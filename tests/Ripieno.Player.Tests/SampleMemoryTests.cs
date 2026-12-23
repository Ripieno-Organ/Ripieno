using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

public class SampleMemoryTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(24_000)]      // half a second, mono: a small object for .NET
    [InlineData(48_000)]      // its low bytes at 24 bit, stereo
    [InlineData(200_000)]
    public void Sample_arrays_are_never_among_the_objects_the_collector_moves(int length)
    {
        var shorts = SampleMemory.Shorts(length);
        var bytes = SampleMemory.Bytes(length);
        var copy = SampleMemory.Copy(new short[] { 1, -2, 3 });

        Assert.Equal(length, shorts.Length);
        Assert.Equal(length, bytes.Length);
        Assert.All(shorts, s => Assert.Equal(0, s));
        Assert.Equal(new short[] { 1, -2, 3 }, copy);
        // Pinned and large arrays are reported as generation 2 from birth: a gen-0/1 collection never touches them
        Assert.Equal(2, GC.GetGeneration(shorts));
        Assert.Equal(2, GC.GetGeneration(bytes));
        Assert.Equal(2, GC.GetGeneration(copy));
    }
}
