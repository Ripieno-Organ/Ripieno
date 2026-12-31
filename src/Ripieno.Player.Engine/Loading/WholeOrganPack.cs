using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Loading.Composition;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// The «pacchetto Ripieno» of an organ (6 Nov 2026, user's idea): every sample of every microphone at the quality of its
/// WAV, in one <c>.ripieno</c> file. It is made once, in the background after the first load whatever quality that load
/// chose, and never again unless the user asks; every later load reads it at the quality chosen then. A lower quality reads
/// less of it, so it loads faster: each sample is stored as
/// <list type="number">
/// <item>its 16-bit mono part (the mid of a stereo sample): all a 16-bit mono load reads;</item>
/// <item>the side of a stereo sample: added for 16-bit stereo;</item>
/// <item>the bits below 16 of a 24-bit sample: added for 24 bit.</item>
/// </list>
/// Parts 1 and 2 are in the fast <see cref="DeltaBlock"/> codec. The 16-bit values are the 24-bit ones rounded as
/// <see cref="WavLoader"/> rounds them, so every quality read from here is bit for bit what WavLoader gives from the WAV.
/// Keys are paths relative to the organ's folder: moving the organ keeps its package. The index comes last and the file
/// gets its name only when complete, so a file with a valid trailer is a whole one.
/// <para>Since format 4 (6 Nov 2026, step 2) the package also holds the .organ and the images of its panels: opened by
/// itself (<see cref="Unpack"/>) it is the whole organ, with no need of the original folder.</para>
/// </summary>
public sealed partial class WholeOrganPack : IDisposable
{
    /// <summary>
    /// 14 Nov 2026, user: «.ripieno» looked like an organ rewritten by Ripieno; the file is the personal cache Ripieno makes from
    /// the user's own sample set on the PC that imported it, as Hauptwerk and GrandOrgue keep theirs, so its name says so.
    /// Files with the old names are renamed at start (<see cref="OldExtension"/>, <see cref="OldSoundsExtension"/>).
    /// </summary>
    public const string Extension = ".ripienoCache";
    public const string OldExtension = ".ripieno";

    /// <summary>
    /// A package of sounds alone (8 Nov 2026): the samples of several organs of one set, read by the light packages of those
    /// organs. It is not an organ, so the library (which lists <see cref="Extension"/>) never shows it.
    /// </summary>
    public const string SoundsExtension = ".ripienoSuoniCache";
    public const string OldSoundsExtension = ".suoni";

    /// <summary>The name a package file has now when <paramref name="path"/> has one of the old extensions, else <paramref name="path"/>.</summary>
    public static string RenamedPath(string path) =>
        path.EndsWith(OldExtension, StringComparison.OrdinalIgnoreCase) ? path[..^OldExtension.Length] + Extension
        : path.EndsWith(OldSoundsExtension, StringComparison.OrdinalIgnoreCase) ? path[..^OldSoundsExtension.Length] + SoundsExtension
        : path;
    private const uint Magic = 0x4F504952; // "RIPO"
    private const int Version = 6;
    /// <summary>
    /// The oldest format still read: 4 has no «samples from» field (every package of it holds its own samples), 5 has no
    /// <see cref="SeekPoint"/> (the release recorded after an attack is reached by decoding everything before it).
    /// </summary>
    private const int OldestVersion = 4;

    /// <summary>The file beside an organ unpacked from a package that says which package holds its samples.</summary>
    public const string MarkerName = "pacchetto.txt";

    /// <summary>Files of the organ folder kept in the package besides the samples: the .organ's panel images.</summary>
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".bmp", ".png", ".jpg", ".jpeg", ".gif", ".tif", ".tiff" };
    private const int TrailerBytes = 8 + 4 + 4 + 4; // index length, index CRC, version, magic
    private const int FlushEvery = 256 * 1024 * 1024;

    /// <summary>
    /// Plain text at the start of every new cache, readable in any editor (14 Nov 2026, user: «cache personale, non
    /// distribuire»). Nothing reads it: every offset is absolute and the index sits at the end. ASCII only, so it reads the
    /// same in any code page.
    /// </summary>
    internal static readonly byte[] Notice = Encoding.ASCII.GetBytes(
        "Cache Ripieno - copia di lavoro personale, fatta su questo computer dal sample set del suo proprietario. "
        + "Non distribuire: su un altro computer va rifatta dai file originali del set.\r\n"
        + "Ripieno cache - personal working copy, made on this computer from its owner's sample set. "
        + "Do not distribute: on another computer, make it again from the original set files.\r\n\r\n");

    private enum Layout : byte
    {
        Unreadable = 0,
        /// <summary>Mid (or the only channel), side, low bits: the parts above.</summary>
        Split = 1,
        /// <summary>The samples as WavLoader gives them at full quality (part 1 interleaved, part 3 low bytes): the rare
        /// sample whose rounding or side does not fit 16 bits, or with more than two channels.</summary>
        Plain = 2,
    }

    private sealed record Entry(long Size, long Ticks, Layout Layout, int Channels, int Rate, int Cue, int Unity, double Fraction,
        SampleLoop[] Loops, (int, int, int)[] Levels, int Frames, bool HasLow, int Part1, int Part2, int Part3, long Offset, SeekPoint Seek = default);

    /// <summary>
    /// Where the decoding of a split sample can start without what comes before (format 6, 11 Nov 2026): the block of 64
    /// frames that holds its cue point, so «solo l'inizio» reads the moments of the release without decoding the whole attack.
    /// </summary>
    /// <param name="Frame">First frame of that block; 0 = the sample has no such point.</param>
    /// <param name="Pos1">Byte position of the block in part 1 (<paramref name="Pos2"/>: in part 2, the side).</param>
    /// <param name="A1">The value of part 1 at the frame before the block (<paramref name="A2"/>: two frames before); B: the same for part 2.</param>
    private readonly record struct SeekPoint(int Frame, int Pos1, int Pos2, int A1, int A2, int B1, int B2);

    /// <summary>A sample that could not be decoded when the package was made: kept, so it is not asked again.</summary>
    private static Entry UnreadableEntry(FileStamp stamp) =>
        new(stamp.Size, stamp.Ticks, Layout.Unreadable, 0, 0, -1, 0, 0, [], new (int, int, int)[4], 0, false, 0, 0, 0, 0);

    /// <summary>A sample just coded, stored at <paramref name="offset"/>.</summary>
    private static Entry EntryOf(FileStamp stamp, Prepared p, long offset)
    {
        var s = p.Sample!;
        return new Entry(stamp.Size, stamp.Ticks, p.Layout, s.Channels, s.SampleRate, s.CuePoint, s.MidiUnityNote, s.MidiPitchFraction,
            s.Loops.ToArray(), p.Levels, s.Frames, s.Low != null, p.Part1, p.Part2, p.Part3, offset, p.Seek);
    }

    /// <summary>One sample of the index, as <see cref="ReadIndex(SafeFileHandle, out long)"/> reads it back.</summary>
    private static void WriteEntry(BinaryWriter w, string key, Entry e)
    {
        w.Write(key);
        w.Write(e.Size); w.Write(e.Ticks);
        w.Write((byte)e.Layout);
        w.Write(e.Channels); w.Write(e.Rate); w.Write(e.Cue); w.Write(e.Unity); w.Write(e.Fraction);
        w.Write(e.Loops.Length);
        foreach (var l in e.Loops) { w.Write(l.Start); w.Write(l.End); }
        for (int m = 0; m < 4; m++) { var (amp, der, peak) = e.Levels[m]; w.Write(amp); w.Write(der); w.Write(peak); }
        w.Write(e.Frames); w.Write(e.HasLow);
        w.Write(e.Part1); w.Write(e.Part2); w.Write(e.Part3);
        w.Write(e.Offset);
        w.Write(e.Seek.Frame); w.Write(e.Seek.Pos1); w.Write(e.Seek.Pos2);
        w.Write(e.Seek.A1); w.Write(e.Seek.A2); w.Write(e.Seek.B1); w.Write(e.Seek.B2);
    }

    private sealed record Attachment(long Size, long Ticks, long Offset, int Stored, bool Deflated);

    private readonly SafeFileHandle _handle;
    private long _bytesRead;
    private readonly IReadOnlyList<WholeOrganPack> _sources;   // the packages whose samples this one reads besides its own (a «light» package)
    private readonly Dictionary<string, Entry> _entries;       // its own samples
    private readonly Dictionary<string, Attachment> _attachments;

    /// <summary>The .organ inside the package (its key), null when it holds none.</summary>
    public string? OrganFile { get; }

    /// <summary>The other files of the organ inside the package (the .organ and its images), by key.</summary>
    public IReadOnlyCollection<string> Attachments => _attachments.Keys.Where(k => !k.StartsWith(MemoryPrefix, StringComparison.Ordinal)).ToList();

    /// <summary>The organ the package was made from (the ChurchName of its .organ).</summary>
    public string OrganName { get; }

    /// <summary>Where the package is.</summary>
    public string FilePath { get; }

    /// <summary>The first package this one reads samples from (a light package: other organs of the same set), else null.</summary>
    public string? SamplesPackage => _sources.Count > 0 ? _sources[0].FilePath : null;

    /// <summary>Every package this one reads samples from, in the order they are searched (after its own samples).</summary>
    public IReadOnlyList<string> SamplesPackages => _sources.Select(s => s.FilePath).ToList();

    /// <summary>Samples the package can give, its own and those of its sources, unreadable ones included.</summary>
    public int Count => _sources.Count == 0 ? _entries.Count : _entries.Keys.Concat(_sources.SelectMany(s => s._entries.Keys)).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private WholeOrganPack(SafeFileHandle handle, string path, Index index, IReadOnlyList<WholeOrganPack>? sources = null)
    {
        _handle = handle;
        _sources = sources ?? [];
        FilePath = path;
        OrganName = index.Name;
        OrganFile = index.OrganFile;
        _attachments = index.Attachments;
        _entries = index.Entries;
    }

    /// <summary>The paths of a «samples from» field: several packages are joined with '|' (a file name cannot hold one).</summary>
    private static List<string> SourcePaths(string samplesFrom, string package) =>
        samplesFrom.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => SourceOnDisk(p, package)).ToList();

    /// <summary>Where it was made, else beside the package; each also under its new name (a package made before the rename).</summary>
    private static string SourceOnDisk(string p, string package)
    {
        string beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(package)) ?? ".", NameOf(p));
        foreach (string c in new[] { p, RenamedPath(p), beside, RenamedPath(beside) })
            if (File.Exists(c)) return c;
        return beside;
    }

    /// <summary>The file name of a path written by any system: on a phone the «\» of a package made on Windows is not a separator.</summary>
    private static string NameOf(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    private sealed record Index(string Name, string? OrganFile, Dictionary<string, Attachment> Attachments, Dictionary<string, Entry> Entries, string SamplesFrom = "");

    /// <summary>The key of a sample file: its path relative to the organ's folder.</summary>
    public static string KeyFor(string organFolder, string file) => Path.GetRelativePath(organFolder, file);

    /// <summary>
    /// The package of the organ in <paramref name="packageFolder"/>, or null with <paramref name="path"/> where it is to be
    /// made. It is named after the .organ file; another organ with the same file name gets the name with a short code.
    /// </summary>
    public static WholeOrganPack? Find(string packageFolder, string organPath, string organName, out string path)
    {
        string stem = Path.GetFileNameWithoutExtension(organPath);
        path = Path.Combine(packageFolder, stem + Extension);
        var pack = TryOpen(path);
        if (pack == null && !File.Exists(path)) return null;
        if (pack != null && pack.OrganName == organName) return pack;
        // The name is taken by another organ (or by a damaged file, made again in its place)
        if (pack != null)
        {
            pack.Dispose();
            path = Path.Combine(packageFolder, $"{stem} ({ShortCode(organName)}){Extension}");
            pack = TryOpen(path);
            if (pack != null && pack.OrganName != organName) { pack.Dispose(); pack = null; }
        }
        return pack;
    }

    /// <summary>
    /// <see cref="Find(string, string, string, out string)"/> over several folders (12 Nov 2026: packages can live in any of the
    /// user's organ folders): the first package found wins; with none, <paramref name="path"/> is where it is to be made in the
    /// first folder.
    /// </summary>
    public static WholeOrganPack? FindIn(IEnumerable<string> packageFolders, string organPath, string organName, out string path)
    {
        string? first = null;
        foreach (string folder in packageFolders.Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pack = Find(folder, organPath, organName, out string here);
            first ??= here;
            if (pack != null) { path = here; return pack; }
        }
        path = first ?? throw new ArgumentException("nessuna cartella dei pacchetti", nameof(packageFolders));
        return null;
    }

    private static string ShortCode(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 4);

    /// <summary>
    /// The package at <paramref name="path"/>, or null. The sample files are not looked at: the package is trusted for every
    /// file it knows (5 Nov 2026, user's choice: on the server checking each WAV took ~25 s of an empty loading page). A
    /// changed WAV is only noticed when the user makes the package again.
    /// </summary>
    public static WholeOrganPack? TryOpen(string path) => TryOpen(path, withSources: true);

    /// <summary>The package opened as a source of another: only its own samples count (8 Nov 2026).</summary>
    internal static WholeOrganPack? OpenOwnSamples(string path) => TryOpen(path, withSources: false);

    /// <param name="withSources">False for the package opened as the source of another: only its own samples count.</param>
    private static WholeOrganPack? TryOpen(string path, bool withSources)
    {
        SafeFileHandle? handle = null;
        try
        {
            if (!File.Exists(path)) return null;
            if (OrganComposition.Is(path)) return OpenComposition(path);
            // Asynchronous (7 Dec 2026): Windows runs the reads of a synchronous handle one at a time, whatever the threads;
            // the samples read in parallel at load and on demand then waited in line (cold Skinner on demand: 8.4 s at 57 MB/s)
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.Asynchronous);
            if (ReadIndex(handle) is { } index)
            {
                if (index.SamplesFrom.Length == 0 || !withSources) return new WholeOrganPack(handle, path, index);
                // A light package (another organ of the same set, 8 Nov 2026): its organ and pictures (and the samples the others
                // lacked) are here, the rest of its samples in the packages it names, found where they were or else beside this one
                var sources = new List<WholeOrganPack>();
                foreach (string source in SourcePaths(index.SamplesFrom, path))
                {
                    var opened = string.Equals(Path.GetFullPath(source), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) ? null : TryOpen(source, withSources: false);
                    if (opened == null)
                    {
                        foreach (var s in sources) s.Dispose();
                        EngineLog.Report("pacchetto leggero senza uno dei pacchetti dei suoni " + path, new FileNotFoundException(source));
                        handle.Dispose();
                        return null;
                    }
                    sources.Add(opened);
                }
                return new WholeOrganPack(handle, path, index, sources);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException or ArgumentException)
        {
            EngineLog.Report("pacchetto organo non letto " + path, ex);
        }
        handle?.Dispose();
        return null;
    }

    /// <summary>
    /// Starts making the package of an organ without loading it («Crea tutti i pacchetti», 6 Nov 2026: done in the evening
    /// for a whole folder); null when the organ has its package already.
    /// </summary>
    public static Writer? StartFor(string organPath, string cacheRoot, int cores = 0) => StartFor(organPath, [cacheRoot], cores);

    /// <summary>
    /// <see cref="StartFor(string, string, int)"/> with the package looked for in every folder of <paramref name="packageFolders"/>
    /// and made, when none has it, in the first one.
    /// </summary>
    public static Writer? StartFor(string organPath, IReadOnlyList<string> packageFolders, int cores = 0)
    {
        string name = new Ripieno.Core.Parsing.Go.OdfReader().Read(organPath).ChurchName;
        using var existing = FindIn(packageFolders, organPath, name, out string path);
        return existing != null ? null : new Writer(path, name, organPath, null, cores);
    }

    /// <summary>A file of the organ kept in the package (the .organ, an image), as it was on disk.</summary>
    public byte[] ReadAttachment(string key) => ReadAttachment(_handle, _attachments[key]);

    private static byte[] ReadAttachment(SafeFileHandle handle, Attachment a)
    {
        var stored = new byte[a.Stored];
        ReadAll(handle, stored, a.Offset);
        if (!a.Deflated) return stored;
        var data = new byte[a.Size];
        using var inflate = new System.IO.Compression.DeflateStream(new MemoryStream(stored), System.IO.Compression.CompressionMode.Decompress);
        inflate.ReadExactly(data);
        return data;
    }

    /// <summary>
    /// The organ of a package, ready to load: its .organ and images written to a folder of <paramref name="cacheRoot"/> named
    /// after the organ (the same wherever the package is kept, so the organ's settings follow it), with the
    /// <see cref="MarkerName"/> file that sends the loader to the package for the samples. Written again only when the
    /// package moved or changed. Returns the path of the .organ.
    /// One at a time (22 Dec 2026): this is the one owner of the wait, callers need none. Until then only the pictures of the
    /// cards waited for each other, and an organ touched while its picture was made said «Impossibile leggere il file». One
    /// gate for every organ, not one each: organs of the same set share the pictures kept beside their folders.
    /// </summary>
    public static string Unpack(string packagePath, string cacheRoot)
    {
        lock (UnpackGate) return UnpackLocked(packagePath, cacheRoot);
    }

    private static readonly object UnpackGate = new();

    private static string UnpackLocked(string packagePath, string cacheRoot)
    {
        packagePath = Path.GetFullPath(packagePath);
        using var pack = TryOpen(packagePath)
            ?? throw new InvalidDataException(L.T("La cache non si legge: è danneggiata o di una versione di Ripieno diversa.") + " " + packagePath);
        if (pack.OrganFile == null)
            throw new InvalidDataException(L.T("Questa cache contiene solo i suoni, non il file .organ: rifalla caricando l'organo originale.") + " " + packagePath);
        string folder = UnpackFolder(pack, cacheRoot);
        string organ = Inside(folder, pack.OrganFile);
        string marker = Path.Combine(folder, MarkerName);
        string stamp = packagePath + "|" + File.GetLastWriteTimeUtc(packagePath).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (File.Exists(organ) && File.Exists(marker) && File.ReadAllText(marker) == stamp) return organ;
        // Pictures kept beside the organ's folder come back beside it (Aperti\OrganInstallationPackages); one that was farther away
        // (another disk, several levels up) comes back inside the organ's folder and the unpacked .organ is told so
        string aperti = Path.GetFullPath(Path.GetDirectoryName(folder)!) + Path.DirectorySeparatorChar;
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in pack.Attachments)
        {
            string target = Path.GetFullPath(Path.Combine(folder, OfThisSystem(key)));
            if (!target.StartsWith(aperti, StringComparison.OrdinalIgnoreCase))
            {
                var parts = key.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".." && p != "." && !p.Contains(':'));
                string inside = Path.Combine("_esterni", string.Join(Path.DirectorySeparatorChar, parts));
                moved[Path.GetRelativePath(folder, target)] = inside;
                target = Inside(folder, inside);
            }
            // Each file keeps the date it had when the package was made, and one already there as the package has it is left
            // alone (11 Nov 2026): the package gets a new date whenever the organ's choices or picture are saved in it, and
            // an organ unpacked again with the date of that moment lost its measures, which are stamped with the size and
            // date of the .organ (they were then taken again at the next load, walking every sample)
            var a = pack._attachments[key];
            var there = new FileInfo(target);
            if (there.Exists && there.Length == a.Size && there.LastWriteTimeUtc == DateOf(a)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, pack.ReadAttachment(key));
            SetDate(target, a);
        }
        if (moved.Count > 0)
        {
            PointToMovedPictures(organ, folder, moved);
            // Rewritten, but from the same package always the same way: it keeps the date of the original too
            SetDate(organ, pack._attachments[pack.OrganFile]);
        }
        File.WriteAllText(marker, stamp);
        return organ;
    }

    private static readonly DateTime OldestDate = new(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The date an unpacked file gets: the one kept in the package; one made without a date (an organ written by the
    /// import) or with one a disk cannot store gets a fixed date, the same at every unpacking.
    /// </summary>
    private static DateTime DateOf(Attachment a) =>
        a.Ticks >= OldestDate.Ticks && a.Ticks <= DateTime.MaxValue.Ticks - TimeSpan.TicksPerDay ? new DateTime(a.Ticks, DateTimeKind.Utc) : OldestDate;

    private static void SetDate(string file, Attachment a)
    {
        // Not set (a disk that refuses it): the file keeps the date of now and only the measures are taken again
        try { File.SetLastWriteTimeUtc(file, DateOf(a)); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Rewrites, in an unpacked .organ, the pictures that came back inside the organ's folder instead of where they were.</summary>
    private static void PointToMovedPictures(string organ, string folder, Dictionary<string, string> moved)
    {
        var lines = File.ReadAllLines(organ, System.Text.Encoding.Latin1);
        string baseDir = folder + Path.DirectorySeparatorChar;
        for (int i = 0; i < lines.Length; i++)
        {
            int eq = lines[i].IndexOf('=');
            if (eq <= 0 || !IsImage(lines[i][(eq + 1)..].Trim())) continue;
            try
            {
                string rel = Path.GetRelativePath(folder, OrganLoader.Resolve(baseDir, lines[i][(eq + 1)..].Trim()));
                if (moved.TryGetValue(rel, out var inside)) lines[i] = lines[i][..(eq + 1)] + inside;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        File.WriteAllLines(organ, lines, System.Text.Encoding.Latin1);
    }

    /// <summary>
    /// A key of the package as a path of this system: a package made on Windows writes «Fourier\Stop001\…», which on Android,
    /// Linux and macOS is the name of one file and not a file in two folders (23 Dec 2026, the phone found no live stop).
    /// </summary>
    private static string OfThisSystem(string key) => key.Replace('\\', Path.DirectorySeparatorChar);

    /// <summary>A key as a path inside <paramref name="folder"/>; a key leading out of it (a damaged or forged package) is refused.</summary>
    private static string Inside(string folder, string key)
    {
        string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, OfThisSystem(key)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("Percorso non valido nella cache:") + key);
        return full;
    }

    /// <summary>The light packages of <paramref name="folder"/> that read their samples from <paramref name="mainPackage"/> (8 Nov 2026).</summary>
    public static IReadOnlyList<string> LightPackagesOf(string folder, string mainPackage)
    {
        var found = new List<string>();
        if (!Directory.Exists(folder)) return found;
        string main = Path.GetFullPath(mainPackage);
        foreach (string file in Directory.EnumerateFiles(folder, "*" + Extension))
        {
            if (string.Equals(Path.GetFullPath(file), main, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (SamplesPackagesOf(file).Any(from => string.Equals(Path.GetFullPath(from), main, StringComparison.OrdinalIgnoreCase))) found.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException or ArgumentException) { }
        }
        return found;
    }

    /// <summary>The packages a light package reads samples from (where they were made, or else beside it); empty for a package with only its own samples or one that cannot be read.</summary>
    public static IReadOnlyList<string> SamplesPackagesOf(string package)
    {
        try
        {
            using var handle = File.OpenHandle(package, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReadIndex(handle) is { SamplesFrom.Length: > 0 } index ? SourcePaths(index.SamplesFrom, package) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException or ArgumentException) { return []; }
    }

    /// <summary>
    /// Bytes on disk an organ's sounds take: the package itself plus the packages it reads samples from (a light package
    /// is a few MB, its sounds sit in a .ripienoSuoniCache or in other organs' caches).
    /// </summary>
    public static long BytesWithSamples(string package)
    {
        long bytes = 0;
        foreach (string file in SamplesPackagesOf(package).Prepend(package).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { if (File.Exists(file)) bytes += new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return bytes;
    }

    /// <summary>The first of <see cref="SamplesPackagesOf"/>, or null.</summary>
    public static string? SamplesPackageOf(string package) => SamplesPackagesOf(package).FirstOrDefault();

    /// <summary>The package an unpacked organ comes from, or null for an organ in its own folder.</summary>
    public static string? PackageNextTo(string organPath)
    {
        try
        {
            string marker = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".", MarkerName);
            // An organ being imported has its marker in memory (OrganFiles, 11 Nov 2026: nothing beside the package)
            if (!Ripieno.Core.Io.OrganFiles.Exists(marker)) return null;
            string text = Ripieno.Core.Io.OrganFiles.ReadAllText(marker, System.Text.Encoding.UTF8);
            int bar = text.LastIndexOf('|');
            return bar > 0 ? text[..bar] : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Whether the package knows <paramref name="key"/>, with the size and date the WAV had when the package was made.</summary>
    public bool Knows(string key, out FileStamp stamp)
    {
        var found = Locate(key);
        stamp = found is { } f ? new FileStamp(f.Entry.Size, f.Entry.Ticks) : default;
        return found != null;
    }

    /// <summary>Whether the package knows <paramref name="key"/> as a file it could not decode (an encrypted sample).</summary>
    public bool IsUnreadable(string key) => Find(key) is { } found && found.Entry.Layout == Layout.Unreadable;

    /// <summary>The entry of a sample and the handle of the file that holds it: the package's own samples first, then those of its sources in order.</summary>
    private (Entry Entry, SafeFileHandle Handle)? Find(string key) => Locate(key) is { } found ? (found.Entry, found.Owner._handle) : null;

    /// <summary>The entry of a sample and the package whose file holds it (for a composed organ: in the cache of its source).</summary>
    private (Entry Entry, WholeOrganPack Owner)? Locate(string key)
    {
        if (_bySource != null) return SourceKey(key) is { } at ? at.Source.Locate(at.Key) : null;
        if (_entries.TryGetValue(key, out var e)) return (e, this);
        foreach (var source in _sources)
            if (source._entries.TryGetValue(key, out e)) return (e, source);
        return null;
    }

    /// <summary>
    /// The sample at the quality asked, as <see cref="WavLoader.Load"/> would give it from the WAV; null for a file that
    /// could not be read when the package was made, or on a disk error.
    /// </summary>
    public SampleData? Read(string key, bool fullResolution, bool mono)
    {
        if (Find(key) is not { } found) return null;
        var e = found.Entry;
        var data = ReadEntry(found.Handle, key, e, fullResolution, mono);
        if (data != null) Interlocked.Add(ref _bytesRead, BytesFor(e.Layout, e.Channels, e.HasLow, e.Part1, e.Part2, e.Part3, fullResolution, mono));
        return data;
    }

    /// <summary>
    /// Bytes this package (with its sources) has read from the disk so far: what a loading really took from the cache at
    /// its choices of microphones, bits, mono and «Su richiesta» (6 Dec 2026, user: the loading page said 27.59 GB, the
    /// whole cache, for a load of one real microphone of three).
    /// </summary>
    public long BytesRead => Interlocked.Read(ref _bytesRead);

    // Where the time of the reads goes, every thread and every package added up (28 Dec 2026, user: a load at 550-880 MB/s
    // from a disk that gives 3400): the disk alone, and the decoding of what it gave. Two timestamps a sample.
    private static long s_diskTicks, s_decodeTicks;

    /// <summary>Seconds spent so far, on all threads together, waiting for the disk and decoding what it gave: the loader takes the difference over a load.</summary>
    public static (double Disk, double Decode) ReadClock =>
        (Interlocked.Read(ref s_diskTicks) / (double)System.Diagnostics.Stopwatch.Frequency, Interlocked.Read(ref s_decodeTicks) / (double)System.Diagnostics.Stopwatch.Frequency);

    private static void Clocked(ref long ticks, long since) => Interlocked.Add(ref ticks, System.Diagnostics.Stopwatch.GetTimestamp() - since);

    private static SampleData? ReadEntry(SafeFileHandle handle, string key, Entry e, bool fullResolution, bool mono) =>
        ReadFrames(handle, key, e, fullResolution, mono, null) is var (data, low, channels) ? Sample(e, data, low, channels, fullResolution, mono) : null;

    /// <summary>
    /// The frames of a sample whole, decoded into <paramref name="scratch"/> (the arrays it gives are then LONGER than
    /// the sample: <paramref name="frames"/> and <paramref name="channels"/> say how much of them is the sample) for who
    /// only passes them on (Sound.Baking.AtRead). False for a sample the package cannot give.
    /// </summary>
    internal bool ReadInto(string key, bool fullResolution, bool mono, SampleScratch scratch, out short[] data, out byte[]? low, out int frames, out int channels)
    {
        (data, low, frames, channels) = ([], null, 0, 0);
        if (Find(key) is not { } found || ReadFrames(found.Handle, key, found.Entry, fullResolution, mono, scratch) is not var (d, l, c)) return false;
        var e = found.Entry;
        (data, low, frames, channels) = (d, l, e.Frames, c);
        Interlocked.Add(ref _bytesRead, BytesFor(e.Layout, e.Channels, e.HasLow, e.Part1, e.Part2, e.Part3, fullResolution, mono));
        return true;
    }

    private static (short[] Data, byte[]? Low, int Channels)? ReadFrames(SafeFileHandle handle, string key, Entry e, bool fullResolution, bool mono, SampleScratch? scratch)
    {
        if (e.Layout == Layout.Unreadable) return null;
        try
        {
            int length = BytesFor(e.Layout, e.Channels, e.HasLow, e.Part1, e.Part2, e.Part3, fullResolution, mono);
            var buffer = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                long t = System.Diagnostics.Stopwatch.GetTimestamp();
                ReadAll(handle, buffer.AsSpan(0, length), e.Offset);
                Clocked(ref s_diskTicks, t);
                t = System.Diagnostics.Stopwatch.GetTimestamp();
                var decoded = Decode(e.Layout, e.Channels, e.Frames, e.HasLow, e.Part1, e.Part2, e.Part3, buffer, fullResolution, mono, scratch);
                Clocked(ref s_decodeTicks, t);
                return decoded;
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or IndexOutOfRangeException or EndOfStreamException)
        {
            EngineLog.Report("pacchetto organo non letto " + key, ex);
            return null;
        }
    }

    /// <summary>What a sample the package holds is made of, from the index alone (<see cref="SampleFootprint"/>); false when it does not hold it.</summary>
    internal bool Shape(string key, out SampleShape shape) => Shape(key, out shape, out _);

    /// <summary>The same, with the frame after the end of the last loop (0 = no loop): what <see cref="OrganLoader.RawFramesToKeep(int, int, int, int, int, bool)"/> asks.</summary>
    internal bool Shape(string key, out SampleShape shape, out int loopsEnd)
    {
        shape = default;
        loopsEnd = 0;
        if (Find(key) is not { } found || found.Entry.Layout == Layout.Unreadable) return false;
        var e = found.Entry;
        shape = new SampleShape(e.Frames, e.Rate, e.Channels, e.Cue, e.HasLow);
        foreach (var loop in e.Loops) loopsEnd = Math.Max(loopsEnd, loop.End + 1);
        return true;
    }

    /// <summary>
    /// A sample as <see cref="Read"/> gives it, without its frames: loops, cue, levels, rate and channels are those of
    /// the whole sample, from the index alone (nothing is read from the disk). For what is planned before the samples
    /// are read (Sound.Baking.AtRead). <paramref name="hasLow"/>: read whole, it will have the low byte.
    /// </summary>
    internal SampleData? Outline(string key, bool fullResolution, bool mono, out int frames, out bool hasLow)
    {
        (frames, hasLow) = (0, false);
        if (Find(key) is not { } found || found.Entry.Layout == Layout.Unreadable) return null;
        var e = found.Entry;
        (frames, hasLow) = (e.Frames, fullResolution && e.HasLow);
        return Sample(e, [], null, mono && e.Channels == 2 ? 1 : e.Channels, fullResolution, mono);
    }

    /// <summary>
    /// The first <paramref name="frames"/> frames of a sample, decoded without the rest (10 Nov 2026, «decodifica solo
    /// l'inizio»): bit-exact with the same frames of <see cref="Read"/>, with the whole sample's loops, cue and levels.
    /// Only the bytes those frames need are read from the disk. <paramref name="totalFrames"/> = frames of the whole sample.
    /// </summary>
    public SampleData? ReadStart(string key, bool fullResolution, bool mono, int frames, out int totalFrames)
    {
        totalFrames = 0;
        if (Find(key) is not { } found || found.Entry.Layout == Layout.Unreadable) return null;
        var e = found.Entry;
        totalFrames = e.Frames;
        frames = Math.Clamp(frames, 0, e.Frames);
        // The plain layout is channel after channel: the frames of the second channel are after all those of the first
        if (e.Layout == Layout.Plain || frames == e.Frames)
        {
            var whole = ReadEntry(found.Handle, key, e, fullResolution, mono);
            if (whole != null) Interlocked.Add(ref _bytesRead, BytesFor(e.Layout, e.Channels, e.HasLow, e.Part1, e.Part2, e.Part3, fullResolution, mono));
            if (whole == null || frames == e.Frames) return whole;
            return Sample(e, SampleMemory.Copy(whole.Data.AsSpan(0, frames * whole.Channels)), whole.Low == null ? null : SampleMemory.Copy(whole.Low.AsSpan(0, frames * whole.Channels)), whole.Channels, fullResolution, mono);
        }
        try
        {
            // Each part is read only as far as these frames reach: a delta block never takes more than its worst case
            bool low = fullResolution && e.HasLow;
            bool side = e.Channels == 2 && (!mono || low);
            int p1 = Math.Min(e.Part1, DeltaBlock.MaxEncodedBytes(frames, 1));
            int p2 = side ? Math.Min(e.Part2, DeltaBlock.MaxEncodedBytes(frames, 1)) : 0;
            int p3 = low ? Math.Min(e.Part3, frames * e.Channels) : 0;
            var buffer = ArrayPool<byte>.Shared.Rent(p1 + p2 + p3);
            try
            {
                long t = System.Diagnostics.Stopwatch.GetTimestamp();
                ReadAll(found.Handle, buffer.AsSpan(0, p1), e.Offset);
                if (p2 > 0) ReadAll(found.Handle, buffer.AsSpan(p1, p2), e.Offset + e.Part1);
                if (p3 > 0) ReadAll(found.Handle, buffer.AsSpan(p1 + p2, p3), e.Offset + e.Part1 + e.Part2);
                Clocked(ref s_diskTicks, t);
                Interlocked.Add(ref _bytesRead, p1 + p2 + p3);
                t = System.Diagnostics.Stopwatch.GetTimestamp();
                var (data, lowBits, channels) = Decode(e.Layout, e.Channels, frames, e.HasLow, p1, p2, p3, buffer, fullResolution, mono);
                Clocked(ref s_decodeTicks, t);
                return Sample(e, data, lowBits, channels, fullResolution, mono);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or IndexOutOfRangeException or EndOfStreamException)
        {
            EngineLog.Report("pacchetto organo non letto " + key, ex);
            return null;
        }
    }

    /// <summary>
    /// The first <paramref name="frames"/> frames from the cue point of a sample (the release recorded after an attack),
    /// decoded from the block that holds it without what comes before (format 6): bit-exact with the same frames of
    /// <see cref="Read"/>. False when the package has no such point for the sample (an older package, another layout) or
    /// the disk fails: the caller then reads the sample from its first frame.
    /// </summary>
    internal bool ReadCueWindow(string key, bool fullResolution, bool mono, int frames, out short[] data, out byte[]? low) =>
        ReadCueWindow(key, fullResolution, mono, frames, 0, out data, out low, out _);

    /// <summary>
    /// The same with up to <paramref name="lead"/> frames before the cue point in front (as many as the block that holds
    /// it has: <paramref name="led"/>): what a filter that reads around the cue point needs (Sound.Baking).
    /// </summary>
    internal bool ReadCueWindow(string key, bool fullResolution, bool mono, int frames, int lead, out short[] data, out byte[]? low, out int led)
    {
        data = [];
        low = null;
        led = 0;
        if (Find(key) is not { } found) return false;
        var e = found.Entry;
        if (e.Layout != Layout.Split || e.Seek.Frame <= 0 || e.Cue < e.Seek.Frame) return false;
        int from = e.Seek.Frame, n = Math.Min(e.Frames, e.Cue + frames) - from;
        if (n <= e.Cue - from) return false;
        try
        {
            bool lowBits = fullResolution && e.HasLow;
            bool side = e.Channels == 2 && (!mono || lowBits);
            // A little more than the worst case of the frames asked: the last block may be a short one
            int worst = DeltaBlock.MaxEncodedBytes(n, 1) + 160;
            int p1 = Math.Min(e.Part1 - e.Seek.Pos1, worst);
            int p2 = side ? Math.Min(e.Part2 - e.Seek.Pos2, worst) : 0;
            int p3 = lowBits ? n * e.Channels : 0;
            var buffer = ArrayPool<byte>.Shared.Rent(p1 + p2 + p3);
            try
            {
                ReadAll(found.Handle, buffer.AsSpan(0, p1), e.Offset + e.Seek.Pos1);
                if (p2 > 0) ReadAll(found.Handle, buffer.AsSpan(p1, p2), e.Offset + e.Part1 + e.Seek.Pos2);
                if (p3 > 0) ReadAll(found.Handle, buffer.AsSpan(p1 + p2, p3), e.Offset + e.Part1 + e.Part2 + (long)from * e.Channels);
                Interlocked.Add(ref _bytesRead, p1 + p2 + p3);
                var job = new ProgressiveSample(buffer, e.Channels, n, lowBits, mono, p1, p2, p3,
                    DeltaBlock.Cursor.At(0, e.Seek.A1, e.Seek.A2), DeltaBlock.Cursor.At(0, e.Seek.B1, e.Seek.B2));
                job.Step(n);
                led = Math.Clamp(lead, 0, e.Cue - from);
                int skip = (e.Cue - from - led) * job.Channels;
                data = job.Data[skip..];
                low = job.Low?[skip..];
                return true;
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or IndexOutOfRangeException or EndOfStreamException)
        {
            EngineLog.Report("pacchetto organo non letto " + key, ex);
            return false;
        }
    }

    /// <summary>Decoded frames with what the index knows of the sample: loops, cue, pitch, levels at this quality.</summary>
    private static SampleData Sample(Entry e, short[] data, byte[]? low, int channels, bool fullResolution, bool mono) => new()
    {
        Data = data, Low = low, Channels = channels, SampleRate = e.Rate, Loops = e.Loops, CuePoint = e.Cue,
        MidiUnityNote = e.Unity, MidiPitchFraction = e.Fraction, PresetLevels = e.Levels[Mode(fullResolution, mono)],
    };

    private static int Mode(bool fullResolution, bool mono) => (fullResolution ? 0 : 2) + (mono ? 1 : 0);

    /// <summary>How much of a sample's bytes a quality needs: the parts are in order, so always the first ones.</summary>
    private static int BytesFor(Layout layout, int channels, bool hasLow, int part1, int part2, int part3, bool fullResolution, bool mono)
    {
        if (layout == Layout.Plain) return part1 + part2 + part3;
        bool low = fullResolution && hasLow;
        bool side = channels == 2 && (!mono || low);
        return part1 + (side ? part2 : 0) + (low ? part3 : 0);
    }

    /// <summary>A stereo pair back from its mid and side (lossless: the side keeps the bit the mid lost).</summary>
    internal static (int Left, int Right) Unmix(int mid, int side)
    {
        int sum = (mid << 1) | (side & 1);
        return ((sum + side) >> 1, (sum - side) >> 1);
    }

    /// <summary>
    /// The first <paramref name="frames"/> frames of a sample from its parts (all of them, or as far as those frames reach),
    /// starting at index 0 of <paramref name="bytes"/>.
    /// </summary>
    private static (short[] Data, byte[]? Low, int Channels) Decode(Layout layout, int channels, int frames, bool hasLow,
        int part1, int part2, int part3, byte[] bytes, bool fullResolution, bool mono, SampleScratch? scratch = null)
    {
        bool low = fullResolution && hasLow;
        if (layout == Layout.Plain)
        {
            int sourceChannels = channels;
            // Rounded to 16 bit as WavLoader rounds, mixed down as WavLoader.DownmixToMono: by the native codec (pack.rs)
            if (mono && channels == 2) channels = 1;
            int count = frames * channels;
            var data = scratch?.Shorts(count) ?? SampleMemory.ShortsToFill(count);   // written whole by the codec right below
            byte[]? lo = !low ? null : scratch?.Bytes(count) ?? SampleMemory.BytesToFill(count);
            var sample = new PackSample { Channels = sourceChannels, Frames = frames, Low = hasLow ? 1 : 0, Full = fullResolution ? 1 : 0, Mono = mono ? 1 : 0, Part1 = part1, Part2 = part2, Part3 = part3 };
            Sound.NativeAudio.EnsureReady();
            unsafe
            {
                fixed (byte* b = bytes)
                fixed (short* d = data)
                fixed (byte* l = lo)
                    DeltaBlock.Check(Sound.NativeAudio.ripieno_pack_plain(b, Math.Min(bytes.Length, part1 + part2 + part3), &sample, d, l, count));
            }
            return (data, lo, channels);
        }

        // One decoder for the split layout: the whole sample here is the progressive decoding done in one step
        bool side = channels == 2 && (!mono || low);
        var job = new ProgressiveSample(bytes, channels, frames, low, mono, part1, side ? part2 : 0, low ? part3 : 0, wholeAtOnce: true, scratch: scratch);
        job.Step(frames);
        return (job.Data, job.Low, job.Channels);
    }

    private static Index? ReadIndex(SafeFileHandle handle) => ReadIndex(handle, out _);

    private static Index? ReadIndex(SafeFileHandle handle, out long indexStart) => ReadIndex(handle, out indexStart, out _);

    /// <summary>How far back from the end of the file the last whole index is looked for.</summary>
    private const int LostTailBytes = 64 << 20;

    /// <summary>
    /// The index in use and where it ends (<paramref name="end"/>): the end of the file, or, when Ripieno was closed while
    /// it was adding after the index (what is remembered, a resumed import), the last whole index before the broken addition
    /// (7 Dec 2026: such a cache could not be read any more, with every sample still inside). The bytes after
    /// <paramref name="end"/> are nobody's: a writer cuts them or writes over them.
    /// </summary>
    private static Index? ReadIndex(SafeFileHandle handle, out long indexStart, out long end)
    {
        end = RandomAccess.GetLength(handle);
        if (ReadIndexEndingAt(handle, end, out indexStart) is { } whole) return whole;
        long length = end, from = Math.Max(0, length - LostTailBytes);
        var tail = new byte[length - from];
        ReadAll(handle, tail, from);
        // (the trailer at the very end was tried above)
        for (int i = tail.Length - 5; i >= TrailerBytes - 4; i--)
        {
            if (BitConverter.ToUInt32(tail, i) != Magic) continue;
            try
            {
                if (ReadIndexEndingAt(handle, from + i + 4, out indexStart) is not { } older) continue;
                end = from + i + 4;
                return older;
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or ArgumentException)
            {
                // The same four bytes by chance inside the data: not a trailer
            }
        }
        indexStart = 0;
        end = length;
        return null;
    }

    private static Index? ReadIndexEndingAt(SafeFileHandle handle, long fileLength, out long indexStart)
    {
        indexStart = 0;
        if (fileLength < TrailerBytes) return null;
        var trailer = new byte[TrailerBytes];
        ReadAll(handle, trailer, fileLength - TrailerBytes);
        long indexLength = BitConverter.ToInt64(trailer, 0);
        if (BitConverter.ToUInt32(trailer, 16) != Magic || BitConverter.ToInt32(trailer, 12) is < OldestVersion or > Version) return null;
        int version = BitConverter.ToInt32(trailer, 12);
        indexStart = fileLength - TrailerBytes - indexLength;
        if (indexLength <= 0 || indexLength > int.MaxValue || indexStart < 0) return null;
        var index = new byte[indexLength];
        ReadAll(handle, index, indexStart);
        if (SampleCache.Crc32(index) != BitConverter.ToUInt32(trailer, 8)) return null;

        using var r = new BinaryReader(new MemoryStream(index), Encoding.UTF8);
        string name = r.ReadString();
        string organFile = OfThisSystem(r.ReadString());
        var attachments = new Dictionary<string, Attachment>(StringComparer.OrdinalIgnoreCase);
        for (int i = r.ReadInt32(); i > 0; i--)
        {
            string key = OfThisSystem(r.ReadString());
            var a = new Attachment(r.ReadInt64(), r.ReadInt64(), r.ReadInt64(), r.ReadInt32(), r.ReadBoolean());
            if (a.Offset < 0 || a.Stored < 0 || a.Size < 0 || a.Offset + a.Stored > indexStart) return null;
            attachments[key] = a;
        }
        int count = r.ReadInt32();
        var entries = new Dictionary<string, Entry>(count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            string file = OfThisSystem(r.ReadString());
            long size = r.ReadInt64(), ticks = r.ReadInt64();
            var layout = (Layout)r.ReadByte();
            int channels = r.ReadInt32(), rate = r.ReadInt32(), cue = r.ReadInt32(), unity = r.ReadInt32();
            double fraction = r.ReadDouble();
            var loops = new SampleLoop[r.ReadInt32()];
            for (int l = 0; l < loops.Length; l++) loops[l] = new SampleLoop(r.ReadInt32(), r.ReadInt32());
            var levels = new (int, int, int)[4];
            for (int m = 0; m < 4; m++) levels[m] = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            int frames = r.ReadInt32();
            bool hasLow = r.ReadBoolean();
            int part1 = r.ReadInt32(), part2 = r.ReadInt32(), part3 = r.ReadInt32();
            long offset = r.ReadInt64();
            var seek = version >= 6 ? new SeekPoint(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()) : default;
            if (layout is not (Layout.Unreadable or Layout.Split or Layout.Plain) || channels < 0 || frames < 0
                || part1 < 0 || part2 < 0 || part3 < 0 || offset < 0 || offset + part1 + part2 + part3 > indexStart) return null;
            // A point that makes no sense is no point: the sample is then read from its first frame, as before
            if (seek.Frame <= 0 || seek.Frame >= frames || seek.Frame % 64 != 0 || seek.Pos1 < 0 || seek.Pos1 > part1 || seek.Pos2 < 0 || seek.Pos2 > part2) seek = default;
            entries[file] = new Entry(size, ticks, layout, channels, rate, cue, unity, fraction, loops, levels, frames, hasLow, part1, part2, part3, offset, seek);
        }
        string samplesFrom = version >= 5 ? r.ReadString() : "";
        return new Index(name, organFile.Length == 0 ? null : organFile, attachments, entries, samplesFrom);
    }

    private static void ReadAll(SafeFileHandle handle, Span<byte> target, long offset)
    {
        while (!target.IsEmpty)
        {
            int n = RandomAccess.Read(handle, target, offset);
            if (n <= 0) throw new EndOfStreamException();
            target = target[n..];
            offset += n;
        }
    }

    public void Dispose()
    {
        _handle.Dispose();
        foreach (var source in _sources) source.Dispose();
    }

    /// <summary>
    /// Makes the package on its own low-priority thread, after the organ is loaded and playing: the .organ and its images,
    /// then every sample file of the organ, every microphone, at full quality. Samples the load already holds at full
    /// quality are taken from memory; the others are read from their WAV, a few at a time, so the memory it takes stays small.
    /// </summary>
    public sealed class Writer
    {
        private readonly TaskCompletionSource<bool> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _path, _organName, _organPath, _organFolder;
        private readonly Func<string, SampleData?>? _inMemory;
        private readonly int _cores;
        private int _total = 1, _written;
        private volatile bool _abandoned;

        /// <summary>Completes with true when the package is in place.</summary>
        public Task<bool> Finished => _done.Task;

        /// <summary>Share of the samples already in the file, 0 to 1.</summary>
        public double Fraction => Math.Min(1.0, Volatile.Read(ref _written) / (double)Math.Max(1, Volatile.Read(ref _total)));

        /// <param name="inMemory">A sample the load holds exactly as <c>WavLoader.Load(file, true, false)</c> gives it, or null.</param>
        /// <param name="cores">Cores used; 0 = half of them (the organ is being played meanwhile).</param>
        public Writer(string path, string organName, string organPath, Func<string, SampleData?>? inMemory, int cores = 0)
        {
            _cores = cores > 0 ? cores : Math.Max(1, Environment.ProcessorCount / 2);
            _path = path;
            _organName = organName;
            _organPath = Path.GetFullPath(organPath);
            _organFolder = Path.GetDirectoryName(_organPath) ?? ".";
            _inMemory = inMemory;
            new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Pacchetto organo" }.Start();
        }

        /// <summary>Gives up (organ unloaded or load cancelled): nothing is left behind.</summary>
        public void Abandon() => _abandoned = true;

        private void Run()
        {
            string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool ok = false;
            try
            {
                string folder = Path.GetDirectoryName(_path)!;
                Directory.CreateDirectory(folder);
                // What an earlier run left when the program was closed while writing
                foreach (string old in Directory.EnumerateFiles(folder, Path.GetFileName(_path) + ".*.tmp")) File.Delete(old);
                // Every microphone: the .organ is read afresh (a load may have left microphones out)
                var files = OrganLoader.AllSampleFiles(_organPath);
                var attachments = AttachmentFiles(_organPath);
                Volatile.Write(ref _total, files.Count);
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                    ok = !_abandoned && WriteAll(stream, files, attachments);
                if (ok) File.Move(temp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or AggregateException)
            {
                EngineLog.Report("pacchetto organo non scritto " + _path, ex);
                ok = false;
            }
            if (!ok) try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _done.SetResult(ok);
        }

        private bool WriteAll(FileStream stream, IReadOnlyList<string> files, IReadOnlyList<string> attachments)
        {
            stream.Write(Notice);
            var seen = new Dictionary<string, (long Offset, int Bytes)>();
            using var index = new MemoryStream();
            using var w = new BinaryWriter(index, Encoding.UTF8, leaveOpen: true);
            w.Write(_organName);
            w.Write(KeyFor(_organFolder, _organPath));
            // The .organ and its images, deflated (bitmaps shrink a lot): small next to the samples
            w.Write(attachments.Count);
            foreach (string file in attachments)
            {
                var info = new FileInfo(file);
                byte[] data = File.ReadAllBytes(file);
                using var packed = new MemoryStream();
                using (var deflate = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                    deflate.Write(data);
                bool deflated = packed.Length < data.Length;
                byte[] stored = deflated ? packed.ToArray() : data;
                w.Write(KeyFor(_organFolder, file));
                w.Write((long)data.Length);
                w.Write(info.LastWriteTimeUtc.Ticks);
                w.Write(stream.Position);
                w.Write(stored.Length);
                w.Write(deflated);
                stream.Write(stored);
            }
            int count = 0, cores = _cores;
            long unflushed = 0;
            var work = new Prepared?[cores * 4];
            var stamps = new FileStamp[work.Length];
            var options = new ParallelOptions { MaxDegreeOfParallelism = cores };
            var countAt = index.Position;
            w.Write(0);
            for (int start = 0; start < files.Count; start += work.Length)
            {
                if (_abandoned) return false;
                int n = Math.Min(work.Length, files.Count - start);
                // Reading, rounding and coding on half of the cores; the file itself is written in order, from here
                Parallel.For(0, n, options, i => (work[i], stamps[i]) = Prepare(files[start + i]));
                for (int i = 0; i < n; i++)
                {
                    Volatile.Write(ref _written, start + i + 1);
                    var p = work[i];
                    work[i] = null;
                    if (p is not { } prepared) continue; // missing file: a later load reads it from its WAV, if it turns up
                    count++;
                    string key = KeyFor(_organFolder, files[start + i]);
                    if (prepared.Sample == null)
                    {
                        WriteEntry(w, key, UnreadableEntry(stamps[i]));
                        continue;
                    }
                    int bytes = prepared.Part1 + prepared.Part2 + prepared.Part3;
                    if (!seen.TryGetValue(prepared.Hash, out var stored))
                    {
                        seen[prepared.Hash] = stored = (stream.Position, bytes);
                        stream.Write(prepared.Bytes, 0, bytes);
                        // Bounded, so Windows does not pile gigabytes up in memory waiting for the disk
                        unflushed += bytes;
                        if (unflushed >= FlushEvery) { stream.Flush(true); unflushed = 0; }
                    }
                    ArrayPool<byte>.Shared.Return(prepared.Bytes);
                    WriteEntry(w, key, EntryOf(stamps[i], prepared, stored.Offset));
                }
            }
            if (_abandoned) return false;

            w.Write("");   // samples from: none, this package holds its own
            w.Flush();
            index.Position = countAt;
            w.Write(count);
            w.Flush();
            var body = index.ToArray();
            stream.Write(body);
            stream.Write(BitConverter.GetBytes((long)body.Length));
            stream.Write(BitConverter.GetBytes(SampleCache.Crc32(body)));
            stream.Write(BitConverter.GetBytes(Version));
            stream.Write(BitConverter.GetBytes(Magic));
            stream.Flush(true);
            return true;
        }

        private (Prepared?, FileStamp) Prepare(string file)
        {
            if (_abandoned) return default;
            var info = new FileInfo(file);
            if (!info.Exists) return default;
            var stamp = new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks);
            SampleData sample;
            try
            {
                sample = _inMemory?.Invoke(file) ?? WavLoader.Load(file, fullResolution: true, mono: false);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or UnauthorizedAccessException)
            {
                return (new Prepared(null, Layout.Unreadable, [], 0, 0, 0, [], "", default), stamp);
            }
            return (Encode(sample), stamp);
        }
    }

    /// <summary>
    /// The files of the organ kept beside the samples: the .organ itself and every image its sections name (any key whose
    /// value is an image file under the organ's folder; GrandOrgue's built-in images are in Ripieno already).
    /// </summary>
    internal static IReadOnlyList<string> AttachmentFiles(string organPath)
    {
        string organ = Path.GetFullPath(organPath);
        // 9 Nov 2026, Forcalquier: its images sit in ..\OrganInstallationPackages (beside the organ's folder), they were left out
        // and the console came up as bare wood once the original files were deleted
        // The numbers of the stops played live travel with them too (LiveStops; none for any other organ)
        return [organ, .. ImageFiles(organPath, alsoBeside: true).Where(File.Exists), .. LiveStops.CopyFiles(organPath).Where(File.Exists)];
    }

    /// <summary>Every image file the .organ's sections name under its folder (full paths, not looked for on disk).</summary>
    internal static IReadOnlyList<string> ImageFiles(string organPath, bool alsoBeside = false)
    {
        string organ = Path.GetFullPath(organPath);
        string folder = (Path.GetDirectoryName(organ) ?? ".") + Path.DirectorySeparatorChar;
        // A package holds everything the organ needs (user, 9 Nov 2026): for a package the pictures may be anywhere (Hauptwerk
        // conversions keep them in a sibling folder, ..\OrganInstallationPackages); otherwise only those under the organ's folder
        string limit = alsoBeside ? "" : folder;
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { organ };
        foreach (var section in Ripieno.Core.Parsing.Go.OdfReader.ParseSections(organPath).Values)
            foreach (var (_, value) in section.Values)
            {
                string v = value.Trim();
                if (!IsImage(v)) continue;
                string full;
                try { full = OrganLoader.Resolve(folder, v); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
                if (full.StartsWith(limit, StringComparison.OrdinalIgnoreCase) && seen.Add(full)) files.Add(full);
            }
        return files;
    }

    /// <summary>Whether a file name is one of the image kinds a package keeps beside the samples.</summary>
    public static bool IsImage(string file) => ImageExtensions.Contains(Path.GetExtension(file));

    private readonly record struct Prepared(SampleData? Sample, Layout Layout, byte[] Bytes, int Part1, int Part2, int Part3,
        (int, int, int)[] Levels, string Hash, SeekPoint Seek);

    /// <summary>The parts of a sample (as WavLoader gives it at full quality), with its levels at every quality.</summary>
    private static Prepared Encode(SampleData s)
    {
        int c = s.Channels, frames = s.Frames;
        bool hasLow = s.Low != null;
        var layout = c is 1 or 2 ? Layout.Split : Layout.Plain;
        short[]? first = null, second = null, sixteen = null;
        byte[]? rest = null;
        if (layout == Layout.Split)
        {
            // The 16-bit value is the 24-bit one rounded as WavLoader rounds it; the rest goes in a signed byte
            var a = hasLow ? new short[frames * c] : s.Data;
            sixteen = a;
            if (hasLow)
            {
                rest = new byte[frames * c];
                for (int i = 0; i < a.Length && layout == Layout.Split; i++)
                {
                    int v = s.Data[i] << 8 | s.Low![i];
                    int q = Math.Clamp((v + 128) >> 8, short.MinValue, short.MaxValue);
                    int r = v - q * 256;
                    if (r is < -128 or > 127) layout = Layout.Plain;
                    a[i] = (short)q;
                    rest[i] = (byte)(sbyte)r;
                }
            }
            if (layout == Layout.Split && c == 2)
            {
                first = new short[frames];
                second = new short[frames];
                for (int f = 0; f < frames; f++)
                {
                    int l = a[2 * f], r = a[2 * f + 1], side = l - r;
                    if (side is < short.MinValue or > short.MaxValue) { layout = Layout.Plain; break; }
                    first[f] = (short)((l + r) >> 1);
                    second[f] = (short)side;
                }
            }
            else first = a;
        }

        byte[] bytes;
        int part1, part2 = 0, part3 = 0;
        var seek = default(SeekPoint);
        if (layout == Layout.Plain)
        {
            int lowBytes = s.Low?.Length ?? 0;
            bytes = ArrayPool<byte>.Shared.Rent(DeltaBlock.MaxEncodedBytes(s.Data.Length, c) + lowBytes);
            part1 = DeltaBlock.Encode(s.Data, c, bytes);
            if (s.Low != null) { s.Low.CopyTo(bytes.AsSpan(part1)); part3 = lowBytes; }
        }
        else
        {
            bytes = ArrayPool<byte>.Shared.Rent(DeltaBlock.MaxEncodedBytes(frames, 1) * c + (rest?.Length ?? 0));
            // The block that holds the cue point: where «solo l'inizio» starts decoding the release recorded after an attack
            int mark = s.CuePoint > 0 && s.CuePoint < frames ? s.CuePoint / 64 * 64 : 0;
            if (mark < 128) mark = -1;
            part1 = DeltaBlock.Encode(first, 1, bytes, mark, out int pos1);
            int pos2 = 0;
            if (second != null) part2 = DeltaBlock.Encode(second, 1, bytes.AsSpan(part1), mark, out pos2);
            if (mark > 0 && pos1 >= 0 && pos2 >= 0)
                seek = new SeekPoint(mark, pos1, pos2, first![mark - 1], first[mark - 2], second?[mark - 1] ?? 0, second?[mark - 2] ?? 0);
            if (rest != null) { rest.CopyTo(bytes.AsSpan(part1 + part2)); part3 = rest.Length; }
        }

        // Levels at each quality, measured on what a load at that quality gets back. The split layout is lossless, so three
        // of the four are here already and are not decoded again (25 Dec 2026: two thirds of an import's processor time went
        // in decoding what had just been coded): 16 bit stereo is the rounded samples, 16 bit mono the mid, 24 bit stereo the
        // top 16 bits the WAV gave. Only 24 bit mono is a mix the decoder makes, and the plain layout is rare: those are decoded.
        short[]? InHand(bool full, bool mono) =>
            layout != Layout.Split ? null : full ? (mono ? null : s.Data) : mono ? first : sixteen;
        var span = bytes.AsSpan(0, part1 + part2 + part3);
        var levels = new (int, int, int)[4];
        // 16 bit and stereo first: a quality that gets back the same samples as one of those takes its levels
        foreach (bool full in new[] { false, true })
            foreach (bool mono in new[] { false, true })
            {
                int mode = Mode(full, mono);
                int same = Mode(full && hasLow, mono && c == 2);
                if (same != mode) { levels[mode] = levels[same]; continue; }
                if (InHand(full, mono) is { } held)
                {
                    levels[mode] = SampleData.LevelsOf(held, mono ? 1 : c);
                    continue;
                }
                var (data, _, channels) = Decode(layout, c, frames, hasLow, part1, part2, part3, bytes, full, mono);
                levels[mode] = SampleData.LevelsOf(data, channels);
            }

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData([(byte)layout, (byte)c, (byte)(hasLow ? 1 : 0)]);
        sha.AppendData(span);
        return new Prepared(s, layout, bytes, part1, part2, part3, levels, Convert.ToHexString(sha.GetHashAndReset()), seek);
    }
}

/// <summary>Size and last write time (UTC ticks) a sample file has on disk.</summary>
public readonly record struct FileStamp(long Size, long Ticks);
