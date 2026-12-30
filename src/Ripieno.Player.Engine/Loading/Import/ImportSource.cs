using System.IO.Compression;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>A file inside a source: its path there ('/' or '\'), size, last write time (UTC ticks, 0 unknown), index.</summary>
public sealed record ImportEntry(string Path, long Size, long Ticks, int Index);

/// <summary>
/// Where «Carica nuovo organo» takes an organ's files from: a folder on disk, a zip (.orgue, .zip, a zipped .organ), or an
/// archive 7-Zip opens (.rar, .7z, Hauptwerk's .CompressedArchive). Files are handed over one by one, in the source's own
/// order, as bytes in memory.
/// </summary>
public abstract class ImportSource : IDisposable
{
    /// <summary>The file the user chose.</summary>
    public required string FilePath { get; init; }

    /// <summary>
    /// The file name shown while importing. A synthesized organ is read from the .organ unpacked in the work folder, but the user
    /// chose its .ripienoSintesi (19 Nov 2026: «perchè .organ il file, si confonde con GrandOrgue»): that one is named.
    /// </summary>
    public string? ShownFile { get; init; }

    public string ShownName => ShownFile ?? Path.GetFileName(FilePath);

    /// <summary>True when the samples are made from data (a .ripienoSintesi), not read: the import then says it generates them.</summary>
    public bool Synthesized { get; init; }

    /// <summary>What <paramref name="entry"/> is made for, shown while it is made: the rank of a synthesized pipe; null otherwise.</summary>
    public virtual string? Making(ImportEntry entry) => null;

    /// <summary>Every file of the source (a folder lists only what <see cref="FolderSource.Want"/> asked).</summary>
    public abstract IReadOnlyList<ImportEntry> Entries { get; }

    /// <summary>
    /// Hands each of <paramref name="wanted"/> to <paramref name="got"/> (bytes, or null when it could not be read); with
    /// <paramref name="toFile"/> a file is written to that stream instead (bytes null). Returns what went wrong.
    /// </summary>
    public abstract IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?> got,
        Func<ImportEntry, Stream?>? toFile, CancellationToken cancel);

    /// <summary>One file in memory (the .organ, the Hauptwerk XML), or null.</summary>
    public byte[]? ReadOne(ImportEntry entry, CancellationToken cancel)
    {
        byte[]? result = null;
        Extract([entry], (_, bytes) => result = bytes, null, cancel);
        return result;
    }

    public virtual void Dispose() { }

    /// <summary>Tests: archives read by SharpCompress even where 7z.dll is (for this async flow only, other tests untouched).</summary>
    internal static readonly AsyncLocal<bool> ManagedOnly = new();

    /// <summary>The source for a file the user chose; null when nothing can open it.</summary>
    /// <param name="listed">While an archive's list of files is read: files so far, volumes opened (see <see cref="SevenZip.Open"/>).</param>
    public static ImportSource? Open(string path, Action<long, int>? listed = null, CancellationToken cancel = default)
    {
        Span<byte> head = stackalloc byte[4];
        using (var f = File.OpenRead(path)) head = head[..f.Read(head)];
        if (head.Length >= 2 && head[0] == 'P' && head[1] == 'K') return new ZipSource(path);
        // 7z.dll on Windows (tried on the real organ archives); SharpCompress, all in .NET, on Linux/macOS or without it
        IArchiveReader? archive = SevenZip.Available && !ManagedOnly.Value ? SevenZip.Open(path, listed, cancel) : ManagedArchive.Open(path, listed, cancel);
        return archive == null ? null : new SevenZipSource(path, archive);
    }

    /// <summary>
    /// What the user is told of a chosen file nothing could open: one that starts as an archive is an archive cut short
    /// (27 Dec 2026: a RAR still being copied was said not to be a RAR), any other is not an archive at all.
    /// </summary>
    public static string WhyNotOpened(string path)
    {
        Span<byte> head = stackalloc byte[6];
        using (var f = File.OpenRead(path)) head = head[..f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
        bool archive = head.StartsWith("PK"u8) || head.StartsWith("Rar!"u8) || head.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C]);
        string name = Path.GetFileName(path);
        return archive
            ? L.F("«{0}» è incompleto o danneggiato. Se lo stai ancora copiando o scaricando, aspetta che finisca e riprova.", name)
            : L.F("Non so aprire «{0}»: non è un organo, un archivio zip, RAR o 7z.", name);
    }

    /// <summary>
    /// Volumes after the first of a split archive (7-Zip opens them from the first one): name.part2.rar, name.r00,
    /// name.7z.002, name.z01. A .part1.rar or .001 is a first volume.
    /// </summary>
    public static bool IsLaterVolume(string path)
    {
        string name = Path.GetFileName(path).ToLowerInvariant();
        var part = System.Text.RegularExpressions.Regex.Match(name, @"\.part0*(\d+)\.rar$");
        if (part.Success) return part.Groups[1].Value != "1";
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"\.(r\d\d|z\d\d)$")) return true;
        var numbered = System.Text.RegularExpressions.Regex.Match(name, @"\.(\d{3})$");
        return numbered.Success && numbered.Groups[1].Value != "001";
    }
}

/// <summary>Files of a folder on disk, for an organ (or a Hauptwerk set) that is installed but not packed yet.</summary>
public sealed class FolderSource : ImportSource
{
    private readonly List<ImportEntry> _entries = [];
    private readonly HashSet<string> _listed = new(StringComparer.OrdinalIgnoreCase);

    public required string Root { get; init; }

    public override IReadOnlyList<ImportEntry> Entries => _entries;

    public override string? Making(ImportEntry entry) =>
        Synthesized ? Ripieno.Core.Synthesis.SynthesizedSamples.RankName(System.IO.Path.Combine(Root, entry.Path)) : null;

    /// <summary>
    /// Makes the source list <paramref name="files"/> (paths relative to <see cref="Root"/>) that exist, and every file
    /// below <paramref name="folders"/> whose extension is in <paramref name="extensions"/>: a folder is never listed whole.
    /// </summary>
    public void Want(IEnumerable<string> files, IEnumerable<string> folders, IReadOnlySet<string> extensions)
    {
        foreach (string f in files) Add(System.IO.Path.Combine(Root, f));
        foreach (string folder in folders)
        {
            string dir = System.IO.Path.Combine(Root, folder);
            if (!Directory.Exists(dir)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (string f in Directory.EnumerateFiles(dir, "*", options))
                if (extensions.Contains(System.IO.Path.GetExtension(f))) Add(f);
        }
    }

    private void Add(string full)
    {
        var info = new FileInfo(full);
        if (!info.Exists)
        {
            // A synthesized organ ships its stop folders with sintesi.json and no WAV: the WAV is made when it is read
            if (Ripieno.Core.Synthesis.SynthesizedSamples.Size(full) is long size)
            {
                string made = System.IO.Path.GetRelativePath(Root, System.IO.Path.GetFullPath(full));
                if (_listed.Add(made)) _entries.Add(new ImportEntry(made, size, Ripieno.Core.Synthesis.SynthesizedSamples.Ticks(full), _entries.Count));
            }
            return;
        }
        string rel = System.IO.Path.GetRelativePath(Root, info.FullName);
        if (_listed.Add(rel)) _entries.Add(new ImportEntry(rel, info.Length, info.LastWriteTimeUtc.Ticks, _entries.Count));
    }

    public override IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?> got,
        Func<ImportEntry, Stream?>? toFile, CancellationToken cancel)
    {
        var errors = new List<string>();
        // Files of a disk are read a few at a time, ahead of the one handed over (25 Dec 2026: with one reader the
        // processors that code the samples waited for the disk); still handed over one by one, in order, on this thread.
        // A synthesized pipe is made, not read: one at a time.
        int readers = Synthesized ? 1 : Readers;
        var ahead = new Queue<(ImportEntry Entry, Task<(byte[]? Bytes, string? Error)> Read)>();
        void HandOver()
        {
            var (e, read) = ahead.Dequeue();
            var (bytes, error) = read.GetAwaiter().GetResult();
            if (error != null) errors.Add(error);
            got(e, bytes);
        }
        foreach (var e in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            if (ahead.Count >= readers) HandOver();
            // (a thread of its own for each read: the pool's threads are the ones coding the samples)
            ahead.Enqueue((e, readers == 1 ? Task.FromResult(Read(e)) : Task.Factory.StartNew(() => Read(e), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        }
        while (ahead.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            HandOver();
        }
        return errors;
    }

    /// <summary>How many files of a folder are read at once.</summary>
    private const int Readers = 4;

    private (byte[]? Bytes, string? Error) Read(ImportEntry e)
    {
        string path = System.IO.Path.Combine(Root, e.Path);
        try { return (File.Exists(path) ? File.ReadAllBytes(path) : Ripieno.Core.Synthesis.SynthesizedSamples.Make(path) ?? File.ReadAllBytes(path), null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, e.Path + ": " + ex.Message); }
    }
}

/// <summary>A zip: GrandOrgue's .orgue (stored entries), a .zip, a .organ that is really a zip. Read by .NET, no 7-Zip needed.</summary>
public sealed class ZipSource : ImportSource
{
    private readonly ZipArchive _zip;
    private readonly List<ImportEntry> _entries = [];

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public ZipSource(string path)
    {
        FilePath = path;
        _zip = ZipFile.OpenRead(path);
        for (int i = 0; i < _zip.Entries.Count; i++)
        {
            var z = _zip.Entries[i];
            if (z.FullName.EndsWith('/') || z.FullName.EndsWith('\\')) continue;
            _entries.Add(new ImportEntry(z.FullName, z.Length, z.LastWriteTime.UtcTicks, i));
        }
    }

    public override IReadOnlyList<ImportEntry> Entries => _entries;

    public override IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?> got,
        Func<ImportEntry, Stream?>? toFile, CancellationToken cancel)
    {
        var errors = new List<string>();
        // In the order they are in the file: a disk (or a network share) reads it straight through
        foreach (var e in wanted.OrderBy(e => e.Index))
        {
            cancel.ThrowIfCancellationRequested();
            byte[]? bytes = null;
            try
            {
                using var input = _zip.Entries[e.Index].Open();
                var file = toFile?.Invoke(e);
                if (file != null)
                {
                    using (file) input.CopyTo(file);
                }
                else
                {
                    bytes = new byte[e.Size];
                    input.ReadExactly(bytes);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(e.Path + ": " + ex.Message);
                bytes = null;
            }
            got(e, bytes);
        }
        return errors;
    }

    public override void Dispose() => _zip.Dispose();
}

/// <summary>An archive 7-Zip (or, without 7z.dll, SharpCompress) opens, with all its volumes.</summary>
public sealed class SevenZipSource : ImportSource
{
    private readonly IArchiveReader _archive;

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    internal SevenZipSource(string path, IArchiveReader archive)
    {
        FilePath = path;
        _archive = archive;
    }

    public override IReadOnlyList<ImportEntry> Entries => _archive.Entries;

    /// <summary>The other volumes 7-Zip opened (shown to the user, so a missing one is noticed).</summary>
    public IReadOnlyList<string> Volumes => _archive.Volumes;

    public override IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?> got,
        Func<ImportEntry, Stream?>? toFile, CancellationToken cancel) =>
        _archive.Extract(wanted, (e, bytes, ok) => got(e, ok ? bytes : null), toFile, cancel);

    public override void Dispose() => _archive.Dispose();
}
