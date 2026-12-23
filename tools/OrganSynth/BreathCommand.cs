using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// RipienoSintesi soffio "cartella di una copia (copia.json.gz)" --out cartella [--nome Principale] [--piedi 8] [--solo 48,60] [--misure]
/// Trial of the breath as the live engine will make it (<see cref="LiveBreath"/>), to be HEARD before it enters the
/// engine: the same stop as «copia», same harmonics, same volume, only the breath made the new way. Writes the WAVs
/// where «confronto» and «tre» look for them and verifica-soffio.md: the new breath against the copy's, alone (the
/// harmonics taken off both), band by band in attack, sustain and release.
/// </summary>
internal static class BreathCommand
{
    private sealed record Part(double Level, double Worst, double WorstHz, double[] Copy, double[] Live);
    private sealed record Row(int Note, Part Attack, Part Sustain, Part Release, string Image);
    public static bool AgainstMeasure;
    /// <summary>--senza: the stop with no breath at all, harmonics only: is the breath heard?</summary>
    public static bool Without;

    public static int Run(string folder, string output, string name, double feet, string? only)
    {
        string file = Path.Combine(folder, "copia.json.gz");
        if (!File.Exists(file)) { Console.Error.WriteLine("Manca copia.json.gz in " + folder + ": prima «RipienoSintesi copia»"); return 1; }
        RankCopy rank;
        using (var gz = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
            rank = JsonSerializer.Deserialize<RankCopy>(gz)!;
        var wanted = only?.Split(',').Select(int.Parse).ToHashSet();
        int rate = rank.Rate;
        var voices = new List<Synth.Voice>();
        var rows = new List<Row>();
        double peak = 1e-9;
        foreach (var copy in rank.Pipes.Where(p => wanted == null || wanted.Contains(p.Note)))
        {
            int seed = SynthesizedSamples.Seed(name, copy.Note) + CopyCommand.SeedShift;
            var full = CopySynth.Make(copy, copy.Note, rate, seed);
            var voice = CopySynth.Make(copy, copy.Note, rate, seed, breath: false);
            // The copy's scale, so the two stops play at the same volume
            peak = Math.Max(peak, full.Sustain.Concat(full.Release).Max(ch => ch.Max(Math.Abs)));
            int frames = voice.Sustain[0].Length, tail = voice.Release.Length > 0 ? voice.Release[0].Length : 0;
            var sustain = LiveBreath.Sustain(copy, rate, seed, frames);
            var release = tail > 0 ? LiveBreath.Release(copy, rate, seed + 1, tail) : [];
            rows.Add(new Row(copy.Note,
                Compare(Breath(full.Sustain, voice.Sustain), sustain, 0, rate * 3 / 10, 4096, rate),
                Compare(Breath(full.Sustain, voice.Sustain), sustain, CopyLayout.AttackFrames, frames, 16384, rate),
                tail > 4096 ? Compare(Breath(full.Release, voice.Release), release, 0, Math.Min(tail - rate / 20, rate), 4096, rate) : new Part(0, 0, 0, [], []),
                sustain.Length < 2 ? "mono" : $"{StereoSim.Alike(Breath(full.Sustain, voice.Sustain)[0], Breath(full.Sustain, voice.Sustain)[1], CopyLayout.AttackFrames, frames):+0.00;-0.00}/{StereoSim.Alike(sustain[0], sustain[1], CopyLayout.AttackFrames, frames):+0.00;-0.00}"));
            // --misure: which of the two breaths is nearer to what was measured, first side, bands from 100 to 800 Hz
            if (AgainstMeasure && tail > 0)
            {
                var ch0 = copy.Channels[0];
                int hops = Math.Min(ch0.ReleaseBreath.Length, 100);
                var a = CopyDsp.BandPowers(Breath(full.Release, voice.Release)[0], copy.ReleaseWindow / 2, CopyLayout.ReleaseHop, hops, rate);
                var b = CopyDsp.BandPowers(release[0], copy.ReleaseWindow / 2, CopyLayout.ReleaseHop, hops, rate);
                int ah = Math.Min(ch0.AttackBreath.Length, 30);
                var c = CopyDsp.BandPowers(Breath(full.Sustain, voice.Sustain)[0], 0, CopyLayout.BreathHop, ah, rate);
                var d = CopyDsp.BandPowers(sustain[0], 0, CopyLayout.BreathHop, ah, rate);
                for (int band = 6; band < 16; band++)
                {
                    double Db(double[][] rows, int n) => 10 * Math.Log10(rows.Take(n).Sum(r => band < r.Length ? r[band] : 0) / n + 1e-30);
                    Console.WriteLine($"    {SynthLayout.BandCentres[band],5:0} Hz rilascio: misura {Db(ch0.ReleaseBreath, hops):0.0}, copia {Db(a, hops):0.0}, nuovo {Db(b, hops):0.0} | attacco: misura {Db(ch0.AttackBreath, ah):0.0}, copia {Db(c, ah):0.0}, nuovo {Db(d, ah):0.0}");
                }
            }
            // The WAV repeats from the end of the loop to its start: the breath's last tenth of a second gives way to
            // what came just before the loop start, so the return has no seam (live there is no loop)
            int cross = rate / 10, end = voice.LoopEnd + 1;
            foreach (var s in sustain)
                for (int i = 0; i < cross; i++)
                {
                    double t = (i + 0.5) / cross;
                    s[end - cross + i] = (float)(s[end - cross + i] * Math.Cos(t * Math.PI / 2) + s[voice.LoopStart - cross + i] * Math.Sin(t * Math.PI / 2));
                }
            for (int s = 0; s < sustain.Length && !Without; s++)
            {
                for (int i = 0; i < frames; i++) voice.Sustain[s][i] += sustain[s][i];
                for (int i = 0; i < tail; i++) voice.Release[s][i] += release[s][i];
            }
            voices.Add(voice);
            var r = rows[^1];
            Console.WriteLine($"  {copy.Note}: soffio nuovo contro quello della copia, scarto peggiore attacco {r.Attack.Worst:+0.0;-0.0} dB, sostegno {r.Sustain.Worst:+0.0;-0.0} dB, rilascio {r.Release.Worst:+0.0;-0.0} dB");
        }
        if (voices.Count == 0) { Console.Error.WriteLine("Nessuna canna in " + file); return 1; }

        string stopFolder = Path.Combine(output, $"{name} {feet:0.##}");
        Directory.CreateDirectory(stopFolder);
        float scale = (float)Math.Min(1, 0.89 / peak);
        foreach (string stale in Directory.GetFiles(stopFolder, "*.wav")) File.Delete(stale);
        foreach (var v in voices)
        {
            foreach (var ch in v.Sustain.Concat(v.Release)) for (int i = 0; i < ch.Length; i++) ch[i] *= scale;
            Dsp.WriteWav24(Path.Combine(stopFolder, $"{v.Note:000}.wav"), v.Sustain, v.Rate, v.Note, (v.LoopStart, v.LoopEnd));
            if (v.Release.Length > 0) Dsp.WriteWav24(Path.Combine(stopFolder, $"{v.Note:000}{SynthesizedSamples.ReleaseSuffix}.wav"), v.Release, v.Rate, v.Note, null);
        }
        // «confronto» pairs the stops through the old measure kept beside the copy
        string old = Path.Combine(folder, "misure.json");
        if (File.Exists(old)) File.Copy(old, Path.Combine(output, "misure.json"), true);
        string report = Report(rows, rank.Source);
        File.WriteAllText(Path.Combine(output, "verifica-soffio.md"), report, Encoding.UTF8);
        Console.WriteLine(report[report.IndexOf("## Riassunto", StringComparison.Ordinal)..report.IndexOf("## Banda per banda", StringComparison.Ordinal)]);
        Console.WriteLine("Scritto in " + output);
        return 0;
    }

    /// <summary>The breath of the copy alone: the same pipe made with and without it, one taken off the other.</summary>
    private static float[][] Breath(float[][] full, float[][] bare) =>
        full.Select((ch, s) => ch.Select((v, i) => v - bare[s][i]).ToArray()).ToArray();

    /// <summary>Third-octave bands of the two breaths between two samples, the sides' powers added.</summary>
    private static Part Compare(float[][] copy, float[][] live, int from, int to, int size, int rate)
    {
        double[] Bands(float[][] sides)
        {
            var sum = new double[CopyLayout.Bands];
            foreach (var s in sides) { var b = CopyDsp.Thirds(CopyDsp.Psd(s, from, to, size, rate), rate); for (int i = 0; i < sum.Length; i++) sum[i] += b[i]; }
            return sum;
        }
        double[] a = Bands(copy), b = Bands(live);
        double top = a.Max(), worst = 0, hz = 0;
        // «Worst» only among the bands within 30 dB of the strongest
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] < top * 1e-3) continue;
            double d = 10 * Math.Log10((b[i] + 1e-20) / (a[i] + 1e-20));
            if (Math.Abs(d) > Math.Abs(worst)) { worst = d; hz = SynthLayout.BandCentres[i]; }
        }
        return new Part(10 * Math.Log10((b.Sum() + 1e-20) / (a.Sum() + 1e-20)), worst, hz, a, b);
    }

    private static string Report(List<Row> rows, string source)
    {
        var s = new StringBuilder();
        s.AppendLine($"# Soffio fatto come dal vivo, copia di «{source}»: verifica").AppendLine();
        s.AppendLine("Solo il soffio (le armoniche sono tolte da tutti e due): quello nuovo, fatto a blocchi senza tabelle, contro quello della copia, in bande di terzo d'ottava.");
        s.AppendLine("«Livello» = differenza di volume complessivo del soffio, «peggiore» = la banda che si scosta di più tra quelle entro 30 dB dalla più forte.");
        s.AppendLine("Il soffio è rumore: due estrazioni dello stesso soffio differiscono già di 1-2 dB nelle bande strette e nei momenti brevi (attacco).");
        s.AppendLine("«Immagine» = somiglianza tra sinistra e destra del soffio nel sostegno, copia/nuovo.").AppendLine();
        s.AppendLine("| Tasto | Attacco livello | Attacco peggiore | Sostegno livello | Sostegno peggiore | Rilascio livello | Rilascio peggiore | Immagine |");
        s.AppendLine("|---|---|---|---|---|---|---|---|");
        string Cell(Part p) => $"{p.Level:+0.0;-0.0} dB | {p.Worst:+0.0;-0.0} dB a {p.WorstHz:0} Hz";
        foreach (var r in rows) s.AppendLine($"| {r.Note} | {Cell(r.Attack)} | {Cell(r.Sustain)} | {Cell(r.Release)} | {r.Image} |");
        s.AppendLine().AppendLine("## Riassunto").AppendLine();
        double Median(Func<Row, double> f) { var o = rows.Select(f).Select(Math.Abs).Order().ToList(); return o[o.Count / 2]; }
        s.AppendLine($"- Canne: {rows.Count}.");
        s.AppendLine($"- Scarto peggiore tipico (mediana): attacco {Median(r => r.Attack.Worst):0.0} dB, sostegno {Median(r => r.Sustain.Worst):0.0} dB, rilascio {Median(r => r.Release.Worst):0.0} dB.");
        s.AppendLine($"- Livello tipico (mediana): attacco {Median(r => r.Attack.Level):0.0} dB, sostegno {Median(r => r.Sustain.Level):0.0} dB, rilascio {Median(r => r.Release.Level):0.0} dB.");
        s.AppendLine().AppendLine("## Banda per banda (soffio della copia dB / scarto del nuovo dB)").AppendLine();
        foreach (var r in rows)
        {
            s.AppendLine($"### Tasto {r.Note}").AppendLine().AppendLine("| Hz | Attacco | Sostegno | Rilascio |").AppendLine("|---|---|---|---|");
            string Band(Part p, int i) => i < p.Copy.Length && p.Copy[i] >= p.Copy.Max() * 3.2e-5 ? $"{10 * Math.Log10(p.Copy[i]):0.0} / {10 * Math.Log10((p.Live[i] + 1e-20) / p.Copy[i]):+0.0;-0.0}" : "";
            for (int i = 0; i < CopyLayout.Bands; i++)
                s.AppendLine($"| {SynthLayout.BandCentres[i]:0} | {Band(r.Attack, i)} | {Band(r.Sustain, i)} | {Band(r.Release, i)} |");
            s.AppendLine();
        }
        return s.ToString();
    }
}
