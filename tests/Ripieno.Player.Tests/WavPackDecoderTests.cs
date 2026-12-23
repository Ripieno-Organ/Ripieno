using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

/// <summary>
/// The sample is a real pipe of GrandOrgue's demo organ (GPL), stored as WavPack under a .wav
/// name the way GrandOrgue's sample-set compressor writes it.
/// </summary>
public sealed class WavPackDecoderTests
{
    private static byte[] DemoPipe() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "wavpack-demo-bourdon-103G.wav"));

    [Fact]
    public void A_GrandOrgue_compressed_pipe_becomes_its_original_wav()
    {
        var packed = DemoPipe();
        Assert.True(WavPackDecoder.IsWavPack(packed));

        var wav = WavPackDecoder.ToWav(packed, "103-G.wav");   // every block passes its CRC or this throws

        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));   // the RIFF size of the original file fits exactly
    }

    [Fact]
    public void The_wav_loader_reads_a_compressed_pipe_with_its_loop()
    {
        var sample = WavLoader.Decode(DemoPipe(), "103-G.wav");

        Assert.True(sample.Frames > 1000);
        Assert.True(sample.SampleRate >= 22050);
        Assert.NotEmpty(sample.Loops);                     // smpl chunk comes from the stored RIFF trailer
        Assert.InRange(sample.Data.Max(s => Math.Abs((int)s)), 1, 999999);
    }

    [Fact]
    public void A_damaged_file_is_refused_instead_of_playing_noise()
    {
        var packed = DemoPipe();
        packed[packed.Length / 2] ^= 0x5A;

        Assert.Throws<InvalidDataException>(() => WavPackDecoder.ToWav(packed, "broken.wav"));
    }
}
