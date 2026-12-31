using System.Collections.Concurrent;
using System.Globalization;
using Ripieno.Core.Audio;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>One pipe played alone: does it sound, at which pitch, how loud, does its release follow, any click.</summary>
internal sealed record PipeResult(string Rank, int Pipe, int Midi, string Note, string Status, double? Cents, double SustainDb,
    double PeakDb, double ReleaseDb, int Clicks, int Harmonic, double? FileCents = null)
{
    /// <summary>The sample file itself is off by the same amount: a defect of the set, GrandOrgue plays it the same.</summary>
    public bool OffInFile => Cents != null && FileCents != null && Math.Abs(Cents.Value - FileCents.Value) < FileMatchCents;

    private const double FileMatchCents = 3;

    /// <summary>Loops of its first attack sample: with more than one the engine draws which (two runs may play different ones).</summary>
    public int Loops { get; init; }

    /// <summary>With the tuning in use it plays its frames as they are (no cents left, the organ's rate): what a wind lane takes.</summary>
    public bool Copies { get; init; }
}

/// <summary>
/// Every pipe of every rank (or of the ranks chosen) through the real engine, one at a time: 0.5 s of attack, 0.7 s of
/// sustain measured, then the key is let go and 1 s of release is measured. The pitch is what comes out of the engine
/// (retuning and temperament included), compared with equal temperament on the key it is played from.
/// </summary>
internal static class PipeCheck
{
    private const double AttackSeconds = 0.5, SustainSeconds = 0.7, ReleaseSeconds = 1.0;
    private static readonly string[] PitchClasses = ["Do", "Do#", "Re", "Mib", "Mi", "Fa", "Fa#", "Sol", "Lab", "La", "Sib", "Si"];

    public static void Run(OrganRig rig, CheckOptions o, Report report)
    {
        Console.WriteLine("Canne una per una…");
        var ranks = rig.Ranks.Ranks.Where(r => o.RankFilter == null || r.Rank.Name.Contains(o.RankFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        var results = new ConcurrentBag<PipeResult>();
        // For each pipe, whether it copies its frames with the tuning of the check (Baking.Cents = the owner)
        var tuned = Baking.Cents(rig.Loaded.Sound.Pipes, Temperaments.ByName(o.Temperament));
        int rate = Baking.Rate(rig.Loaded.Sound);
        int done = 0;
        Parallel.ForEach(ranks, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
            () => (Engine: rig.NewEngine(), Detector: new SamplePitchDetector()),
            (rank, _, worker) =>
            {
                for (int i = 0; i < rank.Rank.Pipes.Count && i < o.MaxPipes; i++)
                {
                    var measured = Measure(rig, worker.Engine, worker.Detector, rank, i);
                    if (rig.Loaded.Sound.Pipes[rank.FirstGlobalPipe + i] is { Attacks.Length: > 0 } sounding)
                        measured = measured with { Loops = sounding.Attacks[0].Sample.Loops.Count, Copies = Baking.Left(tuned[rank.FirstGlobalPipe + i], sounding.Attacks[0].Sample) == 0f && sounding.Attacks[0].Sample.SampleRate == rate };
                    results.Add(measured);
                }
                int n = Interlocked.Increment(ref done);
                if (n % 10 == 0 || n == ranks.Count) Console.WriteLine($"  {n}/{ranks.Count} ranghi");
                return worker;
            },
            worker => worker.Engine.Dispose());
        Summarise(results.OrderBy(r => r.Rank, StringComparer.Ordinal).ThenBy(r => r.Pipe).ToList(), o, report);
    }

    private static PipeResult Measure(OrganRig rig, Ripieno.Player.Engine.Sound.SoundEngine engine, SamplePitchDetector detector, EffectiveRank rank, int index)
    {
        var goPipe = rank.Rank.Pipes[index];
        int midi = rank.FirstMidiNote + index;
        int harmonic = goPipe.HarmonicNumber > 0 ? goPipe.HarmonicNumber : rank.Rank.HarmonicNumber;
        string note = Ripieno.Core.Building.SampleNaming.FormatNote(midi);
        int global = rank.FirstGlobalPipe + index;
        PipeResult Result(string status, double? cents = null, double sustain = -200, double peak = -200, double release = -200, int clicks = 0, int h = 0) =>
            new(rank.Rank.Name, index + 1, midi, note, status, cents, sustain, peak, release, clicks, h == 0 ? harmonic : h);

        if (goPipe.IsDummy) return Result("finta");
        // REF: pipes sound another rank's pipe, measured there
        if (goPipe.IsReference) return Result("rimando");
        if (rig.Loaded.Sound.Pipes[global] == null) return Result("senza suono");

        var audio = new List<float>((int)((AttackSeconds + SustainSeconds + ReleaseSeconds) * OrganRig.Rate * 2) + 4096);
        engine.PipeOn(global);
        OrganRig.Render(engine, AttackSeconds, audio);
        int sustainStart = audio.Count;
        OrganRig.Render(engine, SustainSeconds, audio);
        int releaseStart = audio.Count;
        engine.PipeOff(global);
        OrganRig.Render(engine, ReleaseSeconds, audio);
        engine.AllNotesOff();
        OrganRig.RenderUntilSilent(engine, 6);

        var all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(audio);
        var whole = AudioMeasures.Measure(all, OrganRig.Rate);
        var sustain = AudioMeasures.Measure(all[sustainStart..releaseStart], OrganRig.Rate);
        var release = AudioMeasures.Measure(all[(releaseStart + OrganRig.Rate / 10 * 2)..], OrganRig.Rate);
        // The knock of a drawstop or of a key is over before the sustain is measured: it did sound (29 Dec 2026, Pekela: 17 «canne mute»)
        if (sustain.RmsDb < -90 && whole.PeakDb > -90 && rig.Loaded.Sound.Pipes[global]!.NoiseKind != Ripieno.Core.Models.Go.GoNoiseKind.None)
            return Result("rumore", sustain: sustain.RmsDb, peak: whole.PeakDb, release: release.RmsDb, clicks: whole.Clicks);
        if (sustain.RmsDb < -90) return Result(SilentInFile(rig.Loaded.Sound.Pipes[global]!) ? "muta nel set" : "muta", sustain: sustain.RmsDb, peak: whole.PeakDb, release: release.RmsDb, clicks: whole.Clicks);

        // The stated footage first, then the octaves and the usual mutations, each in a narrow window
        var mono = AudioMeasures.Mono(all[sustainStart..releaseStart]);
        double et = 440 * Math.Pow(2, (midi - 69) / 12.0);
        foreach (int h in Candidates(harmonic))
        {
            double expected = et * h / 8.0;
            double? hz = detector.Detect(mono, OrganRig.Rate, expected, h == harmonic ? 120 : 60);
            if (hz == null) continue;
            double cents = 1200 * Math.Log2(hz.Value / expected);
            return Result(h == harmonic ? "ok" : "piede diverso", cents, sustain.RmsDb, whole.PeakDb, release.RmsDb, whole.Clicks, h) with
            {
                FileCents = FileCents(detector, rig.Loaded.Sound.Pipes[global]!, expected),
            };
        }
        return Result("intonazione non misurabile", null, sustain.RmsDb, whole.PeakDb, release.RmsDb, whole.Clicks);
    }

    /// <summary>
    /// Every attack of the pipe is digital silence as loaded from the set, bar a few stray values (Pibrac's
    /// "dummy.wav" placeholder: zeros with 7 stray values after the loop, so it never sounds).
    /// </summary>
    private static bool SilentInFile(Ripieno.Player.Engine.Sound.PipeSound pipe) =>
        pipe.Attacks.All(a => a.Sample.Tail == null && CountNonZero(a.Sample.Data) <= a.Sample.Data.Length / 50);

    private static int CountNonZero(short[] data)
    {
        int n = 0;
        foreach (short s in data) if (Math.Abs((int)s) > 1) n++;
        return n;
    }

    /// <summary>
    /// Pitch of the first attack as stored in the set, before any PitchTuning or temperament, in cents from the same
    /// expected frequency the engine output was compared with.
    /// </summary>
    private static double? FileCents(SamplePitchDetector detector, Ripieno.Player.Engine.Sound.PipeSound pipe, double expectedHz)
    {
        if (pipe.Attacks.Length == 0) return null;   // a pipe played live (LiveStops) has no file to measure
        var sample = pipe.Attacks[0].Sample;
        int frames = sample.RawFrames, from = frames / 4, count = Math.Min(frames / 2, sample.SampleRate * 2);
        if (count <= 0) return null;
        var mono = new float[count];
        for (int i = 0; i < count; i++) mono[i] = sample.Data[(from + i) * sample.Channels] / 32768f;
        double? hz = detector.Detect(mono, sample.SampleRate, expectedHz, 120);
        // The file as the set made it: a sample baked at the load (--cottura) is that many cents away from it
        return hz == null ? null : 1200 * Math.Log2(hz.Value / expectedHz) - sample.BakedCents;
    }

    /// <summary>Silent through Ripieno's fault (missing sound or engine), not because the set's file is silence.</summary>
    private static bool IsSilent(PipeResult p) => p.Status is "muta" or "senza suono";

    private static IEnumerable<int> Candidates(int stated)
    {
        yield return stated;
        foreach (int h in new[] { 8, 16, 4, 32, 2, 64, 24, 12, 40, 20, 48, 10, 6, 56, 28 })
            if (h != stated) yield return h;
    }

    private static void Summarise(List<PipeResult> pipes, CheckOptions o, Report report)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = new List<string> { "| Rango | canne | mute/senza suono | non misurate | mediana cent | scarto max | fuori tolleranza | click |", "|---|---|---|---|---|---|---|---|" };
        var outliers = new List<string>();
        var setDefects = new List<string>();
        var classDeviation = new List<double>[12];
        for (int i = 0; i < 12; i++) classDeviation[i] = new List<double>();

        foreach (var g in pipes.GroupBy(p => p.Rank))
        {
            var measured = g.Where(p => p.Cents != null).ToList();
            double median = measured.Count == 0 ? 0 : Median(measured.Select(p => p.Cents!.Value));
            var off = measured.Where(p => Math.Abs(p.Cents!.Value - median) > o.PitchToleranceCents).ToList();
            double worst = measured.Count == 0 ? 0 : measured.Max(p => Math.Abs(p.Cents!.Value - median));
            int silent = g.Count(p => IsSilent(p));
            int unmeasured = g.Count(p => p.Status == "intonazione non misurabile");
            int clicks = g.Sum(p => p.Clicks);
            int own = g.Count(p => p.Status is not ("finta" or "rimando"));
            lines.Add(string.Format(inv, "| {0} | {1} | {2} | {3} | {4} | {5:0.0} | {6} | {7} |", g.Key, own, silent, unmeasured, Signed(median), worst, off.Count, clicks));
            foreach (var p in off.Where(p => !p.OffInFile).Take(6)) outliers.Add($"- {p.Rank} canna {p.Pipe} ({p.Note}): {Signed(p.Cents!.Value)} cent, {Signed(p.Cents.Value - median)} dalla mediana del rango");
            foreach (var p in off.Where(p => p.OffInFile)) setDefects.Add($"- {p.Rank} canna {p.Pipe} ({p.Note}): {Signed(p.Cents!.Value)} cent, il file del set è già così ({Signed(p.FileCents!.Value)})");
            foreach (var p in measured) classDeviation[(p.Midi % 12 + 12) % 12].Add(p.Cents!.Value - median);
        }
        report.Text("Canne: per rango", lines);
        var mute = pipes.Where(p => IsSilent(p)).ToList();
        if (mute.Count > 0)
            report.Text("Canne mute o senza suono", mute.Take(40).Select(p => $"- {p.Rank} canna {p.Pipe} ({p.Note}): {p.Status}, picco {p.PeakDb:0} dBFS")
                .Append(mute.Count > 40 ? $"- … e altre {mute.Count - 40} (tutte in report.json)" : ""));
        if (outliers.Count > 0) report.Text($"Canne fuori di più di {o.PitchToleranceCents:0} cent dalla mediana del loro rango", outliers);
        var silentSet = pipes.Where(p => p.Status == "muta nel set").ToList();
        setDefects.AddRange(silentSet.Select(p => $"- {p.Rank} canna {p.Pipe} ({p.Note}): il campione del set è silenzio"));
        if (setDefects.Count > 0) report.Text("Difetti del set (sono già nei file, GrandOrgue li suona uguali)", setDefects);

        // A temperament (or a retuning error) shows as the same deviation on every pipe of one note name
        var classes = Enumerable.Range(0, 12).Select(i => classDeviation[i].Count == 0 ? (double?)null : Median(classDeviation[i])).ToArray();
        report.Text("Scarto medio per nota (tutti i ranghi, rispetto alla mediana del rango)",
            ["| " + string.Join(" | ", PitchClasses) + " |", "|" + string.Concat(Enumerable.Repeat("---|", 12)),
             "| " + string.Join(" | ", classes.Select(c => c == null ? "-" : Signed(c.Value))) + " |"]);

        int total = pipes.Count(p => p.Status is not ("finta" or "rimando"));
        int silentAll = pipes.Count(p => IsSilent(p));
        int outAll = outliers.Count;
        int clicksAll = pipes.Sum(p => p.Clicks);
        double spread = classes.Where(c => c != null).Select(c => Math.Abs(c!.Value)).DefaultIfEmpty(0).Max();
        report.Section("pipes", new { pipes = total, silent = silentAll, clicks = clicksAll, pitchClassCents = classes, results = pipes });

        if (silentAll > 0) report.Add(Verdict.Fail, "canne", $"{silentAll} canne mute o senza suono su {total}");
        if (setDefects.Count > 0) report.Add(Verdict.Warn, "set", $"{setDefects.Count} canne con il difetto già nel file del set (vedi elenco): non è Ripieno");
        if (outAll > 0) report.Add(Verdict.Warn, "intonazione", $"{outAll} canne oltre {o.PitchToleranceCents:0} cent dalla mediana del loro rango (vedi elenco)");
        if (spread > 5) report.Add(Verdict.Warn, "intonazione", $"le note non sono equabili: scarto per nota fino a {spread:0.0} cent (temperamento del set o errore di accordatura?)");
        if (clicksAll > 0) report.Add(Verdict.Warn, "click", $"{clicksAll} salti bruschi nel suono delle canne singole");
        if (silentAll == 0 && outAll == 0 && clicksAll == 0 && setDefects.Count == 0) report.Add(Verdict.Ok, "canne", $"{total} canne: tutte suonano, intonate entro {o.PitchToleranceCents:0} cent, nessun click");
    }

    /// <summary>"+1.2", "-0.4", "0.0": a value that rounds to zero carries no sign.</summary>
    private static string Signed(double cents)
    {
        double r = Math.Round(cents, 1);
        return r == 0 ? "0.0" : r.ToString("+0.0;-0.0", CultureInfo.InvariantCulture);
    }

    private static double Median(IEnumerable<double> values)
    {
        var s = values.Order().ToArray();
        return s.Length == 0 ? 0 : s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
    }
}
