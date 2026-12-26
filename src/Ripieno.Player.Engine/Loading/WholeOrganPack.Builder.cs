using System.Buffers;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Loading;

public sealed partial class WholeOrganPack
{
    /// <summary>
    /// A package filled a file at a time, in any order, from bytes in memory: «Carica nuovo organo» (7 Nov 2026) takes the files
    /// out of an archive in the archive's order and never writes a WAV to disk. It can be closed half done (<see cref="Commit"/>
    /// writes a readable index) and opened again later to add the files of another archive: an organ that comes in several
    /// archives grows in the same package until it is whole. Without <see cref="OrganFile"/> the package is not an organ
    /// yet and nothing loads it (user, 7 Nov 2026: "organo incompleto non si può suonare").
    /// </summary>
    public sealed class Builder : IDisposable
    {
        private readonly FileStream _file;
        private readonly SafeFileHandle _handle;
        private readonly object _gate = new();
        private readonly Dictionary<string, Entry> _entries;
        private readonly Dictionary<string, Attachment> _attachments;
        private readonly Dictionary<string, (long Offset, int Bytes)> _seen = new(StringComparer.Ordinal);
        // What is measured of each sample alone (release decay, loop crossfades) while it is here decoded: kept in the package as a measure
        private readonly Dictionary<string, AnalysisCache.SampleMeasure> _measures;
        private bool _measuresChanged;
        private const string MeasuresKey = MemoryPrefix + MeasuresPrefix + AnalysisCache.SampleMeasuresName;
        private long _end;
        // The length at which the file ends with a whole index (0 = it has none yet). New bytes go after it, never over it,
        // so a commit that fails (disk full) cuts the file back to what was readable before.
        private long _valid;
        private bool _broken;
        private Builder? _owner;  // the package that holds the samples when this one is a light package

        /// <summary>Where the package is being made.</summary>
        public string FilePath { get; }

        private readonly List<WholeOrganPack> _readers = [];   // packages whose samples this one reads without touching them
        private string _loadedSamplesFrom = "";

        /// <summary>The packages whose samples this one uses (written in the index, joined with '|'), empty when it holds all its own.</summary>
        public string SamplesFromPath =>
            _owner != null || _readers.Count > 0
                ? string.Join('|', (_owner != null ? new[] { _owner.FilePath } : []).Concat(_readers.Select(r => r.FilePath)))
                : _loadedSamplesFrom;

        /// <summary>The packages named in <see cref="SamplesFromPath"/> as they were when this one was opened (before they are attached again).</summary>
        public IReadOnlyList<string> SamplesFromPaths => SamplesFromPath.Split('|', StringSplitOptions.RemoveEmptyEntries);

        /// <summary>
        /// Reads the samples of the package <paramref name="path"/> too, without touching it (8 Nov 2026: an organ imported later
        /// than the one that has the same samples does not read them again, nor copy them). False when it cannot be opened.
        /// </summary>
        public bool AddSampleSource(string path)
        {
            string full = Path.GetFullPath(path);
            if (string.Equals(full, Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase)) return false;
            lock (_gate)
            {
                if (_readers.Any(r => string.Equals(Path.GetFullPath(r.FilePath), full, StringComparison.OrdinalIgnoreCase))) return true;
                if (_owner != null && string.Equals(Path.GetFullPath(_owner.FilePath), full, StringComparison.OrdinalIgnoreCase)) return true;
                var opened = WholeOrganPack.OpenOwnSamples(path);
                if (opened == null) return false;
                _readers.Add(opened);
                return true;
            }
        }

        /// <summary>Whether the package holds the sample <paramref name="key"/> made from a file of this size (or another package it reads has it so).</summary>
        public bool HasSample(string key, long size, long ticks = -1)
        {
            if (_owner != null && _owner.HasSample(key, size, ticks)) return true;
            lock (_gate)
            {
                if (_owner == null && _entries.TryGetValue(key, out var e) && e.Size == size && (ticks < 0 || e.Ticks == ticks)) return true;
                foreach (var reader in _readers)
                    if (reader.Knows(key, out var stamp) && stamp.Size == size && (ticks < 0 || stamp.Ticks == ticks)) return true;
            }
            return false;
        }

        /// <summary>
        /// Makes this a light package (8 Nov 2026, a second organ of the same set): the samples it adds, asks for and reads are
        /// those of <paramref name="owner"/>, an opened package of the first organ; only the organ and its pictures stay here.
        /// The owner is disposed with this one.
        /// </summary>
        public void UseSamplesOf(Builder owner) => _owner = owner;

        /// <summary>The organ's name (ChurchName), written in the index.</summary>
        public string OrganName { get; set; }

        /// <summary>The .organ's key once the organ is complete; null while files are missing.</summary>
        public string? OrganFile { get; set; }

        private Builder(string path, FileStream file, Index? index, long end)
        {
            FilePath = path;
            _file = file;
            _handle = file.SafeFileHandle;
            _end = end;
            _valid = index != null ? end : 0;
            OrganName = index?.Name ?? "";
            OrganFile = index?.OrganFile;
            _loadedSamplesFrom = index?.SamplesFrom ?? "";
            _entries = index?.Entries ?? new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            _attachments = index?.Attachments ?? new Dictionary<string, Attachment>(StringComparer.OrdinalIgnoreCase);
            // (an import gone on with: what was measured before is still wanted)
            byte[]? measures = null;
            if (_attachments.TryGetValue(MeasuresKey, out var kept))
                try { measures = WholeOrganPack.ReadAttachment(_handle, kept); }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { }
            _measures = AnalysisCache.UnpackSampleMeasures(measures);
        }

        /// <summary>Opens the package at <paramref name="path"/> to add to it, or starts it when there is none (or it is damaged).</summary>
        public static Builder Open(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0);
            Index? index = null;
            long end = 0;
            try
            {
                // What is added goes after the index in use, which stays whole until the next one is written
                end = file.Length;
                if (file.Length > 0) index = ReadIndex(file.SafeFileHandle, out _, out end);
                // An addition Ripieno was closed on is cut away: the file ends with its last whole index again
                if (index != null && end < file.Length) file.SetLength(end);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or ArgumentException)
            {
                // (a disk that could not be read is not a damaged cache: that error goes to the caller, nothing is started again)
                index = null;
            }
            catch { file.Dispose(); throw; }
            if (index == null)
            {
                // The sounds other organs read are never started again over what is there
                if (file.Length > 0 && path.EndsWith(SoundsExtension, StringComparison.OrdinalIgnoreCase))
                {
                    file.Dispose();
                    throw new InvalidDataException(L.F("Il file dei suoni «{0}» non si legge: non lo tocco. Spostalo o cancellalo tu, poi importa di nuovo.", Path.GetFileName(path)));
                }
                // A new (or unreadable) cache starts again from its notice
                RandomAccess.Write(file.SafeFileHandle, Notice, 0);
                end = Notice.Length;
            }
            return new Builder(path, file, index, end);
        }

        /// <summary>Whether the package holds the sample or the attachment <paramref name="key"/>.</summary>
        public bool Has(string key)
        {
            lock (_gate) return _entries.ContainsKey(key) || _attachments.ContainsKey(key) || _owner != null && _owner.HasSample(key) || _readers.Any(r => r.Knows(key, out _));
        }

        public bool HasSample(string key)
        {
            if (_owner != null && _owner.HasSample(key)) return true;
            lock (_gate) return _entries.ContainsKey(key) || _readers.Any(r => r.Knows(key, out _));
        }

        public bool HasAttachment(string key)
        {
            lock (_gate) return _attachments.ContainsKey(key);
        }

        /// <summary>Samples held, unreadable ones included.</summary>
        public int SampleCount
        {
            get { if (_owner != null) return _owner.SampleCount; lock (_gate) return _entries.Count; }
        }

        /// <summary>Samples that could not be decoded (a Hauptwerk set whose samples are encrypted).</summary>
        public int UnreadableCount
        {
            get { if (_owner != null) return _owner.UnreadableCount; lock (_gate) return _entries.Values.Count(e => e.Layout == Layout.Unreadable); }
        }

        public IReadOnlyList<string> AttachmentKeys
        {
            get { lock (_gate) return _attachments.Keys.ToList(); }
        }

        /// <summary>
        /// Adds a WAV given as its bytes: decoded and coded on the calling thread (call it from several at once), written under
        /// a lock. A file that is not a sample Ripieno can read is kept as unreadable, so it is not asked again.
        /// </summary>
        public void AddSample(string key, FileStamp stamp, ReadOnlySpan<byte> wav)
        {
            if (_owner != null) { _owner.AddSample(key, stamp, wav); return; }
            Prepared? prepared;
            AnalysisCache.SampleMeasure? measure = null;
            try
            {
                var decoded = WavLoader.Decode(wav, key, fullResolution: true, mono: false);
                prepared = Encode(decoded);
                measure = AnalysisCache.MeasuredAtImport(decoded);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException or EndOfStreamException or IOException)
            {
                prepared = null;
            }
            lock (_gate)
            {
                if (prepared is not { } p)
                {
                    _entries[key] = UnreadableEntry(stamp);
                    _measuresChanged |= _measures.Remove(key);
                    return;
                }
                if (measure != null)
                {
                    _measures[key] = measure;
                    _measuresChanged = true;
                }
                try
                {
                    int bytes = p.Part1 + p.Part2 + p.Part3;
                    if (!_seen.TryGetValue(p.Hash, out var stored))
                    {
                        RandomAccess.Write(_handle, p.Bytes.AsSpan(0, bytes), _end);
                        _seen[p.Hash] = stored = (_end, bytes);
                        _end += bytes;
                    }
                    _entries[key] = EntryOf(stamp, p, stored.Offset);
                }
                finally { ArrayPool<byte>.Shared.Return(p.Bytes); }
            }
        }

        /// <summary>Adds a file of the organ that is not a sample (the .organ, an image, the Hauptwerk XML), deflated when it shrinks.</summary>
        public void AddAttachment(string key, byte[] data, long ticks)
        {
            using var packed = new MemoryStream();
            using (var deflate = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(data);
            bool deflated = packed.Length < data.Length;
            byte[] stored = deflated ? packed.ToArray() : data;
            lock (_gate)
            {
                RandomAccess.Write(_handle, stored, _end);
                _attachments[key] = new Attachment(data.Length, ticks, _end, stored.Length, deflated);
                _end += stored.Length;
            }
        }

        /// <summary>Leaves an attachment out of the index (its bytes stay in the file, unused).</summary>
        public void RemoveAttachment(string key)
        {
            lock (_gate) _attachments.Remove(key);
        }

        public byte[] ReadAttachment(string key)
        {
            Attachment a;
            lock (_gate) a = _attachments[key];
            return WholeOrganPack.ReadAttachment(_handle, a);
        }

        /// <summary>A sample already in, at full quality: what the conversion of a Hauptwerk organ reads to tune it.</summary>
        public SampleData? ReadSample(string key)
        {
            if (_owner != null && _owner.HasSample(key)) return _owner.ReadSample(key);
            Entry? e;
            lock (_gate) _entries.TryGetValue(key, out e);
            if (e != null) return ReadEntry(_handle, key, e, fullResolution: true, mono: false);
            foreach (var reader in _readers)
                if (reader.Knows(key, out _)) return reader.Read(key, fullResolution: true, mono: false);
            return null;
        }

        /// <summary>Whether <paramref name="key"/> is a sample that was there but could not be decoded.</summary>
        public bool IsUnreadable(string key)
        {
            if (_owner != null && _owner.HasSample(key)) return _owner.IsUnreadable(key);
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var e)) return e.Layout == Layout.Unreadable;
                foreach (var reader in _readers)
                    if (reader.Knows(key, out _)) return reader.IsUnreadable(key);
            }
            return false;
        }

        /// <summary>Writes the index: the file is a valid package from here (an organ only with <see cref="OrganFile"/>).</summary>
        public void Commit()
        {
            _owner?.Commit();
            byte[]? measures = null;
            lock (_gate)
                if (_measures.Count > 0 && (_measuresChanged || !_attachments.ContainsKey(MeasuresKey)))
                {
                    measures = AnalysisCache.PackSampleMeasures(_measures);
                    _measuresChanged = false;
                }
            if (measures != null) AddAttachment(MeasuresKey, measures, DateTime.UtcNow.Ticks);
            lock (_gate)
            {
                using var index = new MemoryStream();
                using (var w = new BinaryWriter(index, Encoding.UTF8, leaveOpen: true))
                {
                    w.Write(OrganName);
                    w.Write(OrganFile ?? "");
                    w.Write(_attachments.Count);
                    foreach (var (key, a) in _attachments)
                    {
                        w.Write(key);
                        w.Write(a.Size); w.Write(a.Ticks); w.Write(a.Offset); w.Write(a.Stored); w.Write(a.Deflated);
                    }
                    w.Write(_entries.Count);
                    foreach (var (key, e) in _entries) WriteEntry(w, key, e);
                    w.Write(SamplesFromPath);
                }
                var body = index.ToArray();
                using var tail = new MemoryStream();
                tail.Write(body);
                tail.Write(BitConverter.GetBytes((long)body.Length));
                tail.Write(BitConverter.GetBytes(SampleCache.Crc32(body)));
                tail.Write(BitConverter.GetBytes(Version));
                tail.Write(BitConverter.GetBytes(Magic));
                var all = tail.ToArray();
                if (_broken) throw new IOException(L.T("La cache non è stata scritta per intero."));
                try
                {
                    RandomAccess.Write(_handle, all, _end);
                    _file.SetLength(_end + all.Length);
                    _file.Flush(flushToDisk: true);
                }
                catch (IOException)
                {
                    // Back to the last whole index: what was in before this run stays readable
                    _broken = true;
                    if (_valid > 0)
                        try { _file.SetLength(_valid); _file.Flush(flushToDisk: true); }
                        catch (IOException) { }
                    throw;
                }
                // The next bytes go after this index, not over it
                _valid = _end += all.Length;
            }
        }

        public void Dispose()
        {
            _file.Dispose();
            _owner?.Dispose();
            foreach (var reader in _readers) reader.Dispose();
        }
    }
}
