using System.IO.Compression;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// What Ripieno remembers about an organ (loading choices, look, audio, the pictures of the home page) kept inside its package
/// (9 Nov 2026, user: move the .ripieno to another PC and nothing has to be set up again). They are attachments whose key starts
/// with <see cref="MemoryPrefix"/>, so they are never unpacked as organ files. They are added at the end of the file: the old index
/// stays as unused bytes, the samples are never rewritten.
/// </summary>
public sealed partial class WholeOrganPack
{
    public const string MemoryPrefix = "$ripieno/";

    /// <summary>The measures of the organ's sound (release decays, loop crossfades, microphones) kept with what is remembered.</summary>
    private const string MeasuresPrefix = "misure/";

    // One writer at a time: the choices are saved from the window, the measures from the analysis in the background
    private static readonly object MemoryGate = new();

    /// <summary>Writes into each of <paramref name="files"/> that is not on disk the measure the package keeps under its name.</summary>
    internal void TakeMeasures(params string?[] files)
    {
        foreach (string? file in files)
        {
            try
            {
                if (file == null || File.Exists(file) || ReadMemory(MeasuresPrefix + Path.GetFileName(file)) is not { } bytes) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                EngineLog.Report("misure dell'organo non prese dal pacchetto " + file, ex);
            }
        }
    }

    /// <summary>Keeps in the package the measures in <paramref name="files"/> (those on disk); nothing is written when it has them already.</summary>
    internal static void KeepMeasures(string packagePath, params string?[] files)
    {
        try
        {
            var items = new Dictionary<string, byte[]>();
            foreach (string? file in files)
                if (file != null && File.Exists(file)) items[MeasuresPrefix + Path.GetFileName(file)] = File.ReadAllBytes(file);
            if (items.Count > 0) SetMemory(packagePath, items);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EngineLog.Report("misure dell'organo non salvate nel pacchetto " + packagePath, ex);
        }
    }

    private Dictionary<string, AnalysisCache.SampleMeasure>? _sampleMeasures;

    /// <summary>
    /// What was measured of the sample <paramref name="key"/> when it was imported (<see cref="AnalysisCache.MeasuredAtImport"/>),
    /// from the package that holds the sample; null when that one has nothing of it.
    /// </summary>
    internal AnalysisCache.SampleMeasure? SampleMeasure(string key)
    {
        if (_bySource != null) return SourceKey(key) is { } at ? at.Source.SampleMeasure(at.Key) : null;
        if (_entries.ContainsKey(key)) return OwnSampleMeasure(key);
        foreach (var source in _sources)
            if (source._entries.ContainsKey(key)) return source.OwnSampleMeasure(key);
        return null;
    }

    private AnalysisCache.SampleMeasure? OwnSampleMeasure(string key)
    {
        if (_sampleMeasures == null)
        {
            byte[]? bytes = null;
            try { bytes = ReadMeasure(AnalysisCache.SampleMeasuresName); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { EngineLog.Report("misure fatte all'importazione non lette " + FilePath, ex); }
            _sampleMeasures = AnalysisCache.UnpackSampleMeasures(bytes);
        }
        return _sampleMeasures.GetValueOrDefault(key);
    }

    /// <summary>A measure the package keeps under <paramref name="name"/>, null when it has none.</summary>
    internal byte[]? ReadMeasure(string name) => ReadMemory(MeasuresPrefix + name);

    /// <summary>Keeps <paramref name="data"/> in the package as the measure <paramref name="name"/>.</summary>
    internal static void KeepMeasure(string packagePath, string name, byte[] data)
    {
        try { SetMemory(packagePath, new Dictionary<string, byte[]> { [MeasuresPrefix + name] = data }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EngineLog.Report("misura non salvata nel pacchetto " + packagePath, ex);
        }
    }

    /// <summary>A remembered item (e.g. «impostazioni.json», «anteprima.png»), null when the package has none.</summary>
    public byte[]? ReadMemory(string name) => _attachments.TryGetValue(MemoryPrefix + name, out var a) ? ReadAttachment(_handle, a) : null;

    /// <summary>
    /// Stores the items in the package, replacing the ones already there; items equal to what is stored are left alone.
    /// Returns true when the file changed. The samples and the organ's files are never rewritten: what is remembered and
    /// the index come after them, and each save writes them over the bytes the saves before left unused, when there is room
    /// (11 Nov 2026: each save used to add a whole index and the pictures at the end, and the package grew at every session).
    /// A failed write leaves the package as it was.
    /// </summary>
    public static bool SetMemory(string packagePath, IReadOnlyDictionary<string, byte[]> items)
    {
        lock (MemoryGate) return SetMemoryLocked(packagePath, items);
    }

    private static bool SetMemoryLocked(string packagePath, IReadOnlyDictionary<string, byte[]> items)
    {
        // A composition is not a cache: its measures stay in the work folder, the source caches are never written to
        if (Composition.OrganComposition.Is(packagePath)) return false;
        using var handle = File.OpenHandle(packagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // (where the index in use ends: the end of the file, but for a cache Ripieno was closed on while it was adding to it)
        if (ReadIndex(handle, out long indexStart, out long length) is not { } parsed) return false;
        var trailer = new byte[TrailerBytes];
        ReadAll(handle, trailer, length - TrailerBytes);
        int version = BitConverter.ToInt32(trailer, 12);
        var index = new byte[length - TrailerBytes - indexStart];
        ReadAll(handle, index, indexStart);

        // The head of the index (name, organ file, attachment records) is read; the samples part after it is copied as it is
        using var ms = new MemoryStream(index);
        using var r = new BinaryReader(ms, Encoding.UTF8);
        string name = r.ReadString(), organFile = r.ReadString();
        int count = r.ReadInt32();
        var kept = new List<(int Start, int End)>();   // the organ's own files: their records are copied as they are
        var remembered = new List<(string Key, long Size, long Ticks, byte[] Stored, bool Deflated)>();
        int restStart = (int)ms.Position;
        bool changed = false;
        for (int i = 0; i < count; i++)
        {
            int start = (int)ms.Position;
            string key = r.ReadString();
            var a = new Attachment(r.ReadInt64(), r.ReadInt64(), r.ReadInt64(), r.ReadInt32(), r.ReadBoolean());
            restStart = (int)ms.Position;
            if (!key.StartsWith(MemoryPrefix, StringComparison.Ordinal)) { kept.Add((start, restStart)); continue; }
            if (items.TryGetValue(key[MemoryPrefix.Length..], out var wanted) && !ReadAttachment(handle, a).AsSpan().SequenceEqual(wanted))
            {
                changed = true;
                continue;
            }
            // Kept: its bytes are written again with the others, so everything remembered stays together after the samples
            var stored = new byte[a.Stored];
            ReadAll(handle, stored, a.Offset);
            remembered.Add((key, a.Size, a.Ticks, stored, a.Deflated));
        }
        var added = items.Where(i => !remembered.Any(m => m.Key.Equals(MemoryPrefix + i.Key, StringComparison.OrdinalIgnoreCase))).ToList();
        if (!changed && added.Count == 0) return false;
        foreach (var (item, data) in added)
        {
            using var packed = new MemoryStream();
            using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data);
            bool deflated = packed.Length < data.Length;
            remembered.Add((MemoryPrefix + item, data.Length, DateTime.UtcNow.Ticks, deflated ? packed.ToArray() : data, deflated));
        }

        // What is remembered, the index and the trailer, as they are when written from the position given
        byte[] Tail(long position)
        {
            using var tail = new MemoryStream();
            using var w = new BinaryWriter(tail, Encoding.UTF8, leaveOpen: true);
            foreach (var m in remembered) w.Write(m.Stored);
            w.Flush();
            long indexAt = tail.Position;
            w.Write(name);
            w.Write(organFile);
            w.Write(kept.Count + remembered.Count);
            foreach (var (start, end) in kept) w.Write(index, start, end - start);
            long offset = position;
            foreach (var m in remembered)
            {
                w.Write(m.Key);
                w.Write(m.Size);
                w.Write(m.Ticks);
                w.Write(offset);
                w.Write(m.Stored.Length);
                w.Write(m.Deflated);
                offset += m.Stored.Length;
            }
            w.Write(index, restStart, index.Length - restStart);
            w.Flush();
            long indexLength = tail.Position - indexAt;
            uint crc = SampleCache.Crc32(tail.GetBuffer().AsSpan((int)indexAt, (int)indexLength));
            w.Write(indexLength);
            w.Write(crc);
            w.Write(version);
            w.Write(Magic);
            w.Flush();
            return tail.ToArray();
        }

        // The end of what is never rewritten: the samples and the organ's own files
        long liveEnd = Notice.Length;   // never over the notice at the start
        foreach (var e in parsed.Entries.Values) liveEnd = Math.Max(liveEnd, e.Offset + e.Part1 + e.Part2 + e.Part3);
        foreach (var (key, a) in parsed.Attachments)
            if (!key.StartsWith(MemoryPrefix, StringComparison.Ordinal)) liveEnd = Math.Max(liveEnd, a.Offset + a.Stored);
        int tailLength = Tail(0).Length;
        // Over the unused bytes when the new tail fits before the index in use: that one stays whole until the file is cut
        // after the new one, so at every moment the file ends with a valid index. Otherwise at the end, as a first save does.
        bool inPlace = liveEnd + tailLength <= indexStart;
        long at = inPlace ? liveEnd : length;
        using var file = new FileStream(packagePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            file.Seek(at, SeekOrigin.Begin);
            file.Write(Tail(at));
            file.Flush(true);
            // Nothing after the new index: the bytes the old one took, or a broken addition
            if (file.Length != at + tailLength)
            {
                file.SetLength(at + tailLength);
                file.Flush(true);
            }
            return true;
        }
        catch
        {
            if (!inPlace) file.SetLength(length);
            throw;
        }
    }

    /// <summary>The .organ a package unpacks to (without unpacking it), null when the package cannot be read or holds none.</summary>
    public static string? UnpackedOrganOf(string packagePath, string cacheRoot)
    {
        using var pack = TryOpen(Path.GetFullPath(packagePath), withSources: false);
        if (pack?.OrganFile == null) return null;
        return Inside(UnpackFolder(pack, cacheRoot), pack.OrganFile);
    }

    private static string UnpackFolder(WholeOrganPack pack, string cacheRoot)
        => Path.Combine(cacheRoot, "Aperti", $"{Path.GetFileNameWithoutExtension(pack.OrganFile)} ({ShortCode(pack.OrganName)})");
}
