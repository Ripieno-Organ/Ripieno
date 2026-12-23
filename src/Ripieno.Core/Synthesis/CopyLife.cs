namespace Ripieno.Core.Synthesis;

/// <summary>
/// The slow life of a copy brought to the original's (21 Nov 2026, user: «l'originale è più vivo»). Moved from
/// «RipienoSintesi copia» to Core on 23 Nov 2026 so the Fourier import (FourierCache) makes the same copy.
/// </summary>
public static class CopyLife
{
    /// <summary>The movements read without making the sound are looked at every so many samples: nothing in them is faster than 32 Hz.</summary>
    private const int ReadStep = 256;

    /// <summary>
    /// The movement too slow or too irregular for the measured bands (a level that drifts over many seconds) would be
    /// lost and the copy would stand still where the original breathes; a weak harmonic, whose phase is hard to follow,
    /// can come out moving too much instead. So a first copy is made and, side by side and harmonic by harmonic, the
    /// movement of its level from one half second to the next is brought to the original's: what is missing goes to the
    /// slowest band, what is too much is scaled down.
    /// </summary>
    /// <param name="breath">
    /// False, with a measure made without the breath too (<see cref="CopyMeasure.Regions.Lives"/>): the copy as it is
    /// played live, harmonics alone, and neither sound is made or listened to (15 Dec 2026: a third of the work of a
    /// Fourier import). The original's movement comes from the harmonics already followed, the copy's from the slow
    /// movements drawn for it: the same half-second slices, worked out from the numbers.
    /// </param>
    public static void Enliven(Dsp.Wav original, PipeCopy copy, CopyMeasure.Regions at, int rate, int seed, bool mono, bool breath = true)
    {
        var sides = CopyMeasure.Sides(original, mono);
        bool lean = !breath && at.Lives != null;
        // Only the steady loop of the copy is listened to: the attack and the release are not made
        var made = lean ? null : CopySynth.SteadyLoop(copy, copy.Note, rate, seed, copy.F0);
        CopySynth.Draw? draw = null;
        if (lean) using (CopyTimes.Time("life: movements")) draw = CopySynth.Plan(copy, copy.Note, rate, seed, copy.F0, step: ReadStep);
        var win = Dsp.Hann(rate / 2);
        int count = Math.Min(copy.Channels.Min(c => c.AmpSway.Length), (int)(0.45 * rate / copy.F0));
        for (int side = 0; side < sides.Length; side++)
        {
            var ch = copy.Channels[side];
            using var listen = CopyTimes.Time("life: compare");
            double[] reals, nows;
            if (draw != null) (reals, nows) = (at.Lives![side], CopySynth.Lives(draw, ch, side, count, rate, copy.F0));
            else
            {
                var x = sides[side]; var y = made![side];
                (reals, nows) = (Lives(x, at.SteadyStart, at.SteadyEnd, copy.F0, count, rate, win), Lives(y, 0, y.Length, copy.F0, count, rate, win));
            }
            for (int k = 0; k < count; k++)
            {
                double real = k < reals.Length ? reals[k] : 0, now = nows[k];
                if (real > now)
                {
                    // dB to a fraction of the amplitude
                    double missing = Math.Sqrt(real * real - now * now) / 8.686;
                    ch.AmpSway[k][0] = Math.Round(Math.Min(Math.Sqrt(ch.AmpSway[k][0] * ch.AmpSway[k][0] + missing * missing), 0.5), 5);
                }
                else if (now > real * 1.15)
                {
                    double less = Math.Max(0.3, real / now);
                    ch.AmpSway[k] = ch.AmpSway[k].Select(v => Math.Round(v * less, 5)).ToArray();
                    ch.PhaseSway[k] = ch.PhaseSway[k].Select(v => Math.Round(v * less, 5)).ToArray();
                }
            }
        }
    }

    /// <summary>
    /// <see cref="Life"/> of the first <paramref name="count"/> harmonics of <paramref name="f0"/> at once: each slice
    /// is windowed once for all of them and every harmonic is read four samples at a time (25 Nov 2026).
    /// </summary>
    internal static double[] Lives(float[] x, int from, int to, double f0, int count, int rate, double[] win)
    {
        var centres = new List<int>();
        for (int c = from + rate / 4; c + rate / 4 <= to; c += rate / 4) centres.Add(c);
        var lives = new double[Math.Max(0, count)];
        if (centres.Count < 2 || count <= 0) return lives;
        var db = new double[centres.Count][];
        double sum = win.Sum();
        CopyWork.For(0, centres.Count, slice =>
        {
            int size = win.Length, start = centres[slice] - size / 2;
            var xw = System.Buffers.ArrayPool<double>.Shared.Rent(size);
            for (int i = 0; i < size; i++)
            {
                int n = start + i;
                xw[i] = n >= 0 && n < x.Length ? x[n] * win[i] : 0;
            }
            var row = db[slice] = new double[count];
            for (int k = 0; k < count; k++) row[k] = 20 * Math.Log10(2 * Strength(xw, size, 2 * Math.PI * (k + 1) * f0 / rate) / sum + 1e-12);
            System.Buffers.ArrayPool<double>.Shared.Return(xw);
        });
        for (int k = 0; k < count; k++)
        {
            double mean = 0, acc = 0;
            foreach (var row in db) mean += row[k];
            mean /= db.Length;
            foreach (var row in db) acc += (row[k] - mean) * (row[k] - mean);
            lives[k] = Math.Sqrt(acc / (db.Length - 1));
        }
        return lives;
    }

    /// <summary>
    /// The same number as <see cref="Lives"/> for one harmonic given as slow points (re, im), not as sound: the standard
    /// deviation (dB) of its level over <paramref name="slices"/> slices of 2 * <paramref name="half"/> + 1 points, each
    /// a <paramref name="half"/> after the one before, weighed by <paramref name="win"/> (whose sum is <paramref name="sum"/>).
    /// </summary>
    internal static double Spread(int slices, int half, double[] win, double sum, double[] re, double[] im)
    {
        if (slices < 2) return 0;
        double mean = 0, squares = 0;
        for (int s = 0; s < slices; s++)
        {
            double r = 0, i = 0;
            for (int j = 0, at = s * half; j < win.Length; j++, at++) { r += win[j] * re[at]; i += win[j] * im[at]; }
            double db = 20 * Math.Log10(Math.Sqrt(r * r + i * i) / sum + 1e-12);
            mean += db; squares += db * db;
        }
        mean /= slices;
        return Math.Sqrt(Math.Max(0, squares - slices * mean * mean) / (slices - 1));
    }

    /// <summary>|sum of x[i] e^(-i w i)| over the first <paramref name="size"/> values: one phasor per lane of the processor's vectors.</summary>
    private static double Strength(double[] x, int size, double w)
    {
        int lanes = System.Numerics.Vector<double>.Count;
        Span<double> c0 = stackalloc double[lanes], s0 = stackalloc double[lanes];
        for (int j = 0; j < lanes; j++) { var (sj, cj) = Math.SinCos(w * j); c0[j] = cj; s0[j] = -sj; }
        var c = new System.Numerics.Vector<double>(c0); var s = new System.Numerics.Vector<double>(s0);
        var (stepSin, stepCos) = Math.SinCos(w * lanes);
        var dc = new System.Numerics.Vector<double>(stepCos); var ds = new System.Numerics.Vector<double>(-stepSin);
        var re = System.Numerics.Vector<double>.Zero; var im = System.Numerics.Vector<double>.Zero;
        int i = 0;
        for (; i <= size - lanes; i += lanes)
        {
            var v = new System.Numerics.Vector<double>(x, i);
            re += v * c; im += v * s;
            var next = c * dc - s * ds; s = c * ds + s * dc; c = next;
        }
        double r = System.Numerics.Vector.Sum(re), m = System.Numerics.Vector.Sum(im);
        for (; i < size; i++) { var (si, ci) = Math.SinCos(w * i); r += x[i] * ci; m -= x[i] * si; }
        return Math.Sqrt(r * r + m * m);
    }

    /// <summary>Standard deviation (dB) of the level of one frequency over half-second slices.</summary>
    public static double Life(float[] x, int from, int to, double hz, int rate) => Lives(x, from, to, hz, 1, rate, Dsp.Hann(rate / 2))[0];
}
