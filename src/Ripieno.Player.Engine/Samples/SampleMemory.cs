namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// The arrays the samples live in. Under 85 000 bytes .NET would put an array among the small objects, which the
/// collector moves: thousands of them (the half-second starts of «Su richiesta», the low bytes of 24 bit, the short
/// pipes) sat in the young generations after a load, and the first gen-1 collection while playing compacted them
/// with the audio stopped. 14 Nov 2026, Skinner at home, 24 bit on demand, 3.4 GB of starts: «GC gen 1 blocking
/// compacting 6.7 ms» = one late block, heard. Pinned arrays are never moved and never looked at by a gen-0/1
/// collection, like the big ones.
/// </summary>
internal static class SampleMemory
{
    // The runtime's large-object threshold: from here an array is already out of the generations that are compacted
    private const int LargeBytes = 85_000;

    public static short[] Shorts(int length) => length * sizeof(short) >= LargeBytes || length == 0
        ? new short[length]
        : GC.AllocateArray<short>(length, pinned: true);

    public static byte[] Bytes(int length) => length >= LargeBytes || length == 0
        ? new byte[length]
        : GC.AllocateArray<byte>(length, pinned: true);

    /// <summary>
    /// The same arrays not cleared first, for who writes every element at once (a sample decoded whole): clearing
    /// gigabytes that are written over a moment later was time of the load for nothing (28 Dec 2026).
    /// Never for an array read before it is full (a sample decoded a piece at a time).
    /// </summary>
    public static short[] ShortsToFill(int length) => length == 0 ? [] : GC.AllocateUninitializedArray<short>(length, pinned: length * sizeof(short) < LargeBytes);

    public static byte[] BytesToFill(int length) => length == 0 ? [] : GC.AllocateUninitializedArray<byte>(length, pinned: length < LargeBytes);

    public static short[] Copy(ReadOnlySpan<short> source)
    {
        var copy = Shorts(source.Length);
        source.CopyTo(copy);
        return copy;
    }

    public static byte[] Copy(ReadOnlySpan<byte> source)
    {
        var copy = Bytes(source.Length);
        source.CopyTo(copy);
        return copy;
    }
}
