using System.Buffers.Binary;

namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// Decodes the WAV files of a sample set: PCM 8/16/24/32 bit, IEEE float 32, plain or
/// WAVE_FORMAT_EXTENSIBLE, mono or stereo. Loops come from the smpl chunk and the release
/// start from the cue chunk, read the way GrandOrgue does (GOWave: the LAST cue point wins).
/// </summary>
public static class WavLoader
{
    private const ushort FormatPcm = 1;
    private const ushort FormatFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    /// <param name="fullResolution">Keep 24-bit and float material at 24 bits (otherwise rounded to 16).</param>
    /// <param name="mono">Stereo samples become mono (average of the two channels): half the memory and mixing work.</param>
    public static SampleData Load(string path, bool fullResolution = true, bool mono = false)
    {
        // The file goes through a pooled buffer: a fresh array per file would leave gigabytes of garbage on the
        // large object heap while an organ loads, and the collections of that garbage slow the loading down
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        long length = stream.Length;
        if (length > int.MaxValue) throw new InvalidDataException(L.F("File troppo grande: {0}", path));
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            stream.ReadExactly(buffer, 0, (int)length);
            return Decode(buffer.AsSpan(0, (int)length), path, fullResolution, mono);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static SampleData Decode(byte[] file, string nameForErrors = "", bool fullResolution = true, bool mono = false) =>
        Decode(file.AsSpan(), nameForErrors, fullResolution, mono);

    public static SampleData Decode(ReadOnlySpan<byte> span, string nameForErrors = "", bool fullResolution = true, bool mono = false)
    {
        // GrandOrgue sample sets may store their WAVs WavPack-compressed under the .wav name
        if (WavPackDecoder.IsWavPack(span)) span = WavPackDecoder.ToWav(span.ToArray(), nameForErrors);
        if (span.Length < 12 || !Tag(span, 0, "RIFF") || !Tag(span, 8, "WAVE"))
            throw new InvalidDataException(L.F("Non è un file WAV: {0}", nameForErrors));

        ushort format = 0, channels = 0, bits = 0;
        int rate = 0, dataOffset = -1, dataLength = 0, cue = -1, unityNote = 0;
        double pitchFraction = 0;
        var loops = new List<SampleLoop>();

        int pos = 12;
        while (pos + 8 <= span.Length)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(span[(pos + 4)..]);
            int body = pos + 8;
            // A truncated last chunk (common in edited sample sets) still yields what it holds
            if (size < 0 || body + size > span.Length) size = span.Length - body;

            if (Tag(span, pos, "fmt ") && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(span[body..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(span[(body + 2)..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(span[(body + 4)..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(span[(body + 14)..]);
                if (format == FormatExtensible && size >= 26)
                    format = BinaryPrimitives.ReadUInt16LittleEndian(span[(body + 24)..]);
            }
            else if (Tag(span, pos, "data"))
            {
                dataOffset = body;
                dataLength = size;
            }
            else if (Tag(span, pos, "smpl") && size >= 36)
            {
                unityNote = BinaryPrimitives.ReadInt32LittleEndian(span[(body + 12)..]);
                pitchFraction = BinaryPrimitives.ReadUInt32LittleEndian(span[(body + 16)..]) / 4294967296.0 * 100.0;
                int count = BinaryPrimitives.ReadInt32LittleEndian(span[(body + 28)..]);
                for (int i = 0; i < count && body + 36 + (i + 1) * 24 <= body + size; i++)
                {
                    int l = body + 36 + i * 24;
                    int start = BinaryPrimitives.ReadInt32LittleEndian(span[(l + 8)..]);
                    int end = BinaryPrimitives.ReadInt32LittleEndian(span[(l + 12)..]);
                    if (end > start && start >= 0) loops.Add(new SampleLoop(start, end));
                }
            }
            else if (Tag(span, pos, "cue ") && size >= 4)
            {
                int count = BinaryPrimitives.ReadInt32LittleEndian(span[body..]);
                for (int i = 0; i < count && 4 + (i + 1) * 24 <= size; i++)
                {
                    int offset = BinaryPrimitives.ReadInt32LittleEndian(span[(body + 4 + i * 24 + 20)..]);
                    if (offset > cue) cue = offset;
                }
            }

            pos = body + size + (size & 1);
        }

        if (dataOffset < 0 || channels == 0 || rate <= 0)
            throw new InvalidDataException(L.F("WAV senza dati o formato: {0}", nameForErrors));
        if (channels > 2)
            throw new InvalidDataException(L.F("WAV con {0} canali non supportato: {1}", channels, nameForErrors));

        var (data, low) = Convert(span.Slice(dataOffset, dataLength), format, bits, fullResolution, nameForErrors);
        int frames = data.Length / channels;
        if (data.Length % channels != 0)
        {
            Array.Resize(ref data, frames * channels);
            if (low != null) Array.Resize(ref low, frames * channels);
        }

        if (mono && channels == 2)
        {
            (data, low) = DownmixToMono(data, low, frames);
            channels = 1;
        }

        // Loop points past the end of the data would read outside the buffer
        loops.RemoveAll(l => l.End >= frames);
        if (cue >= frames) cue = -1;

        return new SampleData
        {
            Data = data,
            Low = low,
            Channels = channels,
            SampleRate = rate,
            Loops = loops,
            CuePoint = cue,
            MidiUnityNote = unityNote,
            MidiPitchFraction = pitchFraction,
        };
    }

    /// <summary>
    /// Average of left and right, frame by frame. At 24 bits the two halves are joined first
    /// (high 16 bits + low byte), averaged, then split again, so no resolution is lost.
    /// </summary>
    internal static (short[] Data, byte[]? Low) DownmixToMono(short[] stereo, byte[]? low, int frames)
    {
        var data = SampleMemory.Shorts(frames);
        byte[]? lowOut = low == null ? null : SampleMemory.Bytes(frames);
        for (int f = 0; f < frames; f++)
        {
            int l = 2 * f, r = l + 1;
            if (low == null)
                data[f] = (short)((stereo[l] + stereo[r]) >> 1);
            else
            {
                int sum = ((stereo[l] << 8) | low[l]) + ((stereo[r] << 8) | low[r]);
                int avg = sum >> 1;
                data[f] = (short)(avg >> 8);
                lowOut![f] = (byte)(avg & 0xFF);
            }
        }
        return (data, lowOut);
    }

    private static (short[] Data, byte[]? Low) Convert(ReadOnlySpan<byte> raw, ushort format, ushort bits, bool fullResolution, string name)
    {
        if (format == FormatFloat && bits == 32)
            return Split24(raw, raw.Length / 4, fullResolution,
                static (r, i) => (int)Math.Clamp(MathF.Round(BinaryPrimitives.ReadSingleLittleEndian(r[(i * 4)..]) * 8388608f), -8388608f, 8388607f));
        if (format != FormatPcm)
            throw new InvalidDataException(L.F("Formato WAV {0}/{1} bit non supportato: {2}", format, bits, name));

        switch (bits)
        {
            case 8:
            {
                var result = SampleMemory.Shorts(raw.Length);
                for (int i = 0; i < result.Length; i++) result[i] = (short)((raw[i] - 128) << 8);
                return (result, null);
            }
            case 16:
            {
                var result = SampleMemory.Shorts(raw.Length / 2);
                for (int i = 0; i < result.Length; i++) result[i] = BinaryPrimitives.ReadInt16LittleEndian(raw[(i * 2)..]);
                return (result, null);
            }
            case 24:
                return Split24(raw, raw.Length / 3, fullResolution, static (r, i) =>
                {
                    int b = i * 3;
                    return r[b] | r[b + 1] << 8 | (sbyte)r[b + 2] << 16;
                });
            case 32:
                // 24 bits are already below any recording's noise floor
                return Split24(raw, raw.Length / 4, fullResolution, static (r, i) => BinaryPrimitives.ReadInt32LittleEndian(r[(i * 4)..]) >> 8);
            default:
                throw new InvalidDataException(L.F("WAV a {0} bit non supportato: {1}", bits, name));
        }
    }

    private delegate int Sample24(ReadOnlySpan<byte> raw, int index);

    /// <summary>
    /// A 24-bit value either split exactly into high 16 + low 8 bits, or rounded to the nearest
    /// 16-bit step (not truncated: no DC offset).
    /// </summary>
    private static (short[] Data, byte[]? Low) Split24(ReadOnlySpan<byte> raw, int count, bool fullResolution, Sample24 read)
    {
        var data = SampleMemory.Shorts(count);
        if (!fullResolution)
        {
            for (int i = 0; i < count; i++) data[i] = (short)Math.Clamp((read(raw, i) + 128) >> 8, short.MinValue, short.MaxValue);
            return (data, null);
        }
        var low = SampleMemory.Bytes(count);
        for (int i = 0; i < count; i++)
        {
            int v = read(raw, i);
            data[i] = (short)(v >> 8);
            low[i] = (byte)(v & 0xff);
        }
        return (data, low);
    }

    private static bool Tag(ReadOnlySpan<byte> s, int at, string tag) =>
        at + 4 <= s.Length && s[at] == tag[0] && s[at + 1] == tag[1] && s[at + 2] == tag[2] && s[at + 3] == tag[3];
}
