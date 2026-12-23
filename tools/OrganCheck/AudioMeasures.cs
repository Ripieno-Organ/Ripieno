namespace Ripieno.OrganCheck;

/// <summary>What a stretch of stereo output sounds like, in numbers: level, clipping, offset, clicks.</summary>
internal sealed record AudioStats(double PeakDb, long OverFullScale, double RmsDb, double DcOffset, int Clicks, double FirstClickSeconds)
{
    public static double Db(double linear) => linear <= 1e-10 ? -200 : 20 * Math.Log10(linear);
}

internal static class AudioMeasures
{
    /// <summary>
    /// Measures interleaved stereo. A click is a jump between two samples far larger than the signal around it does:
    /// above 0.05 of full scale and 12 times the mean jump of the 10 ms before (a real pipe never moves like that).
    /// </summary>
    public static AudioStats Measure(ReadOnlySpan<float> stereo, int rate)
    {
        double peak = 0, sum = 0, dc = 0;
        long over = 0;
        int clicks = 0;
        double firstClick = -1;
        int window = rate / 100;
        var jumps = new double[2];
        var history = new double[2, window];
        int frames = stereo.Length / 2;
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < 2; c++)
            {
                float x = stereo[2 * f + c];
                double a = Math.Abs(x);
                if (a > peak) peak = a;
                if (a > 1.0) over++;
                sum += x * (double)x;
                dc += x;
                if (f == 0) continue;
                double jump = Math.Abs(x - stereo[2 * (f - 1) + c]);
                int slot = f % window;
                double mean = jumps[c] / Math.Min(f, window);
                if (f > window && jump > 0.05 && jump > 12 * mean)
                {
                    clicks++;
                    if (firstClick < 0) firstClick = (double)f / rate;
                }
                jumps[c] += jump - history[c, slot];
                history[c, slot] = jump;
            }
        int n = Math.Max(1, frames * 2);
        return new AudioStats(AudioStats.Db(peak), over, AudioStats.Db(Math.Sqrt(sum / n)), dc / n, clicks, firstClick);
    }

    /// <summary>Correlation of left and right (1 = the same signal on both sides, 0 = unrelated); 1 when silent.</summary>
    public static double Correlation(ReadOnlySpan<float> stereo)
    {
        double ll = 0, rr = 0, lr = 0;
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            double l = stereo[i], r = stereo[i + 1];
            ll += l * l; rr += r * r; lr += l * r;
        }
        return ll <= 0 || rr <= 0 ? 1 : lr / Math.Sqrt(ll * rr);
    }

    /// <summary>Left and right summed to mono, for the pitch detector.</summary>
    public static float[] Mono(ReadOnlySpan<float> stereo)
    {
        var mono = new float[stereo.Length / 2];
        for (int i = 0; i < mono.Length; i++) mono[i] = 0.5f * (stereo[2 * i] + stereo[2 * i + 1]);
        return mono;
    }

    /// <summary>Writes 32-bit float stereo, readable by any editor.</summary>
    public static void WriteWav(string path, ReadOnlySpan<float> stereo, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        int bytes = stereo.Length * 4;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)3); w.Write((short)2); w.Write(rate); w.Write(rate * 8); w.Write((short)8); w.Write((short)32);
        w.Write("data"u8); w.Write(bytes);
        foreach (float s in stereo) w.Write(s);
    }
}
