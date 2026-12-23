using System.Numerics;

namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// A lossless codec for 16-bit audio that favours decoding speed: second-order prediction per channel, and in each
/// block every residual takes the same number of bits. No entropy coding, so about 1 GB/s per core.
/// </summary>
public static class DeltaBlock
{
    private const int Block = 64;

    /// <summary>Bytes that always suffice for <paramref name="samples"/> samples: a second-order residual takes at most 19 bits.</summary>
    public static int MaxEncodedBytes(int samples, int channels) => samples / 8 * 19 + (samples / Block + channels + 1) * 3;

    /// <returns>The bytes written to <paramref name="target"/>.</returns>
    public static int Encode(ReadOnlySpan<short> samples, int channels, Span<byte> target) => Encode(samples, channels, target, -1, out _);

    /// <summary>
    /// As above, and tells where in the stream the block starting at frame <paramref name="markFrame"/> (a multiple of 64)
    /// of the first channel begins: with the two samples before it, a decoder can start from there (<see cref="Cursor"/>).
    /// </summary>
    /// <param name="markPos">The byte position of that block, -1 when there is none.</param>
    public static int Encode(ReadOnlySpan<short> samples, int channels, Span<byte> target, int markFrame, out int markPos)
    {
        int pos = 0, frames = samples.Length / channels;
        markPos = -1;
        Span<uint> residuals = stackalloc uint[Block];
        for (int c = 0; c < channels; c++)
        {
            int p1 = 0, p2 = 0;
            for (int at = 0; at < frames; at += Block)
            {
                int n = Math.Min(Block, frames - at);
                if (c == 0 && at == markFrame) markPos = pos;
                uint all = 0;
                for (int i = 0; i < n; i++)
                {
                    int x = samples[(at + i) * channels + c], d = x - 2 * p1 + p2;
                    p2 = p1;
                    p1 = x;
                    uint z = (uint)((d << 1) ^ (d >> 31));
                    residuals[i] = z;
                    all |= z;
                }
                int bits = 32 - BitOperations.LeadingZeroCount(all), have = 0;
                target[pos++] = (byte)bits;
                ulong word = 0;
                for (int i = 0; i < n; i++)
                {
                    word |= (ulong)residuals[i] << have;
                    have += bits;
                    while (have >= 8)
                    {
                        target[pos++] = (byte)word;
                        word >>= 8;
                        have -= 8;
                    }
                }
                if (have > 0) target[pos++] = (byte)word;
            }
        }
        return pos;
    }

    /// <summary>Where a single-channel stream was left by <see cref="DecodeNext"/>: byte position and the two last samples (pack.rs, Cursor).</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Cursor
    {
        internal int Pos, P1, P2;

        /// <summary>A cursor at the start of a block: its byte position and the two samples before it (last, the one before).</summary>
        internal static Cursor At(int pos, int last, int beforeLast) => new() { Pos = pos, P1 = last, P2 = beforeLast };
    }

    // The decoding is the native engine's (pack.rs, 12 Dec 2026: its decoders read the samples on demand with it,
    // and this side asks there for everything else, so there is one decoder)

    /// <summary>Damaged bytes, told as the C# decoder told them (the readers of a package expect this).</summary>
    internal static void Check(int answer)
    {
        if (answer == 2) throw new OutOfMemoryException();
        if (answer != 0) throw new IndexOutOfRangeException();
    }

    /// <summary>
    /// Decodes the next <paramref name="samples"/>.Length samples of a single-channel stream from where <paramref name="cursor"/>
    /// was left: bit-exact with <see cref="Decode"/> when every call but the last asks for a multiple of 64 samples.
    /// </summary>
    public static unsafe void DecodeNext(ReadOnlySpan<byte> encoded, ref Cursor cursor, Span<short> samples)
    {
        Sound.NativeAudio.EnsureReady();
        fixed (byte* e = encoded)
        fixed (short* s = samples)
        fixed (Cursor* c = &cursor)
            Check(Sound.NativeAudio.ripieno_pack_next(e, encoded.Length, c, s, samples.Length));
    }

    /// <summary>Fills <paramref name="samples"/>; damaged input ends in an IndexOutOfRangeException or wrong samples, never outside the spans.</summary>
    public static unsafe void Decode(ReadOnlySpan<byte> encoded, Span<short> samples, int channels)
    {
        Sound.NativeAudio.EnsureReady();
        fixed (byte* e = encoded)
        fixed (short* s = samples)
            Check(Sound.NativeAudio.ripieno_pack_whole(e, encoded.Length, s, samples.Length, channels));
    }
}
