using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>
/// The archives 7-Zip opens (RAR, RAR5, 7z, zip, Hauptwerk's .CompressedArchive…) read through its own 7z.dll, file by file
/// into memory: «Carica nuovo organo» (7 Nov 2026, user: "mettere in ripieno il 7zip e usarlo per decomprimere gli organi in
/// memoria") never extracts a sample to disk. 7z.dll (LGPL + unRAR restriction, 7-Zip by Igor Pavlov) ships beside Ripieno;
/// the 7-Zip installed in Program Files is used when it is missing. Volumes (.part2.rar, .r00, .7z.002…) are found by 7-Zip
/// itself through <see cref="OpenCallback"/>, so opening the first volume opens the whole set.
/// </summary>
public static class SevenZip
{
    private const string Prefix = "23170F69-40C1-278A-";

    /// <summary>Handlers tried in turn: each checks the signature, so the extension does not matter.</summary>
    private static readonly (string Name, byte Id)[] Formats = [("rar5", 0xCC), ("rar", 0x03), ("7z", 0x07), ("zip", 0x01), ("cab", 0x08), ("tar", 0xEE)];

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateObjectFunc(ref Guid clsid, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? result);

    private static readonly Lazy<CreateObjectFunc?> Create = new(Load);
    private static string? _loadedFrom;

    /// <summary>Where 7z.dll was found, or null when there is none.</summary>
    public static string? DllPath => Create.Value != null ? _loadedFrom : null;

    public static bool Available => Create.Value != null;

    private static CreateObjectFunc? Load()
    {
        // Linux/macOS: 7z.dll is Windows code and its interfaces are COM ones, which .NET calls only on Windows
        if (!OperatingSystem.IsWindows()) return null;
        string[] places =
        [
            Path.Combine(AppContext.BaseDirectory, "7z.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.dll"),
        ];
        foreach (string place in places)
        {
            if (!File.Exists(place)) continue;
            try
            {
                var lib = NativeLibrary.Load(place);
                if (!NativeLibrary.TryGetExport(lib, "CreateObject", out var proc)) continue;
                _loadedFrom = place;
                return Marshal.GetDelegateForFunctionPointer<CreateObjectFunc>(proc);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                EngineLog.Report("7z.dll non caricata " + place, ex);
            }
        }
        return null;
    }

    /// <summary>
    /// Opens an archive (its first volume): null when no handler recognises it. Throws when 7z.dll is missing or the archive
    /// asks for a password.
    /// </summary>
    /// <param name="listed">While the list of files is read: files listed so far and volumes opened (11 Nov 2026, user: a RAR in 4
    /// volumes of 4 GB on the server stayed 2 minutes on «Apro i file scelti…» and looked stuck: an old RAR has a header before
    /// every file, so listing 14000 files is 14000 seeks over the network).</param>
    /// <param name="cancel">«Annulla» stops the listing at once (14 Nov 2026, user: «se premo annulla deve annullare subito»: the
    /// 8 volumes of Buckeburg on the server went on being listed for minutes after it).</param>
    internal static Archive? Open(string path, Action<long, int>? listed = null, CancellationToken cancel = default)
    {
        var create = Create.Value ?? throw new InvalidOperationException(L.T("Manca 7z.dll: Ripieno non può aprire archivi RAR o 7z."));
        var iid = new Guid(Prefix + "0000-000600600000");
        foreach (var (name, id) in Formats)
        {
            var clsid = new Guid($"{Prefix}1000-000110{id:X2}0000");
            if (create(ref clsid, ref iid, out object? obj) != 0 || obj is not IInArchive archive) continue;
            cancel.ThrowIfCancellationRequested();
            var callback = new OpenCallback(path) { Listed = listed, Cancel = cancel };
            var stream = new InStream(OpenVolumes(path));
            ulong check = 1 << 22;
            int hr = archive.Open(stream, ref check, callback);
            if (hr == 0)
            {
                var opened = new Archive(archive, callback, stream, name);
                if (!opened.EndsEarly) return opened;
                // 7-Zip opens an archive cut short and lists what it finds: said as SharpCompress says it, so that the
                // user hears «incompleto» on every system and not «no organ in these files» (27 Dec 2026)
                opened.Dispose();
                throw new EndOfStreamException(path);
            }
            stream.Dispose();
            callback.Dispose();
            try { archive.Close(); } catch (COMException) { }
            if (OperatingSystem.IsWindows()) Marshal.ReleaseComObject(archive);
            // Aborted by «Annulla»: no other format is tried (each would read the volumes again)
            cancel.ThrowIfCancellationRequested();
            if (callback.PasswordAsked) throw new InvalidDataException(L.T("L'archivio è protetto da una password: Ripieno non lo può aprire.") + " " + path);
        }
        return null;
    }

    /// <summary>
    /// The archive as one stream: a file split by 7-Zip or by hand (name.7z.001, name.002…) is its numbered parts one after
    /// the other (7-Zip itself does the same in its «Split» handler); any other archive is its file.
    /// </summary>
    internal static Stream OpenVolumes(string path)
    {
        var m = System.Text.RegularExpressions.Regex.Match(path, @"^(.*\.)(\d{3})$");
        if (!m.Success || m.Groups[2].Value != "001") return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var parts = new List<string>();
        for (int n = 1; File.Exists($"{m.Groups[1].Value}{n:D3}"); n++) parts.Add($"{m.Groups[1].Value}{n:D3}");
        return new ConcatStream(parts);
    }

    /// <summary>Several files read as one, seekable.</summary>
    private sealed class ConcatStream : Stream
    {
        private readonly FileStream[] _parts;
        private readonly long[] _starts;
        private long _position;

        public ConcatStream(IReadOnlyList<string> files)
        {
            _parts = files.Select(f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)).ToArray();
            _starts = new long[_parts.Length + 1];
            for (int i = 0; i < _parts.Length; i++) _starts[i + 1] = _starts[i] + _parts[i].Length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _starts[^1];
        public override long Position { get => _position; set => _position = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (count > 0 && _position < Length)
            {
                int i = Array.BinarySearch(_starts, _position);
                if (i < 0) i = ~i - 1;
                if (i >= _parts.Length) break;
                var part = _parts[i];
                part.Position = _position - _starts[i];
                int n = part.Read(buffer, offset, (int)Math.Min(count, _starts[i + 1] - _position));
                if (n <= 0) break;
                total += n; offset += n; count -= n; _position += n;
            }
            return total;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            _position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => Length + offset };

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var p in _parts) p.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>The first part of a file split by 7-Zip or by hand (name.7z.001): read as its parts one after the other.</summary>
    internal static bool IsSplitByHand(string path) => path.EndsWith(".001", StringComparison.Ordinal);

    /// <summary>The files of an archive as 7-Zip lists them (directories left out).</summary>
    internal sealed class Archive : IArchiveReader
    {
        private readonly IInArchive _archive;
        private readonly OpenCallback _volumes;
        private readonly InStream _stream;

        public string Format { get; }

        public IReadOnlyList<ImportEntry> Entries { get; }

        internal Archive(IInArchive archive, OpenCallback volumes, InStream stream, string format)
        {
            _archive = archive;
            _volumes = volumes;
            _stream = stream;
            Format = format;
            var entries = new List<ImportEntry>();
            archive.GetNumberOfItems(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (Property(i, PropId.IsDir) is true) continue;
                string? name = Property(i, PropId.Path) as string;
                if (string.IsNullOrEmpty(name)) continue;
                long size = Property(i, PropId.Size) is ulong s ? (long)s : 0;
                long ticks = Property(i, PropId.MTime) is DateTime t ? t.Ticks : 0;
                entries.Add(new ImportEntry(name, size, ticks, (int)i));
            }
            Entries = entries;
        }

        /// <summary>The volumes 7-Zip opened besides the first one.</summary>
        public IReadOnlyList<string> Volumes => _volumes.Opened;

        /// <summary>
        /// True when the file ends before the archive does (7-Zip's «Unexpected end of archive»): a copy or a download
        /// not finished. A volume whose next one is missing is not this: its last file says it goes on elsewhere.
        /// </summary>
        public bool EndsEarly
        {
            get
            {
                const uint ErrorFlags = 71, UnexpectedEnd = 1 << 5;   // kpidErrorFlags, kpv_ErrorFlags_UnexpectedEnd (PropID.h)
                var buffer = Marshal.AllocCoTaskMem(32);
                try
                {
                    for (int b = 0; b < 32; b += 8) Marshal.WriteInt64(buffer, b, 0);
                    return _archive.GetArchiveProperty(ErrorFlags, buffer) == 0 && ReadVariant(buffer) is ulong flags && (flags & UnexpectedEnd) != 0;
                }
                finally
                {
                    PropVariantClear(buffer);
                    Marshal.FreeCoTaskMem(buffer);
                }
            }
        }

        private object? Property(uint index, PropId id)
        {
            var buffer = Marshal.AllocCoTaskMem(32);
            try
            {
                for (int b = 0; b < 32; b += 8) Marshal.WriteInt64(buffer, b, 0);
                if (_archive.GetProperty(index, (uint)id, buffer) != 0) return null;
                return ReadVariant(buffer);
            }
            finally
            {
                PropVariantClear(buffer);
                Marshal.FreeCoTaskMem(buffer);
            }
        }

        /// <summary>
        /// Extracts <paramref name="wanted"/> in archive order (the only fast order for a solid archive), each file handed to
        /// <paramref name="got"/> once whole; <paramref name="target"/> gives a stream to write a file into instead of memory
        /// (a big archive inside the archive), null for memory. Returns the files 7-Zip could not extract, with the reason.
        /// </summary>
        public IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?, bool> got,
            Func<ImportEntry, Stream?>? target, CancellationToken cancel)
        {
            if (wanted.Count == 0) return [];
            var byIndex = wanted.ToDictionary(e => (uint)e.Index);
            var indices = byIndex.Keys.Order().ToArray();
            var callback = new ExtractCallback(byIndex, got, target, cancel);
            int hr = _archive.Extract(indices, (uint)indices.Length, 0, callback);
            cancel.ThrowIfCancellationRequested();
            if (callback.PasswordAsked) throw new InvalidDataException(L.T("L'archivio è protetto da una password: Ripieno non lo può aprire."));
            if (hr != 0 && callback.Errors.Count == 0) callback.Errors.Add($"7-Zip ha interrotto l'estrazione (errore 0x{hr:X8})");
            return callback.Errors;
        }

        public void Dispose()
        {
            try { _archive.Close(); } catch (COMException) { }
            if (OperatingSystem.IsWindows()) Marshal.ReleaseComObject(_archive);
            _stream.Dispose();
            _volumes.Dispose();
        }
    }

    // ------------------------------------------------------------------ PROPVARIANT

    private enum PropId : uint { Path = 3, Name = 4, IsDir = 6, Size = 7, MTime = 12 }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(IntPtr pvar);

    private static object? ReadVariant(IntPtr p)
    {
        ushort vt = (ushort)Marshal.ReadInt16(p);
        return vt switch
        {
            8 => Marshal.PtrToStringBSTR(Marshal.ReadIntPtr(p, 8)),          // VT_BSTR
            11 => Marshal.ReadInt16(p, 8) != 0,                                // VT_BOOL
            19 => (ulong)(uint)Marshal.ReadInt32(p, 8),                        // VT_UI4
            21 => (ulong)Marshal.ReadInt64(p, 8),                              // VT_UI8
            64 => DateTime.FromFileTimeUtc(Marshal.ReadInt64(p, 8)),           // VT_FILETIME
            _ => null,
        };
    }

    // ------------------------------------------------------------------ COM interfaces of 7-Zip (IArchive.h, IStream.h)

    private const int S_OK = 0, S_FALSE = 1;
    private const int E_ABORT = unchecked((int)0x80004004);

    [ComImport, Guid(Prefix + "0000-000600600000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IInArchive
    {
        [PreserveSig] int Open([MarshalAs(UnmanagedType.Interface)] IInStream stream, ref ulong maxCheckStartPosition,
            [MarshalAs(UnmanagedType.Interface)] IArchiveOpenCallback? openCallback);
        [PreserveSig] int Close();
        [PreserveSig] int GetNumberOfItems(out uint numItems);
        [PreserveSig] int GetProperty(uint index, uint propId, IntPtr value);
        [PreserveSig] int Extract([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] uint[]? indices, uint numItems, int testMode,
            [MarshalAs(UnmanagedType.Interface)] IArchiveExtractCallback extractCallback);
        [PreserveSig] int GetArchiveProperty(uint propId, IntPtr value);
        [PreserveSig] int GetNumberOfProperties(out uint numProps);
        [PreserveSig] int GetPropertyInfo(uint index, IntPtr name, IntPtr propId, IntPtr varType);
        [PreserveSig] int GetNumberOfArchiveProperties(out uint numProps);
        [PreserveSig] int GetArchivePropertyInfo(uint index, IntPtr name, IntPtr propId, IntPtr varType);
    }

    [ComImport, Guid(Prefix + "0000-000300010000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISequentialInStream
    {
        [PreserveSig] int Read(IntPtr data, uint size, IntPtr processedSize);
    }

    [ComImport, Guid(Prefix + "0000-000300030000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IInStream
    {
        [PreserveSig] int Read(IntPtr data, uint size, IntPtr processedSize);
        [PreserveSig] int Seek(long offset, uint seekOrigin, IntPtr newPosition);
    }

    [ComImport, Guid(Prefix + "0000-000300020000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISequentialOutStream
    {
        [PreserveSig] int Write(IntPtr data, uint size, IntPtr processedSize);
    }

    [ComImport, Guid(Prefix + "0000-000600100000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IArchiveOpenCallback
    {
        [PreserveSig] int SetTotal(IntPtr files, IntPtr bytes);
        [PreserveSig] int SetCompleted(IntPtr files, IntPtr bytes);
    }

    [ComImport, Guid(Prefix + "0000-000600300000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IArchiveOpenVolumeCallback
    {
        [PreserveSig] int GetProperty(uint propId, IntPtr value);
        [PreserveSig] int GetStream([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Interface)] out IInStream? inStream);
    }

    [ComImport, Guid(Prefix + "0000-000600200000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IArchiveExtractCallback
    {
        // IProgress
        [PreserveSig] int SetTotal(ulong total);
        [PreserveSig] int SetCompleted(IntPtr completeValue);
        // IArchiveExtractCallback
        [PreserveSig] int GetStream(uint index, [MarshalAs(UnmanagedType.Interface)] out ISequentialOutStream? outStream, int askExtractMode);
        [PreserveSig] int PrepareOperation(int askExtractMode);
        [PreserveSig] int SetOperationResult(int opRes);
    }

    [ComImport, Guid(Prefix + "0000-000500100000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ICryptoGetTextPassword
    {
        [PreserveSig] int CryptoGetTextPassword(out IntPtr password);
    }

    // ------------------------------------------------------------------ our side of the calls

    /// <summary>A file of the disk as 7-Zip reads it.</summary>
    [ComVisible(true)]
    internal sealed class InStream(Stream stream) : IInStream, ISequentialInStream, IDisposable
    {
        private byte[] _buffer = new byte[1 << 16];

        public int Read(IntPtr data, uint size, IntPtr processedSize)
        {
            try
            {
                int want = (int)Math.Min(size, int.MaxValue);
                if (_buffer.Length < want) _buffer = new byte[want];
                int n = stream.Read(_buffer, 0, want);
                if (n > 0) Marshal.Copy(_buffer, 0, data, n);
                if (processedSize != IntPtr.Zero) Marshal.WriteInt32(processedSize, n);
                return S_OK;
            }
            catch (IOException) { return unchecked((int)0x80004005); }
        }

        public int Seek(long offset, uint seekOrigin, IntPtr newPosition)
        {
            try
            {
                long pos = stream.Seek(offset, (SeekOrigin)seekOrigin);
                if (newPosition != IntPtr.Zero) Marshal.WriteInt64(newPosition, pos);
                return S_OK;
            }
            catch (IOException) { return unchecked((int)0x80004005); }
        }

        public void Dispose() => stream.Dispose();
    }

    /// <summary>Opening: files listed so far go to <see cref="Listed"/>; the other volumes of a split archive are opened beside the first.</summary>
    [ComVisible(true)]
    internal sealed class OpenCallback(string firstVolume) : IArchiveOpenCallback, IArchiveOpenVolumeCallback, ICryptoGetTextPassword, IDisposable
    {
        private readonly List<InStream> _streams = [];
        private long _files;
        private long _lastReport;
        public List<string> Opened { get; } = [];
        public bool PasswordAsked { get; private set; }

        /// <summary>Files listed so far and volumes opened (the first included), at most 4 times a second.</summary>
        public Action<long, int>? Listed { get; init; }

        /// <summary>«Annulla»: the next callback answers E_ABORT and 7-Zip stops reading.</summary>
        public CancellationToken Cancel { get; init; }

        public int SetTotal(IntPtr files, IntPtr bytes) => S_OK;

        public int SetCompleted(IntPtr files, IntPtr bytes)
        {
            if (files != IntPtr.Zero) _files = Marshal.ReadInt64(files);
            Report(false);
            return Cancel.IsCancellationRequested ? E_ABORT : S_OK;
        }

        private void Report(bool now)
        {
            if (Listed == null) return;
            long tick = Environment.TickCount64;
            if (!now && tick - _lastReport < 250) return;
            _lastReport = tick;
            Listed(_files, Opened.Count + 1);
        }

        public int GetProperty(uint propId, IntPtr value)
        {
            if (propId != (uint)PropId.Name) return S_OK;
            Marshal.WriteInt64(value, 0, 8); // VT_BSTR
            Marshal.WriteIntPtr(value, 8, Marshal.StringToBSTR(Path.GetFileName(firstVolume)));
            return S_OK;
        }

        public int GetStream(string name, out IInStream? inStream)
        {
            inStream = null;
            string path = Path.IsPathRooted(name) ? name : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(firstVolume))!, name);
            if (!File.Exists(path)) return S_FALSE;
            try
            {
                var s = new InStream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16));
                _streams.Add(s);
                if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(firstVolume), StringComparison.OrdinalIgnoreCase))
                {
                    Opened.Add(path);
                    Report(true);
                }
                inStream = s;
                return S_OK;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return S_FALSE; }
        }

        public int CryptoGetTextPassword(out IntPtr password)
        {
            PasswordAsked = true;
            password = IntPtr.Zero;
            return E_ABORT;
        }

        public void Dispose()
        {
            foreach (var s in _streams) s.Dispose();
            _streams.Clear();
        }
    }

    /// <summary>Collects one file at a time; files nobody asked for are skipped (7-Zip still decodes them in a solid block).</summary>
    [ComVisible(true)]
    internal sealed class ExtractCallback(Dictionary<uint, ImportEntry> wanted, Action<ImportEntry, byte[]?, bool> got,
        Func<ImportEntry, Stream?>? target, CancellationToken cancel) : IArchiveExtractCallback, ICryptoGetTextPassword
    {
        private OutStream? _current;
        private ImportEntry? _entry;
        public List<string> Errors { get; } = [];
        public bool PasswordAsked { get; private set; }

        public int SetTotal(ulong total) => S_OK;
        public int SetCompleted(IntPtr completeValue) => cancel.IsCancellationRequested ? E_ABORT : S_OK;

        public int GetStream(uint index, out ISequentialOutStream? outStream, int askExtractMode)
        {
            outStream = null;
            _current = null;
            _entry = null;
            if (cancel.IsCancellationRequested) return E_ABORT;
            if (askExtractMode != 0 || !wanted.TryGetValue(index, out var entry)) return S_OK;
            var file = target?.Invoke(entry);
            _entry = entry;
            _current = new OutStream(file ?? new MemoryStream((int)Math.Clamp(entry.Size, 0, int.MaxValue / 2)), file == null);
            outStream = _current;
            return S_OK;
        }

        public int PrepareOperation(int askExtractMode) => S_OK;

        public int SetOperationResult(int opRes)
        {
            var current = _current;
            var entry = _entry;
            _current = null;
            _entry = null;
            if (current == null || entry == null) return S_OK;
            try
            {
                if (opRes != 0)
                {
                    Errors.Add(entry.Path + ": " + opRes switch
                    {
                        1 => "metodo di compressione non supportato",
                        2 => "dati danneggiati",
                        3 => "CRC sbagliato (archivio danneggiato)",
                        4 => "file cifrato",
                        5 => "archivio troncato (manca un volume?)",
                        _ => "errore " + opRes,
                    });
                    got(entry, null, false);
                }
                else got(entry, current.Bytes(), true);
            }
            catch (OperationCanceledException) { return E_ABORT; }
            finally { current.Dispose(); }
            return cancel.IsCancellationRequested ? E_ABORT : S_OK;
        }

        public int CryptoGetTextPassword(out IntPtr password)
        {
            PasswordAsked = true;
            password = IntPtr.Zero;
            return E_ABORT;
        }
    }

    [ComVisible(true)]
    internal sealed class OutStream(Stream stream, bool memory) : ISequentialOutStream, IDisposable
    {
        private byte[] _buffer = new byte[1 << 16];

        public int Write(IntPtr data, uint size, IntPtr processedSize)
        {
            try
            {
                int n = (int)Math.Min(size, int.MaxValue);
                if (_buffer.Length < n) _buffer = new byte[n];
                Marshal.Copy(data, _buffer, 0, n);
                stream.Write(_buffer, 0, n);
                if (processedSize != IntPtr.Zero) Marshal.WriteInt32(processedSize, n);
                return S_OK;
            }
            catch (IOException) { return unchecked((int)0x80004005); }
        }

        /// <summary>The bytes collected in memory; null for a file written to disk.</summary>
        public byte[]? Bytes()
        {
            if (!memory) { stream.Flush(); return null; }
            var ms = (MemoryStream)stream;
            return ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray();
        }

        public void Dispose() => stream.Dispose();
    }
}
