using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>What «Carica nuovo organo» needs of an archive: its files, its volumes, the files extracted in archive order.</summary>
internal interface IArchiveReader : IDisposable
{
    string Format { get; }
    IReadOnlyList<ImportEntry> Entries { get; }

    /// <summary>The volumes opened besides the first one.</summary>
    IReadOnlyList<string> Volumes { get; }

    /// <summary>
    /// Extracts <paramref name="wanted"/> in archive order, each file handed to <paramref name="got"/> once whole (bytes,
    /// read whole); <paramref name="target"/> gives a stream to write a file into instead of memory (bytes then null).
    /// Returns the files that could not be extracted, with the reason.
    /// </summary>
    IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?, bool> got,
        Func<ImportEntry, Stream?>? target, CancellationToken cancel);
}

/// <summary>
/// RAR (RAR5 too), 7z and tar read by SharpCompress, all in .NET (20 Nov 2026): the archives of «Carica nuovo organo» on
/// Linux and macOS, where 7z.dll cannot run, and on Windows when 7z.dll is missing. Same rule as <see cref="SevenZip"/>:
/// file by file into memory, nothing extracted to disk. Volumes (.part2.rar, .r00…) are found by SharpCompress from the
/// first one; a file split by hand (.7z.001, .002…) is read as one stream.
/// </summary>
internal sealed class ManagedArchive : IArchiveReader
{
    private readonly IArchive _archive;
    private readonly Stream? _joined;

    public string Format { get; }
    public IReadOnlyList<ImportEntry> Entries { get; }
    public IReadOnlyList<string> Volumes { get; }

    private ManagedArchive(IArchive archive, Stream? joined, IReadOnlyList<string> volumes, IReadOnlyList<ImportEntry> entries)
    {
        _archive = archive;
        _joined = joined;
        Volumes = volumes;
        Entries = entries;
        Format = archive.Type.ToString().ToLowerInvariant();
    }

    /// <summary>The archive, or null when SharpCompress does not know its format. Throws when it asks for a password.</summary>
    public static ManagedArchive? Open(string path, Action<long, int>? listed = null, CancellationToken cancel = default)
    {
        IArchive? archive = null;
        Stream? joined = null;
        List<string> volumes = [];
        try
        {
            if (SevenZip.IsSplitByHand(path))
            {
                joined = SevenZip.OpenVolumes(path);
                archive = ArchiveFactory.OpenArchive(joined, new ReaderOptions { LeaveStreamOpen = true });
            }
            else
            {
                var parts = ArchiveFactory.GetFileParts(new FileInfo(path)).ToList();
                if (parts.Count == 0) parts.Add(new FileInfo(path));
                volumes = parts.Skip(1).Select(p => p.FullName).ToList();
                archive = parts.Count > 1 ? ArchiveFactory.OpenArchive(parts, new ReaderOptions()) : ArchiveFactory.OpenArchive(parts[0], new ReaderOptions());
            }
            if (archive.IsEncrypted) throw new InvalidDataException(L.T("L'archivio è protetto da una password: Ripieno non lo può aprire.") + " " + path);

            var entries = new List<ImportEntry>();
            int index = 0;
            foreach (var e in archive.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                int i = index++;
                if (e.IsDirectory || string.IsNullOrEmpty(e.Key)) continue;
                if (e.IsEncrypted) throw new InvalidDataException(L.T("L'archivio è protetto da una password: Ripieno non lo può aprire.") + " " + path);
                long ticks = e.LastModifiedTime is DateTime t ? t.ToUniversalTime().Ticks : 0;
                entries.Add(new ImportEntry(e.Key, e.Size, ticks, i));
                if (entries.Count % 500 == 0) listed?.Invoke(entries.Count, volumes.Count + 1);
            }
            listed?.Invoke(entries.Count, volumes.Count + 1);
            var result = new ManagedArchive(archive, joined, volumes, entries);
            archive = null;
            joined = null;
            return result;
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException(L.T("L'archivio è protetto da una password: Ripieno non lo può aprire.") + " " + path);
        }
        catch (IncompleteArchiveException)
        {
            throw new InvalidDataException(L.T("L'archivio è incompleto: manca uno dei suoi volumi.") + " " + path);
        }
        catch (Exception ex) when (ex is SharpCompressException or InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
        {
            return null;   // not an archive SharpCompress reads
        }
        finally
        {
            archive?.Dispose();
            joined?.Dispose();
        }
    }

    public IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?, bool> got,
        Func<ImportEntry, Stream?>? target, CancellationToken cancel)
    {
        var errors = new List<string>();
        if (wanted.Count == 0) return errors;
        var byIndex = wanted.ToDictionary(e => e.Index);
        if (_archive.IsSolid || _archive.Type == ArchiveType.SevenZip)
            ExtractInOnePass(byIndex, got, target, cancel, errors);
        else
            ExtractOneByOne(byIndex, got, target, cancel, errors);
        return errors;
    }

    /// <summary>
    /// A solid archive (and any 7z) is decoded once from the start: asking file by file would decode the block of every
    /// file again from its beginning. The reader goes through the files in the order of <see cref="Entries"/>.
    /// </summary>
    private void ExtractInOnePass(Dictionary<int, ImportEntry> byIndex, Action<ImportEntry, byte[]?, bool> got,
        Func<ImportEntry, Stream?>? target, CancellationToken cancel, List<string> errors)
    {
        int left = byIndex.Count, index = 0;
        using var reader = _archive.ExtractAllEntries();
        try
        {
            while (left > 0 && reader.MoveToNextEntry())
            {
                cancel.ThrowIfCancellationRequested();
                int i = index++;
                if (reader.Entry.IsDirectory || !byIndex.Remove(i, out var entry)) continue;
                left--;
                Deliver(entry, stream => reader.WriteEntryTo(stream), got, target, cancel, errors);
            }
        }
        catch (Exception ex) when (ex is IOException or SharpCompressException or InvalidDataException or InvalidOperationException)
        {
            errors.Add(L.F("archivio interrotto: {0}", ex.Message));
        }
        foreach (var missing in byIndex.Values)
        {
            errors.Add(missing.Path + ": " + L.T("non estratto (archivio troncato o danneggiato?)"));
            got(missing, null, false);
        }
    }

    private void ExtractOneByOne(Dictionary<int, ImportEntry> byIndex, Action<ImportEntry, byte[]?, bool> got,
        Func<ImportEntry, Stream?>? target, CancellationToken cancel, List<string> errors)
    {
        int index = 0;
        foreach (var e in _archive.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            int i = index++;
            if (!byIndex.Remove(i, out var entry)) continue;
            Deliver(entry, stream => { using var from = e.OpenEntryStream(); from.CopyTo(stream, 1 << 16); }, got, target, cancel, errors);
            if (byIndex.Count == 0) break;
        }
    }

    /// <summary>One file into memory (or its target stream), then to <paramref name="got"/>; a broken file is an error, not a stop.</summary>
    private static void Deliver(ImportEntry entry, Action<Stream> write, Action<ImportEntry, byte[]?, bool> got,
        Func<ImportEntry, Stream?>? target, CancellationToken cancel, List<string> errors)
    {
        var file = target?.Invoke(entry);
        var memory = file == null ? new MemoryStream((int)Math.Clamp(entry.Size, 0, int.MaxValue / 2)) : null;
        try
        {
            write(new CancellableStream(file ?? memory!, cancel));
            if (memory == null) { file!.Flush(); got(entry, null, true); }
            else got(entry, memory.Length == memory.Capacity ? memory.GetBuffer() : memory.ToArray(), true);
        }
        catch (Exception ex) when (ex is IOException or SharpCompressException or InvalidDataException or NotSupportedException)
        {
            errors.Add(entry.Path + ": " + ex.Message);
            got(entry, null, false);
        }
        finally
        {
            file?.Dispose();
            memory?.Dispose();
        }
    }

    public void Dispose()
    {
        _archive.Dispose();
        _joined?.Dispose();
    }

    /// <summary>The stream a file is written into, stopping at «Annulla» even in the middle of a big file.</summary>
    private sealed class CancellableStream(Stream inner, CancellationToken cancel) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            cancel.ThrowIfCancellationRequested();
            inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            cancel.ThrowIfCancellationRequested();
            inner.Write(buffer);
        }
    }
}
