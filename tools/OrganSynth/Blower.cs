using Ripieno.Core.Models.Go;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// The blower of a synthetic organ (22 Nov 2026, user: «vorrei sentire l'accensione del motore che soffia come altri organi»).
/// Like the blower of a Hauptwerk set it is a hidden stop with ONE pipe, always on (<see cref="GoNoiseKind.Blower"/>, so the
/// «Soffiatore» level in the organ settings drives it): the attack is the motor spinning up (hum rising from nothing to
/// 50 Hz with its harmonics, wind coming in), then a seamless loop (steady hum + wind rumble), the release the motor
/// running down when the organ is closed. The loop is periodic by construction (every component has a whole number of
/// cycles in it) so it has no seam and no loop crossfade.
/// </summary>
internal static class Blower
{
    private const int Rate = 48000;
    private const int LoopFrames = 1 << 18;          // 5.46 s
    private const double SpinUp = 4.0, SpinDown = 3.5;   // seconds
    private const double LevelDb = -40;              // RMS of the steady blower (user, 22 Nov: -34 was louder than the music, half the level): the settings slider moves it
    public const string Folder = "Soffiatore";

    /// <summary>Writes the two WAVs into <paramref name="output"/>\Soffiatore and puts the hidden stop on the first manual (the pedal).</summary>
    public static void Add(GoOrgan organ, string output)
    {
        WriteSamples(Path.Combine(output, Folder));
        var pipe = new GoPipe { PipeNumber = 1, SamplePath = Path.Combine(Folder, "soffiatore.wav"), AcceptsRetuning = false, LoadRelease = false };
        pipe.Releases.Add(new GoPipeRelease { SamplePath = Path.Combine(Folder, "soffiatore-rilascio.wav"), MaxKeyPressTime = -1 });
        var rank = new GoRank
        {
            Name = "Rumore: soffiatore", FirstMidiNoteNumber = 60, NumberOfLogicalPipes = 1, WindchestGroupIndex = 1, AcceptsRetuning = false,
        };
        rank.Pipes.Add(pipe);
        organ.Ranks.Add(rank);
        var stop = new GoStop
        {
            Name = "Rumore: soffiatore", NoiseKind = GoNoiseKind.Blower, StoreInGeneral = false, StoreInDivisional = false,
            DefaultToEngaged = true, GcState = -1, Displayed = false, NumberOfAccessiblePipes = 1,
        };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count, PipeCount = 1 });
        organ.Manuals[0].Stops.Add(stop);
    }

    /// <summary>The WAVs only (the live organ deletes every WAV of its folder after building, then asks for these again).</summary>
    public static void WriteSamples(string folder)
    {
        Directory.CreateDirectory(folder);
        var rnd = new Random(497);
        // Wind: two independent periodic noises (left, right) from random-phase spectra
        float[][] wind = [Wind(rnd), Wind(rnd)];
        int hum = (int)Math.Round(50.0 * LoopFrames / Rate);   // bin of 50 Hz: a whole number of cycles per loop
        double motor = hum * (double)Rate / LoopFrames;

        int up = (int)(SpinUp * Rate), down = (int)(SpinDown * Rate);
        var steady = new float[2][];
        var attack = new float[2][];
        var release = new float[2][];
        for (int c = 0; c < 2; c++)
        {
            steady[c] = new float[LoopFrames];
            for (int i = 0; i < LoopFrames; i++) steady[c][i] = (float)(wind[c][i] + Hum(2 * Math.PI * motor * i / Rate, 1.0));
        }
        // Spin-up: hum frequency follows ramp r(t) 0 -> 1 and ends on phase 0, where the loop starts; the wind is the end of
        // the periodic noise (so it flows into the loop) rising with the motor
        var ramp = new double[up];
        for (int i = 0; i < up; i++) { double t = (double)i / up; ramp[i] = 1 - Math.Pow(1 - t, 2.2); }   // fast at first, settling
        var phase = new double[up];
        double acc = 0;
        for (int i = up - 1; i >= 0; i--) { acc += ramp[i] / Rate; phase[i] = -2 * Math.PI * motor * acc; }
        for (int c = 0; c < 2; c++)
        {
            attack[c] = new float[up];
            for (int i = 0; i < up; i++)
            {
                double t = (double)i / up, env = t * t * (3 - 2 * t);
                double w = wind[c][LoopFrames - up + i] * env * (0.35 + 0.65 * ramp[i]);
                attack[c][i] = (float)(w + Hum(phase[i], env * ramp[i]));
            }
        }
        // Spin-down: the loop goes on (phase 0 at its start), the motor slows and the wind dies away
        var rampDown = new double[down];
        var phaseDown = new double[down];
        acc = 0;
        for (int i = 0; i < down; i++)
        {
            double t = (double)i / down;
            rampDown[i] = Math.Pow(1 - t, 1.6);
            phaseDown[i] = 2 * Math.PI * motor * acc;
            acc += rampDown[i] / Rate;
        }
        for (int c = 0; c < 2; c++)
        {
            release[c] = new float[down];
            for (int i = 0; i < down; i++)
            {
                double t = (double)i / down, env = Math.Pow(1 - t, 1.8);
                release[c][i] = (float)(wind[c][i] * env * (0.2 + 0.8 * rampDown[i]) + Hum(phaseDown[i], env * rampDown[i]));
            }
        }

        // Level: RMS of the steady part to LevelDb
        double e = 0;
        for (int c = 0; c < 2; c++) for (int i = 0; i < LoopFrames; i++) e += steady[c][i] * (double)steady[c][i];
        double scale = Math.Pow(10, LevelDb / 20) / Math.Sqrt(e / (2.0 * LoopFrames));
        foreach (var set in new[] { steady, attack, release })
            foreach (var ch in set) for (int i = 0; i < ch.Length; i++) ch[i] = (float)(ch[i] * scale);

        // soffiatore.wav = spin-up then the loop; the loop is the steady part, played over and over
        var whole = new float[2][];
        for (int c = 0; c < 2; c++)
        {
            whole[c] = new float[up + LoopFrames];
            attack[c].CopyTo(whole[c], 0);
            steady[c].CopyTo(whole[c], up);
        }
        Dsp.WriteWav24(Path.Combine(folder, "soffiatore.wav"), whole, Rate, 60, (up, up + LoopFrames - 1));
        Dsp.WriteWav24(Path.Combine(folder, "soffiatore-rilascio.wav"), release, Rate, 60, null);
        Console.WriteLine($"Soffiatore: accensione {SpinUp:0.#} s, ciclo {LoopFrames / (double)Rate:0.0} s, spegnimento {SpinDown:0.#} s, livello {LevelDb} dB");
    }

    /// <summary>The motor: 50 Hz with the harmonics an induction motor and its fan give; phase is of the 50 Hz.</summary>
    private static double Hum(double phase, double amount) =>
        amount * (0.5 * Math.Sin(phase) + 0.30 * Math.Sin(2 * phase + 0.7) + 0.16 * Math.Sin(3 * phase + 1.9) + 0.10 * Math.Sin(4 * phase + 0.2) + 0.05 * Math.Sin(6 * phase + 2.6)) * 0.35;

    /// <summary>Wind rumble: noise, strong under 300 Hz, falling above 700 Hz; periodic in <see cref="LoopFrames"/>.</summary>
    private static float[] Wind(Random rnd)
    {
        var re = new double[LoopFrames];
        var im = new double[LoopFrames];
        for (int k = 1; k < LoopFrames / 2; k++)
        {
            double f = (double)k * Rate / LoopFrames;
            if (f < 25 || f > 6000) continue;
            double a = (f < 300 ? Math.Sqrt(f / 300) : 1) / (1 + Math.Pow(f / 700, 2)) * (f < 40 ? (f - 25) / 15 : 1);
            double ph = rnd.NextDouble() * 2 * Math.PI;
            re[k] = a * Math.Cos(ph); im[k] = a * Math.Sin(ph);
            re[LoopFrames - k] = re[k]; im[LoopFrames - k] = -im[k];
        }
        Dsp.Fft(re, im, inverse: true);
        double peakSq = 0;
        foreach (double v in re) peakSq += v * v;
        double norm = 0.12 / Math.Sqrt(peakSq / LoopFrames);
        var o = new float[LoopFrames];
        for (int i = 0; i < LoopFrames; i++) o[i] = (float)(re[i] * norm);
        return o;
    }
}
