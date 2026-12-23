using System.Collections.Concurrent;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Ripieno's own blower (the organ's «elettroventilatore»), for the organs whose set has no recorded one or in place of
/// it: a fan coming up to speed, then running. The user picks the voice organ by organ (10 Dec 2026; in General Settings
/// before) among the ones listed in <see cref="Voices"/> (9 Dec 2026, chosen by ear from a dozen trials). Synthesised, never taken from a set or a recording (copyright): each voice is
/// a spectral shape (<see cref="SyntheticBlowerShapes"/>) filled with random phases and turned back into sound once, so the
/// running part is exactly periodic and loops with no seam. The spin-up is that same sound read slower at first (a fan's
/// noise rises in pitch with its speed), so it joins the loop without a step.
/// Built once per voice (about 0.1 s, a few MB), kept for the whole run; the engine plays it as one looping pipe of kind
/// Blower, so the per-organ «Volume elettroventilatore» acts on it like on a recorded blower.
/// </summary>
public static class SyntheticBlower
{
    public const int SampleRate = 48000;

    /// <summary>2^19 frames, about 11 s: the running part, long enough that the loop is not heard as a repeat.</summary>
    internal const int LoopFrames = 1 << 19;

    /// <summary>Loudness of the running part, A-weighted, in dBFS (the voices sound equally loud whatever their spectrum).</summary>
    internal const double LevelDbA = -38;

    /// <summary>Highest peak allowed, dBFS (a voice with strong lows is held down by it rather than by its loudness).</summary>
    internal const double PeakDbfs = -6;

    /// <summary>One voice: how it sounds (power at a frequency, linear) and how it starts.</summary>
    /// <param name="Key">Kept in the settings; never changes once published.</param>
    /// <param name="Name">Shown in the list (Italian; the UI translates it).</param>
    /// <param name="Power">Power of the running sound at a frequency, linear, any scale.</param>
    /// <param name="SpinUpSeconds">Time from switch-on to full speed.</param>
    /// <param name="StartSpeed">Speed at switch-on, 0..1 of the running speed.</param>
    /// <param name="WobbleHz">Slow beat of the blades (0 = none) and its depth.</param>
    /// <param name="Whoop">Level of the noise falling in pitch while the motor starts (0 = none), as in the big fan.</param>
    /// <param name="LeverClick">The click of the lever that switches the motor on, at the start.</param>
    public sealed record Voice(string Key, string Name, Func<double, double> Power, double SpinUpSeconds, double StartSpeed,
        double WobbleHz = 0, double WobbleDepth = 0, double Whoop = 0, bool LeverClick = false);

    private static double Desk(double hz, double shift) => SyntheticBlowerShapes.Power(SyntheticBlowerShapes.Desk, hz / shift);
    private static double Industrial(double hz, double shift) => SyntheticBlowerShapes.Power(SyntheticBlowerShapes.Industrial, hz / shift);
    private static double BigFan(double hz, double shift) => SyntheticBlowerShapes.Power(SyntheticBlowerShapes.BigFanLines, hz / shift);
    private static double BigFanAir(double hz, double shift) => 0.35 * SyntheticBlowerShapes.Power(SyntheticBlowerShapes.BigFanSmooth, hz / shift);
    private static double HighCut(double hz, double at) => 1 / (1 + Math.Pow(hz / at, 4));
    /// <summary>The low rumble of a big blower, around 45 Hz (the Hauptwerk recording of Szczecinek).</summary>
    private static double Rumble(double hz) => 1 / (1 + Math.Pow((hz - 45) / 10, 2));

    /// <summary>The voices offered, in the order of the list; the first is the default.</summary>
    public static IReadOnlyList<Voice> Voices { get; } =
    [
        // 9 Dec 2026, the user: only these six kept (the household-vacuum ones, their mix and «grande e lento» removed),
        // all named «Modello n» under «Elettroventilatore di Ripieno» (no fan or vacuum names: nothing that is not the organ's). Keys never reused.
        new("ventola-fischi-attenuati", "Modello 1", h => 0.5 * BigFan(h, 0.8) + 0.5 * BigFanAir(h, 0.8), 7.0, 0.50, Whoop: 0.6, LeverClick: true),
        new("tavolo-grave", "Modello 2", h => Desk(h, 0.6), 6.0, 0.10, 8, 0.10),
        new("industriale", "Modello 3", h => Industrial(h, 1.0), 3.0, 0.20),
        new("industriale-grave", "Modello 4", h => Industrial(h, 0.65), 4.0, 0.15),
        new("industriale-morbido", "Modello 5", h => Industrial(h, 0.8) * HighCut(h, 1500), 4.0, 0.15),
        new("come-szczecinek", "Modello 6", h => Industrial(h, 0.7) * HighCut(h, 2500) + 2.0 * Rumble(h), 4.5, 0.12),
    ];

    /// <summary>The voice of <paramref name="key"/>, the first one when unknown or empty.</summary>
    public static Voice VoiceOf(string? key) => Voices.FirstOrDefault(v => v.Key == key) ?? Voices[0];


    /// <summary>The blower as a pipe of the organ, on a windchest of its own (no tremulant, no swell box).</summary>
    public static PipeSound Pipe(int windchest, string? key) => new()
    {
        Attacks = [new AttackSection { Sample = Sample(key) }],
        AcceptsRetuning = false,
        Windchest = windchest,
        MidiKey = 36,
        NoiseKind = Ripieno.Core.Models.Go.GoNoiseKind.Blower,
    };

    private static readonly ConcurrentDictionary<string, Lazy<SampleData>> Built = new();

    /// <summary>The sound of a voice: made the first time it is asked for, then kept (every voice asked keeps its own).</summary>
    public static SampleData Sample(string? key)
    {
        var voice = VoiceOf(key);
        return Built.GetOrAdd(voice.Key, _ => new Lazy<SampleData>(() => Build(voice))).Value;
    }

    /// <summary>Where the loop starts in a voice's sound: the end of its spin-up.</summary>
    internal static int SpinUpFrames(Voice voice) => (int)(voice.SpinUpSeconds * SampleRate);

    private static SampleData Build(Voice voice)
    {
        var (left, right) = Running(voice);
        double energy = 0;
        float peak = 0;
        for (int i = 0; i < LoopFrames; i++)
        {
            energy += (double)left[i] * left[i] + (double)right[i] * right[i];
            peak = Math.Max(peak, Math.Max(Math.Abs(left[i]), Math.Abs(right[i])));
        }
        double rmsA = Math.Sqrt(energy / (2.0 * LoopFrames) * AWeightedShare(voice));
        double scale = rmsA > 0 ? 32768 * Math.Pow(10, LevelDbA / 20) / rmsA : 0;
        if (peak > 0) scale = Math.Min(scale, 32768 * Math.Pow(10, PeakDbfs / 20) / peak);

        int spin = SpinUpFrames(voice);
        var data = new short[(spin + LoopFrames) * 2];
        // Spin-up: the running sound read at the motor's speed (pitch and level rise together), placed so that it ends on a
        // whole frame of the loop; from there the loop goes on frame by frame
        double read = 0;
        for (int i = 0; i < spin; i++) read += Speed(voice, i, spin);
        double position = Math.Ceiling(read) - read;
        int loopStart = (int)Math.Ceiling(read) % LoopFrames;
        var whoop = new Whoop(voice, spin);
        var click = voice.LeverClick ? LeverClick.Make() : null;
        double steady = Math.Sqrt(energy / (2.0 * LoopFrames));
        for (int i = 0; i < spin; i++)
        {
            double speed = Speed(voice, i, spin), level = Math.Pow(speed, 2.5);
            double l = Cubic(left, position) * level, r = Cubic(right, position) * level;
            position += speed;
            var (wl, wr) = whoop.Next(i, steady);
            l += wl;
            r += wr;
            if (click != null && i < click.Left.Length)
            {
                l += click.Left[i] * steady * LeverClick.LevelOverRunning;
                r += click.Right[i] * steady * LeverClick.LevelOverRunning;
            }
            data[2 * i] = ToShort(l * scale);
            data[2 * i + 1] = ToShort(r * scale);
        }
        for (int i = 0; i < LoopFrames; i++)
        {
            int j = (loopStart + i) % LoopFrames;
            data[2 * (spin + i)] = ToShort(left[j] * scale);
            data[2 * (spin + i) + 1] = ToShort(right[j] * scale);
        }
        return new SampleData
        {
            Data = data,
            Channels = 2,
            SampleRate = SampleRate,
            Loops = [new SampleLoop(spin, spin + LoopFrames - 1)],
            MidiUnityNote = 36,
        };
    }

    private static short ToShort(double v) => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);

    /// <summary>Speed of the motor at frame <paramref name="i"/> of the spin-up, from the start speed to 1, fast at first.</summary>
    private static double Speed(Voice voice, int i, int spin)
    {
        double t = spin > 0 ? (double)i / spin : 1;
        return voice.StartSpeed + (1 - voice.StartSpeed) * (1 - (1 - t) * (1 - t));
    }

    /// <summary>
    /// The running sound, both channels, exactly periodic over <see cref="LoopFrames"/>. Under 200 Hz the two channels
    /// are one sound (a rumble that long is heard in both ears); above it each bin's phase is moved by a random amount up
    /// to a quarter turn either way, so the air is a little wider than the motor. The move is uniform: a phase drawn as a
    /// mix of two uniform ones would leave a coherent part, heard as a click at every loop (found 9 Dec 2026).
    /// </summary>
    private static (float[] Left, float[] Right) Running(Voice voice)
    {
        var fft = new Fft(LoopFrames);
        double bin = (double)SampleRate / LoopFrames;
        var random = new Random(11);
        var shared = new double[LoopFrames / 2];
        var magnitude = new double[LoopFrames / 2];
        for (int k = 1; k < LoopFrames / 2; k++)
        {
            double hz = k * bin;
            magnitude[k] = Math.Sqrt(Math.Max(0, voice.Power(hz))) / (1 + Math.Pow(20 / hz, 4));
            shared[k] = random.NextDouble() * 2 * Math.PI;
        }
        var channels = new float[2][];
        for (int c = 0; c < 2; c++)
        {
            var re = new float[LoopFrames];
            var im = new float[LoopFrames];
            for (int k = 1; k < LoopFrames / 2; k++)
            {
                double phase = shared[k];
                if (c == 1 && k * bin >= 200) phase += 0.5 * (random.NextDouble() * 2 * Math.PI - Math.PI);
                re[k] = (float)(magnitude[k] * Math.Cos(phase));
                im[k] = (float)(magnitude[k] * Math.Sin(phase));
                re[LoopFrames - k] = re[k];
                im[LoopFrames - k] = -im[k];
            }
            fft.Inverse(re, im);
            if (voice.WobbleHz > 0)
            {
                double wobble = Math.Round(voice.WobbleHz / bin) * bin;   // a whole number of beats in the loop
                for (int i = 0; i < LoopFrames; i++) re[i] *= (float)(1 + voice.WobbleDepth * Math.Sin(2 * Math.PI * wobble * i / SampleRate));
            }
            channels[c] = re;
        }
        return (channels[0], channels[1]);
    }

    /// <summary>Share of a voice's power the ear weighs (A-weighting), so voices of different spectra sound as loud.</summary>
    private static double AWeightedShare(Voice voice)
    {
        double all = 0, weighed = 0;
        for (double f = 20; f < 16000; f *= 1.01)
        {
            double p = Math.Max(0, voice.Power(f)) / (1 + Math.Pow(20 / f, 4)) * f;
            double f2 = f * f;
            double ra = 12194.0 * 12194 * f2 * f2 / ((f2 + 20.6 * 20.6) * Math.Sqrt((f2 + 107.7 * 107.7) * (f2 + 737.9 * 737.9)) * (f2 + 12194.0 * 12194));
            all += p;
            weighed += p * ra * ra * Math.Pow(10, 0.2);
        }
        return all > 0 ? weighed / all : 1;
    }

    /// <summary>Catmull-Rom read of a periodic sound between its frames.</summary>
    private static float Cubic(float[] x, double p)
    {
        int n = x.Length, i = (int)Math.Floor(p);
        double t = p - i;
        float a = x[((i - 1) % n + n) % n], b = x[(i % n + n) % n], c = x[((i + 1) % n + n) % n], d = x[((i + 2) % n + n) % n];
        return (float)(b + 0.5 * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a))));
    }

    /// <summary>
    /// The noise falling in pitch while a big motor starts (about 400 Hz down to 40 Hz over the spin-up, loud at first and
    /// fading into the running sound): a resonant band on white noise whose centre glides down.
    /// </summary>
    private sealed class Whoop(Voice voice, int spin)
    {
        private readonly Random _random = new(21);
        private BandPass _left, _right;

        public (double Left, double Right) Next(int i, double steady)
        {
            if (voice.Whoop <= 0 || spin <= 0) return (0, 0);
            double t = (double)i / spin, centre = 40 + 360 * Math.Pow(1 - t, 1.5), q = 6;
            _left.Tune(centre, q);
            _right.Tune(centre, q);
            // A band-pass of white noise keeps sqrt(band / Nyquist) of it: divided out, so the level is the band's own
            double level = voice.Whoop * steady * 1.5 / (0.577 * Math.Sqrt(centre / q / (SampleRate / 2.0)))
                * Math.Min(1, t * 20) * Math.Pow(1 - t, 0.7);
            double xl = _random.NextDouble() * 2 - 1, xr = 0.7 * xl + 0.3 * (_random.NextDouble() * 2 - 1);
            return (_left.Next(xl) * level, _right.Next(xr) * level);
        }
    }

    /// <summary>
    /// The lever that switches the motor on: a first tick as it is thrown, the latch's snap 48 ms later with two small
    /// bounces, crisp metal ringing and only a small thump of the contactor. The user asked for it half as loud as a first
    /// trial and «tipo una leva che aziono e che fa lo scatto» (9 Dec 2026).
    /// </summary>
    private sealed record LeverClick(float[] Left, float[] Right)
    {
        /// <summary>Loudness of its first 60 ms over the running sound's RMS.</summary>
        public const double LevelOverRunning = 2.25;

        public static LeverClick Make() => new(Channel(31), Channel(32));

        private static float[] Channel(int seed)
        {
            int n = (int)(0.6 * SampleRate);
            var random = new Random(seed);
            (double At, double Level)[] strikes = [(0.0, 0.45), (0.048, 1.0), (0.056, 0.35), (0.071, 0.15)];
            var excitation = new double[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / SampleRate, e = 0;
                foreach (var (at, level) in strikes) if (t >= at) e += level * Math.Exp(-(t - at) / 0.0015);
                excitation[i] = e * (random.NextDouble() * 2 - 1);
            }
            var x = new double[n];
            (double Hz, double Q, double Gain)[] rings = [(1750, 18, 0.8), (3150, 20, 0.7), (5200, 22, 0.5), (8800, 6, 0.3), (640, 8, 0.25)];
            foreach (var (hz, q, gain) in rings)
            {
                var ring = new BandPass();
                ring.Tune(hz, q);
                for (int i = 0; i < n; i++) x[i] += gain * ring.Next(excitation[i]) * 6;
            }
            double low = 0, k = 1 - Math.Exp(-2 * Math.PI * 140.0 / SampleRate);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / SampleRate;
                low += k * (random.NextDouble() * 2 - 1 - low);
                x[i] += 0.4 * excitation[i] + (t >= 0.048 ? 2.5 * low * Math.Exp(-(t - 0.048) / 0.06) : 0);
            }
            double sum = 0;
            int head = (int)(0.06 * SampleRate);
            for (int i = 0; i < head; i++) sum += x[i] * x[i];
            double norm = sum > 0 ? 1 / Math.Sqrt(sum / head) : 0;
            var o = new float[n];
            for (int i = 0; i < n; i++) o[i] = (float)(x[i] * norm * Math.Min(1.0, (n - i) / (0.1 * SampleRate)));
            return o;
        }
    }

    /// <summary>
    /// A resonant band-pass (RBJ, constant 0 dB peak gain), retunable between samples: the whoop's gliding band, the lever's
    /// rings and the wood of the drawstops (<see cref="SyntheticStopAction"/>).
    /// </summary>
    internal struct BandPass
    {
        private double _b0, _a1, _a2, _z1, _z2;

        public void Tune(double hz, double q)
        {
            double w0 = 2 * Math.PI * hz / SampleRate, alpha = Math.Sin(w0) / (2 * q), a0 = 1 + alpha;
            _b0 = alpha / a0;
            _a1 = -2 * Math.Cos(w0) / a0;
            _a2 = (1 - alpha) / a0;
        }

        public double Next(double x)
        {
            double y = _b0 * x + _z1;
            _z1 = -_a1 * y + _z2;
            _z2 = -_b0 * x - _a2 * y;
            return y;
        }
    }
}
