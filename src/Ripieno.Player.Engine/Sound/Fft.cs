using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// In-place radix-2 complex FFT in single precision, for one power-of-two size, re/im split.
/// Twiddles (one contiguous table per stage) and the bit-reversal permutation are computed once,
/// so a transform never allocates: the audio thread can call it. The stages whose butterflies
/// span at least a vector run on <see cref="Vector{T}"/>, the first three scalar. The inverse
/// divides by N, so Inverse(Forward(x)) = x.
/// </summary>
internal sealed class Fft
{
    private readonly float[] _cos, _sin;   // stage with half-length h uses entries [h, 2h)
    private readonly int[] _reverse;

    public Fft(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0) throw new ArgumentException("La FFT vuole una potenza di 2", nameof(size));
        Size = size;
        _cos = new float[size];
        _sin = new float[size];
        for (int half = 1; half < size; half <<= 1)
            for (int k = 0; k < half; k++)
            {
                double a = -Math.PI * k / half;
                _cos[half + k] = (float)Math.Cos(a);
                _sin[half + k] = (float)Math.Sin(a);
            }
        _reverse = new int[size];
        int bits = int.TrailingZeroCount(size);
        for (int i = 0; i < size; i++)
            _reverse[i] = (int)(ReverseBits((uint)i) >> (32 - bits));
    }

    public int Size { get; }

    private static uint ReverseBits(uint v)
    {
        v = ((v >> 1) & 0x55555555u) | ((v & 0x55555555u) << 1);
        v = ((v >> 2) & 0x33333333u) | ((v & 0x33333333u) << 2);
        v = ((v >> 4) & 0x0F0F0F0Fu) | ((v & 0x0F0F0F0Fu) << 4);
        v = ((v >> 8) & 0x00FF00FFu) | ((v & 0x00FF00FFu) << 8);
        return (v >> 16) | (v << 16);
    }

    public void Forward(Span<float> re, Span<float> im) => Transform(re, im, 1f);

    public void Inverse(Span<float> re, Span<float> im)
    {
        Transform(re, im, -1f);
        float scale = 1f / Size;
        for (int i = 0; i < Size; i++) { re[i] *= scale; im[i] *= scale; }
    }

    private void Transform(Span<float> re, Span<float> im, float sign)
    {
        int n = Size;
        if (re.Length < n || im.Length < n) throw new ArgumentException("Buffer più corto della FFT");
        re = re[..n];
        im = im[..n];

        ref float r0 = ref MemoryMarshal.GetReference(re);
        ref float i0 = ref MemoryMarshal.GetReference(im);
        ref int rev = ref MemoryMarshal.GetReference(_reverse.AsSpan());
        for (int i = 0; i < n; i++)
        {
            int j = Unsafe.Add(ref rev, i);
            if (j > i)
            {
                (Unsafe.Add(ref r0, i), Unsafe.Add(ref r0, j)) = (Unsafe.Add(ref r0, j), Unsafe.Add(ref r0, i));
                (Unsafe.Add(ref i0, i), Unsafe.Add(ref i0, j)) = (Unsafe.Add(ref i0, j), Unsafe.Add(ref i0, i));
            }
        }

        ref float cos = ref MemoryMarshal.GetReference(_cos.AsSpan());
        ref float sin = ref MemoryMarshal.GetReference(_sin.AsSpan());
        int width = Vector<float>.Count;
        int half = 1;
        for (; half < n && half < width; half <<= 1)
        {
            int len = half << 1;
            for (int start = 0; start < n; start += len)
                for (int k = 0; k < half; k++)
                {
                    float wr = Unsafe.Add(ref cos, half + k), wi = sign * Unsafe.Add(ref sin, half + k);
                    int a = start + k, b = a + half;
                    ref float ra = ref Unsafe.Add(ref r0, a); ref float ia = ref Unsafe.Add(ref i0, a);
                    ref float rb = ref Unsafe.Add(ref r0, b); ref float ib = ref Unsafe.Add(ref i0, b);
                    float xr = rb, xi = ib;
                    float yr = xr * wr - xi * wi;
                    float yi = xr * wi + xi * wr;
                    rb = ra - yr; ib = ia - yi;
                    ra += yr; ia += yi;
                }
        }

        if (half >= n) return;
        var vre = MemoryMarshal.Cast<float, Vector<float>>(re);
        var vim = MemoryMarshal.Cast<float, Vector<float>>(im);
        var vcos = MemoryMarshal.Cast<float, Vector<float>>(_cos.AsSpan());
        var vsin = MemoryMarshal.Cast<float, Vector<float>>(_sin.AsSpan());
        var vsign = new Vector<float>(sign);
        for (; half < n; half <<= 1)
        {
            int len = half << 1;
            int hv = half / width, lenv = len / width;
            for (int start = 0; start < n / width; start += lenv)
                for (int k = 0; k < hv; k++)
                {
                    var wr = vcos[hv + k];
                    var wi = vsign * vsin[hv + k];
                    int a = start + k, b = a + hv;
                    var xr = vre[b]; var xi = vim[b];
                    var yr = xr * wr - xi * wi;
                    var yi = xr * wi + xi * wr;
                    var ar = vre[a]; var ai = vim[a];
                    vre[b] = ar - yr; vim[b] = ai - yi;
                    vre[a] = ar + yr; vim[a] = ai + yi;
                }
        }
    }
}
