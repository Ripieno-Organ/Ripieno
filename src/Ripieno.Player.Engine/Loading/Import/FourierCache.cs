using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ripieno.Core.Audio;
using Ripieno.Core.Parsing.Go;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>What «Carica nuovo organo» makes of the organ (23 Nov 2026, user: «chiede se vuoi fare la cache ripieno, oppure
/// la cache ripieno fourier fedele o quella ridotta»).</summary>
public enum CacheKind { Samples, FourierFaithful, FourierReduced }

/// <summary>
/// The Fourier cache of any organ: every pipe of a cache of samples measured (<see cref="CopyMeasure"/>, the same copy
/// «RipienoSintesi copia» makes) and written as a stop played live from its harmonics (<see cref="CompactCopy"/>,
/// «copia.ripienoVivo» beside the stop, pipes named «NNN.vivo», see <see cref="LiveStops"/>). The result is a folder with
/// a new .organ that the importer turns into a cache like any other. A pipe that cannot be copied (too short, no pitch,
/// noises, percussive ranks) keeps its samples: its WAVs are written back from the cache beside the new .organ. With
/// «borrow» (22 Dec 2026) such a pipe of a rank played live takes instead the nearest live pipe of its rank, retuned.
/// <para>
/// Pitch: the live voice sounds on the equal-tempered note of its copy, so each pipe's PitchTuning grows by the cents its
/// recording stood off that note: the pipe sounds where its sample did, and the organ's own tuning is kept as it is.
/// Level: the copy is measured on the samples as they are, the live voice comes out at the same level.
/// </para>
/// </summary>
public static class FourierCache
{
    /// <summary>Where the stops played live are written inside the new organ's folder.</summary>
    public const string LiveFolder = "Fourier";

    public static CompactOptions OptionsOf(CacheKind kind) => kind == CacheKind.FourierReduced ? CompactOptions.Reduced : CompactOptions.Faithful;

    /// <summary>« (Fourier fedele)» / « (Fourier ridotto)»: added to the organ's name, so its cache sits beside the one of samples.</summary>
    public static string NameSuffix(CacheKind kind) => kind switch
    {
        CacheKind.FourierFaithful => " (Fourier fedele)",
        CacheKind.FourierReduced => " (Fourier ridotto)",
        _ => "",
    };

    /// <summary>
    /// Where the Fourier cache of <paramref name="source"/> goes: beside its cache of samples. A composition (30 Dec 2026) has
    /// no cache: its Fourier, the other sound of the same organ (<see cref="OrganVariants"/>), is named after it, beside the cache of its first source (a folder of organs).
    /// </summary>
    public static string PathFor(string source, CacheKind kind)
    {
        if (!OrganComposition.Is(source)) return OrganVariants.PathOf(source, kind);
        var c = OrganComposition.Read(source);
        if (c.Sources.Count == 0) throw new InvalidDataException(L.T("La composizione non si legge:") + " " + source);
        string folder = Path.GetDirectoryName(Path.GetFullPath(c.Sources[0].Cache))!;
        return Path.Combine(folder, OrganImporter.SafeName(c.Name.Length > 0 ? c.Name : Path.GetFileNameWithoutExtension(source)) + NameSuffix(kind) + WholeOrganPack.Extension);
    }

    /// <summary>
    /// What would be lost by making the Fourier of <paramref name="source"/>, null = nothing (30 Dec 2026, review). For a composition: an organ of
    /// its name, or a Fourier file it did not make, in any of the folders (the importer replaces one wherever it is). For an
    /// organ: the composition that wrote its own Fourier under that name.
    /// </summary>
    public static string? NameTaken(string source, IEnumerable<string> organFolders)
    {
        string target = PathFor(source, CacheKind.FourierFaithful);
        if (!OrganComposition.Is(source)) return File.Exists(target) ? OrganVariants.CompositionOf(target) : null;
        string? own = OrganVariants.Of(source).Faithful;
        return organFolders.Append(Path.GetDirectoryName(target)!).Select(f => Path.Combine(f, Path.GetFileName(target)))
            .SelectMany(f => new[] { OrganVariants.SamplesOf(f), f })
            .FirstOrDefault(f => File.Exists(f) && !string.Equals(Path.GetFullPath(f), own, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Writes in the composition that <paramref name="package"/> is its Fourier, made of it as it is now. The one before, under another name, goes.</summary>
    public static void Claim(string composition, string package)
    {
        string? before = OrganVariants.Of(composition).Faithful;
        var c = OrganComposition.Read(composition);
        (c.FourierFile, c.FourierMark) = (Path.GetFullPath(package), c.SoundMark());
        c.Write(composition);
        Release(package, composition);
        if (before != null && !string.Equals(before, c.FourierFile, StringComparison.OrdinalIgnoreCase)) TryDelete(before);
    }

    /// <summary>
    /// The file <paramref name="fourier"/> is made new by somebody else: a composition whose own Fourier was there, since deleted, no
    /// longer says it is its.
    /// </summary>
    public static void Release(string fourier, string? maker = null)
    {
        while (OrganVariants.CompositionOf(fourier, except: maker) is { } old)
        {
            var c = OrganComposition.Read(old);
            (c.FourierFile, c.FourierMark) = (null, null);
            c.Write(old);
        }
    }

    /// <summary>Ranks that are noises or effects: no pitch to follow, they keep their samples.</summary>
    private static readonly Regex NoiseName = new(
        @"rumor|noise|motor|blower|soffiant|ventilat|mantic|campan|bell|glock|carillon|timpan|timbal|tambur|drum|cymbel|zimbel|usignol|nightingale|vogel|uccell|tremol|action|azione|key\s*(on|off)|tasto",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PipeKey = new(@"^Pipe(\d{3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The parts of a pipe's definition that belong to its samples: gone when it plays live.</summary>
    private static readonly string[] SampleSuffixes =
        ["Attack", "Release", "LoadRelease", "IsTremulant", "AttackStart", "CuePoint", "ReleaseEnd", "LoopCrossfadeLength", "LoopCount", "Loop",
         "MaxTimeSinceLastRelease", "AttackVelocity", "MaxKeyPressTime"];

    /// <summary>The new .organ, how many pipes play live and how many kept their samples; which variant it is.</summary>
    public sealed record Made(string Organ, int Live, int Kept, CacheKind Kind = CacheKind.FourierFaithful);

    /// <summary>How long the last measure took and where the time went, for the log: the pace of a real organ read at home.</summary>
    public static string LastMeasure { get; private set; } = "";

    private sealed record PipeJob(string Section, int Number, string Key, string? ReleaseKey, double HintHz, string RankName = "");

    /// <summary>A pipe measured: packed at once for each variant asked (in their order), its numbers not kept.</summary>
    private sealed record Copied(CompactCopy.PackedPipe[] Packed, int Note, double Cents, int Rate);

    /// <summary>
    /// Makes the folder of the Fourier organ from the cache of samples <paramref name="package"/>, inside
    /// <paramref name="work"/>; returns the new .organ. <paramref name="progress"/> gets one step per pipe copied.
    /// </summary>
    public static Made Make(string package, CacheKind kind, string work, IProgress<ImportProgress>? progress, CancellationToken cancel, bool borrow = false) =>
        Make(package, [kind], work, progress, cancel, borrow)[0];

    /// <summary>
    /// Every Fourier variant of <paramref name="kinds"/> from ONE measure of the pipes (23 Nov 2026: the measure is the long
    /// part, hours for a big organ; «fedele» and «ridotto» differ only in how the copies are written). One folder per
    /// variant inside <paramref name="work"/>, one <see cref="Made"/> per variant in the order asked; Samples is ignored.
    /// <paramref name="borrow"/>: no pipe of a rank played live keeps its samples (see the class).
    /// </summary>
    public static IReadOnlyList<Made> Make(string package, IEnumerable<CacheKind> kinds, string work, IProgress<ImportProgress>? progress, CancellationToken cancel, bool borrow = false)
    {
        var wanted = kinds.Where(k => k != CacheKind.Samples).Distinct().ToList();
        if (wanted.Count == 0) return [];
        Directory.CreateDirectory(work);
        progress?.Report(new(L.T("Apro la cache con i campioni…"), 0, Path.GetFileName(package)));
        // One plain organ folder per variant: its samples are written there, not read from a package
        var organs = wanted.Select(kind =>
        {
            // A composition (17 Dec 2026) has no samples of its own: its working .organ reads them from its sources' caches
            string folder = Path.Combine(work, kind.ToString());
            string organ = OrganComposition.Is(package) ? CompositionBuilder.Unpack(package, folder) : WholeOrganPack.Unpack(package, folder);
            TryDelete(Path.Combine(Path.GetDirectoryName(organ)!, WholeOrganPack.MarkerName));
            return organ;
        }).ToList();
        string organPath = organs[0];
        string organDir = Path.GetDirectoryName(organPath)!;

        // Opened as the loader opens it: the samples of a light package or of a composition come from the packages they are in
        using var pack = WholeOrganPack.TryOpen(package)
            ?? throw new InvalidDataException(L.T("La cache non si legge: è danneggiata o di una versione di Ripieno diversa.") + " " + package);
        // The keys are relative to the organ's folder: the same in every variant's folder
        string KeyOf(string odfPath) => WholeOrganPack.KeyFor(organDir, OrganLoader.Resolve(organDir, odfPath));

        var sections = OdfReader.ParseSections(organPath);
        var jobs = Jobs(sections, KeyOf);

        // Every distinct recording is measured once, on every core but one (a sample used by two ranks is the same pipe)
        var copies = new ConcurrentDictionary<string, Copied?>(StringComparer.OrdinalIgnoreCase);
        var distinct = jobs.GroupBy(j => j.Key + "|" + j.ReleaseKey, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        int done = 0;
        string about = About;
        progress?.Report(new(L.T("Rifaccio ogni canna dalle sue armoniche…"), 0, L.F("{0} canne da misurare", distinct.Count), about));
        CopyTimes.Reset();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Taken in the organ's order (no buffering): the stop shown is the one really being measured, rank after rank
        var ordered = System.Collections.Concurrent.Partitioner.Create(distinct, EnumerablePartitionerOptions.NoBuffering);
        Parallel.ForEach(ordered, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, job =>
        {
            // One pipe per core, each on its own thread: loops nested inside left the cores waiting for each other
            copies[job.Key + "|" + job.ReleaseKey] = CopyWork.OnePerCore(() => CopyOf(pack, job, wanted));
            int now = Interlocked.Increment(ref done);
            if (now % 4 == 0 || now == distinct.Count)
                progress?.Report(new(L.F("Rifaccio dalle armoniche: {0}", job.RankName), MeasureShare * now / distinct.Count,
                    L.F("canna {0} di {1}", now, distinct.Count), about));
        });
        cancel.ThrowIfCancellationRequested();
        LastMeasure = string.Create(CultureInfo.InvariantCulture,
            $"{distinct.Count} canne misurate in {clock.Elapsed.TotalSeconds:F1} s ({clock.Elapsed.TotalSeconds / Math.Max(1, distinct.Count):F2} s a canna, {Environment.ProcessorCount} processori); lavoro per fase: {CopyTimes.Report()}");

        var made = new List<Made>(wanted.Count);
        for (int i = 0; i < wanted.Count; i++)
        {
            // The rest of the bar shared by the variants written: it is full only when the last one is
            double from = MeasureShare + (1 - MeasureShare) * i / wanted.Count, to = MeasureShare + (1 - MeasureShare) * (i + 1) / wanted.Count;
            made.Add(Write(pack, organs[i], sections, jobs, copies, wanted[i], i, progress, cancel, from, to, borrow));
        }
        // The measure leaves gigabytes of buffers behind: given back now, not when the app happens to need them
        copies.Clear();
        SystemMemory.GiveBack(aggressive: true);
        return made;
    }

    /// <summary>The part of the bar for measuring the pipes; the rest is writing the stops and the samples kept.</summary>
    private const double MeasureShare = 0.85;

    /// <summary>The words under the bar while a Fourier cache is made: what is done and what it is for.</summary>
    public static string About => L.T(
        "Ripieno ascolta ogni canna registrata e ne scrive la «ricetta»: quali armoniche ha, quanto forti, come nasce, come "
        + "respira e come si spegne. Poi la suona dal vivo da quella ricetta invece di leggere la registrazione. Lo scopo è "
        + "una cache che occupa pochissima memoria e si carica in un attimo, con un suono quasi uguale all'originale.");

    /// <summary>One variant written from the pipes measured: the compact copies, the edited .organ, the samples kept as WAVs.</summary>
    private static Made Write(WholeOrganPack pack, string organPath, Dictionary<string, OdfSection> sections, List<PipeJob> jobs,
        ConcurrentDictionary<string, Copied?> copies, CacheKind kind, int variant, IProgress<ImportProgress>? progress, CancellationToken cancel,
        double from = 0, double to = 1, bool borrow = false)
    {
        string organDir = Path.GetDirectoryName(organPath)!;
        // Rank by rank: the copied pipes into one compact file, the new paths and tunings for the .organ
        var edits = new Dictionary<string, Dictionary<string, string?>>(StringComparer.OrdinalIgnoreCase);
        int live = 0;
        // Writing the stops is the first half of this variant's part of the bar, the samples kept the second
        double middle = (from + to) / 2;
        var ranks = jobs.GroupBy(j => j.Section, StringComparer.OrdinalIgnoreCase).ToList();
        int rankDone = 0;
        foreach (var rank in ranks)
        {
            cancel.ThrowIfCancellationRequested();
            var section = sections[rank.Key];
            progress?.Report(new(L.F("Scrivo il registro dal vivo: {0}", section.GetString("Name", rank.Key).Trim()),
                from + (middle - from) * rankDone++ / Math.Max(1, ranks.Count), L.F("registro {0} di {1}", rankDone, ranks.Count)));
            var made = rank.Select(j => (Job: j, Copy: copies.GetValueOrDefault(j.Key + "|" + j.ReleaseKey))).ToList();
            int rate = made.Where(m => m.Copy != null).GroupBy(m => m.Copy!.Rate).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? 0;
            var good = made.Where(m => m.Copy != null && m.Copy.Rate == rate).ToList();
            // A rank whose pipes mostly have no pitch (a noise read as a pipe) keeps all of its samples
            if (good.Count == 0 || good.Count * 2 < made.Count) continue;

            // One entry per recording: two pipes of the rank sounding the same file play the same live pipe
            var entries = good.Select(g => g.Copy!).Distinct().ToList();
            int[] again = CompactCopy.Again(entries.Select(e => e.Note));
            string folder = Path.Combine(LiveFolder, SafeFolder(rank.Key));
            Directory.CreateDirectory(Path.Combine(organDir, folder, SafeFolder(rank.Key)));
            CompactCopy.Write(Path.Combine(organDir, folder, CompactCopy.FileName), section.GetString("Name", rank.Key), rate,
                entries.Select(e => e.Packed[variant]).ToList(), OptionsOf(kind).ShapeEvery);

            var edit = edits[rank.Key] = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            // The pipe itself, or (borrow) the nearest live one of the rank: the lower of two as near
            var played = made.Select(m => good.Contains(m) ? (m.Job, From: m) : (m.Job, From: good.MinBy(g => (Math.Abs(g.Job.Number - m.Job.Number), g.Job.Number))))
                .Where(p => borrow || p.From.Job == p.Job).ToList();
            foreach (var (job, source) in played)
            {
                var c = source.Copy!;
                string nnn = job.Number.ToString("000", CultureInfo.InvariantCulture);
                string name = CompactCopy.PipeName(c.Note, again[entries.IndexOf(c)]);
                edit["Pipe" + nnn] = Path.Combine(folder, SafeFolder(rank.Key), name + LiveStops.Extension);
                foreach (var key in section.Values.Keys.Where(k => IsSamplePart(k, nnn))) edit[key] = null;
                edit["Pipe" + nnn + "LoadRelease"] = "N";
                string lender = "Pipe" + source.Job.Number.ToString("000", CultureInfo.InvariantCulture);
                // A pipe borrowed sounds as far from its lender as their keys are, at the lender's level
                float tuning = section.GetFloat(lender + "PitchTuning") + (float)c.Cents + 100f * (job.Number - source.Job.Number);
                if (source.Job != job)
                    foreach (string level in new[] { "Gain", "AmplitudeLevel" })
                        edit["Pipe" + nnn + level] = section.Values.GetValueOrDefault(lender + level);
                edit["Pipe" + nnn + "PitchTuning"] = Math.Round(tuning, 2).ToString(CultureInfo.InvariantCulture);
                live++;
            }
        }
        // Kept = every pipe with samples that is not live (noises and percussive ranks too, never asked to be copied)
        int kept = sections.Values.Sum(sec => sec.Values.Count(v => PipeKey.IsMatch(v.Key) && IsSampled(v.Value.Trim()))) - live;
        if (live == 0) throw new InvalidDataException(L.T("Nessuna canna di questo organo si può rifare dalle armoniche: resta la cache con i campioni."));

        string church = sections.TryGetValue("Organ", out var organ) ? organ.GetString("ChurchName", "") : "";
        string newName = (church.Length > 0 ? church : Path.GetFileNameWithoutExtension(organPath)) + NameSuffix(kind);
        (edits.TryGetValue("Organ", out var organEdit) ? organEdit : edits["Organ"] = new(StringComparer.OrdinalIgnoreCase))["ChurchName"] = newName;
        string newOrgan = Path.Combine(organDir, SafeFile(newName) + ".organ");
        WriteEdited(organPath, newOrgan, edits);
        if (!string.Equals(newOrgan, organPath, StringComparison.OrdinalIgnoreCase)) TryDelete(organPath);

        // The samples still named by the new organ (pipes kept, noises) come out of the cache as WAVs
        var keptFiles = OrganLoader.AllSampleFiles(newOrgan);
        int fileDone = 0;
        foreach (string file in keptFiles)
        {
            cancel.ThrowIfCancellationRequested();
            if (fileDone++ % 8 == 0)
                progress?.Report(new(L.T("Tengo i campioni dei rumori e delle canne che non si rifanno…"),
                    middle + (to - middle) * fileDone / Math.Max(1, keptFiles.Count), L.F("file {0} di {1}", fileDone, keptFiles.Count)));
            if (File.Exists(file)) continue;
            string key = WholeOrganPack.KeyFor(organDir, file);
            if (ReadWhole(pack, key) is not { } sample) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, PackageFiles.ToWav(sample));
        }
        return new Made(newOrgan, live, kept, kind);
    }

    private static bool IsSampled(string path) =>
        path.Length > 0 && !path.Equals("DUMMY", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("REF:", StringComparison.OrdinalIgnoreCase) && !LiveStops.IsLive(path);

    private static bool IsSamplePart(string key, string nnn)
    {
        string prefix = "Pipe" + nnn;
        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || key.Length == prefix.Length) return false;
        string rest = key[prefix.Length..];
        return SampleSuffixes.Any(s => rest.StartsWith(s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every sampled pipe of every rank that can be copied, with where its pitch should be.</summary>
    private static List<PipeJob> Jobs(Dictionary<string, OdfSection> sections, Func<string, string> keyOf)
    {
        var jobs = new List<PipeJob>();
        foreach (var (name, section) in sections)
        {
            var numbers = section.Values.Keys.Select(k => PipeKey.Match(k)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            if (numbers.Count == 0) continue;
            if (section.GetBool("Percussive") || NoiseName.IsMatch(section.GetString("Name", name))) continue;
            int first = section.GetInt("FirstMidiNoteNumber", 36);
            int harmonic = section.GetInt("HarmonicNumber", 8);
            float rankTuning = section.GetFloat("PitchTuning");
            foreach (int n in numbers.Order())
            {
                string nnn = n.ToString("000", CultureInfo.InvariantCulture);
                string path = section.GetString("Pipe" + nnn, "").Trim();
                if (!IsSampled(path)) continue;
                if (section.GetBool("Pipe" + nnn + "Percussive")) continue;
                string? release = null;
                int releases = section.GetInt("Pipe" + nnn + "ReleaseCount");
                if (releases > 0)
                {
                    // The release after the longest key press (-1 = any): the one a held chord ends with
                    int best = Enumerable.Range(1, releases).OrderByDescending(r =>
                    {
                        int max = section.GetInt($"Pipe{nnn}Release{r:000}MaxKeyPressTime", -1);
                        return max < 0 ? int.MaxValue : max;
                    }).First();
                    string r = section.GetString($"Pipe{nnn}Release{best:000}", "").Trim();
                    if (r.Length > 0) release = r;
                }
                int key = section.GetInt("Pipe" + nnn + "MIDIKeyNumber", 0) is > 0 and var k ? k : first + n - 1;
                int h = section.GetInt("Pipe" + nnn + "HarmonicNumber", 0) is > 0 and var hn ? hn : harmonic;
                double tuning = rankTuning + section.GetFloat("Pipe" + nnn + "PitchTuning");
                // Where the recording should sound: the key's note at its footage, before the tuning the organ gives it
                double hint = 440 * Math.Pow(2, (key - 69) / 12.0) * h / 8.0 * Math.Pow(2, -tuning / 1200);
                try { jobs.Add(new PipeJob(name, n, keyOf(path), release == null ? null : keyOf(release), hint, section.GetString("Name", name).Trim())); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
            }
        }
        return jobs;
    }

    private static readonly SamplePitchDetector Detector = new();

    /// <summary>A sample at full quality, every channel: what the copy is measured on.</summary>
    private static SampleData? ReadWhole(WholeOrganPack pack, string key) => pack.Read(key, fullResolution: true, mono: false);

    /// <summary>The copy of one pipe, null when its recording cannot give one (it keeps its samples).</summary>
    private static Copied? CopyOf(WholeOrganPack pack, PipeJob job, IReadOnlyList<CacheKind> wanted)
    {
        try
        {
            var read = CopyTimes.Time("read");
            if (ReadWhole(pack, job.Key) is not { } sample) return null;
            var whole = ToWav(sample, 0, sample.RawFrames);
            // A release recorded in the same file starts at its cue: the attack ends there
            var attack = sample.CuePoint > 0 && sample.CuePoint < sample.RawFrames ? ToWav(sample, 0, sample.CuePoint) : whole;
            Dsp.Wav? release = null;
            if (job.ReleaseKey != null && ReadWhole(pack, job.ReleaseKey) is { } rel && rel.SampleRate == sample.SampleRate && rel.Channels == sample.Channels)
                release = ToWav(rel, Math.Max(0, rel.CuePoint), rel.RawFrames);
            else if (sample.CuePoint > 0 && sample.CuePoint < sample.RawFrames)
                release = ToWav(sample, sample.CuePoint, sample.RawFrames);

            // The pitch: near where the organ says, else near where the file itself says (its smpl note)
            var mono = attack.Mono();
            int from = Math.Min(mono.Length / 3, sample.SampleRate), to = Math.Min(mono.Length, from + sample.SampleRate * 2);
            var steady = mono[from..to];
            read.Dispose();
            double? f0;
            using (CopyTimes.Time("pitch"))
            {
                f0 = PitchOf(steady, sample.SampleRate, job.HintHz);
                if (f0 is not > 0 && sample.MidiUnityNote > 0)
                    f0 = PitchOf(steady, sample.SampleRate, 440 * Math.Pow(2, (sample.MidiUnityNote + sample.MidiPitchFraction / 100.0 - 69) / 12.0));
            }
            if (f0 is not > 0) return null;
            int note = (int)Math.Round(69 + 12 * Math.Log2(f0.Value / 440));
            if (note < 0 || note > 127) return null;

            // Harmonics alone: a stop played live has no breath, and the compact file does not write it
            var copy = CopyMeasure.Pipe(attack, release, note, f0.Value, mono: false, out var regions, breath: false);
            using (CopyTimes.Time("life")) CopyLife.Enliven(attack, copy, regions, sample.SampleRate, SynthesizedSamples.Seed(SafeFolder(job.Section), note), mono: false, breath: false);
            using (CopyTimes.Time("pack"))
                return new Copied(wanted.Select(kind => CompactCopy.Pack(copy, sample.SampleRate, OptionsOf(kind))).ToArray(), copy.Note, copy.Cents, sample.SampleRate);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException or InvalidOperationException
                                       or IOException or OverflowException or AggregateException)
        {
            return null;
        }
    }

    /// <summary>A pitch that holds this much of the sound is taken at once; one that holds less than the least is no pitch.</summary>
    private const double SurePitch = 0.97, LeastPitch = 0.5;

    /// <summary>
    /// The pitch of a recording near where it should sound, or an octave or two below when the sound is there: an
    /// organ file with no footage for a 16' stop puts the hint an octave too high, and the pitch found there left the
    /// copy without its fundamental and odd harmonics (17 Dec 2026: Pibrac's Soubasse 16, 20 dB too soft and a loud
    /// wrong tone at key up). Null when no pitch holds the sound: the pipe keeps its samples.
    /// </summary>
    internal static double? PitchOf(float[] steady, int rate, double hintHz)
    {
        double best = 0, share = 0;
        foreach (int octave in new[] { 1, 2, 4 })
        {
            if (Detector.Detect(steady, rate, hintHz / octave) is not { } found || found <= 0) continue;
            double holds = SamplePitchDetector.Explained(steady, rate, found);
            // An octave below holds everything the octave above does: it is the pitch only when it holds clearly more
            if (best <= 0 || share < 0.9 * holds) (best, share) = (found, holds);
            if (share >= SurePitch) break;
        }
        return best > 0 && share >= LeastPitch ? best : null;
    }

    /// <summary>Frames [from, to) of a sample as floats in -1..1, one array per channel.</summary>
    private static Dsp.Wav ToWav(SampleData s, int from, int to)
    {
        int channels = s.Channels, frames = Math.Max(0, to - from);
        var ch = new float[channels][];
        for (int c = 0; c < channels; c++) ch[c] = new float[frames];
        using (s.Hold())
            for (int f = 0; f < frames; f++)
                for (int c = 0; c < channels; c++)
                    ch[c][f] = s[(from + f) * channels + c] / 32768f;
        return new Dsp.Wav { Channels = ch, Rate = s.SampleRate };
    }

    /// <summary>
    /// The .organ written again line by line, every byte as it was but the keys of <paramref name="edits"/> (per section:
    /// a value = set, null = removed); keys not in the file are added at the end of their section.
    /// </summary>
    internal static void WriteEdited(string from, string to, Dictionary<string, Dictionary<string, string?>> edits)
    {
        var latin = Encoding.Latin1;
        var lines = File.ReadAllLines(from, latin);
        var output = new List<string>(lines.Length);
        string? current = null;
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Close()
        {
            if (current == null || !edits.TryGetValue(current, out var edit)) return;
            // Added before the blank lines that end the section
            int at = output.Count;
            while (at > 0 && output[at - 1].Trim().Length == 0) at--;
            output.InsertRange(at, edit.Where(e => e.Value != null && !written.Contains(e.Key)).Select(e => e.Key + "=" + e.Value));
        }
        foreach (string line in lines)
        {
            string t = line.Trim();
            if (t.StartsWith('[') && t.Contains(']'))
            {
                Close();
                current = t[1..t.IndexOf(']')].Trim();
                written.Clear();
                output.Add(line);
                continue;
            }
            int eq = line.IndexOf('=');
            if (current != null && eq > 0 && !t.StartsWith(';') && edits.TryGetValue(current, out var edit))
            {
                string key = line[..eq].Trim();
                if (edit.TryGetValue(key, out var value))
                {
                    if (value != null && written.Add(key)) output.Add(key + "=" + value);
                    continue;
                }
            }
            output.Add(line);
        }
        Close();
        File.WriteAllLines(to, output, latin);
    }

    private static string SafeFolder(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '_'));

    private static string SafeFile(string name)
    {
        var bad = Ripieno.Core.Io.FileNames.Invalid;
        return string.Concat(name.Select(c => bad.Contains(c) ? '_' : c)).Trim();
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
