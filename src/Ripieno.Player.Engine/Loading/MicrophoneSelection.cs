using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Loading;

/// <summary>What is done with one microphone of a multi-microphone set.</summary>
public enum MicMode
{
    /// <summary>Its samples are loaded and played.</summary>
    Real,
    /// <summary>Not loaded, not heard.</summary>
    Off,
    /// <summary>Not loaded: recreated from the closest loaded one (<see cref="Sound.MicrophoneSimulator"/>).</summary>
    Simulated,
}

/// <summary>
/// The microphones of an organ before it is loaded, with what each costs in memory.
/// </summary>
/// <param name="Labels">The microphones, the closest first (<see cref="PerspectiveFinder.ClosestFirst"/>).</param>
/// <param name="BytesByLabel">Size of the files only that microphone uses.</param>
/// <param name="CommonBytes">Size of the files every choice loads (stops recorded once, noises, ...).</param>
/// <param name="Groups">Stops recorded with several microphones.</param>
public sealed record MicrophonePlan(IReadOnlyList<string> Labels, IReadOnlyDictionary<string, long> BytesByLabel, long CommonBytes, int Groups)
{
    /// <summary>The part of <see cref="BytesByLabel"/> that is release files (the ones the compression shrinks).</summary>
    public IReadOnlyDictionary<string, long> ReleaseBytesByLabel { get; init; } = new Dictionary<string, long>();

    /// <summary>The part of <see cref="CommonBytes"/> that is release files.</summary>
    public long CommonReleaseBytes { get; init; }

    /// <summary>Bytes a sample takes in the files (3 for a 24-bit set, 2 for 16-bit, 4 for float); 3 when unknown.</summary>
    public int BytesPerSampleOnDisk { get; init; } = 3;

    /// <summary>Files read to learn what the files become in memory, per microphone ("" = the files every choice loads).</summary>
    public IReadOnlyDictionary<string, MemorySample> Samples { get; init; } = new Dictionary<string, MemorySample>();

    /// <summary>
    /// Every file the organ's pipes use, with what it is made of and the ranks that use it, read from the cache index
    /// (6 Dec 2026); null when the organ has no cache that holds them all: then the memory is guessed from the files read.
    /// </summary>
    public IReadOnlyList<PlannedFile>? Files { get; init; }

    /// <summary>The stops recorded with several microphones (<see cref="Groups"/> is how many).</summary>
    public IReadOnlyList<PerspectiveGroup> GroupList { get; init; } = [];

    /// <summary>
    /// The pipes played live from their harmonics (a Fourier variant): the memory each one's table takes once loaded and
    /// its rank (15 Dec 2026: the loading page counted a Fourier organ with the gigabytes of its samples). Whatever the
    /// bits, mono or «Su richiesta»: a table is the same.
    /// </summary>
    public IReadOnlyList<LivePipe> Live { get; init; } = [];

    /// <summary>The ranks this choice does not load: those of the microphones left out or simulated (<see cref="MicrophoneSelection.Kept"/>).</summary>
    private HashSet<int> Dropped(IReadOnlyDictionary<string, MicMode> choice)
    {
        var dropped = new HashSet<int>();
        foreach (var group in GroupList)
        {
            var kept = MicrophoneSelection.Kept(group, choice).Kept;
            foreach (var m in group.Members) if (!kept.Contains(m)) dropped.Add(m.RankIndex);
        }
        return dropped;
    }

    /// <summary>Memory the tables of the live pipes take with this choice of microphones.</summary>
    public long LiveBytes(IReadOnlyDictionary<string, MicMode> choice)
    {
        if (Live.Count == 0) return 0;
        var dropped = Dropped(choice);
        return Live.Where(p => !dropped.Contains(p.Rank)).Sum(p => p.Bytes);
    }

    /// <summary>Memory the organ takes with this choice, loaded raw at full resolution (about what the files take on disk).</summary>
    public long Estimate(IReadOnlyDictionary<string, MicMode> choice) => Estimate(choice, LoadCost.Raw);

    /// <summary>
    /// Memory the samples take with this choice, counted file by file from the cache index as the loader keeps them
    /// (<see cref="SampleFootprint"/>), with the files the loader really reads (<see cref="MicrophoneSelection.Kept"/>: a
    /// stop without the real microphone chosen loads its simulated ones); null when <see cref="Files"/> is not known.
    /// 6 Dec 2026, Buckeburg on demand: the guess said 0.7-1.0 GB, the load took 1.9.
    /// </summary>
    public long? Exact(IReadOnlyDictionary<string, MicMode> choice, LoadCost cost, bool onDemand)
    {
        if (Files == null) return null;
        var dropped = Dropped(choice);
        long total = 0;
        foreach (var f in Files)
            if (f.Ranks.Any(r => !dropped.Contains(r))) total += SampleFootprint.Loaded(f.Shape, cost.FullResolution, cost.Mono, onDemand);
        // Tails compressed up front (never on demand): by the share measured on the files read
        if (!onDemand && cost.CompressKbps != null && Samples.Count > 0)
            total = (long)(total * Samples.Values.Average(s => s.CompressedShare(cost)));
        return total;
    }

    /// <summary>
    /// Memory the samples take with this choice and the loading settings (28 Oct 2026: the estimate ignored 16 bit and the
    /// compression, so a set that fits at 16 bit with lossless tails was refused as if loaded raw).
    /// </summary>
    public long Estimate(IReadOnlyDictionary<string, MicMode> choice, LoadCost cost) => SampleBytes(choice, cost) + LiveBytes(choice);

    /// <summary>The samples alone, without the tables of the live pipes.</summary>
    private long SampleBytes(IReadOnlyDictionary<string, MicMode> choice, LoadCost cost)
    {
        if (Exact(choice, cost, onDemand: false) is long exact) return exact;
        var real = Labels.Where(l => Mode(choice, l) == MicMode.Real).ToList();
        // Measured on files of the organ when there are some (29 Oct 2026: the guess below took the format of one file
        // for all, so 16 and 24 bit could come out the same, and shrank whole attack files as if they were tails)
        if (Samples.TryGetValue("", out var common) || Samples.Count > 0)
        {
            double total = (common?.BytesFor(CommonBytes, cost) ?? CommonBytes);
            foreach (var label in real)
                total += Samples.TryGetValue(label, out var measured) ? measured.BytesFor(BytesByLabel[label], cost) : BytesByLabel[label];
            return (long)total;
        }
        long all = CommonBytes + real.Sum(l => BytesByLabel[l]);
        long releases = CommonReleaseBytes + real.Sum(l => ReleaseBytesByLabel.TryGetValue(l, out var b) ? b : 0);
        double sample = cost.BytesPerSample(BytesPerSampleOnDisk) / (double)BytesPerSampleOnDisk * (cost.Mono ? 0.5 : 1);
        return (long)(((all - releases) + releases * cost.TailFactor) * sample);
    }

    /// <summary>
    /// Memory the samples take at load with «Su richiesta»: only the first <paramref name="seconds"/> of every file, kept
    /// raw (14 Nov 2026: the page showed half the free RAM instead, the same for every choice). Measured on the files
    /// read; 10 % of the whole when none was read.
    /// </summary>
    public long EstimateStart(IReadOnlyDictionary<string, MicMode> choice, LoadCost cost, double seconds) =>
        SampleStartBytes(choice, cost, seconds) + LiveBytes(choice);

    private long SampleStartBytes(IReadOnlyDictionary<string, MicMode> choice, LoadCost cost, double seconds)
    {
        var raw = cost with { TailFactor = 1, CompressKbps = null };
        if (Exact(choice, raw, onDemand: true) is long exact) return exact;
        if (Samples.Count == 0) return (long)(SampleBytes(choice, raw) * 0.1);
        double ShareOf(string key) => Samples.TryGetValue(key, out var s) ? s.StartShare(seconds)
            : Samples.Values.Average(v => v.StartShare(seconds));
        var none = Labels.ToDictionary(l => l, _ => MicMode.Simulated, StringComparer.Ordinal);
        double total = SampleBytes(none, raw) * ShareOf("");
        foreach (var label in Labels.Where(l => Mode(choice, l) == MicMode.Real))
        {
            var one = new Dictionary<string, MicMode>(none, StringComparer.Ordinal) { [label] = MicMode.Real };
            total += (SampleBytes(one, raw) - SampleBytes(none, raw)) * ShareOf(label);
        }
        return (long)total;
    }

    /// <summary>Memory at load: <see cref="EstimateStart"/> with «Su richiesta», else <see cref="Estimate(IReadOnlyDictionary{string, MicMode}, LoadCost)"/>.</summary>
    public long Bytes(IReadOnlyDictionary<string, MicMode> choice, LoadCost cost, bool onDemand) =>
        onDemand ? EstimateStart(choice, cost, DemandSamples.HeadSeconds) : Estimate(choice, cost);

    /// <summary>
    /// The choice made before (a microphone it does not know is loaded), or the closest one real and the others simulated.
    /// No microphone is off any more (29 Oct 2026): one switched off by an older version is simulated.
    /// </summary>
    /// The main microphone (the closest, the first) is always real (14 Nov 2026, user: «il microfono standard deve essere
    /// sempre acceso, ma neanche opzionale»): the simulated ones are made from it, so a choice saved without it gets it back.
    public Dictionary<string, MicMode> Complete(IReadOnlyDictionary<string, MicMode>? saved) =>
        Labels.Select((l, i) => (l, i == 0 ? MicMode.Real : saved == null ? MicMode.Simulated : QualityLadder.Heard(Mode(saved, l))))
            .ToDictionary(x => x.l, x => x.Item2);

    private static MicMode Mode(IReadOnlyDictionary<string, MicMode> choice, string label) => choice.TryGetValue(label, out var m) ? m : MicMode.Real;
}

/// <summary>
/// What the loading settings do to the memory of a sample: the bytes it keeps per sample, mono, and what is left of a
/// release tail after the compression (1 = raw; lossless about half; Opus about a tenth). Auto mode compresses nothing
/// up front, so it counts as raw.
/// </summary>
/// <param name="FullResolution">24-bit material stays 24-bit (3 bytes) instead of 16 (2).</param>
/// <param name="CompressKbps">Tails compressed up front at this Opus bitrate (0 = lossless); null = loaded raw.</param>
public sealed record LoadCost(bool FullResolution, bool Mono, double TailFactor, int? CompressKbps = null)
{
    public static readonly LoadCost Raw = new(true, false, 1);

    public static LoadCost From(bool fullResolution, bool mono, SampleCompression compression) =>
        new(fullResolution, mono, compression.Mode != CompressionMode.On ? 1 : compression.BitrateKbps <= 0 ? 0.5 : 0.1,
            compression.Mode == CompressionMode.On ? Math.Max(0, compression.BitrateKbps) : null);

    /// <summary>Bytes kept in RAM for a sample stored with <paramref name="onDisk"/> bytes in the file.</summary>
    public int BytesPerSample(int onDisk) => onDisk <= 2 ? 2 : FullResolution ? 3 : 2;
}

/// <summary>A file the organ's pipes use: what it is made of (from the cache index) and the ranks (0-based) whose pipes use it.</summary>
public sealed record PlannedFile(SampleShape Shape, int[] Ranks);

/// <summary>A pipe played live: the memory its table takes once loaded, and the rank it belongs to.</summary>
public readonly record struct LivePipe(long Bytes, int Rank);

/// <summary>One file of the organ as the loader sees it: what it takes on disk and what it is made of.</summary>
/// <param name="Deep">It has more than 16 bits (24-bit or float): full resolution keeps a third byte.</param>
/// <param name="KeepFrames">Frames kept raw when the tail is compressed (OrganLoader.RawFramesToKeep); 0 = never compressed.</param>
public sealed record SampledFile(string Path, long DiskBytes, long Frames, int Channels, bool Deep, int Rate, long KeepFrames);

/// <summary>
/// A spread of an organ's files read for real, to tell what the rest becomes in memory with each loading choice: the
/// bytes of a choice per byte on disk, applied to all the files of the same microphone.
/// </summary>
public sealed class MemorySample(IReadOnlyList<SampledFile> files)
{
    private double? _losslessShare;

    public IReadOnlyList<SampledFile> Files { get; } = files;

    /// <summary>What <paramref name="diskBytes"/> of such files take in memory with <paramref name="cost"/>.</summary>
    public double BytesFor(long diskBytes, LoadCost cost)
    {
        long disk = Files.Sum(f => f.DiskBytes);
        return disk <= 0 ? diskBytes : diskBytes * (Files.Sum(f => Bytes(f, cost)) / disk);
    }

    /// <summary>Memory with <paramref name="cost"/> per memory of the same files loaded raw at its bits and channels.</summary>
    public double CompressedShare(LoadCost cost)
    {
        double raw = Files.Sum(f => Bytes(f, cost with { CompressKbps = null }));
        return raw <= 0 ? 1 : Files.Sum(f => Bytes(f, cost)) / raw;
    }

    /// <summary>Share of the frames that falls in the first <paramref name="seconds"/> of each file read.</summary>
    public double StartShare(double seconds)
    {
        double all = Files.Sum(f => (double)f.Frames * f.Channels);
        return all <= 0 ? 0.1 : Files.Sum(f => Math.Min(f.Frames, seconds * f.Rate) * f.Channels) / all;
    }

    private double Bytes(SampledFile f, LoadCost cost)
    {
        int bytes = cost.FullResolution && f.Deep ? 3 : 2;
        int channels = cost.Mono && f.Channels == 2 ? 1 : f.Channels;
        if (cost.CompressKbps is not int kbps || f.KeepFrames <= 0) return (double)f.Frames * channels * bytes;
        double tail = f.Frames - f.KeepFrames;
        // The tail codecs keep 16 bits; Opus spends its bitrate per second (half for mono), lossless what it measured
        double tailBytes = kbps == 0
            ? tail * channels * 2 * LosslessShare()
            : tail / f.Rate * (channels == 1 ? kbps / 2.0 : kbps) * 125;
        return (double)f.KeepFrames * channels * bytes + tailBytes;
    }

    /// <summary>Lossless tail bytes per raw 16-bit tail byte, measured once by encoding the tails of the files read.</summary>
    private double LosslessShare()
    {
        if (_losslessShare is double known) return known;
        double raw = 0, packed = 0;
        foreach (var f in Files.Where(f => f.KeepFrames > 0).Take(12))
        {
            try
            {
                var data = Samples.WavLoader.Load(f.Path, fullResolution: false);
                var compressed = data.Compressed((int)f.KeepFrames, 0);
                raw += (double)(data.Frames - f.KeepFrames) * data.Channels * 2;
                packed += compressed.Tail?.MemoryBytes ?? 0;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { }
        }
        _losslessShare = raw > 0 ? packed / raw : 0.55;
        return _losslessShare.Value;
    }
}

/// <summary>What the loading left out: the groups as they were, the files of the pipes made DUMMY (to measure a few of them) and the choice.</summary>
public sealed record LeftOutMicrophones(IReadOnlyList<PerspectiveGroup> Groups, IReadOnlyDictionary<GoPipe, string> OriginalPaths,
    IReadOnlyDictionary<string, MicMode> Choice)
{
    public MicMode ModeOf(string label) => Choice.TryGetValue(label, out var mode) ? mode : MicMode.Real;

    /// <summary>Gain (dB) of the ODF the loaded ranks had before they got back the level of the others (rank index, 0-based).</summary>
    public IReadOnlyDictionary<int, float> OriginalGains { get; init; } = new Dictionary<int, float>();

    /// <summary>The ODF gain of a rank as converted.</summary>
    public float GainOf(GoRank rank, int index) => OriginalGains.TryGetValue(index, out var gain) ? gain : rank.Gain;
}

/// <summary>
/// Loads only the microphones chosen (26 Oct 2026: loading every microphone of COMPOSITE001_NEOCLASSIC filled 39 of the
/// 48 GB of RAM and took 8 minutes instead of 20 seconds). A microphone left out has its pipes made DUMMY in the ODF read
/// in memory, so no file of it is read and none is reported missing; the microphones kept get back the level the
/// conversion took off for the sum of all of them (-10·log10(n) dB), so a stop stays as loud.
/// </summary>
public static class MicrophoneSelection
{
    /// <summary>The microphones of the organ and their size on disk; null when it has only one.</summary>
    public static MicrophonePlan? Plan(string organPath, GoOrgan odf)
    {
        var plan = Measure(organPath, odf);
        return plan.Labels.Count == 0 ? null : plan;
    }

    /// <summary>
    /// The microphones alone, without measuring the files (null when the set was recorded with one): enough to load the organ.
    /// 5 Nov 2026: the load measured every folder and read sample files first, on the server 25 s of nothing on screen
    /// even with the cache, and for a one-microphone set the result was thrown away.
    /// </summary>
    public static MicrophonePlan? Labels(GoOrgan odf)
    {
        var groups = PerspectiveFinder.Find(odf, new OrganRanks(odf));
        var labels = PerspectiveFinder.ClosestFirst(groups);
        return labels.Count == 0 ? null : new MicrophonePlan(labels, new Dictionary<string, long>(), 0, groups.Count);
    }

    /// <summary>
    /// The sizes of the organ's files, with its microphones apart; a set recorded with one has no labels and everything in common.
    /// <paramref name="progress"/> gets 0..1 as the folders are listed (first half) and the sample files read (second half).
    /// </summary>
    public static MicrophonePlan Measure(string organPath, GoOrgan odf, Action<double>? progress = null)
    {
        var ranks = new OrganRanks(odf);
        var groups = PerspectiveFinder.Find(odf, ranks);
        var labelOf = new Dictionary<int, string>();
        foreach (var g in groups)
            foreach (var m in g.Members)
                labelOf[m.RankIndex] = m.Label;
        var labels = PerspectiveFinder.ClosestFirst(groups);

        // An organ opened from its cache: the plan made the first time is in the package (7 Dec 2026, rule computed-once-kept:
        // 0.7 s of the loading settings page went in walking ~27000 files that never change)
        // The live pipes of a Fourier variant: their tables are memory too, read from the compact files beside the organ
        string liveDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        var livePaths = ranks.Ranks.Select((rank, r) => (r, Paths: rank.Rank.Pipes.Where(p => !p.IsDummy && !p.IsReference && LiveStops.IsLive(p.SamplePath))
            .Select(p => OrganLoader.Resolve(liveDir, p.SamplePath)).ToList())).Where(x => x.Paths.Count > 0).ToList();
        var tableBytes = livePaths.Count == 0 ? [] : LiveStops.TableBytes(livePaths.SelectMany(x => x.Paths));
        var live = livePaths.SelectMany(x => x.Paths.Where(tableBytes.ContainsKey).Select(p => new LivePipe(tableBytes[p], x.r))).ToList();

        string? packagePath = WholeOrganPack.PackageNextTo(organPath);
        using var pack = packagePath != null ? WholeOrganPack.TryOpen(packagePath) : null;
        string? organStamp = pack != null ? KeptPlan.StampOf(organPath) : null;
        if (pack != null && organStamp != null && KeptPlan.Read(pack, organStamp) is { } kept && labels.All(kept.BytesByLabel.ContainsKey))
        {
            progress?.Invoke(1);
            return kept.ToPlan(labels, groups) with { Live = live };
        }

        // Every file with who uses it: a microphone, or every choice (null)
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        var owners = new Dictionary<string, HashSet<string?>>(StringComparer.OrdinalIgnoreCase);
        var ranksOf = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var releaseFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var attackFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Each .organ spelling resolved once: a pipe names the same file as sample path and again as attack or release
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        string Full(string odfPath) => resolved.TryGetValue(odfPath, out var full) ? full : resolved[odfPath] = OrganLoader.Resolve(baseDir, odfPath);
        for (int r = 0; r < ranks.Ranks.Count; r++)
        {
            string? label = labelOf.TryGetValue(r, out var l) ? l : null;
            foreach (var pipe in ranks.Ranks[r].Rank.Pipes)
            {
                foreach (var path in OrganLoader.SamplePaths(pipe))
                {
                    string full = Full(path);
                    if (!owners.TryGetValue(full, out var set)) owners[full] = set = [];
                    set.Add(label);
                    if (!ranksOf.TryGetValue(full, out var users)) ranksOf[full] = users = [];
                    users.Add(r);
                }
                foreach (var rel in pipe.Releases)
                    if (!string.IsNullOrEmpty(rel.SamplePath)) releaseFiles.Add(Full(rel.SamplePath));
                if (!pipe.IsDummy && !pipe.IsReference) attackFiles.Add(Full(pipe.SamplePath));
                foreach (var a in pipe.Attacks)
                    if (!string.IsNullOrEmpty(a.SamplePath)) attackFiles.Add(Full(a.SamplePath));
            }
        }
        var bytes = labels.ToDictionary(l => l, _ => 0L, StringComparer.Ordinal);
        var releaseBytes = labels.ToDictionary(l => l, _ => 0L, StringComparer.Ordinal);
        long common = 0, commonReleases = 0;
        int bytesPerSample = 0;
        var sizes = FileSizes(owners.Keys, progress == null ? null : f => progress(f * 0.5));
        // Only a WAV that is on the disk can tell its bits, and a few tries are enough (7 Dec 2026: an organ opened from
        // its cache has none, and every one of its tens of thousands of files was opened in vain: most of the 2.7 s the
        // loading settings page made the user wait)
        var onDisk = new HashSet<string>(sizes.Keys, StringComparer.OrdinalIgnoreCase);
        int formatTries = 0;
        // An organ opened from its package (imported) has no WAV on disk: the package knows the size each one had
        // (8 Nov 2026: the loading page showed 0.0 GB for every quality of an imported organ)
        if (pack != null)
            foreach (string file in owners.Keys)
                if (!sizes.ContainsKey(file) && pack.Knows(WholeOrganPack.KeyFor(baseDir, file), out var stamp))
                    sizes[file] = stamp.Size;
        foreach (var (file, users) in owners)
        {
            if (!sizes.TryGetValue(file, out long length)) continue;
            if (bytesPerSample == 0 && formatTries < 8 && onDisk.Contains(file))
            {
                formatTries++;
                bytesPerSample = BytesPerSampleOf(file);
            }
            bool release = releaseFiles.Contains(file);
            if (users.Contains(null))
            {
                common += length;
                if (release) commonReleases += length;
            }
            else foreach (var label in users)
            {
                bytes[label!] += length;
                if (release) releaseBytes[label!] += length;
            }
        }
        var planned = pack == null ? null : PlannedFiles(ranksOf, pack, baseDir, sizes);
        // No WAV on the disk: the cache index says whether the set has more than 16 bits
        if (bytesPerSample == 0 && planned is { Count: > 0 }) bytesPerSample = planned.Any(f => f.Shape.Deep) ? 3 : 2;
        var plan = new MicrophonePlan(labels, bytes, common, groups.Count)
        {
            Files = planned,
            Live = live,
            GroupList = groups,
            ReleaseBytesByLabel = releaseBytes,
            CommonReleaseBytes = commonReleases,
            BytesPerSampleOnDisk = bytesPerSample > 0 ? bytesPerSample : 3,
            Samples = SampleFiles(owners, releaseFiles, attackFiles, pack, baseDir, progress == null ? null : f => progress(0.5 + f * 0.5)),
        };
        // Kept only when everything came from the package: a WAV on the disk may change, the package's samples do not
        if (packagePath != null && organStamp != null && planned != null && onDisk.Count == 0)
            KeptPlan.Keep(packagePath, organStamp, plan);
        return plan;
    }

    /// <summary>
    /// The size of every existing file among <paramref name="files"/>, from one listing per folder: asking the disk file by
    /// file costs a round trip each, and on a network share thousands of samples took minutes (4 Nov 2026, Bureå on the server).
    /// </summary>
    internal static Dictionary<string, long> FileSizes(IEnumerable<string> files, Action<double>? progress = null)
    {
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var folders = files.GroupBy(f => Path.GetDirectoryName(f) ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        int done = 0;
        Parallel.ForEach(folders, folder =>
        {
            var found = new List<(string, long)>();
            try
            {
                foreach (var info in new DirectoryInfo(folder.Key.Length == 0 ? "." : folder.Key).EnumerateFiles())
                    found.Add((info.FullName, info.Length));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { found.Clear(); }
            lock (sizes)
                foreach (var (path, length) in found) sizes[path] = length;
            progress?.Invoke(Interlocked.Increment(ref done) / (double)folders.Count);
        });
        return sizes;
    }

    /// <summary>
    /// Every file with its shape from the cache index; null when a file the loader would read from its WAV is not in the
    /// cache (its memory is then not known without reading it). A file found nowhere is not loaded, so not counted.
    /// </summary>
    private static List<PlannedFile>? PlannedFiles(Dictionary<string, HashSet<int>> ranksOf, WholeOrganPack pack, string baseDir, Dictionary<string, long> sizes)
    {
        var files = new List<PlannedFile>(ranksOf.Count);
        foreach (var (file, ranks) in ranksOf)
        {
            if (pack.Shape(WholeOrganPack.KeyFor(baseDir, file), out SampleShape shape)) files.Add(new PlannedFile(shape, ranks.ToArray()));
            else if (sizes.ContainsKey(file) && !pack.Knows(WholeOrganPack.KeyFor(baseDir, file), out _)) return null;
        }
        return files;
    }

    /// <summary>Files read per microphone (and for the common ones): spread over the organ, enough to average its formats.</summary>
    private const int FilesPerSample = 24;

    private static Dictionary<string, MemorySample> SampleFiles(Dictionary<string, HashSet<string?>> owners, HashSet<string> releaseFiles, HashSet<string> attackFiles,
        WholeOrganPack? pack, string baseDir, Action<double>? progress = null)
    {
        var byOwner = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (file, users) in owners)
        {
            string key = users.Contains(null) ? "" : users.First()!;
            if (!byOwner.TryGetValue(key, out var list)) byOwner[key] = list = [];
            list.Add(file);
        }
        var result = new Dictionary<string, MemorySample>(StringComparer.Ordinal);
        int total = byOwner.Values.Sum(l => Math.Min(FilesPerSample, l.Count)), done = 0;
        foreach (var (key, list) in byOwner)
        {
            list.Sort(StringComparer.OrdinalIgnoreCase);
            int step = Math.Max(1, list.Count / FilesPerSample);
            var picked = Enumerable.Range(0, Math.Min(FilesPerSample, list.Count)).Select(i => list[Math.Min(list.Count - 1, i * step + step / 2)]).ToList();
            var read = new System.Collections.Concurrent.ConcurrentBag<SampledFile>();
            Parallel.ForEach(picked, file =>
            {
                try
                {
                    var info = new FileInfo(file);
                    string key = WholeOrganPack.KeyFor(baseDir, file);
                    bool releaseOnly = releaseFiles.Contains(file) && !attackFiles.Contains(file);
                    if (info.Exists)
                    {
                        var data = Samples.WavLoader.Load(file);
                        read.Add(new SampledFile(file, info.Length, data.Frames, data.Channels, data.Low != null, data.SampleRate,
                            OrganLoader.RawFramesToKeep(data, releaseOnly)));
                    }
                    // In the cache: its index knows all of this, no sound is read (7 Dec 2026: these whole samples
                    // decoded were the rest of the wait of the loading settings page)
                    else if (pack != null && pack.Knows(key, out var stamp) && pack.Shape(key, out SampleShape shape, out int loopsEnd))
                        read.Add(new SampledFile(file, stamp.Size, shape.Frames, shape.Channels, shape.Deep, shape.Rate,
                            OrganLoader.RawFramesToKeep(shape.Frames, shape.Rate, shape.Channels, shape.Cue, loopsEnd, releaseOnly)));
                    else return;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or IndexOutOfRangeException) { }
                progress?.Invoke(Interlocked.Increment(ref done) / (double)Math.Max(1, total));
            });
            if (!read.IsEmpty) result[key] = new MemorySample(read.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList());
        }
        return result;
    }

    /// <summary>Bytes per sample in a WAV's fmt chunk, 0 when it cannot be read.</summary>
    private static int BytesPerSampleOf(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != 0x46464952) return 0;   // RIFF
            reader.ReadUInt32();
            if (reader.ReadUInt32() != 0x45564157) return 0;   // WAVE
            while (stream.Position + 8 <= stream.Length)
            {
                uint id = reader.ReadUInt32();
                uint size = reader.ReadUInt32();
                if (id == 0x20746D66 && size >= 16)             // fmt
                {
                    stream.Seek(14, SeekOrigin.Current);
                    return (reader.ReadUInt16() + 7) / 8;
                }
                stream.Seek(size + (size & 1), SeekOrigin.Current);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return 0;
    }

    /// <summary>
    /// The microphones of a stop that are loaded with this choice, and whether one of them is real (<paramref name="choice"/>
    /// without a label = real). The one rule <see cref="Apply"/> follows and <see cref="MicrophonePlan.Exact"/> counts.
    /// </summary>
    public static (List<PerspectiveMember> Kept, bool Fed) Kept(PerspectiveGroup group, IReadOnlyDictionary<string, MicMode> choice)
    {
        var kept = group.Members.Where(m => !choice.TryGetValue(m.Label, out var mode) || mode == MicMode.Real).ToList();
        bool fed = kept.Count > 0;
        // A stop with no real microphone has nothing to make the simulated ones from (MicrophoneSimulator.Build feeds only
        // stops with a real one): its «simulated» microphones are loaded real. 19 Nov 2026, Buckeburg's pedal and
        // Brustwerk have no Front (Direct): the first microphone stayed alone at half the stop's level, those divisions
        // 4.5 dB low in the piece and with the timbre of one microphone
        if (!fed) kept = group.Members.Where(m => choice.TryGetValue(m.Label, out var mode) && mode == MicMode.Simulated).ToList();
        if (kept.Count == 0) kept = [group.Members[0]];
        return (kept, fed);
    }

    /// <summary>
    /// Leaves out of the ODF the microphones that are not <see cref="MicMode.Real"/>. A stop never goes silent: when none
    /// of its microphones is chosen, its first one stays. Returns what was left out, null when nothing was.
    /// </summary>
    public static LeftOutMicrophones? Apply(GoOrgan odf, IReadOnlyDictionary<string, MicMode> choice)
    {
        var ranks = new OrganRanks(odf);
        var groups = PerspectiveFinder.Find(odf, ranks);
        var original = new Dictionary<GoPipe, string>(ReferenceEqualityComparer.Instance);
        var gains = new Dictionary<int, float>();
        foreach (var group in groups)
        {
            var (kept, fed) = Kept(group, choice);
            if (kept.Count == group.Members.Count) continue;
            // A simulated microphone is still heard: the level is shared as if it were loaded
            int heard = kept.Count + (fed ? group.Members.Count(m => !kept.Contains(m) && choice.TryGetValue(m.Label, out var mode) && mode == MicMode.Simulated) : 0);
            float back = (float)(10 * Math.Log10(group.Members.Count / (double)heard));
            foreach (var member in group.Members)
            {
                var rank = ranks.Ranks[member.RankIndex].Rank;
                if (kept.Contains(member))
                {
                    gains.TryAdd(member.RankIndex, rank.Gain);
                    rank.Gain += back;
                }
                else
                    foreach (var pipe in rank.Pipes)
                    {
                        original[pipe] = pipe.SamplePath;
                        pipe.SamplePath = "DUMMY";
                    }
            }
        }
        return original.Count == 0 ? null : new LeftOutMicrophones(groups, original, new Dictionary<string, MicMode>(choice, StringComparer.Ordinal))
        {
            OriginalGains = gains,
        };
    }
}
