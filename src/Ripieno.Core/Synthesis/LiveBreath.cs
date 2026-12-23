namespace Ripieno.Core.Synthesis;

/// <summary>
/// The breath of a <see cref="PipeCopy"/> (all that is not a harmonic) in the form the live engine can afford
/// (21 Nov 2026): no table per pipe, a new noise every time. <see cref="CopySynth"/> keeps 6 s of shaped noise per pipe
/// and side (about 1 MB each) and cuts it in bands; here the noise is made in short overlapping blocks, each from a
/// random spectrum with the wanted power in every bin at that instant, so the fine shape of the steady sound and the
/// rise and fall of every band cost the same: one small inverse transform per block.
/// Three layers, each at the rate its frequencies need: the low one has 6 Hz of detail (the body between the low
/// harmonics), the high one 10 ms of timing (the chiff).
/// Trial: written here first to be heard as WAVs; the native engine gets the same recipe afterwards.
/// </summary>
public static class LiveBreath
{
    /// <summary>One layer: made at rate / Down, blocks of Size samples, bins from FromHz up to ToHz.</summary>
    private sealed record Layer(int Down, int Size, double FromHz, double ToHz);

    private static readonly Layer[] Layers = [new(32, 256, 18, 350), new(8, 256, 350, 1500), new(1, 1024, 1500, 1e9)];
    /// <summary>Taps per phase of the filter that brings a layer back to the full rate.</summary>
    private const int Taps = 12;
    /// <summary>Instants of a block at which the wanted level is read.</summary>
    private const int Points = 8;
    private const int EaseFrames = 25 * CopyLayout.AttackHop;

    /// <summary>Attack and steady breath of every side, <paramref name="frames"/> samples from the first.</summary>
    public static float[][] Sustain(PipeCopy m, int rate, int seed, int frames) => Make(m, rate, seed, frames, false);

    /// <summary>The breath of the release alone, as the release WAV has it, with its final fade.</summary>
    public static float[][] Release(PipeCopy m, int rate, int seed, int frames)
    {
        var sides = Make(m, rate, seed, frames, true);
        int fade = rate / 20;
        foreach (var s in sides)
            for (int n = Math.Max(0, frames - fade); n < frames; n++) s[n] *= (frames - n) / (float)fade;
        return sides;
    }

    private static float[][] Make(PipeCopy m, int rate, int seed, int frames, bool release)
    {
        int sides = m.Channels.Count, bands = CopyLayout.Bands;
        var result = Enumerable.Range(0, sides).Select(_ => new float[frames]).ToArray();
        // Steady power of each band on each side, summed over the bins of every layer: what each bin's share is taken of
        var steady = new double[sides][];
        var bins = Layers.Select(l => Bins(l, rate)).ToArray();
        for (int s = 0; s < sides; s++)
        {
            steady[s] = new double[bands];
            for (int li = 0; li < Layers.Length; li++)
                foreach (int k in bins[li]) { double hz = Hz(Layers[li], rate, k); steady[s][CopyLayout.BandOf(hz)] += Fine(m.Channels[s].Breath, hz) * Width(Layers[li], rate); }
        }
        // A band too narrow to hold a bin of its own gives its power to the nearest bin of the lowest layer
        var orphans = Enumerable.Range(0, bands).Where(b => !Enumerable.Range(0, Layers.Length).Any(li => bins[li].Any(k => CopyLayout.BandOf(Hz(Layers[li], rate, k)) == b)))
            .Where(b => SynthLayout.BandCentres[b] < Layers[0].ToHz)
            .ToLookup(b => bins[0].MinBy(k => Math.Abs(Hz(Layers[0], rate, k) - SynthLayout.BandCentres[b])));

        var rnd = new Random(seed);
        for (int li = 0; li < Layers.Length; li++)
        {
            var layer = Layers[li];
            int size = layer.Size, hop = size / 2, length = frames / layer.Down + size + 2 * Taps;
            var window = Enumerable.Range(0, size).Select(n => Math.Sin(Math.PI * (n + 0.5) / size)).ToArray();
            var low = Enumerable.Range(0, sides).Select(_ => new double[length]).ToArray();
            var re = new double[size]; var im = new double[size];
            var mean = new double[bands];
            // Per bin and side: its band, its share of the band's steady power, how much it shares with the other side
            var of = bins[li].Select(k => CopyLayout.BandOf(Hz(layer, rate, k))).ToArray();
            var share = new double[sides][]; var together = new double[bins[li].Length];
            for (int s = 0; s < sides; s++)
                share[s] = bins[li].Select((k, i) => steady[s][of[i]] > 1e-30 ? Fine(m.Channels[s].Breath, Hz(layer, rate, k)) * Width(layer, rate) / steady[s][of[i]] : 0).ToArray();
            for (int i = 0; i < together.Length; i++) together[i] = Together(m, Hz(layer, rate, bins[li][i]));
            var common = new (double Re, double Im)[bins[li].Length];

            for (int centre = 0; centre - hop < length; centre += hop)
            {
                long at = (long)centre * layer.Down;
                for (int i = 0; i < common.Length; i++) common[i] = Gauss(rnd);
                for (int s = 0; s < sides; s++)
                {
                    // What the band must have over the whole block, weighed as the block's window weighs it: a chiff
                    // shorter than the block keeps all its energy instead of being caught or missed by chance
                    Array.Clear(mean);
                    double weights = 0;
                    for (int p = 0; p < Points; p++)
                    {
                        double offset = (p + 0.5) / Points * size - hop, w = Math.Pow(Math.Cos(Math.PI * offset / size), 2);
                        long t = at + (long)(offset * layer.Down);
                        if (t < 0) continue;
                        weights += w;
                        for (int b = 0; b < bands; b++) mean[b] += w * Mean(m, s, b, t, steady[s][b], release);
                    }
                    for (int b = 0; b < bands; b++) mean[b] /= weights;
                    Array.Clear(re); Array.Clear(im);
                    for (int i = 0; i < common.Length; i++)
                    {
                        int k = bins[li][i];
                        double power = share[s][i] * mean[of[i]];
                        if (li == 0) foreach (int b in orphans[k]) power += mean[b];
                        var own = Gauss(rnd);
                        double g = together[i], a = Math.Sqrt(Math.Abs(g)) * (s > 0 && g < 0 ? -1 : 1), o = Math.Sqrt(1 - Math.Abs(g));
                        // Two mirrored bins give twice the power of one: half each
                        double sigma = Math.Sqrt(power / 2);
                        re[k] = re[size - k] = sigma * (a * common[i].Re + o * own.Re);
                        im[k] = sigma * (a * common[i].Im + o * own.Im);
                        im[size - k] = -im[k];
                    }
                    Dsp.Fft(re, im, inverse: true);
                    for (int n = Math.Max(0, hop - centre); n < size && centre - hop + n < length; n++) low[s][centre - hop + n] += re[n] * window[n];
                }
            }
            for (int s = 0; s < sides; s++) Raise(low[s], layer.Down, result[s]);
        }
        return result;
    }

    private static int[] Bins(Layer l, int rate) =>
        Enumerable.Range(1, l.Size / 2 - 1).Where(k => Hz(l, rate, k) >= l.FromHz && Hz(l, rate, k) < Math.Min(l.ToHz, 0.47 * rate)).ToArray();

    private static double Width(Layer l, int rate) => rate / (double)l.Down / l.Size;
    private static double Hz(Layer l, int rate, int bin) => bin * Width(l, rate);

    /// <summary>A complex number with unit mean square.</summary>
    private static (double Re, double Im) Gauss(Random rnd)
    {
        double r = Math.Sqrt(-Math.Log(1 - rnd.NextDouble())), a = 2 * Math.PI * rnd.NextDouble();
        return (r * Math.Cos(a), r * Math.Sin(a));
    }

    /// <summary>The steady breath (power per Hz) at a frequency: a straight line between the measured points on a log-log scale.</summary>
    private static double Fine(double[] psd, double hz)
    {
        var centres = CopyLayout.FineCentres;
        int count = Math.Min(centres.Length, psd.Length);
        if (count == 0 || hz < 18) return 0;
        double at = 12 * Math.Log2(hz / centres[0]);
        if (at <= 0) return psd[0];
        if (at >= count - 1) return psd[count - 1];
        int i = (int)at;
        double t = at - i;
        return Math.Exp(Math.Log(Math.Max(psd[i], 1e-22)) * (1 - t) + Math.Log(Math.Max(psd[i + 1], 1e-22)) * t);
    }

    private static double Together(PipeCopy m, double hz)
    {
        if (m.Channels.Count < 2) return 1;
        int i = (int)Math.Round(12 * Math.Log2(Math.Max(hz, 1) / CopyLayout.FineCentres[0]));
        return i >= 0 && i < m.BreathTogether.Length ? Math.Clamp(m.BreathTogether[i], -1, 1) : 0;
    }

    /// <summary>Mean square a band must have at sample <paramref name="at"/>: the measured attack eased into the steady level, or the measured release.</summary>
    private static double Mean(PipeCopy m, int side, int band, long at, double steady, bool release)
    {
        var ch = m.Channels[side];
        if (release) return Row(ch.ReleaseBreath, Math.Max(0, (at - m.ReleaseWindow / 2) / (double)CopyLayout.ReleaseHop), band);
        if (at >= CopyLayout.AttackFrames || ch.AttackBreath.Length == 0) return steady;
        double ease = Math.Clamp((at - (CopyLayout.AttackFrames - EaseFrames)) / (double)EaseFrames, 0, 1);
        return (1 - ease) * Row(ch.AttackBreath, Math.Max(0, at / (double)CopyLayout.BreathHop), band) + ease * steady;
    }

    private static double Row(double[][] rows, double pos, int band)
    {
        if (rows.Length == 0) return 0;
        double Cell(int h) => band < rows[h].Length ? Math.Max(rows[h][band], 0) : 0;
        int i = (int)pos;
        if (i >= rows.Length - 1) return Cell(rows.Length - 1);
        double t = pos - i;
        return Cell(i) * (1 - t) + Cell(i + 1) * t;
    }

    /// <summary>Adds <paramref name="low"/> to <paramref name="into"/> brought up <paramref name="factor"/> times in rate, sample for sample in time.</summary>
    private static void Raise(double[] low, int factor, float[] into)
    {
        if (factor == 1) { for (int n = 0; n < into.Length; n++) into[n] += (float)low[n]; return; }
        // Windowed sinc cut at the layer's own half rate: one set of taps per position between two low samples
        var taps = new double[factor][];
        for (int p = 0; p < factor; p++)
        {
            taps[p] = new double[Taps];
            double sum = 0;
            for (int j = 0; j < Taps; j++)
            {
                double x = j - Taps / 2 + 1 - p / (double)factor, w = Kaiser((j + 1 - p / (double)factor) / Taps * 2 - 1);
                sum += taps[p][j] = (Math.Abs(x) < 1e-12 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x)) * w;
            }
            for (int j = 0; j < Taps; j++) taps[p][j] /= sum;
        }
        Parallel.For(0, (into.Length + 4095) / 4096, block =>
        {
            for (int n = block * 4096; n < Math.Min(into.Length, block * 4096 + 4096); n++)
            {
                int m = n / factor;
                var t = taps[n % factor];
                double v = 0;
                for (int j = 0; j < Taps; j++)
                {
                    int i = m + j - Taps / 2 + 1;
                    if (i >= 0 && i < low.Length) v += low[i] * t[j];
                }
                into[n] += (float)v;
            }
        });
    }

    /// <summary>Kaiser window (80 dB) at x in -1..1.</summary>
    private static double Kaiser(double x)
    {
        const double beta = 7.86;
        static double Bessel(double v) { double sum = 1, term = 1; for (int i = 1; i < 30; i++) { term *= v * v / (4.0 * i * i); sum += term; } return sum; }
        return Math.Abs(x) >= 1 ? 0 : Bessel(beta * Math.Sqrt(1 - x * x)) / Bessel(beta);
    }
}
