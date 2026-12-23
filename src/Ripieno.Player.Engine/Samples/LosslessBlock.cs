namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// A lossless codec for blocks of 16-bit audio, in the manner of FLAC's fixed predictors: each channel (stereo
/// as left and left minus right) is predicted from its last samples with the order 0..3 polynomial that leaves
/// the smallest residuals, and the residuals are Rice coded with the best parameter. What comes out is the
/// input to the bit. A release tail decays slowly and smoothly, so it shrinks to about half; the user can pick
/// it instead of Opus when memory runs out (26 Oct 2026: "senza perdita, anche se comprime meno").
/// </summary>
public static class LosslessBlock
{
    private const int MaxOrder = 3, EscapeQuotient = 31, EscapeBits = 24;

    /// <summary>Appends one block of <paramref name="frames"/> interleaved frames to <paramref name="output"/>.</summary>
    public static void Encode(ReadOnlySpan<short> interleaved, int frames, int channels, List<byte> output)
    {
        if (channels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(channels));
        var bits = new BitWriter(output);
        Span<int> signal = frames <= 4096 ? stackalloc int[frames] : new int[frames];
        for (int c = 0; c < channels; c++)
        {
            for (int i = 0; i < frames; i++)
                signal[i] = channels == 1 || c == 0 ? interleaved[i * channels]
                    : interleaved[i * channels] - interleaved[i * channels + 1];   // side = left - right
            EncodeChannel(signal, ref bits);
        }
        bits.Flush();
    }

    /// <summary>Decodes one block written by <see cref="Encode"/> into <paramref name="interleaved"/>; returns the bytes it used.</summary>
    public static int Decode(ReadOnlySpan<byte> input, Span<short> interleaved, int frames, int channels)
    {
        var bits = new BitReader(input);
        for (int c = 0; c < channels; c++)
        {
            int order = bits.Read(2), k = bits.Read(5);
            int x1 = 0, x2 = 0, x3 = 0;   // the last three samples, newest first
            for (int i = 0; i < frames; i++)
            {
                int value;
                if (i < order) value = Unzigzag(bits.Read(18));
                else
                {
                    int residual = Unzigzag(bits.ReadRice(k, EscapeQuotient, EscapeBits));
                    value = residual + order switch
                    {
                        0 => 0,
                        1 => x1,
                        2 => 2 * x1 - x2,
                        _ => 3 * x1 - 3 * x2 + x3,
                    };
                }
                x3 = x2; x2 = x1; x1 = value;
                int at = i * channels;
                if (channels == 1 || c == 0) interleaved[at] = (short)value;
                else interleaved[at + 1] = (short)(interleaved[at] - value);   // right = left - side
            }
        }
        return bits.BytesUsed;
    }

    private static void EncodeChannel(ReadOnlySpan<int> x, ref BitWriter bits)
    {
        // The predictor that leaves the least to code
        int bestOrder = 0;
        long bestSum = long.MaxValue;
        for (int order = 0; order <= MaxOrder; order++)
        {
            long sum = 0;
            for (int i = order; i < x.Length; i++) sum += Math.Abs(Residual(x, i, order));
            if (sum < bestSum) { bestSum = sum; bestOrder = order; }
        }
        int n = Math.Max(1, x.Length - bestOrder);
        // Rice parameter near log2 of the mean residual, refined by counting bits
        double mean = (double)bestSum / n;
        int guess = mean < 1 ? 0 : Math.Min(20, (int)Math.Log2(mean));
        int bestK = guess;
        long bestBits = long.MaxValue;
        for (int k = Math.Max(0, guess - 1); k <= Math.Min(30, guess + 2); k++)
        {
            long total = 0;
            for (int i = bestOrder; i < x.Length; i++) total += RiceBits(Zigzag(Residual(x, i, bestOrder)), k);
            if (total < bestBits) { bestBits = total; bestK = k; }
        }

        bits.Write(bestOrder, 2);
        bits.Write(bestK, 5);
        for (int i = 0; i < x.Length; i++)
        {
            if (i < bestOrder) bits.Write(Zigzag(x[i]), 18);
            else bits.WriteRice(Zigzag(Residual(x, i, bestOrder)), bestK, EscapeQuotient, EscapeBits);
        }
    }

    private static int Residual(ReadOnlySpan<int> x, int i, int order) => order switch
    {
        0 => x[i],
        1 => x[i] - x[i - 1],
        2 => x[i] - 2 * x[i - 1] + x[i - 2],
        _ => x[i] - 3 * x[i - 1] + 3 * x[i - 2] - x[i - 3],
    };

    private static int Zigzag(int v) => (v << 1) ^ (v >> 31);
    private static int Unzigzag(int u) => (u >>> 1) ^ -(u & 1);

    private static long RiceBits(int u, int k)
    {
        int q = u >>> k;
        return q >= EscapeQuotient ? EscapeQuotient + EscapeBits : q + 1 + k;
    }

    private struct BitWriter(List<byte> output)
    {
        private ulong _acc;
        private int _count;

        public void Write(int value, int bits)
        {
            _acc = (_acc << bits) | ((ulong)(uint)value & ((1UL << bits) - 1));
            _count += bits;
            while (_count >= 8)
            {
                _count -= 8;
                output.Add((byte)(_acc >> _count));
            }
        }

        /// <summary>Unary quotient (ones ended by a zero) then k bits; a huge quotient escapes to a plain value.</summary>
        public void WriteRice(int u, int k, int escape, int escapeBits)
        {
            int q = u >>> k;
            if (q >= escape)
            {
                for (int i = 0; i < escape; i++) Write(1, 1);
                Write(u, escapeBits);
                return;
            }
            for (int i = 0; i < q; i++) Write(1, 1);
            Write(0, 1);
            if (k > 0) Write(u, k);
        }

        public void Flush()
        {
            if (_count > 0) output.Add((byte)(_acc << (8 - _count)));
            _acc = 0;
            _count = 0;
        }
    }

    private ref struct BitReader(ReadOnlySpan<byte> input)
    {
        private readonly ReadOnlySpan<byte> _input = input;
        private int _bit;

        public readonly int BytesUsed => (_bit + 7) >> 3;

        public int Read(int bits)
        {
            if (bits == 0) return 0;
            int value = (int)(Peek() >> (64 - bits));
            Skip(bits);
            return value;
        }

        public int ReadRice(int k, int escape, int escapeBits)
        {
            int q = System.Numerics.BitOperations.LeadingZeroCount(~Peek());   // the ones of the unary quotient
            if (q >= escape)
            {
                Skip(escape);
                return Read(escapeBits);
            }
            Skip(q + 1);
            return (q << k) | Read(k);
        }

        /// <summary>The next bits at the top of the word, at least 57 valid; zeros past the end of the input.</summary>
        private readonly ulong Peek()
        {
            int at = _bit >> 3;
            ulong word;
            if (at + 8 <= _input.Length) word = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(_input[at..]);
            else
            {
                word = 0;
                for (int i = 0; i < 8; i++) word = (word << 8) | (at + i < _input.Length ? _input[at + i] : (byte)0);
            }
            return word << (_bit & 7);
        }

        private void Skip(int bits)
        {
            _bit += bits;
            if (_bit > _input.Length * 8) throw new InvalidDataException(L.T("Blocco senza perdita troncato."));
        }
    }
}
