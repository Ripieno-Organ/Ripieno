using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Ripieno's own drawstop noise (12 Dec 2026, the user: «quando si tirano questi registri … puoi far fare anche il rumore
/// del registro che si tira?»): the knob pulled out or pushed in on a mechanical console, heard when the stops are drawn
/// on a console theme whose knobs make one (<c>ConsoleTheme.StopSound</c>) and the set has no recorded drawstop noise of
/// its own (the recorded one wins). Synthesised, never taken from a set or a recording (copyright), like
/// <see cref="SyntheticBlower"/>.
/// <para>
/// Modelled on the measures of the recorded ones of Norrfjärden (12 Dec 2026, the user: the first, bright and dry knock
/// «non va bene, ascolta questi»): dark (most of the energy at 60-250 Hz, the wood and the windchest ringing at 70-100 and
/// 140-200 Hz, 1 kHz already 20-25 dB down), about a second long, and not one knock but a mechanism: 0.1-0.3 s of the
/// hand moving the knob, quiet; then a cluster of 5-9 strikes 3-8 ms apart, nearly as strong as each other (rod,
/// trundle, slider reaching their stops); then a rattle dying over 300-400 ms; all in the room of the church. Every stop
/// has a take of its own and always the same (<see cref="TakeOf"/>), a little left or right, as the recorded ones are
/// one per knob.
/// </para>
/// They are percussive pipes of kind StopAction added at the end of every organ (after Ripieno's blower), so the organ's
/// «Rumore dei registri» switches them on and off and sets their level like a recorded one. Built once (a few tens of
/// ms, about 5 MB), kept for the whole run.
/// </summary>
public static class SyntheticStopAction
{
    public const int SampleRate = SyntheticBlower.SampleRate;

    /// <summary>Takes of each way (pull, push): the stops share them out (<see cref="TakeOf"/>).</summary>
    public const int Variants = 10;

    /// <summary>Pipes added to an organ: the pulls first, then the pushes.</summary>
    public const int PipeCount = 2 * Variants;

    /// <summary>Highest peak of a take, dBFS (the recorded ones peak at -6 to -20).</summary>
    internal const double PeakDbfs = -12;

    /// <summary>Length of a take: the mechanism and the room's tail after it.</summary>
    internal const double Seconds = 1.3;

    /// <summary>One sound of the knobs: what a theme names in its <c>StopSound</c>.</summary>
    /// <param name="Key">Kept in the theme files; never changes once published.</param>
    /// <param name="Name">Shown where a list of them is offered (Italian; the UI translates it).</param>
    public sealed record Voice(string Key, string Name);

    /// <summary>The voices; the first is the one played for any key not known.</summary>
    public static IReadOnlyList<Voice> Voices { get; } =
    [
        new("pomello", "Pomello di legno"),
    ];

    /// <summary>The voice of <paramref name="key"/>, null when there is no key (the theme's knobs are silent).</summary>
    public static Voice? VoiceOf(string? key) =>
        string.IsNullOrWhiteSpace(key) ? null : Voices.FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Voices[0];

    /// <summary>The take of a stop (0 .. <see cref="Variants"/>-1), from its name: always the same for the same stop.</summary>
    public static int TakeOf(string name)
    {
        uint h = 2166136261;   // FNV-1a: stable between runs, unlike string.GetHashCode
        foreach (char c in name) h = (h ^ c) * 16777619;
        return (int)(h % Variants);
    }

    /// <summary>The pipes of the drawstop noise, on a windchest (no tremulant, no swell box): <see cref="Variants"/> pulls, then as many pushes.</summary>
    public static PipeSound[] Pipes(int windchest)
    {
        var pipes = new PipeSound[PipeCount];
        for (int i = 0; i < PipeCount; i++)
            pipes[i] = new PipeSound
            {
                Attacks = [new AttackSection { Sample = Takes[i] }],
                AcceptsRetuning = false,
                Windchest = windchest,
                MidiKey = 60,
                Percussive = true,
                NoiseKind = Ripieno.Core.Models.Go.GoNoiseKind.StopAction,
            };
        return pipes;
    }

    private static readonly Lazy<SampleData[]> Built = new(() =>
        Enumerable.Range(0, PipeCount).AsParallel().AsOrdered().Select(i => Take(pull: i < Variants, i % Variants)).ToArray());

    /// <summary>The takes, pulls first: made the first time an organ asks for them.</summary>
    internal static SampleData[] Takes => Built.Value;

    private static SampleData Take(bool pull, int variant)
    {
        // A pull and a push of the same take are the same knob: its wood and its place are drawn from the variant alone
        var knob = new Random(1000 + variant);
        double Spread(Random r, double amount) => 1 + amount * (r.NextDouble() * 2 - 1);
        var modes = Modes(knob, Spread);
        double pan = (knob.Next(2) == 0 ? -1 : 1) * (1.5 + 3 * knob.NextDouble());   // dB, + = right

        var random = new Random((pull ? 100 : 200) + variant);
        int n = (int)(Seconds * SampleRate);
        var excitation = new double[n];
        var handling = new double[n];

        // The hand on the knob: a quiet, dark rubbing with a soft bump or two
        double before = (pull ? 0.12 : 0.08) + (pull ? 0.18 : 0.12) * random.NextDouble();
        Handling(handling, random, before);
        int bumps = random.Next(1, 3);
        for (int b = 0; b < bumps; b++) Strike(excitation, random, before * (0.2 + 0.7 * random.NextDouble()), Db(-24 - 6 * random.NextDouble()));

        // The cluster: rod, trundle and slider reaching their stops, nearly as strong as each other
        double t = before;
        int strikes = pull ? random.Next(6, 10) : random.Next(5, 8);
        Strike(excitation, random, t - 0.004 - 0.004 * random.NextDouble(), Db(-8 - 4 * random.NextDouble()));   // the first touch
        for (int s = 0; s < strikes; s++)
        {
            Strike(excitation, random, t, Db(-6 * random.NextDouble() - (s == 0 ? 0 : 1)));
            t += 0.003 + 0.005 * random.NextDouble();
        }
        // The rattle settling, quieter and sparser as it goes
        double rattle = 0.38 + 0.15 * random.NextDouble();
        for (double r = 0.006; r < rattle; r += 0.004 + 0.012 * random.NextDouble() * (1 + r / rattle))
            Strike(excitation, random, t + r, Db(-9 - 18 * r / rattle - 4 * random.NextDouble()));

        // The wood and the windchest ringing at their own pitches
        var dry = new double[n];
        foreach (var (hz, q, gain) in modes)
        {
            var ring = new SyntheticBlower.BandPass();
            ring.Tune(hz, q);
            for (int i = 0; i < n; i++) dry[i] += gain * ring.Next(excitation[i]);
        }
        // a little of the strike itself, then all of it dark as measured: two poles at 450 Hz, 12 dB an octave over them
        // (the strikes alone are as bright as a click: Norrfjärden is 20-25 dB down at 1 kHz, 40 at 4 kHz)
        double first = 0, second = 0, k = 1 - Math.Exp(-2 * Math.PI * 450.0 / SampleRate);
        for (int i = 0; i < n; i++)
        {
            first += k * (dry[i] + 0.08 * excitation[i] + handling[i] - first);
            second += k * (first - second);
            dry[i] = second;
        }

        // The church: the same sound a moment later from everywhere, a different room in each ear
        var left = Room(dry, seed: 1, wet: 0.6);
        var right = Room(dry, seed: 2, wet: 0.6);
        double gl = Math.Pow(10, -pan / 40), gr = Math.Pow(10, pan / 40);

        double peak = 0;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Max(Math.Abs(left[i] * gl), Math.Abs(right[i] * gr)));
        double strength = (pull ? 1.0 : 0.85) * Spread(random, 0.15);
        double scale = peak > 0 ? 32768 * Math.Pow(10, PeakDbfs / 20) * Math.Min(1, strength) / peak : 0;
        int fade = (int)(0.15 * SampleRate);
        var data = new short[2 * n];
        for (int i = 0; i < n; i++)
        {
            double tail = Math.Min(1.0, (n - 1 - i) / (double)fade);
            data[2 * i] = ToShort(left[i] * gl * scale * tail);
            data[2 * i + 1] = ToShort(right[i] * gr * scale * tail);
        }
        return new SampleData { Data = data, Channels = 2, SampleRate = SampleRate, MidiUnityNote = 60 };
    }

    private static double Db(double db) => Math.Pow(10, db / 20);

    /// <summary>
    /// The pitches a knob's mechanism rings at (frequency, Q, level), moved together a little per knob: the windchest and
    /// the slider low (70-100 Hz, where the recorded ones are strongest), the trundle and the jamb (140-200 Hz), the knob
    /// and its rod higher and fainter. Levels set so that, as measured, 1 kHz falls 20-25 dB under the lows.
    /// </summary>
    private static (double Hz, double Q, double Gain)[] Modes(Random knob, Func<Random, double, double> spread)
    {
        double s = spread(knob, 0.12);
        return
        [
            (82 * s * spread(knob, 0.08), 7, 1.0),
            (105 * s * spread(knob, 0.08), 6, 0.6),
            (165 * s * spread(knob, 0.10), 8, 0.7),
            (230 * s * spread(knob, 0.10), 9, 0.4),
            (380 * s * spread(knob, 0.12), 9, 0.22),
            (620 * s * spread(knob, 0.12), 8, 0.12),
            (1050 * s * spread(knob, 0.15), 6, 0.05),
        ];
    }

    /// <summary>A strike of the mechanism at <paramref name="at"/> seconds: a short burst of noise, a millisecond or two.</summary>
    private static void Strike(double[] x, Random random, double at, double level)
    {
        int start = (int)(at * SampleRate);
        double decay = (0.0008 + 0.0012 * random.NextDouble()) * SampleRate;
        for (int i = Math.Max(0, start); i < Math.Min(x.Length, start + (int)(8 * decay)); i++)
            x[i] += level * 6 * Math.Exp(-(i - start) / decay) * (random.NextDouble() * 2 - 1);
    }

    /// <summary>The hand moving the knob before the mechanism moves: dark noise, rising and falling, 25-35 dB under the strikes.</summary>
    private static void Handling(double[] x, Random random, double seconds)
    {
        int length = Math.Min(x.Length, (int)(seconds * SampleRate));
        var band = new SyntheticBlower.BandPass();
        band.Tune(160 + 120 * random.NextDouble(), 0.8);
        double level = 0.05 + 0.04 * random.NextDouble();
        for (int i = 0; i < length; i++)
        {
            double t = (double)i / length;
            x[i] += level * Math.Sin(Math.PI * t) * band.Next(random.NextDouble() * 2 - 1);
        }
    }

    /// <summary>
    /// A small church around the console (Schroeder: four damped combs in parallel, two all-passes after), its tail about
    /// 1 s; <paramref name="seed"/> moves the delays so each ear hears a room of its own.
    /// </summary>
    private static double[] Room(double[] dry, int seed, double wet)
    {
        int n = dry.Length;
        double scale = SampleRate / 44100.0;
        int[] combs = seed == 1 ? [1557, 1617, 1491, 1422] : [1580, 1640, 1514, 1445];
        int[] passes = seed == 1 ? [225, 556] : [248, 579];
        var sum = new double[n];
        foreach (int c in combs)
        {
            int d = (int)(c * scale);
            var line = new double[d];
            double feedback = Math.Pow(10, -3.0 * d / (1.0 * SampleRate)), damp = 0.35, filtered = 0;
            for (int i = 0, p = 0; i < n; i++, p = (p + 1) % d)
            {
                double y = line[p];
                filtered = y * (1 - damp) + filtered * damp;
                line[p] = dry[i] + filtered * feedback;
                sum[i] += y * 0.25;
            }
        }
        foreach (int a in passes)
        {
            int d = (int)(a * scale);
            var line = new double[d];
            for (int i = 0, p = 0; i < n; i++, p = (p + 1) % d)
            {
                double b = line[p], x = sum[i];
                line[p] = x + 0.5 * b;
                sum[i] = b - 0.5 * line[p];
            }
        }
        var output = new double[n];
        for (int i = 0; i < n; i++) output[i] = dry[i] + wet * sum[i];
        return output;
    }

    private static short ToShort(double v) => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);
}
