namespace Ripieno.Core.Audio;

/// <summary>
/// Reads WAV file metadata, specifically the smpl chunk which contains
/// MIDI note number and pitch fraction information critical for pitch tuning.
/// </summary>
public class WavMetadataReader
{
    public WavSampleMetadata? ReadMetadata(string filePath)
    {
        if (!Ripieno.Core.Io.OrganFiles.Exists(filePath)) return null;

        try
        {
            using var stream = Ripieno.Core.Io.OrganFiles.OpenRead(filePath);
            using var reader = new BinaryReader(stream);

            // RIFF header
            if (new string(reader.ReadChars(4)) != "RIFF") return null;
            reader.ReadInt32(); // file size
            if (new string(reader.ReadChars(4)) != "WAVE") return null;

            // Search for smpl chunk
            while (stream.Position < stream.Length - 8)
            {
                string chunkId = new string(reader.ReadChars(4));
                int chunkSize = reader.ReadInt32();

                if (chunkId == "smpl")
                {
                    return ReadSmplChunk(reader, chunkSize);
                }

                // Skip to next chunk (aligned to 2 bytes)
                int skipBytes = chunkSize + (chunkSize % 2);
                if (stream.Position + skipBytes > stream.Length) break;
                stream.Seek(skipBytes, SeekOrigin.Current);
            }
        }
        catch
        {
            // Silently fail - not all files will have smpl chunks
        }

        return null;
    }

    private static WavSampleMetadata ReadSmplChunk(BinaryReader reader, int chunkSize)
    {
        var result = new WavSampleMetadata();

        // smpl chunk structure:
        // 0: Manufacturer (4 bytes)
        // 4: Product (4 bytes)
        // 8: Sample Period (4 bytes)
        // 12: MIDI Unity Note (4 bytes) <- this is the MIDI note
        // 16: MIDI Pitch Fraction (4 bytes) <- fractional pitch
        // 20: SMPTE Format (4 bytes)
        // 24: SMPTE Offset (4 bytes)
        // 28: Num Sample Loops (4 bytes)
        // 32: Sampler Data (4 bytes)
        // 36+: Loop data

        if (chunkSize < 36) return result;

        reader.ReadInt32(); // Manufacturer
        reader.ReadInt32(); // Product
        result.SamplePeriod = reader.ReadUInt32();
        result.MidiUnityNote = reader.ReadInt32();
        uint pitchFraction = reader.ReadUInt32();
        // Fraction of a semitone above the unity note, 0x80000000 = 50 cents. Keep it exact:
        // truncating to whole cents shifts every pipe by up to 1 cent.
        result.MidiPitchFraction = pitchFraction / 4294967296.0 * 100.0;

        reader.ReadInt32(); // SMPTE Format
        reader.ReadInt32(); // SMPTE Offset
        int numLoops = reader.ReadInt32();
        reader.ReadInt32(); // Sampler Data size

        // Read loop points
        for (int i = 0; i < numLoops && reader.BaseStream.Position + 24 <= reader.BaseStream.Length; i++)
        {
            reader.ReadInt32(); // Cue Point ID
            int loopType = reader.ReadInt32();
            int loopStart = reader.ReadInt32();
            int loopEnd = reader.ReadInt32();
            reader.ReadInt32(); // Fraction
            reader.ReadInt32(); // Play Count

            result.Loops.Add(new WavLoop
            {
                LoopType = loopType,
                LoopStart = loopStart,
                LoopEnd = loopEnd
            });
        }

        return result;
    }
}

public class WavSampleMetadata
{
    public int MidiUnityNote { get; set; }
    public double MidiPitchFraction { get; set; }  // cents above MidiUnityNote, 0 to <100
    public uint SamplePeriod { get; set; }
    public List<WavLoop> Loops { get; } = new();

    /// <summary>
    /// Calculated sample frequency from sample period.
    /// SamplePeriod is in nanoseconds, so freq = 1e9 / period.
    /// </summary>
    public double SampleFrequencyHz =>
        SamplePeriod > 0 ? 1_000_000_000.0 / SamplePeriod : 0;
}

public class WavLoop
{
    public int LoopType { get; set; }  // 0=forward, 1=ping-pong, 2=reverse
    public int LoopStart { get; set; }
    public int LoopEnd { get; set; }
}
