using System.Text.Json;
using Ripieno.Core.Audio;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// RipienoSintesi stereosim "cartella di una copia mono" --out cartella [--originale "cartella con A0"] [--forza 0.5] [--coda 250] [--larghezza 0.7]
/// TRIAL of a better simulated stereo for Ripieno's engine (21 Nov 2026, user: «portare lo stereo simulato vicino a
/// quello vero»), made on WAVs so it can be heard in the A/B organ before the native engine is touched.
///
/// Second recipe (the first, a delay between the sides and five early echoes, was heard and judged not lively: its
/// numbers on the whole sound were right, the ear wanted more). What a real pair of microphones gives a HELD note:
/// each harmonic reaches each side through the whole room, direct sound plus thousands of reflections, so its level
/// and phase on that side are those of the room at that one frequency, and they change within a few Hz. Hence
///   - every harmonic has its own left/right difference, another one on the next note;
///   - the small wavering of the pipe's pitch moves each harmonic across that fine pattern, so its level breathes,
///     differently on the two sides and more for the high harmonics (as measured on Serina: fundamental 0.4 dB,
///     eighth harmonic 1.2 dB).
/// A handful of echoes within 22 ms cannot do it: the pattern must be fine, so the tail must be long. Here each side of
/// each place gets a long, thin, dense tail of its own (random pulses dying away, «velvet noise»): no sound of its own,
/// but the right pattern in frequency. With <c>--originale</c> the strength is chosen so that the left/right
/// differences of the harmonics are as wide as in the real stereo stop.
/// In the engine: per place, not per voice (<see cref="StereoPlaces.Count"/> buses, a fixed cost whatever the voices).
/// </summary>
internal static class StereoSim
{
    // The recipe itself (places, delay between the sides, tails) lives in Ripieno.Core.Audio.StereoPlaces: the engine reads the same numbers
    private static (int Delay, float Gain)[] Tail(int group, int side, double strength, double tailMs, int rate) => StereoPlaces.Tail(group, side, rate, strength, tailMs);

    /// <summary>The place of a pipe as the engine's SimulatedStereo gives it (C side left, C# side right, big pipes outer), -1..+1.</summary>
    private static double Place(int key, double width)
    {
        double outward = 1 - (Math.Clamp(key, 36, 96) - 36) / 60.0 * 0.85;
        return (key % 2 == 0 ? -outward : outward) * width;
    }

    /// <summary>Where a pipe is heard from: its place (one of <see cref="StereoPlaces.Count"/>), the pan of each side and which side hears it late.</summary>
    private static (int Group, double[] Pan, int[] Late) Seat(int key, double width, int rate)
    {
        // The pipe takes the nearest of the places from left to right
        int group = StereoPlaces.Of(Place(key, width));
        return (group, StereoPlaces.Pan(group), [StereoPlaces.Late(group, 0, rate), StereoPlaces.Late(group, 1, rate)]);
    }

    /// <summary>
    /// The tail changes the level of each harmonic by chance, so a pipe could come out louder or softer than its
    /// neighbours (heard 21 Nov 2026: one key 6 dB low). The trim of each side puts the pipe back at its own loudness:
    /// what the place does to each of its harmonics, weighed by how strong that harmonic is in the sample.
    /// Computed once per pipe (in the engine: at load), nothing while playing.
    /// </summary>
    public static double[] Trims(float[] x, int from, int to, int rate, int key, double f0, double strength, double tailMs, double width)
    {
        var (group, _, late) = Seat(key, width, rate);
        to = Math.Min(to, x.Length);
        var win = Dsp.Hann(Math.Min(rate, Math.Max(2, to - from)));
        int centre = (from + to) / 2;
        var trims = new double[2];
        for (int side = 0; side < 2; side++)
        {
            var tail = Tail(group, side, strength, tailMs, rate);
            var hz = new List<double>(); var power = new List<double>();
            for (int k = 1; k <= 32 && k * f0 < 0.45 * rate; k++)
            {
                double a = Dsp.Project(x, centre, win, k * f0, rate).Amp;
                hz.Add(k * f0); power.Add(a * a);
            }
            trims[side] = StereoPlaces.Trim(late[side], tail, hz.ToArray(), power.ToArray(), rate);
        }
        return trims;
    }

    /// <summary>
    /// One mono sound into two sides. With a loop (from <paramref name="loopStart"/> to the end) the tail wraps inside
    /// it, so the loop stays seamless; the last tenth of a second before it slides into that wrapped tail.
    /// </summary>
    public static float[][] Make(float[] x, int rate, int key, double[] trims, double strength, double tailMs, double width, int loopStart = -1)
    {
        int frames = x.Length, loop = loopStart >= 0 ? frames - loopStart : 0, slide = rate / 10;
        var (group, pan, lateOf) = Seat(key, width, rate);
        var result = new float[2][];
        for (int side = 0; side < 2; side++)
        {
            var tail = Tail(group, side, strength, tailMs, rate);
            int late = lateOf[side];
            // The pipe keeps its own loudness whatever the tail does to its harmonics
            double norm = pan[side] * trims[side];
            var y = result[side] = new float[frames];
            double Sound(int n, bool wrapped)
            {
                double v = 0;
                int at = n - late;
                if (wrapped) while (at < loopStart) at += loop;
                if (at >= 0) v = x[at];
                foreach (var (delay, gain) in tail)
                {
                    at = n - delay;
                    if (wrapped) while (at < loopStart) at += loop;
                    if (at >= 0) v += gain * x[at];
                }
                return v * norm;
            }
            Parallel.For(0, (frames + 4095) / 4096, block =>
            {
                for (int n = block * 4096; n < Math.Min(frames, block * 4096 + 4096); n++)
                {
                    if (loop == 0 || n < loopStart - slide) y[n] = (float)Sound(n, false);
                    else if (n >= loopStart) y[n] = (float)Sound(n, true);
                    else
                    {
                        // The same instant one loop later is what the loop will carry: slide into it
                        double c = (n - (loopStart - slide)) / (double)slide;
                        y[n] = (float)((1 - c) * Sound(n, false) + c * Sound(n + loop, true));
                    }
                }
            });
        }
        return result;
    }

    /// <summary>What tells a lively image from a flat one, measured on a held note.</summary>
    private sealed record Image(double Alike, double Spread, double Breath);

    /// <summary>
    /// Alike = correlation of the sides; Spread = how different the left/right balance is from one harmonic to the next
    /// (dB, standard deviation over the first 16); Breath = how much that balance moves in time, harmonic by harmonic
    /// (dB, standard deviation over quarter-second slices, mean of the first 8). A pan gives 1, 0 and 0.
    /// </summary>
    private static Image Measure(float[] left, float[] right, int from, int to, double f0, int rate)
    {
        to = Math.Min(to, left.Length);
        var win = Dsp.Hann(rate / 4);
        var balance = new List<double>(); var breath = new List<double>();
        for (int k = 1; k <= 16 && k * f0 < 0.45 * rate; k++)
        {
            var slices = new List<double>();
            for (int c = from + rate / 8; c + rate / 8 <= to; c += rate / 8)
                slices.Add(20 * Math.Log10((Dsp.Project(left, c, win, k * f0, rate).Amp + 1e-9) / (Dsp.Project(right, c, win, k * f0, rate).Amp + 1e-9)));
            if (slices.Count < 3) continue;
            double mean = slices.Average();
            balance.Add(mean);
            if (k <= 8) breath.Add(Math.Sqrt(slices.Sum(v => (v - mean) * (v - mean)) / (slices.Count - 1)));
        }
        double centre = balance.Count > 0 ? balance.Average() : 0;
        double spread = balance.Count > 1 ? Math.Sqrt(balance.Sum(v => (v - centre) * (v - centre)) / (balance.Count - 1)) : 0;
        return new Image(Alike(left, right, from, to), spread, breath.Count > 0 ? breath.Average() : 0);
    }

    public static int Run(string copy, string output, double strength, double tailMs, double width, string? original)
    {
        string stop = Directory.GetDirectories(copy).First(d => Directory.GetFiles(d, "*.wav").Length > 0);
        string to = Path.Combine(output, Path.GetFileName(stop));
        Directory.CreateDirectory(to);
        string measures = Path.Combine(copy, "misure.json");
        if (File.Exists(measures)) File.Copy(measures, Path.Combine(output, "misure.json"), true);
        var files = Directory.GetFiles(stop, "*.wav").Where(f => !f.Contains(SynthesizedSamples.ReleaseSuffix)).Order().ToList();
        int KeyOf(string f) => int.Parse(Path.GetFileName(f)[..3]);
        double Pitch(int key) => 440 * Math.Pow(2, (key + CopyCommand.Shift(key) - 69) / 12.0);

        // The real stereo stop, when given: what the trial has to look like
        var real = new Dictionary<int, Image>();
        if (original != null && File.Exists(measures))
        {
            var rank = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(measures))!;
            foreach (var p in rank.Pipes)
            {
                if (Directory.GetFiles(Path.Combine(original, "A0"), $"{p.Note:000}*.wav").FirstOrDefault() is not { } o) continue;
                var w = Dsp.ReadWav(o);
                if (w.Channels.Length > 1 && w.Frames > w.Rate * 3) real[p.Note] = Measure(w.Channels[0], w.Channels[1], w.Rate * 3 / 2, w.Frames - w.Rate / 10, p.F0, w.Rate);
            }
            // The strength whose left/right differences between harmonics are as wide as the real ones, on a few keys
            if (real.Count > 0)
            {
                double wanted = real.Values.Average(i => i.Spread);
                var sample = files.Where((_, i) => i % Math.Max(1, files.Count / 6) == 0).ToList();
                double best = double.MaxValue;
                foreach (double s in new[] { 0.15, 0.25, 0.35, 0.5, 0.7, 1.0 })
                {
                    double got = sample.Average(f => { var w = Dsp.ReadWav(f); var mono = w.Mono(); var m = Make(mono, w.Rate, KeyOf(f), Trims(mono, CopyLayout.AttackFrames, w.Frames, w.Rate, KeyOf(f), Pitch(KeyOf(f)), s, tailMs, width), s, tailMs, width, CopyLayout.AttackFrames); return Measure(m[0], m[1], CopyLayout.AttackFrames, w.Frames, Pitch(KeyOf(f)), w.Rate).Spread; });
                    Console.WriteLine($"  forza {s:0.00}: differenze tra le armoniche {got:0.0} dB (vero {wanted:0.0} dB)");
                    if (Math.Abs(got - wanted) < best) { best = Math.Abs(got - wanted); strength = s; }
                }
                Console.WriteLine($"  scelta: forza {strength:0.00}");
            }
        }

        Console.WriteLine("  tasto   volume S / D (dB)   somiglianza S/D   differenze tra armoniche (dB)   respiro per armonica (dB)" + (real.Count > 0 ? "     vero: somiglianza, differenze, respiro" : ""));
        var all = new List<Image>(); var levels = new List<double>();
        foreach (string file in files)
        {
            int key = KeyOf(file);
            var w = Dsp.ReadWav(file);
            // The sustained file of a copy: attack, then the loop to the end
            var mono = w.Mono();
            var trims = Trims(mono, CopyLayout.AttackFrames, w.Frames, w.Rate, key, Pitch(key), strength, tailMs, width);
            var sides = Make(mono, w.Rate, key, trims, strength, tailMs, width, CopyLayout.AttackFrames);
            // Loudness of each side against today's pan of the same sound: 0 dB = the pipe kept its level
            var pan = Seat(key, width, w.Rate).Pan;
            double Level(int side) => 10 * Math.Log10(Power(sides[side], CopyLayout.AttackFrames, w.Frames) / (pan[side] * pan[side] * Power(mono, CopyLayout.AttackFrames, w.Frames) + 1e-30) + 1e-30);
            double levelL = Level(0), levelR = Level(1);
            levels.Add(levelL); levels.Add(levelR);
            Dsp.WriteWav24(Path.Combine(to, Path.GetFileName(file)), sides, w.Rate, key, (CopyLayout.AttackFrames, w.Frames - 1));
            string release = Path.Combine(stop, $"{key:000}{SynthesizedSamples.ReleaseSuffix}.wav");
            if (File.Exists(release))
            {
                var r = Dsp.ReadWav(release);
                Dsp.WriteWav24(Path.Combine(to, Path.GetFileName(release)), Make(r.Mono(), r.Rate, key, trims, strength, tailMs, width), r.Rate, key, null);
            }
            var image = Measure(sides[0], sides[1], CopyLayout.AttackFrames, w.Frames, Pitch(key), w.Rate);
            all.Add(image);
            Console.WriteLine($"  {key,4}     {levelL,5:+0.0;-0.0;0.0} {levelR,5:+0.0;-0.0;0.0}        {image.Alike:+0.00;-0.00}                 {image.Spread,4:0.0}                        {image.Breath:0.00}" +
                              (real.TryGetValue(key, out var t) ? $"                {t.Alike:+0.00;-0.00}   {t.Spread,4:0.0}   {t.Breath:0.00}" : ""));
        }
        if (all.Count == 0) return 1;
        Console.WriteLine($"  media: somiglianza {all.Average(i => i.Alike):+0.00;-0.00}, differenze tra armoniche {all.Average(i => i.Spread):0.0} dB, respiro {all.Average(i => i.Breath):0.00} dB" +
                          (real.Count > 0 ? $"; vero {real.Values.Average(i => i.Alike):+0.00;-0.00}, {real.Values.Average(i => i.Spread):0.0} dB, {real.Values.Average(i => i.Breath):0.00} dB" : "") +
                          ". Solo bilanciamento, com'e' oggi: +1.00, 0.0, 0.00.");
        Console.WriteLine($"  volume rispetto a oggi: scarto medio {levels.Average(Math.Abs):0.0} dB, peggiore {levels.MaxBy(Math.Abs):+0.0;-0.0} dB (0 = ogni canna ha tenuto il suo livello).");
        Console.WriteLine("Scritto in " + output);
        return 0;
    }

    private static double Power(float[] x, int from, int to)
    {
        double acc = 0;
        to = Math.Min(to, x.Length);
        for (int i = from; i < to; i++) acc += x[i] * (double)x[i];
        return acc / Math.Max(1, to - from);
    }

    /// <summary>Correlation of the two sides over [from..to).</summary>
    public static double Alike(float[] a, float[] b, int from, int to)
    {
        double ab = 0, aa = 0, bb = 0;
        for (int i = Math.Max(0, from); i < Math.Min(to, a.Length); i++) { ab += a[i] * (double)b[i]; aa += a[i] * (double)a[i]; bb += b[i] * (double)b[i]; }
        return aa > 0 && bb > 0 ? ab / Math.Sqrt(aa * bb) : 0;
    }

    /// <summary>How much the balance between the two sides moves (dB, standard deviation over 50 ms slices): a fixed pan gives 0.</summary>
    public static double Moving(float[] a, float[] b, int from, int to, int rate)
    {
        int slice = rate / 20;
        var db = new List<double>();
        for (int s = Math.Max(0, from); s + slice <= Math.Min(to, a.Length); s += slice)
        {
            double aa = 0, bb = 0;
            for (int i = s; i < s + slice; i++) { aa += a[i] * (double)a[i]; bb += b[i] * (double)b[i]; }
            db.Add(10 * Math.Log10((aa + 1e-20) / (bb + 1e-20)));
        }
        if (db.Count < 2) return 0;
        double mean = db.Average();
        return Math.Sqrt(db.Sum(v => (v - mean) * (v - mean)) / (db.Count - 1));
    }
}
