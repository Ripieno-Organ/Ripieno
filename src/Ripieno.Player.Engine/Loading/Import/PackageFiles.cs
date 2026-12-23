using System.Buffers.Binary;
using Ripieno.Core.Io;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>
/// The files of a package being imported, as the Hauptwerk conversion reads them (<see cref="OrganFiles"/> mounted on the
/// import folder): a sample comes back as a WAV made from what the package holds (format, smpl with unity note, pitch
/// fraction and loops, cue, the samples), an image or the XML as its bytes. The conversion reads only those fields, so it
/// tunes the organ as from the original WAVs; a sample that could not be decoded comes back as a few bytes that are not a
/// RIFF, so the converter recognises an encrypted set.
/// </summary>
public sealed class PackageFiles(WholeOrganPack.Builder builder) : IVirtualFiles
{
    public bool Exists(string relative) => builder.Has(relative);

    public Stream? OpenRead(string relative)
    {
        if (builder.HasAttachment(relative)) return new MemoryStream(builder.ReadAttachment(relative), writable: false);
        if (!builder.HasSample(relative)) return null;
        if (builder.IsUnreadable(relative)) return new MemoryStream(new byte[16], writable: false);
        var s = builder.ReadSample(relative);
        return s == null ? null : new MemoryStream(ToWav(s), writable: false);
    }

    /// <summary>A WAV with the sample's PCM (24 bit when it has the low bytes, else 16), smpl and cue chunks.</summary>
    public static byte[] ToWav(SampleData s)
    {
        int channels = s.Channels, frames = s.RawFrames;
        int bits = s.Low != null ? 24 : 16, bytesPerSample = bits / 8;
        int dataBytes = frames * channels * bytesPerSample;
        bool smpl = s.MidiUnityNote > 0 || s.MidiPitchFraction > 0 || s.Loops.Count > 0;
        int smplBytes = smpl ? 36 + 24 * s.Loops.Count : 0;
        bool cue = s.CuePoint >= 0;
        int size = 12 + 8 + 16 + (smpl ? 8 + smplBytes : 0) + (cue ? 8 + 28 : 0) + 8 + dataBytes + (dataBytes & 1);
        var b = new byte[size];

        int p = 0;
        void Tag(string t) { for (int i = 0; i < 4; i++) b[p + i] = (byte)t[i]; p += 4; }
        void I32(int v) { BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p), v); p += 4; }
        void U16(int v) { BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(p), (ushort)v); p += 2; }

        Tag("RIFF"); I32(size - 8); Tag("WAVE");
        Tag("fmt "); I32(16);
        U16(1); U16(channels); I32(s.SampleRate); I32(s.SampleRate * channels * bytesPerSample); U16(channels * bytesPerSample); U16(bits);
        if (smpl)
        {
            Tag("smpl"); I32(smplBytes);
            I32(0); I32(0);
            I32(s.SampleRate > 0 ? (int)Math.Round(1e9 / s.SampleRate) : 0);
            I32(s.MidiUnityNote);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(p), (uint)Math.Clamp(Math.Round(s.MidiPitchFraction / 100.0 * 4294967296.0), 0, uint.MaxValue)); p += 4;
            I32(0); I32(0);
            I32(s.Loops.Count); I32(0);
            for (int i = 0; i < s.Loops.Count; i++)
            {
                I32(i); I32(0); I32(s.Loops[i].Start); I32(s.Loops[i].End); I32(0); I32(0);
            }
        }
        if (cue)
        {
            Tag("cue "); I32(28);
            I32(1);
            I32(1); I32(s.CuePoint); Tag("data"); I32(0); I32(0); I32(s.CuePoint);
        }
        Tag("data"); I32(dataBytes);
        var data = s.Data;
        if (bits == 16)
        {
            for (int i = 0; i < data.Length && i < frames * channels; i++) { BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(p), data[i]); p += 2; }
        }
        else
        {
            var low = s.Low!;
            for (int i = 0; i < data.Length && i < frames * channels; i++)
            {
                b[p] = low[i];
                b[p + 1] = (byte)data[i];
                b[p + 2] = (byte)(data[i] >> 8);
                p += 3;
            }
        }
        return b;
    }
}
