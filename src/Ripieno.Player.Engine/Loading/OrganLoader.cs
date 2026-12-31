using System.Collections.Concurrent;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Loading;

/// <param name="DiskBytesDone">Size of the files read so far; with <paramref name="DiskBytesTotal"/> it gives a steady
/// progress (a long release file weighs a hundred attacks, so counting files makes the estimate jump).</param>
/// <param name="ReserveBytes">RAM the PC keeps free: the loading stops when the free RAM falls under it.</param>
/// <param name="ReadBytes">Bytes really taken from the disk so far (from the cache: what these choices read of it, not the
/// size of the files it stands for): over the time gone it is the speed of the load the page shows beside the disk.</param>
public sealed record LoadProgress(int FilesDone, int FilesTotal, long BytesLoaded, string CurrentRank, long DiskBytesDone = 0, long DiskBytesTotal = 0,
    long ReserveBytes = 0, int PrepDone = 0, int PrepTotal = 0, long ReadBytes = 0)
{
    /// <summary>Share of the bar that reading the files takes when the organ also has live pipes to prepare (their tables are the long part).</summary>
    private const double ReadShare = 0.1;

    /// <summary>0..1, by the bytes read when known, else by the files; with live pipes (<paramref name="PrepTotal"/>) the reading is the first tenth and the tables the rest, so the bar reaches 100% when the organ opens.</summary>
    public double Fraction
    {
        get
        {
            double read = DiskBytesTotal > 0 ? Math.Clamp((double)DiskBytesDone / DiskBytesTotal, 0, 1) : FilesTotal > 0 ? (double)FilesDone / FilesTotal : 0;
            return PrepTotal > 0 ? ReadShare * read + (1 - ReadShare) * Math.Clamp((double)PrepDone / PrepTotal, 0, 1) : read;
        }
    }

    /// <summary>The live tables are being made (the files are all read).</summary>
    public bool Preparing => PrepTotal > 0 && PrepDone < PrepTotal;

    /// <summary>
    /// Time still needed at the pace kept so far (<paramref name="elapsed"/> since the loading started), as
    /// GrandOrgue shows it; null until there is enough to judge (2% and one second).
    /// </summary>
    public TimeSpan? Remaining(TimeSpan elapsed)
    {
        double f = Fraction;
        if (f < 0.02 || elapsed.TotalSeconds < 1) return null;
        return TimeSpan.FromSeconds(elapsed.TotalSeconds * (1 - f) / f);
    }
}

public sealed class LoadedOrgan
{
    public required string OrganPath { get; init; }
    public required GoOrgan Odf { get; init; }
    public required OrganSound Sound { get; init; }
    public required IReadOnlyList<string> MissingFiles { get; init; }
    public required IReadOnlyList<string> BrokenFiles { get; init; }
    public long SampleBytes { get; init; }

    /// <summary>What the loader dropped or repaired (unreadable stop numbers, dead REF: pipes, ...): never skipped silently.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Samples whose release tail is kept as Opus (see <see cref="SampleCompression"/>).</summary>
    public int CompressedFiles { get; init; }

    /// <summary>What the set lacks (mono, dry, releases cut short), for the automatic sound enrichment. Null until <see cref="AnalysisTask"/> is done.</summary>
    public SampleSetAnalysis? Analysis { get; internal set; }

    /// <summary>How the microphones of a multi-microphone set differ (null when the set has one): the recipe of the simulated ones.</summary>
    public PerspectiveProfile? Perspectives { get; internal set; }

    /// <summary>The microphones were not measured again: their profile came from the cache (<see cref="PerspectiveCache"/>).</summary>
    public bool PerspectivesFromCache { get; internal set; }

    /// <summary>Release decays and loop crossfades read back from <see cref="AnalysisCache"/> instead of measured.</summary>
    public int AnalysesFromCache { get; internal set; }

    /// <summary>The organ's package (<see cref="WholeOrganPack"/>) being made in the background; null when nothing is being made.</summary>
    public WholeOrganPack.Writer? PackWriter { get; init; }

    public Task<bool>? PackWritten => PackWriter?.Finished;

    /// <summary>The samples read on demand from the package, with their decoders; null when every sample is loaded whole. Disposed when the organ is unloaded.</summary>
    public DemandSamples? Demand { get; init; }

    /// <summary>The load was asked on demand but the organ has no package to read from (yet): it was loaded whole.</summary>
    public bool DemandUnavailable { get; init; }

    /// <summary>The microphones chosen "simulated", made from the closest loaded one; null when none is. Built with the analysis.</summary>
    public MicrophoneSimulation? MicrophoneSimulation { get; internal set; }

    /// <summary>Where the loading time went, for the log (is a cache worth it, is the disk the limit).</summary>
    public LoadTimings? Timings { get; internal set; }

    /// <summary>
    /// The analysis of the sound (release extension, loop smoothing, set analysis, microphone perspectives). The organ
    /// is playable before it ends: the repairs switch on pipe by pipe as they are measured. Completed when the loader
    /// analysed before returning.
    /// </summary>
    /// <summary>What the baking of the tuning did at this load (Sound.Baking); null when the organ was not baked.</summary>
    public Baking.Result? Baked { get; init; }

    public Task AnalysisTask { get; internal set; } = Task.CompletedTask;

    public bool AnalysisDone => AnalysisTask.IsCompleted;
}

/// <param name="ReadSeconds">Reading and decoding the files (all cores).</param>
/// <param name="DiskBytes">Bytes read: the files, or what was really taken from the organ's cache.</param>
/// <param name="AnalysisSeconds">Release extension, loop smoothing and the analysis of the set.</param>
/// <param name="Steps">Where the time after the read went, step by step (the analysis is the part after «|»).</param>
/// <param name="DiskSeconds">Of the read, the time the threads waited for the disk, all of them added up (from the organ's cache only; 0 = not measured).</param>
/// <param name="DecodeSeconds">Of the read, the time the threads spent decoding what the disk gave, all of them added up.</param>
/// <param name="Threads">Threads the read may use at once: the sums above are to be divided by it to compare them with <paramref name="ReadSeconds"/>.</param>
public sealed record LoadTimings(double ReadSeconds, long DiskBytes, double AnalysisSeconds, string Steps = "",
    double DiskSeconds = 0, double DecodeSeconds = 0, int Threads = 0)
{
    public double DiskMegabytesPerSecond => ReadSeconds > 0 ? DiskBytes / 1e6 / ReadSeconds : 0;

    /// <summary>
    /// What the disk alone gave while it was asked, in MB/s: the bytes over the time waited for it on one thread's clock
    /// (the sum of the threads divided by their number). The speed of the load is lower: the cache is decoded as it is read.
    /// </summary>
    public double DiskAloneMegabytesPerSecond => DiskSeconds > 0 && Threads > 0 ? DiskBytes / 1e6 / (DiskSeconds / Threads) : 0;

    /// <summary>Where the read went, when measured: «di cui disco 3.1 s, decodifica 28.4 s, altro 9.3 s sommati su 8 thread».</summary>
    private string ReadParts => DiskSeconds + DecodeSeconds <= 0 || Threads <= 0 ? "" : string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"; di cui disco {DiskSeconds:0.0} s, decodifica {DecodeSeconds:0.0} s, altro {Math.Max(0, ReadSeconds * Threads - DiskSeconds - DecodeSeconds):0.0} s sommati su {Threads} thread, il disco da solo {DiskAloneMegabytesPerSecond:0} MB/s");

    public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"caricato in {ReadSeconds + AnalysisSeconds:0.0} s: lettura {ReadSeconds:0.0} s ({DiskBytes / 1e9:0.00} GB, {DiskMegabytesPerSecond:0} MB/s{ReadParts}), analisi {AnalysisSeconds:0.0} s{(Steps.Length > 0 ? " [" + Steps + "]" : "")}");
}

/// <summary>
/// Reads a .organ and decodes every sample it references, in parallel. Paths are relative to
/// the folder of the .organ, as in GrandOrgue. A file used by several pipes is decoded once.
/// </summary>
public static class OrganLoader
{
    /// <summary>Reads the .organ; samples in folders that do not exist are looked for under its folder (<see cref="SampleLocator"/>).</summary>
    public static GoOrgan ReadOdf(string organPath)
    {
        // A package is binary: read as text it would be held whole in memory (9 Nov 2026, Litomysl filled the RAM)
        if (organPath.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase)
            || organPath.EndsWith(WholeOrganPack.SoundsExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Un pacchetto Ripieno non è un file .organ: va aperto con WholeOrganPack.Unpack. " + organPath);
        var odf = new OdfReader().Read(organPath);
        // An organ unpacked from a package has its samples there, not in folders to look for
        if (WholeOrganPack.PackageNextTo(organPath) == null) SampleLocator.Fix(organPath, odf);
        return odf;
    }

    /// <param name="fullResolution">24-bit material stays 24-bit (3 bytes a sample) instead of 16.</param>
    /// <param name="mono">Stereo samples are loaded as mono (GrandOrgue's "load stereo as mono").</param>
    public static LoadedOrgan Load(string organPath, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default,
        bool fullResolution = true, bool mono = false, SampleCompression? compression = null)
    {
        var odf = ReadOdf(organPath);
        return Load(organPath, odf, progress, cancel, fullResolution, mono, compression);
    }

    /// <param name="leftOut">Microphones the loading leaves out (MicrophoneSelection.Apply): a few of their pipes are still read to measure them.</param>
    public static LoadedOrgan Load(string organPath, GoOrgan odf, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default,
        bool fullResolution = true, bool mono = false, SampleCompression? compression = null, LeftOutMicrophones? leftOut = null,
        bool backgroundAnalysis = false, bool farMicrophone = false, Temperament? bake = null)
    {
        compression ??= SampleCompression.Default;
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";

        // Every distinct file, with the rank that first needs it (shown while loading)
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in new OrganRanks(odf).Ranks)
            foreach (var pipe in r.Rank.Pipes)
                foreach (var path in SamplePaths(pipe))
                    files.TryAdd(Resolve(baseDir, path), r.Rank.Name);

        // Release files (never an attack file) are compressed from their first frames; attack files only after their cue point
        var attackFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var releaseFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in new OrganRanks(odf).Ranks)
            foreach (var pipe in r.Rank.Pipes)
            {
                if (pipe.IsDummy || pipe.IsReference) continue;
                attackFiles.Add(Resolve(baseDir, pipe.SamplePath));
                foreach (var a in pipe.Attacks) if (!string.IsNullOrEmpty(a.SamplePath)) attackFiles.Add(Resolve(baseDir, a.SamplePath));
                foreach (var rel in pipe.Releases) if (!string.IsNullOrEmpty(rel.SamplePath)) releaseFiles.Add(Resolve(baseDir, rel.SamplePath));
            }
        // Auto never compresses up front (the estimate read the memory still held by the organ before and compressed
        // organs that fit): it loads raw and, once the budget is full, compresses every tail, the rest as it comes and
        // what was loaded before at the end (17 Nov 2026: nothing asked, the loading page says it)
        long budget = compression.Mode == CompressionMode.Auto ? compression.EffectiveBudget : long.MaxValue;
        bool compressAll = compression.Mode == CompressionMode.On;
        var budgetGate = new object();
        long loadedAtShortage = 0;
        var shortTold = new Lazy<bool>(() =>
        {
            compression.OnMemoryShort?.Invoke(new MemoryShortage(Interlocked.Read(ref loadedAtShortage), budget, EstimateMemory(organPath, odf)));
            return true;
        });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        int compressed = 0;
        var cache = (compression.Mode != CompressionMode.Off || compression.WholeOrganCache) && !string.IsNullOrEmpty(compression.CacheFolder)
            ? new SampleCache(compression.CacheFolder, organPath) : null;
        // The organ's package: read at the quality chosen now; without one it is made, whole, after this load. An organ
        // unpacked from a package (WholeOrganPack.Unpack) reads that one, whatever the settings say: it has no WAVs.
        string? packPath = null;
        string? packageFile = WholeOrganPack.PackageNextTo(organPath);
        using var pack = packageFile != null ? WholeOrganPack.TryOpen(packageFile)
            : compression.WholeOrganCache && !string.IsNullOrEmpty(compression.CacheFolder)
                ? WholeOrganPack.FindIn(compression.PackageFolders.Count > 0 ? compression.PackageFolders : [compression.CacheFolder!],
                    organPath, odf.ChurchName, out packPath) : null;
        if (packageFile != null && pack == null) odf.LoadWarnings.Add(L.T("La cache di questo organo non si trova o non si legge:") + packageFile);
        string? readBackFrom = pack?.FilePath;
        // Read on demand (road B): the samples' starts now, the rest from a package opened for as long as the organ is loaded
        var demand = compression.OnDemand && pack != null && WholeOrganPack.TryOpen(pack.FilePath) is { } kept
            ? new DemandSamples(kept, fullResolution, mono, compression.EffectiveReserve) : null;

        // The live pipes whose tables are made after the files are read: counted now, so the bar knows from the start that the
        // reading is only the first part (user, 22 Nov 2026: «la barra va subito al 100% ma poi si aspetta tanto»)
        int liveTotal = new OrganRanks(odf).Ranks.SelectMany(r => r.Rank.Pipes)
            .Where(p => !p.IsDummy && !p.IsReference && LiveStops.IsLive(p.SamplePath))
            .Select(p => Path.GetFullPath(Resolve(baseDir, p.SamplePath))).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var samples = new ConcurrentDictionary<string, SampleData>(StringComparer.OrdinalIgnoreCase);
        var missing = new ConcurrentBag<string>();
        var broken = new ConcurrentBag<string>();
        int done = 0;
        long bytes = 0, diskBytes = 0;
        // The loading starts at once (5 Nov 2026: asking the server the size of each WAV first left the page empty ~25 s).
        // With a pack its index has the sizes; without, one listing per folder runs beside the loading and the
        // progress goes by files until it is in.
        long diskTotal = 0;
        if (pack != null)
            foreach (string f in files.Keys) { if (pack.Knows(WholeOrganPack.KeyFor(baseDir, f), out var s)) diskTotal += s.Size; }
        else
            _ = Task.Run(() => Interlocked.Exchange(ref diskTotal, MicrophoneSelection.FileSizes(files.Keys).Values.Sum()));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var readClock = WholeOrganPack.ReadClock;

        // The PC is watched all along (9 Nov 2026, Litomysl froze a 16 GB PC): when its free RAM drops under the reserve the
        // garbage is collected once and, if that is not enough, the loading stops. Never a frozen PC.
        // On demand only the starts are loaded: the PC may be much fuller than a whole load could stand
        long reserve = demand != null ? Math.Min(compression.EffectiveReserve, DemandSamples.LoadFloorBytes) : compression.EffectiveReserve;
        bool pcFull = false;
        long lastCollect = long.MinValue / 2;
        var memoryGate = new object();
        bool PcMemoryOk()
        {
            if (SystemMemory.AvailableBytes() >= reserve) return true;
            lock (memoryGate)
            {
                if (pcFull) return false;
                if (SystemMemory.AvailableBytes() >= reserve) return true;
                // The garbage first (one collection every 2 s at most): only what stays full stops the loading
                if (Environment.TickCount64 - lastCollect > 2000)
                {
                    SystemMemory.GiveBack();
                    lastCollect = Environment.TickCount64;
                    if (SystemMemory.AvailableBytes() >= reserve) return true;
                }
                Interlocked.CompareExchange(ref loadedAtShortage, Interlocked.Read(ref bytes), 0);
                pcFull = true;
                stop.Cancel();
                return false;
            }
        }

        // Mono tails get half the stereo rate
        SampleData Compress(SampleData data, int keep) =>
            data.Compressed(keep, data.Channels == 1 ? compression.BitrateKbps / 2 : compression.BitrateKbps);

        bool OverBudget(long more)
        {
            if (compression.Mode != CompressionMode.Auto || Interlocked.Read(ref bytes) + more <= Interlocked.Read(ref budget)) return false;
            if (compression.BudgetBytes == 0 && RestFits(more)) return false;   // a budget set on purpose stays a hard cap
            Interlocked.CompareExchange(ref loadedAtShortage, Interlocked.Read(ref bytes), 0);
            return shortTold.Value;
        }

        // The budget was taken from the RAM free when the load started. Before asking, the rest of the organ is projected
        // from the share already read (memory per byte on disk so far) and, when it fits the RAM free NOW above the reserve
        // with a tenth to spare, the budget grows and the load goes on without a question (10 Nov 2026: Litomysl asked to
        // compress at 7.5 GB of 7.5 with 3.3 GB still free). The PC guard (PcMemoryOk) still stops it if the PC fills up.
        bool RestFits(long more)
        {
            lock (budgetGate)
            {
                long loaded = Interlocked.Read(ref bytes) + more;
                if (loaded <= Interlocked.Read(ref budget)) return true;   // another thread raised it meanwhile
                long total = Interlocked.Read(ref diskTotal), read = Interlocked.Read(ref diskBytes);
                if (total <= 0 || read <= 0) return false;                 // the size of the organ is not known yet: ask
                long rest = Math.Max(0, (long)((double)loaded * total / read) - loaded);
                long need = rest + rest / 10;
                if (need > SystemMemory.AvailableBytes() - reserve) return false;
                Interlocked.Exchange(ref budget, loaded + need);
                return true;
            }
        }

        // The tuning goes into the samples while they are read (Sound.Baking.AtRead): the pipes are built first, on
        // samples that have their shape and no frames yet, which the package gives for every file or this is not done
        // (the baked samples the versions before kept in the organ's work folder: gigabytes nothing reads any more)
        BakedCache.DropOld(Path.GetDirectoryName(AnalysisCache.PathFor(compression.CacheFolder, organPath, null)));
        OrganSound? built = null;
        Baking.AtRead? atRead = null;
        using var scratch = new ThreadLocal<SampleScratch>(() => new SampleScratch());
        var outlineOf = new Dictionary<string, SampleData>(StringComparer.OrdinalIgnoreCase);
        if (bake != null && pack != null && demand == null && !compressAll && Baking.Available)
        {
            var shapes = new Dictionary<SampleData, Baking.Outline>(ReferenceEqualityComparer.Instance);
            foreach (var file in files)
            {
                string key = WholeOrganPack.KeyFor(baseDir, file.Key);
                if (pack.Outline(key, fullResolution, mono, out int frames, out bool hasLow) is not { } outline) break;
                outlineOf[file.Key] = outline;
                shapes[outline] = new Baking.Outline(frames, hasLow);
            }
            if (outlineOf.Count == files.Count && files.Count > 0)
            {
                built = BuildSound(odf, baseDir, outlineOf, (made, all) =>
                    progress?.Report(new LoadProgress(0, files.Count, 0, "", 0, Interlocked.Read(ref diskTotal), reserve, made, all)));
                atRead = Baking.AtRead.Plan(built, bake, shapes);
            }
        }

        try
        {
            Parallel.ForEach(files, new ParallelOptions { CancellationToken = stop.Token, MaxDegreeOfParallelism = Environment.ProcessorCount },
                file =>
                {
                    if (!PcMemoryOk()) return;
                    // A file the pack knows is read from it without asking the disk where the WAVs are
                    FileStamp stamp = default;
                    string key = WholeOrganPack.KeyFor(baseDir, file.Key);
                    bool exists = pack != null && pack.Knows(key, out stamp);
                    if (!exists)
                    {
                        var info = new FileInfo(file.Key);
                        exists = info.Exists;
                        if (exists) stamp = new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks);
                    }
                    if (!exists) missing.Add(file.Key);
                    else
                    {
                        Interlocked.Add(ref diskBytes, stamp.Size);
                        try
                        {
                            bool releaseOnly = releaseFiles.Contains(file.Key) && !attackFiles.Contains(file.Key);
                            var cacheKey = new SampleCache.Settings(compression.BitrateKbps, mono, fullResolution, releaseOnly);
                            // A cached sample skips both the WAV read and the Opus encoding
                            var data = demand == null && (compressAll || OverBudget(0)) && compression.Mode != CompressionMode.Off ? cache?.TryLoad(file.Key, stamp, cacheKey) : null;
                            SampleData? shape = atRead != null ? outlineOf[file.Key] : null;
                            if (data != null) Interlocked.Increment(ref compressed);
                            // To bake: decoded into this thread's passing buffers and baked from there, so nothing of
                            // the original is ever allocated (unless the memory is short: then as ever, below)
                            else if (shape != null && atRead!.Wants(shape) && !OverBudget(0)
                                && pack!.ReadInto(key, fullResolution, mono, scratch.Value!, out var passing, out var passingLow, out int passed, out int passedChannels)
                                && atRead.Bake(shape, passing, passingLow, passed, passedChannels) is { } fresh) data = fresh;
                            else if (demand != null)
                            {
                                // Only the start stays, and only the start is decoded now: the whole sample when it is
                                // played (a sample whose start cannot be read alone is read whole, as before)
                                var packed = demand.ReadStart(key) ?? pack!.Read(key, fullResolution, mono);
                                data = packed ?? WavLoader.Load(file.Key, fullResolution, mono);
                                _ = data.Levels;
                                // Only what the package gave is read from it again: a sample it could not give now (read from
                                // its WAV instead) would go silent after its start every time it is played
                                if (packed != null && data.Demand == null && demand.StartOf(key, data) is { } start) data = start;
                            }
                            else
                            {
                                data = pack?.Read(key, fullResolution, mono) ?? WavLoader.Load(file.Key, fullResolution, mono);
                                _ = data.Levels; // scanned here, in parallel, for release alignment
                                bool wanted = compressAll || OverBudget(data.MemoryBytes);
                                if (wanted && RawFramesToKeep(data, releaseOnly) is int keep and > 0)
                                {
                                    data = Compress(data, keep);
                                    cache?.Store(file.Key, stamp, cacheKey, data);
                                    Interlocked.Increment(ref compressed);
                                }
                                // Baked by this thread, now: what was read is dropped here and never is a part of the organ
                                else if (shape != null && atRead!.Bake(shape, data) is { } baked) data = baked;
                            }
                            if (shape != null && data.BakedCents == 0f) atRead!.Whole(shape, data);
                            samples[file.Key] = data;
                            Interlocked.Add(ref bytes, data.MemoryBytes);
                        }
                        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
                        {
                            broken.Add($"{file.Key}: {ex.Message}");
                            EngineLog.Report("campione illeggibile " + file.Key, ex);
                        }
                    }
                    int n = Interlocked.Increment(ref done);
                    if (n % 64 == 0 || n == files.Count)
                        progress?.Report(new LoadProgress(n, files.Count, Interlocked.Read(ref bytes), file.Value, Interlocked.Read(ref diskBytes), Interlocked.Read(ref diskTotal), reserve, 0, liveTotal,
                            pack != null ? pack.BytesRead + (demand?.CacheBytesRead ?? 0) : Interlocked.Read(ref diskBytes)));
                });
        }
        catch (OperationCanceledException) when (pcFull && !cancel.IsCancellationRequested)
        {
            // What was read goes back to Windows at once
            samples.Clear();
            demand?.Dispose();
            SystemMemory.GiveBack();
            throw new MemoryShortException(new MemoryShortage(loadedAtShortage, budget, EstimateMemory(organPath, odf), pcFull));
        }
        catch
        {
            // Cancelled or failed: the package kept open for the samples read on demand is let go too
            demand?.Dispose();
            throw;
        }
        // The memory ran out: the tails loaded raw before it did are compressed too, so the organ plays with room to spare
        if (shortTold.IsValueCreated)
        {
            Parallel.ForEach(samples.ToArray(), new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount },
                pair =>
                {
                    bool releaseOnly = releaseFiles.Contains(pair.Key) && !attackFiles.Contains(pair.Key);
                    var data = pair.Value;
                    // (a baked sample stays whole: its tail as Opus would be of the baked frames, which nothing reads back)
                    if (data.BakedCents != 0f || RawFramesToKeep(data, releaseOnly) is not (int keep and > 0)) return;
                    var packed = Compress(data, keep);
                    if (atRead != null) atRead.Whole(outlineOf[pair.Key], packed);
                    samples[pair.Key] = packed;
                    Interlocked.Add(ref bytes, packed.MemoryBytes - data.MemoryBytes);
                    Interlocked.Increment(ref compressed);
                });
        }
        // Compressed release tails are decoded by workers the voices call from the audio thread: ready before it plays
        if (compressed > 0) Sound.TailDecoders.Prepare();
        // No package yet: it is made now, in the background while the organ plays, with every microphone at full
        // quality whatever this load chose (6 Nov 2026, user: "la cache la fa intera e carica come le impostazioni").
        // A package is never made again by itself, not even when the organ gets new samples: those load from their WAV.
        WholeOrganPack.Writer? packWriter = null;
        if (pack == null && packPath != null)
        {
            var asFull = fullResolution && !mono ? samples : null;
            packWriter = new WholeOrganPack.Writer(packPath, odf.ChurchName, organPath,
                asFull == null ? null : f => asFull.TryGetValue(f, out var d) && d.Tail == null ? d : null);
            string oldPacks = SampleCache.OrganFolder(compression.CacheFolder!, organPath);
            // The packs of before (one per quality, 31 Oct - 6 Nov 2026) are not needed any more
            packWriter.Finished.ContinueWith(t =>
            {
                if (!t.Result || !Directory.Exists(oldPacks)) return;
                foreach (string old in Directory.EnumerateFiles(oldPacks, "*.rpk"))
                    try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }, TaskScheduler.Default);
        }

        double readSeconds = clock.Elapsed.TotalSeconds;
        // (the clock is the process's: another organ read at the same moment would be counted too; a load is one at a time)
        var (diskSeconds, decodeSeconds) = (WholeOrganPack.ReadClock.Disk - readClock.Disk, WholeOrganPack.ReadClock.Decode - readClock.Decode);
        // From a cache: what was really taken from it (one microphone of three, only the starts), not the size of the files it stands for
        long readBytes = pack != null ? pack.BytesRead + (demand?.CacheBytesRead ?? 0) : diskBytes;
        if (!string.IsNullOrEmpty(compression.CacheFolder)) SampleCache.DeleteStale(compression.CacheFolder, TimeSpan.FromDays(60));
        clock.Restart();
        try
        {
            return Finish();
        }
        catch
        {
            // Nobody gets the organ: the decoders and the package kept open for the samples read on demand are let go here
            demand?.Dispose();
            throw;
        }

        LoadedOrgan Finish()
        {
            // Where the time after the read goes, for the load line of the log (7 Dec 2026)
            var laps = new System.Text.StringBuilder();
            var lap = System.Diagnostics.Stopwatch.StartNew();
            void Lap(string name)
            {
                laps.Append(System.Globalization.CultureInfo.InvariantCulture, $"{(laps.Length == 0 ? "" : laps[^1] == '|' ? " " : ", ")}{name} {lap.Elapsed.TotalSeconds:0.00}");
                lap.Restart();
            }
            var sound = built ?? BuildSound(odf, baseDir, samples, (made, all) =>
                progress?.Report(new LoadProgress(files.Count, files.Count, Interlocked.Read(ref bytes), "", Interlocked.Read(ref diskBytes), Interlocked.Read(ref diskTotal), reserve, made, all)));
            // The tuning the organ is loaded for goes into its samples (Sound.Baking). Not while the package is being
            // made from these very samples (the first load of an organ: it must keep them as recorded)
            // (baked while it was read, above, whenever the organ's package gave the shape of every sample: the pipes get
            // their samples now. Baked after the read the organ is in memory twice for good: only without a package)
            Baking.Result? baked = atRead != null ? atRead.Finish(sound)
                // (never an organ read on demand: its decoders would bake while it plays, and on a big organ they
                // cannot in time. 1 Jan 2027, Cracow at home: 16 559 releases cut short. User: «su richiesta la scartiamo»)
                : bake != null && packWriter == null && demand == null ? Baking.Apply(sound, bake, cancel) : null;
            if (atRead != null && baked!.BytesBefore > 256L << 20) GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
            if (baked != null && atRead == null)
            {
                foreach (var (file, sample) in samples)
                    if (baked.Replaced.Contains(sample)) samples.TryRemove(file, out _);
                Interlocked.Add(ref bytes, baked.BytesAfter - baked.BytesBefore);
                Lap("cottura");
            }
            if (demand != null)
            {
                // Decoded ahead of play from the middle of the keyboard outwards, attacks before releases. The pedals
                // from the lowest up, half a key at a time: the feet play the low notes most, which by their MIDI key
                // alone would count as far from the middle (13 Dec 2026)
                var priority = new Dictionary<SampleData, double>(ReferenceEqualityComparer.Instance);
                var pedal = new Dictionary<int, double>();
                foreach (var (pipe, key) in new OrganRanks(odf).PedalPipes(odf))
                    pedal[pipe] = Math.Min(pedal.GetValueOrDefault(pipe, double.MaxValue), key * 0.5);
                for (int i = 0; i < sound.Pipes.Length; i++)
                {
                    var p = sound.Pipes[i];
                    if (p == null) continue;
                    double distance = Math.Min(Math.Abs(p.MidiKey - 64), pedal.GetValueOrDefault(i, double.MaxValue));
                    foreach (var a in p.Attacks) priority[a.Sample] = Math.Min(priority.GetValueOrDefault(a.Sample, double.MaxValue), distance);
                    foreach (var r in p.Releases) priority[r.Sample] = Math.Min(priority.GetValueOrDefault(r.Sample, double.MaxValue), distance + 0.5);
                }
                demand.Start(s => priority.GetValueOrDefault(s, 1000));
            }
            // The organ starts to play with nothing young in the heap: what the load left there (tens of thousands of
            // objects, the read buffers) would be moved by the first gen-1 collection, with the audio stopped
            Lap("suono");
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
            Lap("raccolta");
            laps.Append(" |");
            var organRanks = new OrganRanks(odf);
            var warnings = odf.LoadWarnings.Concat(organRanks.UnresolvedReferences(odf)).ToList();
            var organ = new LoadedOrgan
            {
                OrganPath = organPath,
                Odf = odf,
                Sound = sound,
                MissingFiles = missing.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList(),
                BrokenFiles = broken.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList(),
                SampleBytes = bytes,
                // (without the samples replaced: kept here, the originals of an organ read on demand would stay in
                // memory with their starts for as long as the organ is loaded; 1 Jan 2027, Cracow: 1.2 GB)
                Baked = baked == null ? null : baked with { Replaced = new HashSet<SampleData>(ReferenceEqualityComparer.Instance) },
                CompressedFiles = compressed,
                Warnings = warnings,
                Timings = new LoadTimings(readSeconds, readBytes, 0, "", diskSeconds, decodeSeconds, Environment.ProcessorCount),
                PackWriter = packWriter,
                Demand = demand,
                DemandUnavailable = compression.OnDemand && demand == null,
            };

            // The analysis walks every sample once more: in the background it runs on fewer cores, below the audio
            // thread, so the organ is played while it finishes (what it has not measured yet simply stays unrepaired)
            void Analyse()
            {
                lap.Restart();
                int cores = backgroundAnalysis ? Math.Max(1, Environment.ProcessorCount / 2) : Environment.ProcessorCount;
                // The microphones left out are measured on a few pipes: from the package when there is one (an unpacked organ has no WAVs)
                using var readBack = readBackFrom != null ? WholeOrganPack.TryOpen(readBackFrom) : null;
                // The measures of baked samples are of other frames: kept apart, by the tuning they were baked for
                string? analysed = AnalysisCache.PathFor(compression.CacheFolder, organPath, baked is { Samples: > 0 } ? bake!.Name : null);
                string? measured = PerspectiveCache.PathFor(compression.CacheFolder, organPath);
                string? set = AnalysisCache.SetPathFor(compression.CacheFolder, organPath);
                string? single = farMicrophone ? PerspectiveCache.SinglePathFor(compression.CacheFolder, organPath) : null;
                // The measures travel inside the package of an organ opened from one (11 Nov 2026): on another PC, or after
                // its folder was emptied, they are taken from there instead of walking every sample again
                if (packageFile != null) readBack?.TakeMeasures(analysed, measured, single, set);
                var restored = AnalysisCache.Restore(analysed, organPath, sound);
                // The releases and loops an import measured sample by sample: taken from the package, so no sample is decoded for them
                if (readBack != null)
                {
                    var keys = new Dictionary<SampleData, string>(ReferenceEqualityComparer.Instance);
                    foreach (var (file, sample) in samples) keys[sample] = WholeOrganPack.KeyFor(baseDir, file);
                    AnalysisCache.RestoreFromSamples(restored, sound, s => keys.TryGetValue(s, out string? key) ? readBack.SampleMeasure(key) : null);
                }
                Lap("misure lette");
                ReleaseExtension.MeasureAll(sound, cancel, cores, restored.Has);
                Lap("rilasci");
                LoopSmoothing.MeasureAll(sound, cancel, cores);
                Lap("loop");
                // Stopped half way (the organ was unloaded): nothing incomplete is saved, and the samples are let go at once
                cancel.ThrowIfCancellationRequested();
                AnalysisCache.Save(analysed, organPath, sound, restored);
                organ.AnalysesFromCache = restored.Count;
                Lap("misure scritte");
                organ.Analysis = AnalysisCache.SetAnalysis(set, organPath, sound, cores);
                Lap("insieme");
                cancel.ThrowIfCancellationRequested();
                organ.Perspectives = PerspectiveCache.Read(measured, organPath);
                organ.PerspectivesFromCache = organ.Perspectives != null;
                if (organ.Perspectives == null)
                {
                    organ.Perspectives = PerspectiveAnalyzer.Analyze(sound, organRanks, leftOut?.Groups ?? PerspectiveFinder.Find(odf, organRanks), odf, cancel,
                        leftOut == null ? null : (rank, pipe) => ReadLeftOut(baseDir, organRanks.Ranks[rank].Rank.Pipes[pipe], leftOut, readBack), cores);
                    if (organ.Perspectives != null) PerspectiveCache.Write(measured, organPath, organ.Perspectives);
                }
                Lap("microfoni");
                // Every microphone loaded real leaves nothing out, yet the ones the set lacks are still to invent from them
                var simulated = leftOut ?? (farMicrophone && organ.Perspectives != null
                    ? new LeftOutMicrophones(PerspectiveFinder.Find(odf, organRanks), new Dictionary<GoPipe, string>(), new Dictionary<string, MicMode>()) : null);
                organ.MicrophoneSimulation = MicrophoneSimulator.Build(organ.Perspectives, simulated, organRanks, invent: farMicrophone);
                organ.MicrophoneSimulation?.TrimFeed(sound, organRanks);
                if (farMicrophone && organ.MicrophoneSimulation == null && leftOut == null)
                {
                    // What the only microphone hears depends on mono/stereo and on whether only the starts are in memory
                    string shape = (mono ? "mono" : "stereo") + (demand != null ? "|inizi" : "|interi");
                    var source = PerspectiveCache.ReadSingle(single, organPath, shape);
                    if (source == null && PerspectiveAnalyzer.MeasureSingle(sound, organRanks, cancel) is { } taken)
                    {
                        source = taken;
                        PerspectiveCache.WriteSingle(single, organPath, shape, taken);
                    }
                    organ.MicrophoneSimulation = MicrophoneSimulator.BuildInvented(source, organRanks);
                }
                Lap("simulazione");
                if (packageFile != null) WholeOrganPack.KeepMeasures(packageFile, analysed, measured, single, set);
                Lap("misure nella cache");
                // Measured afresh: the simulated microphones are checked against the real ones on a few pipes, for the log
                if (organ.MicrophoneSimulation is { } simulation && leftOut != null && (!organ.PerspectivesFromCache || PerspectiveAnalyzer.CheckCached))
                {
                    PipeSound? Recorded(int rank, int pipe)
                    {
                        int index = organRanks.Ranks[rank].FirstGlobalPipe + pipe;
                        var loaded = (uint)index < (uint)sound.Pipes.Length ? sound.Pipes[index] : null;
                        return loaded is { Attacks.Length: > 0 } ? loaded : ReadLeftOut(baseDir, organRanks.Ranks[rank].Rank.Pipes[pipe], leftOut, readBack);
                    }
                    // The simulation that is played first; then the same microphones with other room noises, only to tell
                    // the simulator from the luck of one noise (RipienoCheck microfoni)
                    var runs = new List<IReadOnlyList<SimulationCheck>> { PerspectiveAnalyzer.Check(simulation, leftOut.Groups, organRanks, Recorded, cancel) };
                    for (int extra = 1; extra < PerspectiveAnalyzer.CheckSeeds && runs[0].Count > 0; extra++)
                        if (MicrophoneSimulator.Build(organ.Perspectives, leftOut, organRanks, firstSeed: 1 + 1000 * extra, invent: farMicrophone) is { } other)
                            runs.Add(PerspectiveAnalyzer.Check(other, leftOut.Groups, organRanks, Recorded, cancel));
                    var checks = SimulationCheck.MeanOf(runs);
                    simulation.Check = checks.Count == 0 ? null : string.Join(Environment.NewLine, checks);
                    simulation.Checks = checks;
                    if (PerspectiveAnalyzer.MixChecked) simulation.Mix = PerspectiveAnalyzer.CheckMix(simulation, leftOut.Groups, organRanks, Recorded, cancel);
                }
                Lap("verifica");
                organ.Timings = new LoadTimings(readSeconds, readBytes, clock.Elapsed.TotalSeconds, laps.ToString(), diskSeconds, decodeSeconds, Environment.ProcessorCount);
            }
            if (backgroundAnalysis) organ.AnalysisTask = Task.Run(Analyse, cancel);
            else Analyse();
            return organ;
        }
    }

    /// <summary>
    /// How many frames of a sample stay raw when its tail goes to Opus; 0 = leave it alone. A release file keeps its
    /// first moments from where it starts; an attack file only qualifies with loops and a cue point (the release recorded after it), and
    /// keeps everything up to the cue point plus those moments.
    /// </summary>
    internal static int RawFramesToKeep(SampleData data, bool releaseOnly) => data.Tail != null ? 0
        : RawFramesToKeep(data.Frames, data.SampleRate, data.Channels, data.CuePoint, data.Loops.Count > 0 ? data.Loops.Max(l => l.End + 1) : 0, releaseOnly);

    /// <summary>The same from the numbers alone, as the cache index knows them (<paramref name="loopsEnd"/> = frame after the last loop, 0 = no loop).</summary>
    internal static int RawFramesToKeep(int frames, int rate, int channels, int cue, int loopsEnd, bool releaseOnly)
    {
        if (channels is not (1 or 2)) return 0;
        int head = (int)(SampleCompression.HeadSeconds * rate);
        int keep;
        // A release file starts at its cue point (BuildPipe): a whole recording used as a release keeps up to there too
        if (releaseOnly) keep = Math.Max(0, cue) + head;
        else if (loopsEnd > 0 && cue >= 0) keep = Math.Max(cue, loopsEnd) + head;
        else return 0;
        keep = Math.Max(keep, Samples.OpusTail.Overlap);
        int minTail = (int)(SampleCompression.MinTailSeconds * rate);
        return frames - keep >= minTail ? keep : 0;
    }

    /// <summary>Bytes the samples will take in RAM at 16 bit: a quick guess from the file sizes.</summary>
    public static long EstimateMemory(string organPath, GoOrgan odf)
    {
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        // an imported organ has its samples in the package, not on disk
        using var pack = WholeOrganPack.PackageNextTo(organPath) is { } packagePath ? WholeOrganPack.TryOpen(packagePath) : null;
        foreach (var r in new OrganRanks(odf).Ranks)
            foreach (var pipe in r.Rank.Pipes)
                foreach (var path in SamplePaths(pipe))
                {
                    string full = Resolve(baseDir, path);
                    if (!seen.Add(full)) continue;
                    var info = new FileInfo(full);
                    if (info.Exists) total += info.Length;
                    else if (pack != null && pack.Knows(WholeOrganPack.KeyFor(baseDir, full), out var stamp)) total += stamp.Size;
                }
        return total;
    }

    /// <summary>A pipe of a microphone left out, read from its files for the measure only: the attack and its first release.</summary>
    private static PipeSound? ReadLeftOut(string baseDir, GoPipe pipe, LeftOutMicrophones leftOut, WholeOrganPack? pack)
    {
        if (!leftOut.OriginalPaths.TryGetValue(pipe, out var path)) return null;
        SampleData Read(string odfPath)
        {
            string full = Resolve(baseDir, odfPath);
            return pack?.Read(WholeOrganPack.KeyFor(baseDir, full), false, false) ?? WavLoader.Load(full, false, false);
        }
        try
        {
            var attack = Read(path);
            var releases = new List<ReleaseSection>();
            if (pipe.Releases.FirstOrDefault(r => !string.IsNullOrEmpty(r.SamplePath)) is { } r)
            {
                var release = Read(r.SamplePath);
                releases.Add(new ReleaseSection { Sample = release, Start = Math.Max(0, release.CuePoint) });
            }
            else if (attack.CuePoint >= 0) releases.Add(new ReleaseSection { Sample = attack, Start = attack.CuePoint });
            return new PipeSound { Attacks = [new AttackSection { Sample = attack }], Releases = releases.ToArray() };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or UnauthorizedAccessException)
        {
            EngineLog.Report("campione di prova non letto", ex);
            return null;
        }
    }

    /// <summary>Every sample file of the organ, every microphone (read afresh: a load may have left microphones out).</summary>
    public static IReadOnlyList<string> AllSampleFiles(string organPath)
    {
        var odf = ReadOdf(organPath);
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        foreach (var r in new OrganRanks(odf).Ranks)
            foreach (var pipe in r.Rank.Pipes)
                foreach (var path in SamplePaths(pipe))
                {
                    string full = Resolve(baseDir, path);
                    if (seen.Add(full)) files.Add(full);
                }
        return files;
    }

    internal static IEnumerable<string> SamplePaths(GoPipe pipe)
    {
        if (pipe.IsDummy || pipe.IsReference) yield break;
        // A pipe played live has no file: its numbers are read apart (LiveStops)
        if (LiveStops.IsLive(pipe.SamplePath)) yield break;
        yield return pipe.SamplePath;
        foreach (var a in pipe.Attacks) if (!string.IsNullOrEmpty(a.SamplePath)) yield return a.SamplePath;
        foreach (var r in pipe.Releases) if (!string.IsNullOrEmpty(r.SamplePath)) yield return r.SamplePath;
    }

    internal static string Resolve(string baseDir, string odfPath)
    {
        string normalized = Ripieno.Core.Io.OrganPath.Local(odfPath);
        // Linux: the spelling of a Windows-made .organ may not match the case on disk
        return Ripieno.Core.Io.RealPathResolver.FindIgnoringCase(
            Path.GetFullPath(Path.IsPathRooted(normalized) ? normalized : Path.Combine(baseDir, normalized)));
    }

    internal static OrganSound BuildSound(GoOrgan odf, string baseDir, IReadOnlyDictionary<string, SampleData> samples, Action<int, int>? livePrepared = null)
    {
        int windchests = Math.Max(1, odf.WindchestGroups.Count);
        var pipes = new List<PipeSound?>();

        var organRanks = new OrganRanks(odf);
        var noiseOfRank = NoiseKinds(odf, organRanks);
        var live = new LiveStops.Reader();
        int tablesMade = live.Prepare(organRanks.Ranks.SelectMany(r => r.Rank.Pipes).Where(p => !p.IsDummy && !p.IsReference && LiveStops.IsLive(p.SamplePath))
            .Select(p => Resolve(baseDir, p.SamplePath)), odf.LoadWarnings, livePrepared);
        // Each table is made from megabytes of numbers unpacked and dropped at once: .NET would keep that memory for
        // itself (15 Dec 2026, Pibrac Fourier: 150 MB of 570 the process took were this, held and empty)
        if (tablesMade > 0) SystemMemory.GiveBack(aggressive: true);
        int rankIndex = 0;
        var windOfPipes = new List<WindNetwork.Pipe>();
        foreach (var r in organRanks.Ranks)
        {
            var rank = r.Rank;
            var noise = noiseOfRank[rankIndex++];
            int firstOfRank = pipes.Count;
            int w = Math.Clamp(rank.WindchestGroupIndex - 1, 0, windchests - 1);
            var wg = odf.WindchestGroups.Count > 0 ? odf.WindchestGroups[w] : new GoWindchestGroup();
            for (int p = 0; p < rank.Pipes.Count; p++)
            {
                pipes.Add(BuildPipe(odf, wg, w, rank, r.FirstMidiNote, rank.Pipes[p], p, baseDir, samples, live));
                var gp = rank.Pipes[p];
                // A noise draws no wind
                windOfPipes.Add(noise != GoNoiseKind.None ? default : new WindNetwork.Pipe(gp.WindCompartment, gp.WindFlow, gp.WindAtInches, gp.WindPitchShare, gp.WindLevelShare));
            }
            for (int p = firstOfRank; p < pipes.Count; p++)
                if (pipes[p] is { } ps)
                {
                    ps.NoiseKind = noise;
                    ps.IndependentRelease = rank.IsPercussive && rank.HasIndependentRelease;
                }
        }

        var microphones = LinkPerspectives(odf, organRanks, pipes);

        var tremulants = odf.Tremulants
            .Select(t => new TremulantSettings(t.TremType == TremulantType.Wave, t.Period, t.StartRate, t.StopRate, t.AmpModDepth))
            .ToArray();
        var windchestTrems = new int[windchests][];
        for (int w = 0; w < windchests; w++)
            windchestTrems[w] = w < odf.WindchestGroups.Count
                ? odf.WindchestGroups[w].TremulantRefs.Where(t => t >= 1 && t <= tremulants.Length).Select(t => t - 1).ToArray()
                : [];

        // Ripieno's own blower, on a windchest of its own (no tremulant, no swell box), silent until asked for: played for a
        // set without a recorded blower, and by the preview in the settings for any organ
        bool ownBlower = pipes.Any(p => p?.NoiseKind == GoNoiseKind.Blower);
        int syntheticBlower = pipes.Count;
        pipes.Add(SyntheticBlower.Pipe(windchests, key: null));
        windchestTrems = [.. windchestTrems, []];
        windchests++;
        // Ripieno's drawstop noises, on the blower's windchest, silent until a stop moves on a console theme that has them
        bool ownStopActions = pipes.Any(p => p?.NoiseKind == GoNoiseKind.StopAction);
        int syntheticStopActions = pipes.Count;
        pipes.AddRange(SyntheticStopAction.Pipes(windchests - 1));

        return new OrganSound
        {
            Microphones = microphones,
            Pipes = pipes.ToArray(),
            WindchestCount = windchests,
            Tremulants = tremulants,
            WindchestTremulants = windchestTrems,
            SyntheticBlower = syntheticBlower,
            OwnBlower = ownBlower,
            SyntheticStopActions = syntheticStopActions,
            OwnStopActions = ownStopActions,
            Wind = OwnWind(odf.Wind, windOfPipes),
        };
    }

    /// <summary>
    /// Every microphone perspective of a pipe points at the first perspective's pipe (<see cref="PipeSound.PhysicalPipe"/>)
    /// and knows its microphone (<see cref="PipeSound.Microphone"/>); returns the microphones in order.
    /// </summary>
    internal static List<string> LinkPerspectives(GoOrgan odf, OrganRanks organRanks, List<PipeSound?> pipes)
    {
        var microphones = new List<string>();
        foreach (var group in Model.PerspectiveFinder.Find(odf, organRanks))
        {
            foreach (var member in group.Members)
            {
                int mic = microphones.IndexOf(member.Label);
                if (mic < 0) { mic = microphones.Count; microphones.Add(member.Label); }
                var ranked = organRanks.Ranks[member.RankIndex];
                for (int p = 0; p < ranked.Rank.Pipes.Count; p++)
                    if (pipes[ranked.FirstGlobalPipe + p] is { } pipe) pipe.Microphone = mic;
            }
            var first = organRanks.Ranks[group.Members[0].RankIndex];
            foreach (var member in group.Members.Skip(1))
            {
                var rank = organRanks.Ranks[member.RankIndex];
                int count = Math.Min(rank.Rank.Pipes.Count, first.Rank.Pipes.Count);
                for (int p = 0; p < count; p++)
                    if (pipes[rank.FirstGlobalPipe + p] is { } pipe) pipe.PhysicalPipe = first.FirstGlobalPipe + p;
            }
        }
        return microphones;
    }

    /// <summary>
    /// The noise kind of each rank (same order as <see cref="OrganRanks.Ranks"/>): from the
    /// ";RipienoNoise=" marker of the stops that play it, else guessed from the stop or rank name
    /// for organs converted elsewhere ("Noises: Blower", "Special: TrackerMan KeyOn noise").
    /// </summary>
    /// <summary>The wind the organ file carries (a conversion from Hauptwerk), as the engine takes it; null = the classic wind.</summary>
    private static OrganWind? OwnWind(GoWind? wind, List<WindNetwork.Pipe> pipes)
    {
        if (wind == null) return null;
        return new WindNetwork
        {
            Compartments = wind.Compartments.Select(c => new WindNetwork.Compartment(c.Id, c.VolumeM3, c.PressureInches, c.Weighted)).ToList(),
            Linkages = wind.Linkages.Select(l => new WindNetwork.Linkage(l.From, l.To, l.FlowKgPerSecond, l.AtInches, l.Open)).ToList(),
            FlatCents = wind.FlatCents,
            FlatAtFlowShare = wind.FlatAtFlowShare,
        }.Shapes(pipes);
    }

    internal static GoNoiseKind[] NoiseKinds(GoOrgan odf, OrganRanks ranks)
    {
        var kinds = new GoNoiseKind[ranks.Ranks.Count];
        foreach (var m in odf.Manuals)
            foreach (var s in m.Stops)
            {
                var kind = s.NoiseKind != GoNoiseKind.None ? s.NoiseKind : GoNoise.FromName(s.Name);
                if (kind == GoNoiseKind.None) continue;
                foreach (var link in ranks.LinksOf(s))
                    if ((uint)link.RankIndex < (uint)kinds.Length) kinds[link.RankIndex] = kind;
            }
        for (int i = 0; i < kinds.Length; i++)
            if (kinds[i] == GoNoiseKind.None) kinds[i] = GoNoise.FromName(ranks.Ranks[i].Rank.Name);
        return kinds;
    }

    /// <summary>A "BlankLoop" placeholder holds only quantisation noise: GrandOrgue never aligns to it.</summary>
    private const int SilentPeak = 4;


    /// <summary>
    /// GrandOrgue's ComputeReleaseAlignmentInfo: each release is aligned against the audible attacks
    /// recorded with the same tremulant state, scaled on the loudest of them.
    /// </summary>
    internal static void AlignReleases(IReadOnlyList<AttackSection> attacks, IEnumerable<ReleaseSection> releases)
    {
        foreach (var release in releases)
        {
            var joinable = attacks.Where(a => a.TremulantState == release.TremulantState && a.Sample.Levels.Peak > SilentPeak).ToList();
            if (joinable.Count == 0) continue;
            int amplitude = Math.Max(release.Sample.Levels.Amplitude, joinable.Max(a => a.Sample.Levels.Amplitude));
            int derivative = Math.Max(release.Sample.Levels.Derivative, joinable.Max(a => a.Sample.Levels.Derivative));
            release.Aligner = ReleaseAlignTable.Compute(release.Sample, release.Start, amplitude, derivative);
        }
    }

    /// <summary>
    /// A pipe recorded both with and without the wave tremulant switches attack while a note is
    /// held; GrandOrgue starts the other attack in phase, so give those attacks an alignment table.
    /// </summary>
    internal static void AlignAttacks(IReadOnlyList<AttackSection> attacks)
    {
        if (attacks.Select(a => a.TremulantState).Distinct().Count() < 2) return;
        var audible = attacks.Where(a => a.Sample.Levels.Peak > SilentPeak).ToList();
        if (audible.Count == 0) return;
        int amplitude = audible.Max(a => a.Sample.Levels.Amplitude);
        int derivative = audible.Max(a => a.Sample.Levels.Derivative);
        foreach (var attack in audible)
            attack.Aligner = ReleaseAlignTable.Compute(attack.Sample, 0, amplitude, derivative);
    }

    private static PipeSound? BuildPipe(GoOrgan odf, GoWindchestGroup wg, int windchest, GoRank rank, int firstMidiNote, GoPipe pipe, int index,
        string baseDir, IReadOnlyDictionary<string, SampleData> samples, LiveStops.Reader live)
    {
        if (pipe.IsDummy || pipe.IsReference) return null;
        SampleData? Find(string path) => samples.TryGetValue(Resolve(baseDir, path), out var s) ? s : null;

        var attacks = new List<AttackSection>();
        var releases = new List<ReleaseSection>();
        // releases found inside attack files go after the declared ReleaseNNN: on a tie the declared one wins. NEOCLASSIC's
        // HW Praestant 8' G2 has an extra attack «_bis» with a cue point; its in-file «release» (no time limit, like rel99999)
        // came first and looped on, so a key held over ~0.45 s never stopped sounding (29 Nov 2026)
        var inFile = new List<ReleaseSection>();
        SynthTable? table = null;
        if (LiveStops.IsLive(pipe.SamplePath))
        {
            table = live.Table(Resolve(baseDir, pipe.SamplePath), odf.LoadWarnings);
            if (table == null) return null;
        }
        else if (!Sampled()) return null;

        void AddAttack(string path, int trem, bool loadRelease, int releaseCrossfade)
        {
            var sample = Find(path);
            if (sample == null) return;
            attacks.Add(new AttackSection { Sample = sample, TremulantState = trem, ReleaseCrossfadeMs = releaseCrossfade });
            // GrandOrgue: a cue point in the attack file marks a release recorded in the same file
            if (loadRelease && sample.CuePoint >= 0)
                inFile.Add(new ReleaseSection { Sample = sample, Start = sample.CuePoint, TremulantState = trem, CrossfadeMs = releaseCrossfade });
        }

        // The attacks and releases of a sampled pipe; false when none of its attacks was loaded
        bool Sampled()
        {
            AddAttack(pipe.SamplePath, pipe.IsTremulant, pipe.LoadRelease, pipe.ReleaseCrossfadeLength);
            foreach (var a in pipe.Attacks) AddAttack(a.SamplePath, a.IsTremulant, a.LoadRelease, a.ReleaseCrossfadeLength);
            foreach (var r in pipe.Releases)
            {
                var sample = Find(r.SamplePath);
                if (sample == null) continue;
                // GrandOrgue (GOSoundProviderWave::AddReleaseSection): any release file starts at its cue point, so a
                // ReleaseNNN naming the attack file itself plays only the release recorded after the attack
                releases.Add(new ReleaseSection
                {
                    Sample = sample,
                    Start = Math.Max(0, sample.CuePoint),
                    TremulantState = r.IsTremulant,
                    MaxKeyPressTime = r.MaxKeyPressTime,
                    CrossfadeMs = r.ReleaseCrossfadeLength,
                });
            }
            if (attacks.Count == 0) return false;
            releases.AddRange(inFile);
            AlignReleases(attacks, releases);
            AlignAttacks(attacks);
            return true;
        }

        // A pipe AmplitudeLevel the reader found missing comes back as 0: GrandOrgue's default is 100
        float pipeAmplitude = pipe.AmplitudeLevel > 0 ? pipe.AmplitudeLevel : 100f;
        float amplitude = odf.AmplitudeLevel / 100f * wg.AmplitudeLevel / 100f * rank.AmplitudeLevel / 100f * pipeAmplitude / 100f;
        float gainDb = odf.Gain + wg.Gain + rank.Gain + pipe.Gain;
        int midiKey = pipe.MidiKeyNumber > 0 ? pipe.MidiKeyNumber : firstMidiNote + index;

        return new PipeSound
        {
            Attacks = attacks.ToArray(),
            Releases = releases.ToArray(),
            Gain = amplitude * MathF.Pow(10f, gainDb / 20f),
            PitchCents = odf.PitchTuning + wg.PitchTuning + rank.PitchTuning + pipe.PitchTuning,
            OwnPitchCents = pipe.PitchTuning,
            KeptPitchCents = wg.PitchTuning + rank.PitchTuning,
            AcceptsRetuning = rank.AcceptsRetuning && pipe.AcceptsRetuning,
            Windchest = windchest,
            MidiKey = midiKey,
            Percussive = rank.IsPercussive || odf.IsPercussive || wg.IsPercussive,
            Live = table,
        };
    }
}
