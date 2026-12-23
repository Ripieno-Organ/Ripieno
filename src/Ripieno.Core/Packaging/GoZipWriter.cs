using System.Buffers.Binary;
using System.Text;

namespace Ripieno.Core.Packaging;

/// <summary>
/// Writes a ZIP the way GrandOrgue's own GOArchiveWriter.cpp does, so GOArchiveReader.cpp reads
/// it without a single log line: every entry STORED, flag 0x0800 (UTF-8 name) and nothing else,
/// version 45, ZIP64 extra field in both headers with the 32-bit fields set to 0xFFFFFFFF,
/// CRC in the local header (no data descriptor: flag bit 3 is refused), internal and external
/// attributes 0, ZIP64 end record + locator + classic end record with 0xFFFF/0xFFFFFFFF.
/// Entries are streamed from disk: the local header is written first and its CRC patched once
/// the data is copied, so a multi-GB sample never sits in memory.
/// </summary>
public sealed class GoZipWriter : IDisposable
{
    private const uint LocalHeaderSignature = 0x04034b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint End64RecordSignature = 0x06064b50;
    private const uint End64LocatorSignature = 0x07064b50;
    private const uint EndRecordSignature = 0x06054b50;
    private const ushort Zip64Version = 45;      // ZIP_ZIP64_VERSION
    private const ushort Utf8NameFlag = 0x0800;
    private const int LocalHeaderSize = 30;
    private const int LocalZip64ExtraSize = 20;  // GOZipLocal64ExtendHeader
    private const int CentralHeaderSize = 46;
    private const int CentralZip64ExtraSize = 28; // GOZipCentral64ExtendHeader
    private const int CopyBufferSize = 1 << 20;

    private readonly FileStream _out;
    private readonly MemoryStream _central = new();
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private long _entries;
    private bool _finished;

    public GoZipWriter(string path)
    {
        _out = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16);
    }

    public long EntryCount => _entries;

    /// <summary>Adds an in-memory entry (organ definition, index).</summary>
    public void AddBytes(string name, ReadOnlySpan<byte> content, DateTime lastWrite)
    {
        long offset = BeginEntry(name, content.Length, lastWrite, out byte[] nameBytes, out ushort time, out ushort date);
        _out.Write(content);
        EndEntry(offset, nameBytes, content.Length, Crc32.Compute(content), time, date);
    }

    /// <summary>
    /// Streams a file into the archive. <paramref name="onBytes"/> receives the count of each
    /// chunk copied, for progress reporting.
    /// </summary>
    public void AddFile(string name, string sourcePath, Action<long>? onBytes, CancellationToken ct)
    {
        var info = new FileInfo(sourcePath);
        long size = info.Length;
        long offset = BeginEntry(name, size, info.LastWriteTime, out byte[] nameBytes, out ushort time, out ushort date);

        uint crc = 0;
        long copied = 0;
        byte[] buffer = new byte[CopyBufferSize];
        using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                   CopyBufferSize, FileOptions.SequentialScan))
        {
            int n;
            while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                crc = Crc32.Append(crc, buffer.AsSpan(0, n));
                _out.Write(buffer, 0, n);
                copied += n;
                onBytes?.Invoke(n);
            }
        }
        if (copied != size)
            throw new IOException($"Il file {sourcePath} è cambiato durante la copia ({copied} byte invece di {size}).");

        EndEntry(offset, nameBytes, size, crc, time, date);
    }

    /// <summary>Writes the central directory and the end records, then closes the file.</summary>
    public void Finish()
    {
        if (_finished) return;
        long directoryOffset = _out.Position;
        _central.Position = 0;
        _central.CopyTo(_out);
        long directorySize = _central.Length;

        long end64Offset = _out.Position;
        Span<byte> b = stackalloc byte[56 + 20 + 22];
        // ZIP64 end of central directory record (GOZipEnd64Record, 56 bytes)
        BinaryPrimitives.WriteUInt32LittleEndian(b[0..], End64RecordSignature);
        BinaryPrimitives.WriteUInt64LittleEndian(b[4..], 56 - 12);
        BinaryPrimitives.WriteUInt16LittleEndian(b[12..], Zip64Version);
        BinaryPrimitives.WriteUInt16LittleEndian(b[14..], Zip64Version);
        BinaryPrimitives.WriteUInt32LittleEndian(b[16..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(b[20..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(b[24..], (ulong)_entries);
        BinaryPrimitives.WriteUInt64LittleEndian(b[32..], (ulong)_entries);
        BinaryPrimitives.WriteUInt64LittleEndian(b[40..], (ulong)directorySize);
        BinaryPrimitives.WriteUInt64LittleEndian(b[48..], (ulong)directoryOffset);
        // ZIP64 locator (GOZipEnd64Locator, 20 bytes)
        BinaryPrimitives.WriteUInt32LittleEndian(b[56..], End64LocatorSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(b[60..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(b[64..], (ulong)end64Offset);
        BinaryPrimitives.WriteUInt32LittleEndian(b[72..], 1);
        // Classic end record (GOZipEndRecord, 22 bytes), every value deferred to ZIP64
        BinaryPrimitives.WriteUInt32LittleEndian(b[76..], EndRecordSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(b[80..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(b[82..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(b[84..], 0xFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(b[86..], 0xFFFF);
        BinaryPrimitives.WriteUInt32LittleEndian(b[88..], 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt32LittleEndian(b[92..], 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(b[96..], 0);
        _out.Write(b);
        _out.Flush(true);
        _out.Dispose();
        _finished = true;
    }

    public void Dispose()
    {
        if (!_finished) _out.Dispose();
        _central.Dispose();
    }

    // ------------------------------------------------------------------ entries

    private long BeginEntry(string name, long size, DateTime lastWrite,
        out byte[] nameBytes, out ushort time, out ushort date)
    {
        if (_finished) throw new InvalidOperationException("Archivio già chiuso.");
        name = name.Replace('\\', '/');
        ValidateName(name);
        if (!_names.Add(name))
            throw new InvalidOperationException($"Il file '{name}' compare due volte nel pacchetto.");

        nameBytes = Encoding.UTF8.GetBytes(name);
        if (nameBytes.Length > ushort.MaxValue)
            throw new InvalidOperationException($"Nome troppo lungo: {name}");
        (time, date) = ToDosDateTime(lastWrite);

        long offset = _out.Position;
        Span<byte> h = stackalloc byte[LocalHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..], LocalHeaderSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(h[4..], Zip64Version);
        BinaryPrimitives.WriteUInt16LittleEndian(h[6..], Utf8NameFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(h[8..], 0); // stored
        BinaryPrimitives.WriteUInt16LittleEndian(h[10..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(h[12..], date);
        BinaryPrimitives.WriteUInt32LittleEndian(h[14..], 0); // CRC, patched in EndEntry
        BinaryPrimitives.WriteUInt32LittleEndian(h[18..], 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt32LittleEndian(h[22..], 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(h[26..], (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(h[28..], LocalZip64ExtraSize);
        _out.Write(h);
        _out.Write(nameBytes);

        Span<byte> x = stackalloc byte[LocalZip64ExtraSize];
        BinaryPrimitives.WriteUInt16LittleEndian(x[0..], 0x0001);
        BinaryPrimitives.WriteUInt16LittleEndian(x[2..], LocalZip64ExtraSize - 4);
        BinaryPrimitives.WriteUInt64LittleEndian(x[4..], (ulong)size);  // uncompressed
        BinaryPrimitives.WriteUInt64LittleEndian(x[12..], (ulong)size); // compressed
        _out.Write(x);
        return offset;
    }

    private void EndEntry(long offset, byte[] nameBytes, long size, uint crc, ushort time, ushort date)
    {
        long end = _out.Position;
        Span<byte> c = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(c, crc);
        _out.Position = offset + 14;
        _out.Write(c);
        _out.Position = end;

        Span<byte> h = stackalloc byte[CentralHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..], CentralHeaderSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(h[4..], Zip64Version); // creator
        BinaryPrimitives.WriteUInt16LittleEndian(h[6..], Zip64Version); // extract
        BinaryPrimitives.WriteUInt16LittleEndian(h[8..], Utf8NameFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(h[10..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(h[12..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(h[14..], date);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], crc);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(h[28..], (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(h[30..], CentralZip64ExtraSize);
        BinaryPrimitives.WriteUInt16LittleEndian(h[32..], 0); // comment
        BinaryPrimitives.WriteUInt16LittleEndian(h[34..], 0); // disk
        BinaryPrimitives.WriteUInt16LittleEndian(h[36..], 0); // internal attributes (GO: must be 0)
        BinaryPrimitives.WriteUInt32LittleEndian(h[38..], 0); // external attributes
        BinaryPrimitives.WriteUInt32LittleEndian(h[42..], 0xFFFFFFFF);
        _central.Write(h);
        _central.Write(nameBytes);

        Span<byte> x = stackalloc byte[CentralZip64ExtraSize];
        BinaryPrimitives.WriteUInt16LittleEndian(x[0..], 0x0001);
        BinaryPrimitives.WriteUInt16LittleEndian(x[2..], CentralZip64ExtraSize - 4);
        BinaryPrimitives.WriteUInt64LittleEndian(x[4..], (ulong)size);
        BinaryPrimitives.WriteUInt64LittleEndian(x[12..], (ulong)size);
        BinaryPrimitives.WriteUInt64LittleEndian(x[20..], (ulong)offset);
        _central.Write(x);
        _entries++;
    }

    /// <summary>The path rules of GOArchiveReader::ReadFileRecord (a refused name fails the whole package).</summary>
    public static void ValidateName(string name)
    {
        bool bad = name.Length == 0
            || name.Contains('\\')
            || name[0] == '/'
            || (name.Length >= 3 && char.IsLetter(name[0]) && name[1] == ':' && name[2] == '/')
            || name.Contains("//")
            || name.EndsWith('/')
            || name.Split('/').Any(s => s == "." || s == "..");
        if (bad)
            throw new InvalidOperationException($"Nome non valido per un pacchetto GrandOrgue: '{name}'");
    }

    private static (ushort time, ushort date) ToDosDateTime(DateTime t)
    {
        if (t.Year < 1980) t = new DateTime(1980, 1, 1);
        if (t.Year > 2107) t = new DateTime(2107, 12, 31, 23, 59, 58);
        ushort time = (ushort)((t.Hour << 11) | (t.Minute << 5) | (t.Second / 2));
        ushort date = (ushort)(((t.Year - 1980) << 9) | (t.Month << 5) | t.Day);
        return (time, date);
    }
}
