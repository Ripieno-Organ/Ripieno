namespace Ripieno.Core.Synthesis;

/// <summary>
/// The full portrait of one real pipe (21 Nov 2026, user: «tutte le misure precise per riportare tutti i colori del
/// suono, il corpo, la sua vita»). Numbers only, never sample data: every harmonic with its level, phase and how it
/// moves, and beside them everything that is NOT a harmonic (wind, pipe body, room) as a fine spectrum, followed in time
/// through the attack and the release. What the harmonics do not carry goes to the «breath», so nothing is left out.
/// </summary>
public sealed class PipeCopy
{
    public int Note { get; set; }
    public double F0 { get; set; }
    public double Cents { get; set; }
    /// <summary>Slow sway of the pitch: phase of the fundamental, radians, standard deviation in each band of <see cref="CopyLayout.SwayEdges"/>.</summary>
    public double[] PitchSway { get; set; } = [];
    /// <summary>Pitch through the release (phase of the fundamental, radians, per hop): it often sags as the wind leaves.</summary>
    public double[] ReleasePitch { get; set; } = [];
    /// <summary>Window (samples) whose centre the first release hop refers to.</summary>
    public int ReleaseWindow { get; set; }
    /// <summary>One side for a mono source, left and right for a stereo one.</summary>
    public List<ChannelCopy> Channels { get; set; } = new();
    /// <summary>
    /// How much the two sides move together (1) or each on its own (0), against each other below zero: the level and the
    /// phase of each harmonic, and the breath at <see cref="CopyLayout.FineCentres"/>. In a real recording the two
    /// sides are never one sound filtered twice: this is what keeps the image alive (21 Nov 2026).
    /// </summary>
    public double[] AmpTogether { get; set; } = [];
    public double[] PhaseTogether { get; set; } = [];
    public double[] BreathTogether { get; set; } = [];
}

/// <summary>What one side (microphone channel) of the pipe sounds like.</summary>
public sealed class ChannelCopy
{
    /// <summary>Steady amplitude of each harmonic (index 0 = fundamental), full scale = 1.</summary>
    public double[] Amp { get; set; } = [];
    /// <summary>Steady phase of each harmonic against the fundamental of the first side: the shape of the wave and the place in the image.</summary>
    public double[] Phase { get; set; } = [];
    /// <summary>Sway of each harmonic on its own, per band: amplitude (fraction) and phase (radians).</summary>
    public double[][] AmpSway { get; set; } = [];
    public double[][] PhaseSway { get; set; } = [];
    /// <summary>What is left of the steady sound once the harmonics are taken off: power per Hz at <see cref="CopyLayout.FineCentres"/>.</summary>
    public double[] Breath { get; set; } = [];
    /// <summary>Attack of every harmonic, every <see cref="CopyLayout.AttackHop"/> samples: amplitude against the steady one, phase against its last value.</summary>
    public double[][] AttackAmp { get; set; } = [];
    public double[][] AttackPhase { get; set; } = [];
    /// <summary>Breath of the attack: mean square in each third-octave band, every <see cref="CopyLayout.BreathHop"/> samples ([hop][band]).</summary>
    public double[][] AttackBreath { get; set; } = [];
    /// <summary>Release of every harmonic, every <see cref="CopyLayout.ReleaseHop"/> samples, against the steady amplitude.</summary>
    public double[][] ReleaseAmp { get; set; } = [];
    /// <summary>Breath of the release ([hop][band]): the body of pipe and room that keeps sounding when the key is let go.</summary>
    public double[][] ReleaseBreath { get; set; } = [];
}

public sealed class RankCopy
{
    public string Source { get; set; } = "";
    public int Rate { get; set; }
    public List<PipeCopy> Pipes { get; set; } = new();
}

/// <summary>Time grids and bands shared by the measure and the synthesis of a <see cref="PipeCopy"/>.</summary>
public static class CopyLayout
{
    public const int AttackHop = 192, AttackHops = 375, BreathHop = 480, ReleaseHop = 480, MaxReleaseHops = 600, SwayHop = 240;
    public const int AttackFrames = AttackHop * AttackHops;
    /// <summary>Edges (Hz) of the bands the slow movements are measured in.</summary>
    // The first band is the slowest movement the loop can hold
    public static readonly double[] SwayEdges = [0.08, 0.25, 0.5, 1, 2, 4, 8, 16, 32];
    /// <summary>Twelfth-octave centres from 20 Hz up: fine enough to keep the body between the low harmonics.</summary>
    public static readonly double[] FineCentres = Enumerable.Range(0, 120).Select(i => 20 * Math.Pow(2, i / 12.0)).ToArray();
    public static int Bands => SynthLayout.BandCentres.Length;
    /// <summary>The third-octave band (index in <see cref="SynthLayout.BandCentres"/>) a frequency belongs to.</summary>
    public static int BandOf(double hz) => Math.Clamp((int)Math.Round(3 * Math.Log2(Math.Max(hz, 1) / 1000)) + 16, 0, Bands - 1);
}

/// <summary>Spectra and shaped noise for the pipe copy.</summary>
public static class CopyDsp
{
    /// <summary>Averaged spectrum of x[from..to): power per Hz, one-sided, <paramref name="n"/> / 2 bins.</summary>
    public static double[] Psd(float[] x, int from, int to, int n, int rate)
    {
        to = Math.Min(to, x.Length);
        int length = Math.Min(n, Math.Max(2, to - from));
        var win = Dsp.Hann(length);
        double sumSq = win.Sum(w => w * w);
        var acc = new double[n / 2];
        var re = new double[n]; var im = new double[n];
        int frames = 0;
        for (int s = from; s + length <= to || frames == 0; s += Math.Max(1, length / 2), frames++)
        {
            Array.Clear(re); Array.Clear(im);
            for (int i = 0; i < length; i++) re[i] = s + i < x.Length && s + i >= 0 ? x[s + i] * win[i] : 0;
            Dsp.Fft(re, im);
            for (int b = 0; b < acc.Length; b++) acc[b] += 2 * (re[b] * re[b] + im[b] * im[b]) / (rate * sumSq);
        }
        for (int b = 0; b < acc.Length; b++) acc[b] /= frames;
        return acc;
    }

    /// <summary>Mean square in each third-octave band of a spectrum from <see cref="Psd"/>.</summary>
    public static double[] Thirds(double[] psd, int rate)
    {
        var bands = new double[CopyLayout.Bands];
        double binHz = rate / (2.0 * psd.Length);
        for (int b = 1; b < psd.Length; b++)
            if (b * binHz >= 20) bands[CopyLayout.BandOf(b * binHz)] += psd[b] * binHz;
        return bands;
    }

    /// <summary>
    /// Mean square in each third-octave band around <paramref name="first"/> + h * <paramref name="hop"/>: a long window
    /// for the bands below 400 Hz (they need the resolution), a short one above (they need the timing).
    /// </summary>
    public static double[][] BandPowers(float[] x, int first, int hop, int hops, int rate)
    {
        var result = new double[hops][];
        int split = CopyLayout.BandOf(400);
        double[] longWin = Dsp.Hann(4096), shortWin = Dsp.Hann(1024);
        CopyWork.For(0, hops, h =>
        {
            var p = new double[CopyLayout.Bands];
            Frame(x, first + h * hop, longWin, rate, p, 0, split);
            Frame(x, first + h * hop, shortWin, rate, p, split, CopyLayout.Bands);
            result[h] = p;
        });
        return result;
    }

    private static void Frame(float[] x, int centre, double[] win, int rate, double[] into, int fromBand, int toBand)
    {
        int n = win.Length, start = centre - n / 2;
        var pool = System.Buffers.ArrayPool<double>.Shared;
        double[] re = pool.Rent(n), im = pool.Rent(n);
        try { Frame(x, start, win, rate, into, fromBand, toBand, re.AsSpan(0, n), im.AsSpan(0, n)); }
        finally { pool.Return(re); pool.Return(im); }
    }

    /// <summary>The third-octave band of every bin of a transform of n points at this rate (-1 below 20 Hz): a logarithm per bin once, not per frame.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int N, int Rate), int[]> BinBands = new();

    private static void Frame(float[] x, int start, double[] win, int rate, double[] into, int fromBand, int toBand, Span<double> re, Span<double> im)
    {
        int n = win.Length;
        re.Clear(); im.Clear();
        // Only the part of the window that lies on the signal counts: the first frames of a release are not half empty
        double sumSq = 0;
        for (int i = 0; i < n; i++)
        {
            int s = start + i;
            if (s < 0 || s >= x.Length) continue;
            re[i] = x[s] * win[i]; sumSq += win[i] * win[i];
        }
        if (sumSq < 1e-9) return;
        Dsp.Fft(re, im);
        var bands = BinBands.GetOrAdd((n, rate), static key =>
        {
            var of = new int[key.N / 2];
            for (int b = 0; b < of.Length; b++) { double f = b * (double)key.Rate / key.N; of[b] = b == 0 || f < 20 ? -1 : CopyLayout.BandOf(f); }
            return of;
        });
        for (int b = 1; b < n / 2; b++)
        {
            int band = bands[b];
            if (band >= fromBand && band < toBand) into[band] += 2 * (re[b] * re[b] + im[b] * im[b]) / (n * sumSq);
        }
    }

    /// <summary>
    /// Noise of exactly <paramref name="length"/> samples with the power per Hz given at <paramref name="centres"/>,
    /// filtered with a circular convolution so it repeats without a seam. 16384 taps: 3 Hz of detail at 48 kHz.
    /// </summary>
    public static double[] LoopNoise(double[] centres, double[] psd, int length, int rate, int seed)
    {
        const int taps = 16384;
        var re = new double[taps]; var im = new double[taps];
        int count = Math.Min(centres.Length, psd.Length);
        if (count == 0) return new double[length];
        var logF = centres.Take(count).Select(v => Math.Log(v)).ToArray();
        var logP = psd.Take(count).Select(v => Math.Log(Math.Max(v, 1e-22))).ToArray();
        for (int b = 0; b <= taps / 2; b++)
        {
            double hz = Math.Max(1, b * (double)rate / taps), lf = Math.Log(hz), lp;
            if (lf <= logF[0]) lp = logP[0];
            else if (lf >= logF[^1]) lp = logP[^1];
            else
            {
                int i = Array.BinarySearch(logF, lf);
                if (i < 0) i = ~i - 1;
                i = Math.Clamp(i, 0, count - 2);
                double t = (lf - logF[i]) / (logF[i + 1] - logF[i]);
                lp = logP[i] * (1 - t) + logP[i + 1] * t;
            }
            // |H|^2 = P * fs / 2 for unit-variance white noise
            double mag = hz < 18 ? 0 : Math.Sqrt(Math.Exp(lp) * rate / 2);
            re[b] = mag;
            if (b > 0 && b < taps / 2) re[taps - b] = mag;
        }
        Dsp.Fft(re, im, inverse: true);
        var win = Dsp.Hann(taps);
        // The same convolution block by block (25 Nov 2026): transforms of 2 * taps points stay in the processor's cache.
        // One transform as long as the whole loop (half a million points, 16 MB) was thirteen times slower as soon as
        // one pipe per core was measured, and was most of the time of a Fourier import.
        const int n = 2 * taps;
        var hr = new double[n]; var hi = new double[n]; var xr = new double[n]; var xi = new double[n];
        for (int i = 0; i < taps; i++) hr[i] = re[(i + taps / 2) % taps] / taps * win[i];
        Dsp.Fft(hr, hi);
        var rnd = new Random(seed);
        var y = new double[length];
        // Two blocks per transform, one as the real part and the next as the imaginary one: the filter is real, so each
        // comes back filtered in its own part
        for (int start = 0; start < length; start += 2 * taps)
        {
            int first = Math.Min(taps, length - start), second = Math.Clamp(length - start - taps, 0, taps);
            Array.Clear(xr); Array.Clear(xi);
            for (int i = 0; i < first; i++) xr[i] = Gauss(rnd);
            for (int i = 0; i < second; i++) xi[i] = Gauss(rnd);
            Dsp.Fft(xr, xi);
            for (int i = 0; i < n; i++) { double a = xr[i] * hr[i] - xi[i] * hi[i]; xi[i] = xr[i] * hi[i] + xi[i] * hr[i]; xr[i] = a; }
            Dsp.Fft(xr, xi, inverse: true);
            // The tail of each block wraps onto the start of the loop: no seam
            for (int i = 0, at = start % length; i < first + taps - 1; i++, at = at + 1 == length ? 0 : at + 1) y[at] += xr[i] / n;
            if (second > 0)
                for (int i = 0, at = (start + taps) % length; i < second + taps - 1; i++, at = at + 1 == length ? 0 : at + 1) y[at] += xi[i] / n;
        }
        return y;
    }

    private static double Gauss(Random rnd)
    {
        double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    /// <summary>
    /// The looped noise laid out over <paramref name="length"/> samples and cut into its third-octave bands (they add up
    /// to the noise again), with the level of each: so every band can be driven on its own through attack and release.
    /// </summary>
    public static (float[][] Bands, double[] Rms) SplitBands(double[] noise, int length, int rate)
    {
        int m = Dsp.NextPow2(length);
        var re = new double[m]; var im = new double[m];
        for (int i = 0; i < m; i++) re[i] = noise[i % noise.Length];
        Dsp.Fft(re, im);
        var bands = new float[CopyLayout.Bands][]; var rms = new double[CopyLayout.Bands];
        CopyWork.For(0, CopyLayout.Bands, b =>
        {
            var br = new double[m]; var bi = new double[m];
            for (int k = 0; k <= m / 2; k++)
            {
                if (CopyLayout.BandOf(k * (double)rate / m) != b) continue;
                br[k] = re[k]; bi[k] = im[k];
                if (k > 0 && k < m / 2) { br[m - k] = re[m - k]; bi[m - k] = im[m - k]; }
            }
            Dsp.Fft(br, bi, inverse: true);
            var o = new float[length];
            double acc = 0;
            for (int i = 0; i < length; i++) { double v = br[i] / m; o[i] = (float)v; acc += v * v; }
            bands[b] = o; rms[b] = Math.Sqrt(acc / length);
        });
        return (bands, rms);
    }
}
