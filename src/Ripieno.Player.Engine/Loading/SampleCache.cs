using System.Security.Cryptography;
using System.Text;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// On-disk cache of the compressed samples (raw head + Opus tail + the measured levels), so only the first load of an
/// organ pays for the Opus encoding. One folder per organ, one self-contained file per sample, each written to a
/// temporary name and renamed: parallel loaders never see half a file. Every file carries a version, the key it was
/// made for (path, size, timestamp, settings) and a CRC; anything that does not match is a miss, never an error.
/// </summary>
public sealed class SampleCache
{
    private const uint Magic = 0x434E5052; // "RPNC"
    private const int Version = 1;
    private const string UsedMarker = ".used";
    private readonly string _folder;

    /// <param name="root">The cache root (e.g. %AppData%\...\Player\Cache).</param>
    public SampleCache(string root, string organPath)
    {
        _folder = OrganFolder(root, organPath);
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(Path.Combine(_folder, UsedMarker), []);   // its timestamp = last load of this organ
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What besides the file itself changes the compressed result.</summary>
    public readonly record struct Settings(int BitrateKbps, bool Mono, bool FullResolution, bool ReleaseOnly);

    /// <summary>The cached sample for <paramref name="file"/>, or null when there is none or it is not valid for these settings.</summary>
    public SampleData? TryLoad(string file, Settings settings)
    {
        var info = new FileInfo(file);
        return info.Exists ? TryLoad(file, new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks), settings) : null;
    }

    /// <summary>
    /// As above, with the size and time of the sample given: an organ opened from a package has no WAV on disk, its stamp is
    /// the one the package keeps (9 Nov 2026: asking the disk failed on every sample and the compression was redone at each load).
    /// </summary>
    public SampleData? TryLoad(string file, FileStamp stamp, Settings settings)
    {
        string entry = EntryPath(file);
        try
        {
            if (!File.Exists(entry)) return null;
            var bytes = File.ReadAllBytes(entry);
            var data = Parse(bytes, file, stamp.Size, stamp.Ticks, settings);
            if (data == null) TryDelete(entry);
            return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException
                                       or ArgumentException or OverflowException or OutOfMemoryException)
        {
            EngineLog.Report("cache campione non letta " + entry, ex);
            TryDelete(entry);
            return null;
        }
    }

    /// <summary>Stores a compressed sample (<see cref="SampleData.Tail"/> set); failures are ignored: the cache is only a speed-up.</summary>
    public void Store(string file, Settings settings, SampleData sample)
    {
        var info = new FileInfo(file);
        if (info.Exists) Store(file, new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks), settings, sample);
    }

    /// <summary>As above, with the size and time of the sample given (the package's, for an organ opened from one).</summary>
    public void Store(string file, FileStamp stamp, Settings settings, SampleData sample)
    {
        if (sample.Tail == null) return;
        string entry = EntryPath(file), temp = entry + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
                stream.Write(Serialize(sample, file, stamp.Size, stamp.Ticks, settings));
            File.Move(temp, entry, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EngineLog.Report("cache campione non scritta " + entry, ex);
            TryDelete(temp);
        }
    }

    /// <summary>Where the organs opened from a package are unpacked, each in its own folder (WholeOrganPack.Unpack).</summary>
    public const string OpenedFolder = "Aperti";

    /// <summary>Where the imports waiting for more archives are kept: never touched by the cache clean-up.</summary>
    public const string ImportsFolder = "Importazioni";

    /// <summary>Deletes the cache of organs not loaded for <paramref name="maxAge"/>.</summary>
    public static void DeleteStale(string root, TimeSpan maxAge, DateTime? now = null)
    {
        try
        {
            if (!Directory.Exists(root)) return;
            var limit = (now ?? DateTime.UtcNow) - maxAge;
            void Check(string dir)
            {
                string marker = Path.Combine(dir, UsedMarker);
                var used = File.Exists(marker) ? File.GetLastWriteTimeUtc(marker) : Directory.GetLastWriteTimeUtc(dir);
                if (used < limit)
                    try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if (name.Equals(ImportsFolder, StringComparison.OrdinalIgnoreCase)) continue;   // half-made imports are not cache
                if (name.Equals(OpenedFolder, StringComparison.OrdinalIgnoreCase))
                {
                    // the organs unpacked there stay (they are what the library opens); only their measures are cache
                    foreach (string organ in Directory.EnumerateDirectories(dir))
                        if (Directory.Exists(Path.Combine(organ, MeasuresFolder))) Check(Path.Combine(organ, MeasuresFolder));
                    continue;
                }
                // Only the folders the cache itself makes (11 Nov 2026): the root is the «Organi» folder of the library, and
                // an organ the user keeps there in its own folder was deleted with its samples after 60 days
                if (IsHashName(name)) Check(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The name <see cref="OrganFolder"/> gives the cache of an organ kept in its own folder: 16 hex digits.</summary>
    private static bool IsHashName(string name) => name.Length == 16 && name.All(Uri.IsHexDigit);

    /// <summary>The measures of an organ opened from a package live inside its own folder: they go with it.</summary>
    private const string MeasuresFolder = "misure";

    /// <summary>
    /// The folder of one organ inside the cache root (where its samples and its measures are kept): inside its own folder of
    /// <see cref="OpenedFolder"/> for an organ opened from a package (8 Nov 2026, user: no litter; before, a hex-named folder
    /// beside the packages stayed behind when the organ was deleted), else a folder named by a hash of its path.
    /// </summary>
    public static string OrganFolder(string root, string organPath)
    {
        string full = Path.GetFullPath(organPath);
        string opened = Path.Combine(Path.GetFullPath(root), OpenedFolder) + Path.DirectorySeparatorChar;
        if (full.StartsWith(opened, StringComparison.OrdinalIgnoreCase))
        {
            string rest = full[opened.Length..];
            int cut = rest.IndexOf(Path.DirectorySeparatorChar);
            if (cut > 0) return Path.Combine(opened, rest[..cut], MeasuresFolder);
        }
        return Path.Combine(root, Hash(full));
    }

    /// <summary>
    /// The hash-named folders directly in the cache root (the measures of a package's organ were kept so before 8 Nov 2026):
    /// they are only measures, made again at the next load. Returns how many were removed.
    /// </summary>
    public static int RemoveHashFolders(string root)
    {
        int removed = 0;
        try
        {
            if (!Directory.Exists(root)) return 0;
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if (!IsHashName(name)) continue;
                try { Directory.Delete(dir, true); removed++; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>
    /// Takes away what nothing uses any more: the unpacked folder of an organ whose package is gone, and the empty
    /// <see cref="ImportsFolder"/>. Quick: run it in the background at start and after a delete.
    /// </summary>
    public static void Tidy(string root)
    {
        try
        {
            string opened = Path.Combine(root, OpenedFolder);
            if (Directory.Exists(opened))
                foreach (string dir in Directory.EnumerateDirectories(opened))
                {
                    string marker = Path.Combine(dir, WholeOrganPack.MarkerName);
                    if (!File.Exists(marker)) continue;
                    string text = File.ReadAllText(marker);
                    int bar = text.LastIndexOf('|');
                    string package = bar > 0 ? text[..bar] : text;
                    if (!File.Exists(package))
                        try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            string imports = Path.Combine(root, ImportsFolder);
            if (Directory.Exists(imports) && !Directory.EnumerateFileSystemEntries(imports).Any())
                try { Directory.Delete(imports); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string EntryPath(string file) => Path.Combine(_folder, Hash(file) + ".rpc");

    /// <summary>Bytes a folder takes on disk, with everything inside it.</summary>
    public static long SizeOnDisk(string root)
    {
        try
        {
            return Directory.Exists(root) ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Bytes one organ's cache takes on disk.</summary>
    public static long SizeOnDisk(string root, string organPath) => SizeOnDisk(OrganFolder(root, organPath));

    /// <summary>Empties the cache of every organ; what is locked stays.</summary>
    public static void Clear(string root) => DeleteStale(root, TimeSpan.Zero, DateTime.UtcNow.AddDays(1));

    /// <summary>Empties the cache of one organ (its samples and its measures); what is locked stays.</summary>
    public static void Clear(string root, string organPath)
    {
        try
        {
            string dir = OrganFolder(root, organPath);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Hash(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())), 0, 8);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void WriteKey(BinaryWriter w, string file, long size, long ticks, Settings s)
    {
        w.Write(file.ToLowerInvariant());
        w.Write(size);
        w.Write(ticks);
        w.Write(s.BitrateKbps);
        w.Write(s.Mono);
        w.Write(s.FullResolution);
        w.Write(s.ReleaseOnly);
        w.Write(SampleCompression.HeadSeconds);
        w.Write(SampleCompression.MinTailSeconds);
        w.Write(OpusTail.Overlap);
    }

    internal static byte[] Serialize(SampleData d, string file, long size, long ticks, Settings s)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(Version);
            WriteKey(w, file, size, ticks, s);
            w.Write(d.Channels);
            w.Write(d.SampleRate);
            w.Write(d.CuePoint);
            w.Write(d.MidiUnityNote);
            w.Write(d.MidiPitchFraction);
            w.Write(d.Loops.Count);
            foreach (var l in d.Loops) { w.Write(l.Start); w.Write(l.End); }
            var (amp, der, peak) = d.Levels;
            w.Write(amp); w.Write(der); w.Write(peak);
            w.Write(d.Data.Length);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(d.Data.AsSpan()));
            w.Write(d.Low != null);
            if (d.Low != null) w.Write(d.Low);
            d.Tail!.Write(w);
        }
        uint crc = Crc32(ms.GetBuffer().AsSpan(0, (int)ms.Length));
        ms.Write(BitConverter.GetBytes(crc));
        return ms.ToArray();
    }

    internal static SampleData? Parse(byte[] bytes, string file, long size, long ticks, Settings expected)
    {
        if (bytes.Length < 12) return null;
        int body = bytes.Length - 4;
        if (Crc32(bytes.AsSpan(0, body)) != BitConverter.ToUInt32(bytes, body)) return null;

        using var ms = new MemoryStream(bytes, 0, body);
        using var r = new BinaryReader(ms, Encoding.UTF8);
        if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) return null;

        // The key written must be byte-identical to the key expected now
        using (var expectedKey = new MemoryStream())
        {
            using (var kw = new BinaryWriter(expectedKey, Encoding.UTF8, leaveOpen: true)) WriteKey(kw, file, size, ticks, expected);
            long start = ms.Position;
            var key = expectedKey.ToArray();
            if (start + key.Length > body || !bytes.AsSpan((int)start, key.Length).SequenceEqual(key)) return null;
            ms.Position = start + key.Length;
        }

        int channels = r.ReadInt32(), rate = r.ReadInt32(), cue = r.ReadInt32(), unity = r.ReadInt32();
        double fraction = r.ReadDouble();
        int loopCount = r.ReadInt32();
        if (channels is not (1 or 2) || rate <= 0 || loopCount < 0 || loopCount * 8L > body - ms.Position) return null;
        var loops = new List<SampleLoop>(loopCount);
        for (int i = 0; i < loopCount; i++) loops.Add(new SampleLoop(r.ReadInt32(), r.ReadInt32()));
        var levels = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

        int dataLength = r.ReadInt32();
        if (dataLength <= 0 || dataLength % channels != 0 || dataLength * 2L > body - ms.Position) return null;
        // Made before 11 Dec 2026: a release file cut before its cue point, where its release starts (OrganLoader.RawFramesToKeep)
        if (dataLength / channels <= cue) return null;
        var data = SampleMemory.Shorts(dataLength);
        var raw = r.ReadBytes(dataLength * 2);
        if (raw.Length != dataLength * 2) return null;
        Buffer.BlockCopy(raw, 0, data, 0, raw.Length);

        byte[]? low = null;
        if (r.ReadBoolean())
        {
            if (dataLength > body - ms.Position) return null;
            low = r.ReadBytes(dataLength);
            if (low.Length != dataLength) return null;
        }

        var tail = OpusTail.Read(r);
        if (ms.Position != body || tail.Channels != channels || tail.RawFrames != dataLength / channels) return null;

        return new SampleData
        {
            Data = data,
            Low = low,
            Channels = channels,
            SampleRate = rate,
            Loops = loops,
            CuePoint = cue,
            MidiUnityNote = unity,
            MidiPitchFraction = fraction,
            Tail = tail,
            PresetLevels = levels,
        };
    }

    private static readonly uint[] CrcTable = BuildTable();

    private static uint[] BuildTable()
    {
        // Slicing-by-8: eight tables, eight bytes per step
        var t = new uint[8 * 256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        for (int i = 256; i < t.Length; i++) t[i] = (t[i - 256] >> 8) ^ t[t[i - 256] & 0xFF];
        return t;
    }

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        var t = CrcTable;
        uint c = 0xFFFFFFFFu;
        while (data.Length >= 8)
        {
            uint low = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data) ^ c;
            uint high = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            c = t[7 * 256 + (low & 0xFF)] ^ t[6 * 256 + ((low >> 8) & 0xFF)] ^ t[5 * 256 + ((low >> 16) & 0xFF)] ^ t[4 * 256 + (low >> 24)]
              ^ t[3 * 256 + (high & 0xFF)] ^ t[2 * 256 + ((high >> 8) & 0xFF)] ^ t[256 + ((high >> 16) & 0xFF)] ^ t[high >> 24];
            data = data[8..];
        }
        foreach (byte b in data) c = t[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }
}
