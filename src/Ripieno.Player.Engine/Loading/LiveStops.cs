using System.IO.Compression;
using System.Text.Json;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// Stops played live by the native engine from the numbers of a synthetic copy, with no WAV (22 Nov 2026, first trial;
/// the format kept inside an organ is decided after the user has listened).
/// <para>
/// A pipe is live when its file in the .organ ends in <see cref="Extension"/>, e.g. «Principale 8\036.vivo»: the file
/// itself does not exist. Its numbers are those of <see cref="CopyFile"/> in the folder that holds «Principale 8», as
/// «RipienoSintesi copia» writes it (beside the stop's folder); 036 is the note of the copy it plays. Nothing else
/// changes: an organ without such paths loads as it always did.
/// </para>
/// </summary>
public static class LiveStops
{
    public const string Extension = ".vivo";
    public const string CopyFile = "copia.json.gz";

    /// <summary>Only the harmonics within this many dB of the strongest one move (LiveTable.Make, the light table for playing).</summary>
    public const double FloorDb = CompactCopy.LiveFloorDb;

    public static bool IsLive(string odfPath) => odfPath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where the numbers of a live pipe are, beside the folder of the stop: the compact file made for playing
    /// (<see cref="CompactCopy.FileName"/>, read at once, a pipe at a time) when it is there, else <see cref="CopyFile"/>.
    /// </summary>
    public static string CopyOf(string pipePath)
    {
        string stop = Path.GetDirectoryName(Path.GetFullPath(pipePath)) ?? ".";
        string folder = Path.GetDirectoryName(stop) ?? stop, compact = Path.Combine(folder, CompactCopy.FileName);
        return File.Exists(compact) ? compact : Path.Combine(folder, CopyFile);
    }

    private static bool IsCompact(string copyFile) => copyFile.EndsWith(CompactCopy.FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The copies the live stops of an organ read (full paths, not looked for on disk): they travel with the organ into its
    /// cache like its pictures. Empty for every organ without live stops.
    /// </summary>
    public static IReadOnlyList<string> CopyFiles(string organPath)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in Ripieno.Core.Parsing.Go.OdfReader.ParseSections(organPath).Values)
            foreach (var (_, value) in section.Values)
            {
                string v = value.Trim();
                if (!IsLive(v)) continue;
                string full;
                try { full = CopyOf(OrganLoader.Resolve(folder, v)); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
                if (seen.Add(full)) files.Add(full);
                // The importer asks with the path of an organ that is not on disk yet (its files are still in the source): File.Exists
                // in CopyOf cannot see the compact file there and answers the JSON name, so both names are given and the source keeps
                // the one it has (23 Nov 2026: compact organs were imported with no numbers at all, silent in the app)
                if (!IsCompact(full) && !File.Exists(full))
                {
                    string stopFolder = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(OrganLoader.Resolve(folder, v)))) ?? ".";
                    string compact = Path.Combine(stopFolder, CompactCopy.FileName);
                    if (seen.Add(compact)) files.Add(compact);
                }
            }
        return files;
    }

    /// <summary>
    /// Memory the table of each live pipe of <paramref name="pipePaths"/> (full paths) takes once loaded
    /// (<see cref="CompactCopy.TableBytes"/>); a pipe whose stop has no compact file, or cannot be read, is not in the answer.
    /// </summary>
    public static Dictionary<string, long> TableBytes(IEnumerable<string> pipePaths)
    {
        var copies = new Dictionary<string, CompactCopy?>(StringComparer.OrdinalIgnoreCase);
        var pipes = new List<(string Path, CompactCopy Copy, int Note, int Again)>();
        foreach (string path in pipePaths.Where(IsLive).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string file = CopyOf(path);
            if (!copies.TryGetValue(file, out var copy))
            {
                try { copy = IsCompact(file) && File.Exists(file) ? CompactCopy.Read(file) : null; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { copy = null; }
                copies[file] = copy;
            }
            if (copy != null && CompactCopy.TryPipeName(Path.GetFileNameWithoutExtension(path), out int note, out int again)) pipes.Add((path, copy, note, again));
        }
        // Each pipe is unpacked to count the release rows its table keeps: on every core (Pibrac, 680 pipes: 1.8 s on one)
        var sizes = new long[pipes.Count];
        Parallel.For(0, pipes.Count, i =>
        {
            try { sizes[i] = pipes[i].Copy.TableBytes(pipes[i].Note, pipes[i].Again); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        });
        var bytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sizes.Length; i++)
            if (sizes[i] > 0) bytes[pipes[i].Path] = sizes[i];
        return bytes;
    }

    /// <summary>The seed name of a stop folder as «RipienoSintesi copia» named it («Principale 8» = «Principale» at 8').</summary>
    internal static string SeedName(string stopFolder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(stopFolder));
        int space = name.LastIndexOf(' ');
        return space > 0 && double.TryParse(name[(space + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)
            ? name[..space] : name;
    }

    /// <summary>
    /// «Intonazione fine» of a loaded organ (23 Nov 2026): the tables of a rank made again with a voicing, to be handed
    /// to the engine in place of those of the load (SoundEngine.SetSynthTable). The numbers of the last copy read are
    /// kept while its stop is being voiced (a copy as JSON takes seconds to read; a compact one nothing).
    /// </summary>
    public sealed class Voicer
    {
        private Reader _reader = new();
        private string _copy = "";

        /// <summary>
        /// The live pipes of <paramref name="rank"/> voiced by <paramref name="fine"/>: (index in OrganSound.Pipes, table).
        /// Empty for a rank of samples. One call at a time.
        /// </summary>
        public List<(int Pipe, SynthTable Table)> Tables(string organPath, EffectiveRank rank, FineVoicing fine, ICollection<string> problems)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
            var live = rank.Rank.Pipes.Select((pipe, index) => (pipe, index))
                .Where(p => !p.pipe.IsDummy && !p.pipe.IsReference && IsLive(p.pipe.SamplePath))
                .Select(p => (Pipe: rank.FirstGlobalPipe + p.index, Path: OrganLoader.Resolve(folder, p.pipe.SamplePath))).ToList();
            if (live.Count == 0) return [];
            string copy = CopyOf(live[0].Path);
            if (!string.Equals(copy, _copy, StringComparison.OrdinalIgnoreCase)) (_reader, _copy) = (new Reader(), copy);
            var made = new SynthTable?[live.Count];
            var told = new System.Collections.Concurrent.ConcurrentBag<string>();
            var reader = _reader;
            Parallel.For(0, live.Count, i =>
            {
                var own = new List<string>();
                made[i] = reader.Voiced(live[i].Path, fine, own);
                foreach (string problem in own) told.Add(problem);
            });
            foreach (string problem in told.Distinct()) problems.Add(problem);
            return live.Select((p, i) => (p.Pipe, Table: made[i])).Where(p => p.Table != null).Select(p => (p.Pipe, p.Table!)).ToList();
        }
    }

    /// <summary>True when the rank has pipes played live from their harmonics: those an «Intonazione fine» can move.</summary>
    public static bool IsLive(EffectiveRank rank) => rank.Rank.Pipes.Any(p => !p.IsDummy && !p.IsReference && IsLive(p.SamplePath));

    /// <summary>Reads the copies and makes the tables of one load; a table serves every pipe that names the same file.</summary>
    internal sealed class Reader
    {
        /// <summary>A copy file: its numbers are read (and decoded) only when a table is really missing from the disk cache.</summary>
        private sealed record CopyState(Lazy<Numbers?> Rank, List<string> Problems, string Key);

        /// <summary>The numbers of a stop, whichever file they come from: its rate and one pipe by its note (and which, when two pipes sound it).</summary>
        private sealed record Numbers(int Rate, Func<int, int, PipeCopy?> Pipe);

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CopyState> _copies = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SynthTable?> _tables = new(StringComparer.OrdinalIgnoreCase);

        private CopyState StateOf(string copyFile) => _copies.GetOrAdd(copyFile, f =>
        {
            var problems = new List<string>();
            // A compact file gives a table in milliseconds: nothing of it is kept on disk a second time
            return new CopyState(new Lazy<Numbers?>(() => Read(f, problems), LazyThreadSafetyMode.ExecutionAndPublication), problems, IsCompact(f) ? "" : KeyOfFile(f));
        });

        /// <summary>
        /// Makes the tables of every live pipe in <paramref name="pipePaths"/> (full paths) at once, on every core: a low
        /// pipe takes about 0.3 s, a stop of 50 pipes one after the other would add seconds to the load. A table already on
        /// disk is only read (22 Nov 2026: the copies, 8-20 MB each, were decoded one after the other at every load even then
        /// = 11 s of a load that reads almost nothing); the copy is decoded only when a table has to be made.
        /// <paramref name="done"/> is told how many tables are ready, of how many, so the page can show the progress.
        /// Returns how many tables were made now.
        /// </summary>
        public int Prepare(IEnumerable<string> pipePaths, ICollection<string> problems, Action<int, int>? done = null)
        {
            var wanted = pipePaths.Where(IsLive).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(p => !_tables.ContainsKey(p)).ToList();
            if (wanted.Count == 0) return 0;
            done?.Invoke(0, wanted.Count);
            // The hash of each copy (the key of its cached tables) on every core
            var copyFiles = wanted.Select(CopyOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Parallel.ForEach(copyFiles, f => StateOf(f));
            var made = new SynthTable?[wanted.Count];
            var told = new List<string>[wanted.Count];
            int ready = 0;
            Parallel.For(0, wanted.Count, i =>
            {
                made[i] = Make(wanted[i], told[i] = new List<string>());
                done?.Invoke(Interlocked.Increment(ref ready), wanted.Count);
            });
            for (int i = 0; i < wanted.Count; i++)
            {
                _tables[wanted[i]] = made[i];
                foreach (string problem in told[i]) problems.Add(problem);
            }
            foreach (string f in copyFiles)
                if (_copies[f] is { Rank.IsValueCreated: true } state)
                    foreach (string problem in state.Problems) problems.Add(problem);
            return wanted.Count;
        }

        /// <summary>The table of the live pipe at <paramref name="pipePath"/> (full path); null, with the reason in <paramref name="problems"/>, when it cannot be made.</summary>
        public SynthTable? Table(string pipePath, ICollection<string> problems)
        {
            string key = Path.GetFullPath(pipePath);
            if (_tables.TryGetValue(key, out var made)) return made;
            _tables[key] = made = Make(key, problems);
            if (_copies.TryGetValue(CopyOf(key), out var state) && state.Rank.IsValueCreated)
                foreach (string problem in state.Problems) if (!problems.Contains(problem)) problems.Add(problem);
            return made;
        }

        /// <summary>
        /// The table of a pipe with an «Intonazione fine» on it: made now from the copy's numbers (callable from several
        /// threads), never kept. With no voicing it is the pipe's own table again.
        /// </summary>
        public SynthTable? Voiced(string pipePath, FineVoicing fine, ICollection<string> problems) =>
            fine.IsNone ? Make(Path.GetFullPath(pipePath), problems) : Make(Path.GetFullPath(pipePath), problems, fine);

        // Callable from several threads at once
        private SynthTable? Make(string pipePath, ICollection<string> problems, FineVoicing? fine = null)
        {
            string copyFile = CopyOf(pipePath);
            string pipeName = Path.GetFileNameWithoutExtension(pipePath);
            if (!CompactCopy.TryPipeName(pipeName, out int note, out int again))
            {
                problems.Add($"Registro dal vivo: {pipePath} non dice la nota (va scritto come 036{Extension}, 036-2{Extension} la seconda canna della stessa nota).");
                return null;
            }
            var state = StateOf(copyFile);
            string name = SeedName(Path.GetDirectoryName(pipePath) ?? "");
            try
            {
                // A table kept on disk needs neither the copy nor its decoding
                if (fine == null && state.Key.Length > 0 && TryReadCached(state.Key, name, pipeName) is { } cached) return new SynthTable(cached);
                var rank = state.Rank.Value;
                if (rank == null) return null;
                var copy = rank.Pipe(note, again);
                if (copy == null)
                {
                    problems.Add($"Registro dal vivo: la canna {pipeName} non è in {copyFile}.");
                    return null;
                }
                // The same seed voiced or not: the movements stay the pipe's own, only as strong as the voicing says
                byte[] bytes = LiveTable.Make(fine?.Apply(copy) ?? copy, note, rank.Rate, SynthesizedSamples.Seed(name, note) + again, floorDb: FloorDb);
                if (fine == null && state.Key.Length > 0) StoreCached(state.Key, name, pipeName, bytes);
                return new SynthTable(bytes);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException or InvalidOperationException or IOException)
            {
                problems.Add($"Registro dal vivo: la canna {note} di {copyFile} non si può suonare ({ex.Message}).");
                return null;
            }
        }

        /// <summary>Bump when LiveTable's layout, FloorDb or the seed rule change: every table made before is then made again.</summary>
        private const string TableFormat = "t4"; // t2, t3 (23 Nov 2026): without the harmonics under CompactCopy.SilentDb (80, then 70 dB); t4 (15 Dec 2026): release rows cut short

        private static string KeyOfFile(string copyFile)
        {
            try { return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(copyFile)))[..16]; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
        }

        /// <summary>
        /// A table is made from the numbers of its copy alone (note, seed, floor), so it is made once and kept on disk (22 Nov 2026:
        /// 594 pipes took 150 s at every load): %LocalAppData%\Ripieno\TabelleVive\&lt;hash of copia.json.gz&gt;\. Written whole
        /// then moved, so a load closed halfway leaves no broken file; a table that cannot be read is made again.
        /// </summary>
        private static string CacheFile(string key, string name, string pipe) =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ripieno", "TabelleVive", key, $"{TableFormat}-{name}-{pipe}-{FloorDb:0}.bin");

        private static byte[]? TryReadCached(string key, string name, string pipe)
        {
            string file = CacheFile(key, name, pipe);
            try { return File.Exists(file) ? File.ReadAllBytes(file) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        private static void StoreCached(string key, string name, string pipe, byte[] bytes)
        {
            string file = CacheFile(key, name, pipe);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string temp = file + "." + Environment.CurrentManagedThreadId + ".tmp";
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // no cache this time: still plays
        }

        private static Numbers? Read(string copyFile, ICollection<string> problems)
        {
            try
            {
                if (IsCompact(copyFile))
                {
                    var compact = CompactCopy.Read(copyFile);
                    if (compact.Notes.Count > 0) return new Numbers(compact.Rate, compact.Pipe);
                }
                else
                {
                    var rank = CompactCopy.ReadJson(copyFile);
                    if (rank is { Rate: > 0, Pipes.Count: > 0 }) return new Numbers(rank.Rate, (note, again) => rank.Pipes.Where(p => p.Note == note).Skip(again).FirstOrDefault());
                }
                problems.Add($"Registro dal vivo: {copyFile} non ha canne.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                problems.Add($"Registro dal vivo: non leggo {copyFile} ({ex.Message}).");
            }
            return null;
        }
    }
}
