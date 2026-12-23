using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// What the engine plays when no organ is loaded, so «Prova audio» and the blower's «Ascolta» in General Settings work
/// before any organ is opened (9 Dec 2026, the user: «non puoi tenere un registro anche sintetico fino a che non c'è un
/// organo caricato?»). One synthetic Ripieno (Principale 8', Ottava 4', XV, XIX, XXII, the high ranks breaking
/// back an octave at the top, user 9 Dec: «usa un po' più registri con ripieno») from <see cref="FirstNote"/> to
/// <see cref="LastNote"/>, all ranks in one sample per key, and Ripieno's blower at the end, as on every organ. Made once on first use (a few MB), then kept; a loaded organ replaces it.
/// </summary>
public static class StandInOrgan
{
    public const int FirstNote = 48, LastNote = 84;
    private const int Rate = 48000;

    /// <summary>About 2 s of loop; its exact length holds a whole number of periods of the key's fundamental.</summary>
    private const double LoopSeconds = 2;
    private const int AttackFrames = Rate * 3 / 50;
    private const double PeakDbfs = -14;

    // Partials of a plain diapason, from the fundamental up
    private static readonly double[] Partials = [1, 0.45, 0.28, 0.16, 0.11, 0.07, 0.05, 0.03];

    // The ranks of the Ripieno as harmonics of the key (8', 4', 2', 1 1/3', 1') and their level. Whole harmonics: the
    // fifth pure and every rank locked to the 8', as a tuned plenum (9 Dec 2026: ranks rounded each on its own beat
    // against each other and the test sounded like an accordion).
    private static readonly (int Harmonic, double Level)[] Ranks = [(1, 1), (2, 0.7), (4, 0.5), (6, 0.38), (8, 0.32)];

    /// <summary>Highest pitch a rank may reach: above it the rank breaks back an octave, as a mixture does.</summary>
    private const double BreakHz = 2400;

    /// <summary>Air of the wind in the pipes, under the steady tone, and the chiff of the speech, over it.</summary>
    private const double AirLevel = 0.012, ChiffLevel = 0.25;
    private static readonly Lazy<OrganSound> Built = new(Build);

    /// <summary>The stand-in organ, made the first time it is asked for.</summary>
    public static OrganSound Sound => Built.Value;

    /// <summary>The pipe of a MIDI note, -1 outside the compass.</summary>
    public static int PipeOf(int midiNote) => midiNote is >= FirstNote and <= LastNote ? midiNote - FirstNote : -1;

    private static OrganSound Build()
    {
        int notes = LastNote - FirstNote + 1;
        var pipes = new PipeSound?[notes + 1];
        for (int n = 0; n < notes; n++)
            pipes[n] = new PipeSound { Attacks = [new AttackSection { Sample = Pipe(FirstNote + n) }], MidiKey = FirstNote + n };
        pipes[notes] = SyntheticBlower.Pipe(windchest: 0, key: null);
        // OwnBlower: the blower sounds only in its preview, never left running behind a test
        return new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]], SyntheticBlower = notes, OwnBlower = true };
    }

    private static SampleData Pipe(int note)
    {
        double hz = 440 * Math.Pow(2, (note - 69) / 12.0);
        int periods = (int)Math.Round(hz * LoopSeconds);
        int loopFrames = (int)Math.Round(periods * Rate / hz);   // the pitch moves by under half a cent so the loop closes
        var data = new short[AttackFrames + loopFrames];
        var wave = new double[loopFrames];
        foreach (var (harmonic, level) in Ranks)
        {
            int h = harmonic;
            while (h > 1 && hz * h > BreakHz) h /= 2;
            for (int p = 0; p < Partials.Length; p++)
            {
                double turns = (double)periods * h * (p + 1);   // whole turns in the loop: no seam, no beat between ranks
                if (turns * Rate / loopFrames > 0.45 * Rate) break;
                // Turned by a rotation, not one sine per frame (a few MB of samples made in a fraction of a second)
                double step = 2 * Math.PI * turns / loopFrames, phase = p * 0.7 + harmonic * 0.31;
                double c = Math.Cos(step), s = Math.Sin(step), re = Math.Cos(phase), im = Math.Sin(phase), a = level * Partials[p];
                for (int i = 0; i < loopFrames; i++)
                {
                    wave[i] += a * im;
                    (re, im) = (re * c - im * s, re * s + im * c);
                }
            }
        }
        double peak = 0;
        foreach (double v in wave) peak = Math.Max(peak, Math.Abs(v));
        // A little air, gently filtered; the filter runs round the loop twice so its end meets its start
        var random = new Random(note);
        var air = new double[loopFrames];
        double low = 0, band = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < loopFrames; i++)
            {
                low += 0.25 * (random.NextDouble() * 2 - 1 - low);
                band += 0.5 * (low - band);
                if (pass == 1) air[i] = (low - band) * peak * AirLevel * 6;
            }
        for (int i = 0; i < loopFrames; i++) wave[i] += air[i];
        peak = 0;
        foreach (double v in wave) peak = Math.Max(peak, Math.Abs(v));
        double scale = 32767 * Math.Pow(10, PeakDbfs / 20) / peak;
        // The speech: the tone rising smoothly, with a short breathy chiff that dies away
        for (int i = 0; i < AttackFrames; i++)
        {
            double t = (double)i / AttackFrames, rise = t * t * (3 - 2 * t);
            double chiff = (random.NextDouble() * 2 - 1) * ChiffLevel * Math.Exp(-6 * t) * (1 - Math.Exp(-60 * t));
            data[i] = ToShort((wave[(loopFrames - AttackFrames % loopFrames + i) % loopFrames] * rise + chiff * peak) * scale);
        }
        for (int i = 0; i < loopFrames; i++) data[AttackFrames + i] = ToShort(wave[i] * scale);
        return new SampleData
        {
            Data = data,
            Channels = 1,
            SampleRate = Rate,
            Loops = [new SampleLoop(AttackFrames, AttackFrames + loopFrames - 1)],
            MidiUnityNote = note,
        };
    }

    private static short ToShort(double v) => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);
}