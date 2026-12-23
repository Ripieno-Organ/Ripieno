using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

/// <summary>The lossless tail codec gives back the input to the bit, and a decaying tail shrinks.</summary>
public class LosslessBlockTests
{
    private static short[] RoundTrip(short[] pcm, int channels, out int bytes)
    {
        int frames = pcm.Length / channels;
        var data = new List<byte>();
        LosslessBlock.Encode(pcm, frames, channels, data);
        var back = new short[pcm.Length];
        Assert.Equal(data.Count, LosslessBlock.Decode(data.ToArray(), back, frames, channels));
        bytes = data.Count;
        return back;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_decaying_tone_comes_back_exactly_and_smaller(int channels)
    {
        const int frames = 960;
        var pcm = new short[frames * channels];
        var noise = new Random(7);
        for (int i = 0; i < frames; i++)
            for (int c = 0; c < channels; c++)
                pcm[i * channels + c] = (short)(9000 * Math.Exp(-i / 600.0) * Math.Sin(2 * Math.PI * 220 * i / 48000 + c) + noise.Next(-20, 21));

        Assert.Equal(pcm, RoundTrip(pcm, channels, out int bytes));
        Assert.True(bytes < pcm.Length * 2 * 0.6, $"{bytes} bytes for {pcm.Length * 2}");
    }

    [Fact]
    public void Extremes_and_noise_survive_the_escape_path()
    {
        var random = new Random(3);
        var pcm = new short[960 * 2];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)random.Next(short.MinValue, short.MaxValue + 1);
        pcm[0] = short.MinValue; pcm[1] = short.MaxValue; pcm[2] = short.MaxValue; pcm[3] = short.MinValue;

        Assert.Equal(pcm, RoundTrip(pcm, 2, out _));
    }

    [Fact]
    public void Silence_takes_almost_nothing()
    {
        var pcm = new short[960 * 2];
        Assert.Equal(pcm, RoundTrip(pcm, 2, out int bytes));
        Assert.True(bytes < 300, $"{bytes} bytes");
    }
}
