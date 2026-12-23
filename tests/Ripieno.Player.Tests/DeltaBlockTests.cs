using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

public sealed class DeltaBlockTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 1000)]
    [InlineData(2, 64)]
    [InlineData(2, 100_001)]
    public void Decoding_returns_every_sample_even_at_full_scale_noise(int channels, int frames)
    {
        var random = new Random(7);
        var samples = new short[frames * channels];
        for (int i = 0; i < samples.Length; i++) samples[i] = random.Next(2) == 0 ? short.MinValue : short.MaxValue;
        var encoded = new byte[DeltaBlock.MaxEncodedBytes(samples.Length, channels)];
        int length = DeltaBlock.Encode(samples, channels, encoded);

        var back = new short[samples.Length];
        DeltaBlock.Decode(encoded.AsSpan(0, length), back, channels);
        Assert.Equal(samples, back);
    }

    [Fact]
    public void Silence_takes_only_the_block_headers()
    {
        var samples = new short[6400];
        var encoded = new byte[DeltaBlock.MaxEncodedBytes(samples.Length, 2)];
        Assert.Equal(100, DeltaBlock.Encode(samples, 2, encoded));
    }
}
