namespace Ripieno.Player.Controls.Notation;

/// <summary>
/// The even pace a scrolling view follows (13 Nov 2026, user: the score moved in jerks; 19 Nov 2026 again, in Partitura
/// and Liturgia, WPF and Avalonia alike). <see cref="XAt"/> changes pace at every note and bar line (a bar of half notes
/// is narrow, a bar of eighths wide), so a view locked to it speeds up and brakes at every beat. The first answer averaged
/// it over ±1 s with 25 samples: a bar lasts about 2 s in a hymn, so the paper still braked at every bar, and the samples
/// stepping over the corners of the map gave the pace small jumps. Now the map is sampled once, 120 times a second, and
/// smoothed with three running means (a bell spread over about 3 s, <see cref="GlideSigma"/>): the pace bends only
/// over a few bars. The music sounding is then a little left or right of the middle, the band shows where.
/// </summary>
internal sealed partial class NotationLayout
{
    private const double GlideRate = 120;       // samples per second of music
    private const double GlideSigma = 1.0;      // seconds: spread of the bell (about half a bar of a hymn)
    private const double GlidePad = 4 * GlideSigma;

    private double[]? _glide;
    private double _glideStart;

    /// <summary>Where a view that scrolls should be at <paramref name="seconds"/>: <see cref="XAt"/> at a pace that only changes gently. No allocation after the first call.</summary>
    public double GlideXAt(double seconds)
    {
        var g = _glide ??= MakeGlide();
        double at = (seconds - _glideStart) * GlideRate;
        if (at <= 0) return g[0] + at / GlideRate * _perQuarter;   // before the music: the pace XAt has there
        if (at >= g.Length - 1) return g[^1];
        int i = (int)at;
        return g[i] + (g[i + 1] - g[i]) * (at - i);
    }

    private double[] MakeGlide()
    {
        _glideStart = _mapSeconds[0] - GlidePad;
        int count = (int)Math.Ceiling((_mapSeconds[^1] + GlidePad - _glideStart) * GlideRate) + 1;
        var x = new double[count];
        for (int i = 0; i < count; i++) x[i] = XAt(_glideStart + i / GlideRate);
        // Three running means of width w make a bell of variance 3 (w² - 1) / 12 samples²
        int half = Math.Max(1, (int)Math.Round(GlideSigma * GlideRate));   // w = 2 sigma
        var work = new double[count];
        for (int pass = 0; pass < 3; pass++)
        {
            RunningMean(x, work, half);
            (x, work) = (work, x);
        }
        return x;
    }

    /// <summary>Mean of <paramref name="from"/> over ±<paramref name="half"/> samples into <paramref name="to"/>; the ends are held.</summary>
    private static void RunningMean(double[] from, double[] to, int half)
    {
        int n = from.Length, width = 2 * half + 1;
        double sum = 0;
        for (int k = -half; k <= half; k++) sum += from[Math.Clamp(k, 0, n - 1)];
        for (int i = 0; i < n; i++)
        {
            to[i] = sum / width;
            sum += from[Math.Min(n - 1, i + half + 1)] - from[Math.Max(0, i - half)];
        }
    }
}
