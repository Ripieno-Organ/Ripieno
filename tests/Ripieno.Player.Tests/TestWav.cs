using System.Text;

namespace Ripieno.Player.Tests;

/// <summary>Builds WAV files in memory: a sine of known pitch, with optional loops and cue points.</summary>
internal static class TestWav
{
    public static byte[] Sine(double hz, double seconds, int rate = 48000, int bits = 16, int channels = 1,
        double amplitude = 0.5, (int Start, int End)[]? loops = null, int[]? cues = null, int unityNote = 0,
        bool extensible = false, bool isFloat = false)
    {
        int frames = (int)(seconds * rate);
        var samples = new double[frames * channels];
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++)
                samples[f * channels + c] = amplitude * Math.Sin(2 * Math.PI * hz * f / rate) * (c == 1 ? -1 : 1);
        return Build(samples, rate, bits, channels, loops, cues, unityNote, extensible, isFloat);
    }

    public static byte[] Build(double[] samples, int rate, int bits, int channels,
        (int Start, int End)[]? loops = null, int[]? cues = null, int unityNote = 0, bool extensible = false, bool isFloat = false)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(0);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));

        int bytesPerSample = bits / 8;
        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(extensible ? 40 : 16);
        w.Write((ushort)(extensible ? 0xFFFE : isFloat ? 3 : 1));
        w.Write((ushort)channels);
        w.Write(rate);
        w.Write(rate * channels * bytesPerSample);
        w.Write((ushort)(channels * bytesPerSample));
        w.Write((ushort)bits);
        if (extensible)
        {
            w.Write((ushort)22);
            w.Write((ushort)bits);
            w.Write(channels == 1 ? 4 : 3);
            w.Write((ushort)(isFloat ? 3 : 1));
            w.Write(new byte[14]);
        }

        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(samples.Length * bytesPerSample);
        foreach (double s in samples)
        {
            if (isFloat) { w.Write((float)s); continue; }
            switch (bits)
            {
                case 8: w.Write((byte)Math.Clamp(Math.Round(s * 127) + 128, 0, 255)); break;
                case 16: w.Write((short)Math.Clamp(Math.Round(s * 32767), short.MinValue, short.MaxValue)); break;
                case 24:
                    int v = (int)Math.Clamp(Math.Round(s * 8388607), -8388608, 8388607);
                    w.Write((byte)v); w.Write((byte)(v >> 8)); w.Write((byte)(v >> 16));
                    break;
                case 32: w.Write((int)Math.Clamp(Math.Round(s * 2147483647.0), int.MinValue, int.MaxValue)); break;
            }
        }
        if ((samples.Length * bytesPerSample) % 2 == 1) w.Write((byte)0);

        if (loops != null || unityNote != 0)
        {
            loops ??= [];
            w.Write(Encoding.ASCII.GetBytes("smpl"));
            w.Write(36 + loops.Length * 24);
            w.Write(0); w.Write(0);
            w.Write((int)(1_000_000_000L / rate));
            w.Write(unityNote);
            w.Write(0); w.Write(0); w.Write(0);
            w.Write(loops.Length);
            w.Write(0);
            for (int i = 0; i < loops.Length; i++)
            {
                w.Write(i); w.Write(0); w.Write(loops[i].Start); w.Write(loops[i].End); w.Write(0); w.Write(0);
            }
        }

        if (cues != null)
        {
            w.Write(Encoding.ASCII.GetBytes("cue "));
            w.Write(4 + cues.Length * 24);
            w.Write(cues.Length);
            for (int i = 0; i < cues.Length; i++)
            {
                w.Write(i); w.Write(cues[i]); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(0); w.Write(0); w.Write(cues[i]);
            }
        }

        w.Flush();
        var bytes = ms.ToArray();
        BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);
        return bytes;
    }

    /// <summary>Frequency of a mono or left-channel signal from its rising zero crossings.</summary>
    public static double MeasureHz(ReadOnlySpan<float> stereo, int rate, int skipFrames = 0)
    {
        int frames = stereo.Length / 2;
        int first = -1, last = -1, count = 0;
        for (int f = skipFrames + 1; f < frames; f++)
        {
            if (stereo[2 * (f - 1)] < 0 && stereo[2 * f] >= 0)
            {
                if (first < 0) first = f; else count++;
                last = f;
            }
        }
        return count == 0 ? 0 : count * (double)rate / (last - first);
    }

    /// <summary>
    /// How much of the left channel is the sine at <paramref name="hz"/>: power at that frequency
    /// (Goertzel) over everything else, in dB. A pure sine scores high; aliasing and distortion lower it.
    /// </summary>
    /// <summary>Amplitude of the sine at <paramref name="hz"/> in the left channel, by least squares.</summary>
    public static double FitAmplitude(ReadOnlySpan<float> stereo, double hz, int rate, int skipFrames)
    {
        int frames = stereo.Length / 2 - skipFrames;
        double w = 2 * Math.PI * hz / rate, a = 0, b = 0;
        for (int f = 0; f < frames; f++)
        {
            double x = stereo[2 * (skipFrames + f)];
            a += x * Math.Sin(w * f);
            b += x * Math.Cos(w * f);
        }
        return Math.Sqrt(a * a + b * b) * 2.0 / frames;
    }

    public static double PurityDb(ReadOnlySpan<float> stereo, double hz, int rate, int skipFrames)
    {
        // Least-squares fit of a sine at hz (the 2x2 normal equations: a plain correlation is exact only over a whole
        // number of periods and stops at about 70 dB otherwise), then the residual is everything else
        int frames = stereo.Length / 2 - skipFrames;
        double w = 2 * Math.PI * hz / rate, ss = 0, cc = 0, sc = 0, xs = 0, xc = 0;
        for (int f = 0; f < frames; f++)
        {
            double sin = Math.Sin(w * f), cos = Math.Cos(w * f), x = stereo[2 * (skipFrames + f)];
            ss += sin * sin; cc += cos * cos; sc += sin * cos; xs += x * sin; xc += x * cos;
        }
        double det = ss * cc - sc * sc, a = (xs * cc - xc * sc) / det, b = (xc * ss - xs * sc) / det;
        double tone = 0, rest = 0;
        for (int f = 0; f < frames; f++)
        {
            double fit = a * Math.Sin(w * f) + b * Math.Cos(w * f);
            double x = stereo[2 * (skipFrames + f)];
            tone += fit * fit;
            rest += (x - fit) * (x - fit);
        }
        return 10 * Math.Log10(tone / Math.Max(rest, 1e-18));
    }

    public static float Peak(ReadOnlySpan<float> stereo, int fromFrame, int toFrame)
    {
        float peak = 0;
        for (int f = fromFrame; f < toFrame; f++) peak = Math.Max(peak, Math.Abs(stereo[2 * f]));
        return peak;
    }
}
