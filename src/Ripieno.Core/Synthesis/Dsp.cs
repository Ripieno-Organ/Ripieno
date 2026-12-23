using System.Numerics;
namespace Ripieno.Core.Synthesis;

/// <summary>Small signal tools: WAV in/out, Hann window, projection on one frequency, FFT.</summary>
public static class Dsp
{
    public sealed class Wav
    {
        public float[][] Channels = Array.Empty<float[]>();
        public int Rate;
        public int Frames => Channels.Length > 0 ? Channels[0].Length : 0;
        public float[] Mono()
        {
            var m = new float[Frames];
            foreach (var ch in Channels)
                for (int i = 0; i < m.Length; i++) m[i] += ch[i] / Channels.Length;
            return m;
        }
    }

    public static Wav ReadWav(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        var s = r.BaseStream;
        if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException(path + ": non è un WAV");
        r.ReadInt32();
        if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException(path + ": non è un WAV");
        int format = 0, channels = 0, rate = 0, bits = 0;
        byte[]? data = null;
        while (s.Position <= s.Length - 8)
        {
            string id = new string(r.ReadChars(4));
            long size = r.ReadUInt32();
            long next = s.Position + size + (size & 1);
            if (id == "fmt ")
            {
                format = r.ReadUInt16(); channels = r.ReadUInt16(); rate = r.ReadInt32();
                r.ReadInt32(); r.ReadUInt16(); bits = r.ReadUInt16();
                if (format == 0xFFFE && size >= 26) { r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32(); format = r.ReadUInt16(); }
            }
            else if (id == "data") data = r.ReadBytes((int)Math.Min(size, s.Length - s.Position));
            if (next > s.Length) break;
            s.Position = next;
        }
        if (data == null || channels <= 0) throw new InvalidDataException(path + ": senza dati");
        int width = bits / 8, frames = data.Length / (width * channels);
        var wav = new Wav { Rate = rate, Channels = new float[channels][] };
        for (int c = 0; c < channels; c++) wav.Channels[c] = new float[frames];
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++)
            {
                int o = (f * channels + c) * width;
                wav.Channels[c][f] = format == 3 ? BitConverter.ToSingle(data, o) : bits switch
                {
                    16 => BitConverter.ToInt16(data, o) / 32768f,
                    24 => (data[o] | data[o + 1] << 8 | (sbyte)data[o + 2] << 16) / 8388608f,
                    32 => BitConverter.ToInt32(data, o) / 2147483648f,
                    _ => (data[o] - 128) / 128f,
                };
            }
        return wav;
    }

    /// <summary>24-bit PCM, with a smpl chunk carrying the unity note and the loop when given.</summary>
    public static void WriteWav24(string path, float[][] ch, int rate, int unityNote, (int Start, int End)? loop) =>
        File.WriteAllBytes(path, Wav24(ch, rate, unityNote, loop));

    /// <summary>16-bit PCM WAV in memory with a little triangular dither (fixed seed, so the same bytes every time).</summary>
    public static byte[] Wav16(float[][] ch, int rate, int unityNote, (int Start, int End)? loop, int seed)
    {
        int frames = ch[0].Length, channels = ch.Length;
        int bytes = frames * channels * 2, smpl = 36 + (loop != null ? 24 : 0);
        using var ms = new MemoryStream((int)WavSize(frames, channels, 16, loop != null));
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(4 + 24 + 8 + bytes + 8 + smpl); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        var data = new byte[bytes];
        uint r = (uint)seed * 2654435761u + 12345;
        for (int f = 0, o = 0; f < frames; f++)
            for (int c = 0; c < channels; c++, o += 2)
            {
                r = r * 1664525u + 1013904223u; double d1 = (r >> 8) / 16777216.0;
                r = r * 1664525u + 1013904223u; double d2 = (r >> 8) / 16777216.0;
                int v = (int)Math.Clamp(Math.Round(ch[c][f] * 32767.0 + d1 - d2), -32768, 32767);
                data[o] = (byte)v; data[o + 1] = (byte)(v >> 8);
            }
        w.Write(data);
        w.Write("smpl"u8); w.Write(smpl);
        w.Write(0); w.Write(0); w.Write(1000000000 / rate); w.Write(unityNote); w.Write(0); w.Write(0); w.Write(0);
        w.Write(loop != null ? 1 : 0); w.Write(0);
        if (loop is { } l) { w.Write(0); w.Write(0); w.Write(l.Start); w.Write(l.End); w.Write(0); w.Write(0); }
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Bytes of a PCM WAV made here: header, data, smpl chunk.</summary>
    public static long WavSize(int frames, int channels, int bits, bool loop) => 8 + 4 + 24 + 8 + (long)frames * channels * (bits / 8) + 8 + 36 + (loop ? 24 : 0);

    /// <summary>Bytes of the file <see cref="Wav24"/> makes: header, data, smpl chunk.</summary>
    public static long Wav24Size(int frames, int channels, bool loop) => 8 + 4 + 24 + 8 + (long)frames * channels * 3 + 8 + 36 + (loop ? 24 : 0);

    /// <summary>24-bit PCM WAV in memory, with a smpl chunk carrying the unity note and the loop when given.</summary>
    public static byte[] Wav24(float[][] ch, int rate, int unityNote, (int Start, int End)? loop)
    {
        int frames = ch[0].Length, channels = ch.Length;
        int bytes = frames * channels * 3, smpl = 36 + (loop != null ? 24 : 0);
        using var ms = new MemoryStream((int)Wav24Size(frames, channels, loop != null));
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(4 + 24 + 8 + bytes + 8 + smpl); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * 3); w.Write((short)(channels * 3)); w.Write((short)24);
        w.Write("data"u8); w.Write(bytes);
        var data = new byte[bytes];
        for (int f = 0, o = 0; f < frames; f++)
            for (int c = 0; c < channels; c++, o += 3)
            {
                int v = (int)Math.Clamp(Math.Round(ch[c][f] * 8388607.0), -8388608, 8388607);
                data[o] = (byte)v; data[o + 1] = (byte)(v >> 8); data[o + 2] = (byte)(v >> 16);
            }
        w.Write(data);
        w.Write("smpl"u8); w.Write(smpl);
        w.Write(0); w.Write(0); w.Write(1000000000 / rate); w.Write(unityNote); w.Write(0); w.Write(0); w.Write(0);
        w.Write(loop != null ? 1 : 0); w.Write(0);
        if (loop is { } l) { w.Write(0); w.Write(0); w.Write(l.Start); w.Write(l.End); w.Write(0); w.Write(0); }
        w.Flush();
        return ms.ToArray();
    }

    public static double[] Hann(int n)
    {
        var w = new double[n];
        for (int i = 0; i < n; i++) w[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / n);
        return w;
    }

    /// <summary>
    /// Amplitude and phase of the component at <paramref name="freq"/> in a window centred on <paramref name="center"/>,
    /// phase referred to sample 0 (x = A cos(w n + phase)). Samples outside the signal count as silence.
    /// </summary>
    public static (double Amp, double Phase) Project(float[] x, int center, double[] win, double freq, int rate)
    {
        int start = center - win.Length / 2;
        double w = 2 * Math.PI * freq / rate;
        double c = Math.Cos(w * start), s = -Math.Sin(w * start), dc = Math.Cos(w), ds = -Math.Sin(w);
        double re = 0, im = 0, sum = 0;
        for (int i = 0; i < win.Length; i++)
        {
            int n = start + i;
            double v = n >= 0 && n < x.Length ? x[n] * win[i] : 0;
            re += v * c; im += v * s; sum += win[i];
            double nc = c * dc - s * ds; s = c * ds + s * dc; c = nc;
        }
        return (2 * Math.Sqrt(re * re + im * im) / sum, Math.Atan2(im, re));
    }

    /// <summary>Window-weighted mean square around <paramref name="center"/>.</summary>
    public static double Power(float[] x, int center, double[] win)
    {
        int start = center - win.Length / 2;
        double acc = 0, sum = 0;
        for (int i = 0; i < win.Length; i++)
        {
            int n = start + i;
            double v = n >= 0 && n < x.Length ? x[n] : 0;
            acc += v * v * win[i]; sum += win[i];
        }
        return acc / sum;
    }

    public static double Wrap(double a)
    {
        a %= 2 * Math.PI;
        if (a > Math.PI) a -= 2 * Math.PI;
        if (a <= -Math.PI) a += 2 * Math.PI;
        return a;
    }

    /// <summary>In-place radix-2 FFT (inverse without the 1/n scale).</summary>
    public static void Fft(Span<double> re, Span<double> im, bool inverse = false)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        // The turns from a table made once per size, laid out stage by stage (those of the stage with half-length h at
        // h..2h-1): no chain of products from one butterfly to the next, and four butterflies at a time (25 Nov 2026)
        var (cos, sin) = Turns.GetOrAdd(n, static size =>
        {
            var c = new double[Math.Max(2, size)]; var s = new double[Math.Max(2, size)];
            for (int h = 1; h < size; h <<= 1)
                for (int k = 0; k < h; k++) (s[h + k], c[h + k]) = Math.SinCos(Math.PI * k / h);
            return (c, s);
        });
        double sign = inverse ? 1 : -1;
        int lanes = System.Numerics.Vector<double>.Count;
        var signs = new System.Numerics.Vector<double>(sign);
        for (int half = 1; half < n; half <<= 1)
            for (int i = 0; i < n; i += 2 * half)
            {
                int k = 0;
                for (; k <= half - lanes; k += lanes)
                {
                    int u = i + k, v = u + half;
                    var cr = System.Numerics.Vector.LoadUnsafe(ref cos[half + k]); var ci = System.Numerics.Vector.LoadUnsafe(ref sin[half + k]) * signs;
                    var vr = System.Numerics.Vector.LoadUnsafe(ref re[v]); var vi = System.Numerics.Vector.LoadUnsafe(ref im[v]);
                    var ur = System.Numerics.Vector.LoadUnsafe(ref re[u]); var ui = System.Numerics.Vector.LoadUnsafe(ref im[u]);
                    var tr = vr * cr - vi * ci; var ti = vr * ci + vi * cr;
                    (ur - tr).StoreUnsafe(ref re[v]); (ui - ti).StoreUnsafe(ref im[v]);
                    (ur + tr).StoreUnsafe(ref re[u]); (ui + ti).StoreUnsafe(ref im[u]);
                }
                for (; k < half; k++)
                {
                    int u = i + k, v = u + half;
                    double cr = cos[half + k], ci = sign * sin[half + k];
                    double tr = re[v] * cr - im[v] * ci, ti = re[v] * ci + im[v] * cr;
                    re[v] = re[u] - tr; im[v] = im[u] - ti; re[u] += tr; im[u] += ti;
                }
            }
    }

    /// <summary>cos and sin of pi k / h at index h + k, for every stage h of a transform of n points: one table per size.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (double[] Cos, double[] Sin)> Turns = new();
    /// <summary>
    /// into[at + n] += (amp + n * dAmp) * cos(angle + n * dAngle) for n below <paramref name="len"/>: a stretch where a
    /// sine's level and phase move in a straight line. One phasor per lane of the processor's vectors, turned by
    /// multiplication: two sines for the whole stretch (25 Nov 2026).
    /// </summary>
    public static void AddTurning(double[] into, int at, int len, double amp, double dAmp, double angle, double dAngle)
    {
        var (s, c) = Math.SinCos(angle);
        var (ds, dc) = Math.SinCos(dAngle);
        int lanes = System.Numerics.Vector<double>.Count, i = 0;
        if (len >= lanes)
        {
            Span<double> cs = stackalloc double[lanes], sn = stackalloc double[lanes], am = stackalloc double[lanes];
            double tc = 1, ts = 0;
            for (int j = 0; j < lanes; j++)
            {
                cs[j] = c; sn[j] = s; am[j] = amp + j * dAmp;
                double r = c * dc - s * ds; s = c * ds + s * dc; c = r;
                r = tc * dc - ts * ds; ts = tc * ds + ts * dc; tc = r;
            }
            var vc = new System.Numerics.Vector<double>(cs); var vs = new System.Numerics.Vector<double>(sn); var va = new System.Numerics.Vector<double>(am);
            var stepC = new System.Numerics.Vector<double>(tc); var stepS = new System.Numerics.Vector<double>(ts); var stepA = new System.Numerics.Vector<double>(lanes * dAmp);
            for (; i <= len - lanes; i += lanes)
            {
                (new System.Numerics.Vector<double>(into, at + i) + va * vc).CopyTo(into, at + i);
                var next = vc * stepC - vs * stepS; vs = vc * stepS + vs * stepC; vc = next;
                va += stepA;
            }
            c = vc[0]; s = vs[0];
        }
        for (; i < len; i++)
        {
            into[at + i] += (amp + i * dAmp) * c;
            double r = c * dc - s * ds; s = c * ds + s * dc; c = r;
        }
    }

    public static int NextPow2(int n) { int p = 1; while (p < n) p <<= 1; return p; }
}
