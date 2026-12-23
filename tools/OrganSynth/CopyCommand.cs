using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// RipienoSintesi copia "cartella registro (A0/R0)" --out cartella [--nome Principale] [--piedi 8] [--solo 48,60]
/// The synthetic copy of a real stop: measures every pipe (<see cref="CopyMeasure"/>), makes it again from the numbers
/// (<see cref="CopySynth"/>) and checks the result against the original, band by band, in attack, sustain and release.
/// Writes the WAVs where «confronto» looks for them, copia.json.gz (the numbers) and verifica.md (the check).
///   RipienoSintesi copia prova --out cartella   makes a known test pipe first: the tool checked without any real set
/// </summary>
internal static class CopyCommand
{
    private sealed record Part(double Level, double Worst, double WorstHz, double[] Real, double[] Copy);
    /// <summary>Another draw of the random parts (--seme): how much of a difference is chance.</summary>
    public static int SeedShift;

    private sealed record Row(int Note, double F0, Part Attack, Part Sustain, Part Release, string Life, string Image);

    /// <summary>--mono: the two sides of a stereo original folded into one, stereo left to Ripieno.</summary>
    public static bool Mono;

    /// <summary>--trasponi n: semitones the samples sound above their key (12 for a 4' stop); files stay named by key.</summary>
    public static Func<int, int> Shift = _ => 0;

    /// <summary>"12" for the whole rank, or "36=24,48=12": from each key up the shift in semitones (breaks of an Italian ripieno).</summary>
    public static Func<int, int> ParseShift(string text)
    {
        if (int.TryParse(text, out int all)) return _ => all;
        var steps = text.Split(',').Select(s => s.Split('=')).Select(a => (From: int.Parse(a[0]), By: int.Parse(a[1]))).OrderBy(a => a.From).ToArray();
        return key => steps.LastOrDefault(s => key >= s.From).By;
    }

    /// <summary>--vita: how much the slow movement of harmonics and pitch is strengthened (1 = as measured).</summary>
    public static double LifeGain = 1;
    private static readonly int[] LifeHarmonics = [1, 2, 4, 8];

    public static int Run(string folder, string output, string name, double feet, string? only)
    {
        if (folder == "prova") folder = TestPipe(Path.Combine(output, "originale-di-prova"));
        string attacks = Directory.Exists(Path.Combine(folder, "A0")) ? Path.Combine(folder, "A0") : folder;
        string releases = Path.Combine(folder, "R0");
        // The old measure gives the pitch of every pipe, and «confronto» reads it to pair the two stops
        var old = Measure.Rank(folder, 0, Shift);
        var wanted = only?.Split(',').Select(int.Parse).ToHashSet();
        var pipes = old.Pipes.Where(p => wanted == null || wanted.Contains(p.Note)).ToList();
        if (pipes.Count == 0) { Console.Error.WriteLine("Nessuna canna da copiare in " + folder); return 1; }
        old.Pipes = pipes;

        string stopFolder = Path.Combine(output, $"{name} {feet:0.##}");
        Directory.CreateDirectory(stopFolder);
        var rank = new RankCopy { Source = old.Source, Rate = old.Rate };
        var voices = new List<Synth.Voice>(); var keys = new List<int>();
        var rows = new List<Row>();
        foreach (var p in pipes)
        {
            string file = Directory.GetFiles(attacks, $"{p.Note:000}*.wav").First(f => !f.Contains("rilascio"));
            string? rel = Path.Combine(releases, Path.GetFileName(file));
            if (!File.Exists(rel)) rel = null;
            try
            {
                var copy = CopyMeasure.Pipe(file, rel, p.Note + Shift(p.Note), p.F0, Mono, out var regions);
                int seed = SynthesizedSamples.Seed(name, p.Note) + SeedShift;
                if (LifeGain != 1)
                {
                    copy.PitchSway = copy.PitchSway.Select(v => v * LifeGain).ToArray();
                    foreach (var ch in copy.Channels)
                    {
                        ch.AmpSway = ch.AmpSway.Select(r => r.Select(v => v * LifeGain).ToArray()).ToArray();
                        ch.PhaseSway = ch.PhaseSway.Select(r => r.Select(v => v * LifeGain).ToArray()).ToArray();
                    }
                }
                Enliven(file, copy, regions, old.Rate, seed);
                rows.Add(Check(file, rel, copy, regions, old.Rate, seed));
                rank.Pipes.Add(copy);
                // What is kept: tuned to equal temperament at 440, Ripieno applies the temperament
                voices.Add(CopySynth.Make(copy, p.Note + Shift(p.Note), old.Rate, seed)); keys.Add(p.Note);
                var r = rows[^1];
                Console.WriteLine($"  {p.Note}: {copy.F0,8:0.00} Hz, {copy.Channels[0].Amp.Length,3} armonici, {copy.Channels.Count} canal{(copy.Channels.Count > 1 ? "i" : "e")}, scarto peggiore attacco {r.Attack.Worst:+0.0;-0.0} dB, " +
                                  $"sostegno {r.Sustain.Worst:+0.0;-0.0} dB, rilascio {r.Release.Worst:+0.0;-0.0} dB");
            }
            catch (InvalidDataException e) { Console.Error.WriteLine($"  {p.Note}: saltata, {e.Message}"); }
        }
        if (voices.Count == 0) return 1;

        // One scale for the whole rank, only down, so the loudest pipe peaks at -1 dB
        double peak = voices.SelectMany(v => v.Sustain.Concat(v.Release)).Max(ch => ch.Max(Math.Abs));
        float scale = (float)Math.Min(1, 0.89 / Math.Max(peak, 1e-9));
        foreach (string stale in Directory.GetFiles(stopFolder, "*.wav")) File.Delete(stale);
        for (int vi = 0; vi < voices.Count; vi++)
        {
            var v = voices[vi];
            foreach (var ch in v.Sustain.Concat(v.Release)) for (int i = 0; i < ch.Length; i++) ch[i] *= scale;
            Dsp.WriteWav24(Path.Combine(stopFolder, $"{keys[vi]:000}.wav"), v.Sustain, v.Rate, v.Note, (v.LoopStart, v.LoopEnd));
            if (v.Release.Length > 0) Dsp.WriteWav24(Path.Combine(stopFolder, $"{keys[vi]:000}{SynthesizedSamples.ReleaseSuffix}.wav"), v.Release, v.Rate, v.Note, null);
        }
        File.WriteAllText(Path.Combine(output, "misure.json"), JsonSerializer.Serialize(old));
        using (var gz = new GZipStream(File.Create(Path.Combine(output, "copia.json.gz")), CompressionLevel.Optimal))
            JsonSerializer.Serialize(gz, rank);
        string report = Report(rows, old.Source, scale);
        File.WriteAllText(Path.Combine(output, "verifica.md"), report, Encoding.UTF8);
        Console.WriteLine(report[report.IndexOf("## Riassunto", StringComparison.Ordinal)..]);
        Console.WriteLine("Scritto in " + output);
        return 0;
    }

    private static double Worst(Row r) => new[] { r.Attack, r.Sustain, r.Release }.Max(p => Math.Abs(p.Worst));

    private static float[] Fold(float[][] sides)
    {
        var sum = new float[sides[0].Length];
        foreach (var s in sides) for (int i = 0; i < sum.Length; i++) sum[i] += s[i] / sides.Length;
        return sum;
    }

    /// <summary>The copy made again at the pitch of the original and compared with it in third-octave bands.</summary>
    private static Row Check(string file, string? releaseFile, PipeCopy copy, CopyMeasure.Regions at, int rate, int seed)
    {
        var sides = CopyMeasure.Sides(Dsp.ReadWav(file), Mono);
        var x = Fold(sides);
        var v = CopySynth.Make(copy, copy.Note, rate, seed, copy.F0);
        var made = Fold(v.Sustain);
        int head = rate * 3 / 10;
        var attack = Compare(x, at.AttackStart, at.AttackStart + head, made, 0, head, 4096, rate);
        var sustain = Compare(x, at.SteadyStart, at.SteadyEnd, made, CopyLayout.AttackFrames, made.Length, 16384, rate);
        var release = new Part(0, 0, 0, [], []);
        if (releaseFile != null && v.Release.Length > 0)
        {
            var rel = Dsp.ReadWav(releaseFile).Mono();
            var madeRel = Fold(v.Release);
            // Up to the tail fade of the copy, one second at most
            int span = Math.Min(Math.Min(rel.Length, madeRel.Length - rate / 20), rate);
            if (span > 4096) release = Compare(rel, 0, span, madeRel, 0, span, 4096, rate);
        }
        // Life: how much the level of a harmonic moves from one half second to the next, original / copy (first side)
        string life = string.Join(" · ", LifeHarmonics.Where(k => k <= copy.Channels[0].Amp.Length).Select(k =>
            $"{k}ª {Life(sides[0], at.SteadyStart, at.SteadyEnd, k * copy.F0, rate):0.00}/{Life(v.Sustain[0], CopyLayout.AttackFrames, made.Length, k * copy.F0, rate):0.00}"));
        // Image: how alike the two sides are, as a whole and in how their loudness moves over time
        string image = sides.Length < 2 ? "mono" :
            $"{StereoSim.Alike(sides[0], sides[1], at.SteadyStart, at.SteadyEnd):+0.00;-0.00}/{StereoSim.Alike(v.Sustain[0], v.Sustain[1], CopyLayout.AttackFrames, made.Length):+0.00;-0.00} · " +
            $"{StereoSim.Moving(sides[0], sides[1], at.SteadyStart, at.SteadyEnd, rate):0.00}/{StereoSim.Moving(v.Sustain[0], v.Sustain[1], CopyLayout.AttackFrames, made.Length, rate):0.00}";
        return new Row(copy.Note, copy.F0, attack, sustain, release, life, image);
    }

    private static void Enliven(string file, PipeCopy copy, CopyMeasure.Regions at, int rate, int seed) =>
        CopyLife.Enliven(Dsp.ReadWav(file), copy, at, rate, seed, Mono);

    internal static double Life(float[] x, int from, int to, double hz, int rate) => CopyLife.Life(x, from, to, hz, rate);

    private static Part Compare(float[] a, int a0, int a1, float[] b, int b0, int b1, int size, int rate)
    {
        var real = CopyDsp.Thirds(CopyDsp.Psd(a, a0, a1, size, rate), rate);
        var copy = CopyDsp.Thirds(CopyDsp.Psd(b, b0, b1, size, rate), rate);
        double top = real.Max(), worst = 0, hz = 0;
        // «Worst» only among the bands within 30 dB of the strongest: a nearly silent band between two harmonics is masked
        for (int i = 0; i < real.Length; i++)
        {
            if (real[i] < top * 1e-3) continue;
            double d = 10 * Math.Log10((copy[i] + 1e-20) / (real[i] + 1e-20));
            if (Math.Abs(d) > Math.Abs(worst)) { worst = d; hz = SynthLayout.BandCentres[i]; }
        }
        return new Part(10 * Math.Log10((copy.Sum() + 1e-20) / (real.Sum() + 1e-20)), worst, hz, real, copy);
    }

    private static string Report(List<Row> rows, string source, double scale)
    {
        var s = new StringBuilder();
        s.AppendLine($"# Copia sintetica di «{source}»: verifica").AppendLine();
        s.AppendLine("Ogni canna rifatta dai numeri è confrontata con l'originale in bande di terzo d'ottava («peggiore» è cercata solo tra le bande entro 30 dB dalla più forte: quelle più deboli sono coperte).");
        s.AppendLine("«Livello» = differenza di volume complessivo, «peggiore» = la banda che si scosta di più. Sotto 1-2 dB l'orecchio non distingue.");
        s.AppendLine("«Vita» = di quanti dB si muove il livello di un'armonica da un mezzo secondo all'altro: originale/copia, per la 1ª, 2ª, 4ª e 8ª armonica.");
        s.AppendLine("«Immagine stereo» = somiglianza tra sinistra e destra (1 = uguali) e di quanti dB oscilla l'equilibrio tra i due lati, originale/copia.").AppendLine();
        s.AppendLine("| Tasto | Hz | Attacco livello | Attacco peggiore | Sostegno livello | Sostegno peggiore | Rilascio livello | Rilascio peggiore | Vita (dB, originale/copia) | Immagine stereo |");
        s.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        string Cell(Part p) => $"{p.Level:+0.0;-0.0} dB | {p.Worst:+0.0;-0.0} dB a {p.WorstHz:0} Hz";
        foreach (var r in rows) s.AppendLine($"| {r.Note} | {r.F0:0.0} | {Cell(r.Attack)} | {Cell(r.Sustain)} | {Cell(r.Release)} | {r.Life} | {r.Image} |");
        s.AppendLine().AppendLine("## Riassunto").AppendLine();
        double Median(Func<Row, double> f) { var o = rows.Select(f).Select(Math.Abs).Order().ToList(); return o[o.Count / 2]; }
        s.AppendLine($"- Canne copiate: {rows.Count}; scala del registro {20 * Math.Log10(scale):+0.0;-0.0} dB.");
        s.AppendLine($"- Scarto peggiore tipico (mediana): attacco {Median(r => r.Attack.Worst):0.0} dB, sostegno {Median(r => r.Sustain.Worst):0.0} dB, rilascio {Median(r => r.Release.Worst):0.0} dB.");
        var off = rows.Where(r => Worst(r) > 3).Select(r => r.Note).ToList();
        s.AppendLine(off.Count == 0 ? "- Nessuna canna oltre 3 dB in nessuna banda." : $"- Canne con una banda oltre 3 dB: {string.Join(", ", off)}.");
        // Band by band, for who wants to see where a pipe differs: level of the original (dB) and copy minus original
        s.AppendLine().AppendLine("## Banda per banda (originale dB / scarto della copia dB)").AppendLine();
        foreach (var r in rows)
        {
            s.AppendLine($"### Tasto {r.Note}").AppendLine().AppendLine("| Hz | Attacco | Sostegno | Rilascio |").AppendLine("|---|---|---|---|");
            string Band(Part p, int i) => i < p.Real.Length && p.Real[i] >= p.Real.Max() * 3.2e-5 ? $"{10 * Math.Log10(p.Real[i]):0.0} / {10 * Math.Log10((p.Copy[i] + 1e-20) / p.Real[i]):+0.0;-0.0}" : "";
            for (int i = 0; i < CopyLayout.Bands; i++)
                s.AppendLine($"| {SynthLayout.BandCentres[i]:0} | {Band(r.Attack, i)} | {Band(r.Sustain, i)} | {Band(r.Release, i)} |");
            s.AppendLine();
        }
        return s.ToString();
    }

    /// <summary>
    /// A made-up pipe with everything a real one has and the first synthesis lost: body between the harmonics, low
    /// rumble, harmonics that move, a chiff, and a release whose low part rings longer than the rest.
    /// </summary>
    private static string TestPipe(string folder)
    {
        const int fs = 48000, note = 48;
        Directory.CreateDirectory(Path.Combine(folder, "A0")); Directory.CreateDirectory(Path.Combine(folder, "R0"));
        double f0 = 440 * Math.Pow(2, (note - 69) / 12.0) * Math.Pow(2, 30 / 1200.0);
        var rnd = new Random(7);
        // Body: noise through two resonances (157 Hz between the first harmonics, 2.4 kHz) plus a rumble under 70 Hz
        float[] Body(int n, int seed)
        {
            var r = new Random(seed);
            var y = new float[n];
            double a1 = 0, a2 = 0, b1 = 0, b2 = 0, low = 0;
            (double c1, double c2) Pole(double hz, double q) { double rr = Math.Exp(-Math.PI * hz / q / fs); return (2 * rr * Math.Cos(2 * Math.PI * hz / fs), -rr * rr); }
            var p = Pole(157, 6); var q2 = Pole(2400, 3);
            for (int i = 0; i < n; i++)
            {
                double w = r.NextDouble() * 2 - 1;
                double a = w + p.c1 * a1 + p.c2 * a2; a2 = a1; a1 = a;
                double b = w + q2.c1 * b1 + q2.c2 * b2; b2 = b1; b1 = b;
                low += 0.008 * (w - low);
                y[i] = (float)(0.00006 * a + 0.0001 * b + 0.05 * low + 0.0003 * w);
            }
            return y;
        }
        int frames = 8 * fs, harmonics = 40;
        var sustain = Body(frames, 1);
        var phases = Enumerable.Range(0, harmonics).Select(_ => rnd.NextDouble() * 6.283).ToArray();
        var rates = Enumerable.Range(0, harmonics).Select(_ => 0.6 + 3 * rnd.NextDouble()).ToArray();
        double phase = 0;
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)fs;
            // Pitch 12 cents sharp at the start, then swaying by a cent and a half
            double cents = 12 * Math.Exp(-t / 0.05) + 1.5 * Math.Sin(2 * Math.PI * 0.8 * t) + 0.8 * Math.Sin(2 * Math.PI * 2.7 * t + 1);
            phase += 2 * Math.PI * f0 * Math.Pow(2, cents / 1200) / fs;
            double v = 0;
            for (int k = 0; k < harmonics; k++)
            {
                double rise = 1 - Math.Exp(-Math.Max(0, t - 0.02) / (0.015 + 0.1 / (k + 1)));
                double sway = 1 + 0.05 * Math.Sin(2 * Math.PI * rates[k] * t + phases[k]);
                v += 0.12 / Math.Pow(k + 1, 1.3) * rise * sway * Math.Cos((k + 1) * phase + phases[k]);
            }
            double chiff = Math.Exp(-Math.Pow((t - 0.035) / 0.012, 2)) * 6;
            sustain[i] = (float)(v + sustain[i] * (Math.Min(1, t / 0.03) + chiff));
        }
        int tail = 2 * fs;
        var release = Body(tail, 2);
        var slow = Body(tail, 3);
        for (int i = 0; i < tail; i++)
        {
            double t = i / (double)fs, v = 0;
            phase += 2 * Math.PI * f0 / fs;
            for (int k = 0; k < harmonics; k++)
                v += 0.12 / Math.Pow(k + 1, 1.3) * Math.Exp(-t / (0.35 / Math.Sqrt(k + 1))) * Math.Cos((k + 1) * phase + phases[k]);
            // The body dies fast, a part of it (the room) much more slowly
            release[i] = (float)(v + release[i] * Math.Exp(-t / 0.12) + slow[i] * 0.8 * Math.Exp(-t / 0.7));
        }
        Dsp.WriteWav24(Path.Combine(folder, "A0", $"{note:000}-c.wav"), [sustain], fs, note, null);
        Dsp.WriteWav24(Path.Combine(folder, "R0", $"{note:000}-c.wav"), [release], fs, note, null);
        return folder;
    }
}
