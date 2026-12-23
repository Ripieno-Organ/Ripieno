using Ripieno.Core.Audio;

namespace Ripieno.Core.Building;

/// <summary>
/// Pitch of a sample when nothing hints at its note. <see cref="SamplePitchDetector"/> needs a
/// hint within a few hundred cents, so a coarse fundamental is found first with the normalised
/// square difference function (McLeod's method: the first autocorrelation peak close to the
/// highest one, which avoids picking an octave below), then refined by the detector within ±100 cents.
/// </summary>
public class UnknownPitchEstimator
{
    private const int MaxFrames = 32768;
    private const int MinFrames = 4096;
    private const double LowestHz = 25;     // below a 32' C (16.4 Hz would need 3 s of analysis; rare)
    private const double HighestHz = 5000;  // top of a 1' rank
    private const int AnalysisWindow = 8192;

    private readonly SamplePitchDetector _detector = new();

    /// <summary>Sounding frequency in Hz, or null when the file is unreadable, silent or not pitched.</summary>
    public double? Estimate(string wavPath)
    {
        try
        {
            var audio = WavAudio.ReadSustain(wavPath, MaxFrames, MinFrames);
            return audio == null ? null : Estimate(audio.Value.Samples, audio.Value.SampleRate);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public double? Estimate(float[] samples, int sampleRate)
    {
        double? coarse = Coarse(samples, sampleRate);
        if (coarse == null) return null;
        return _detector.Detect(samples, sampleRate, coarse.Value, 100) ?? coarse;
    }

    private static double? Coarse(float[] x, int rate)
    {
        int minLag = Math.Max(2, (int)(rate / HighestHz));
        int maxLag = (int)(rate / LowestHz);
        int window = Math.Min(AnalysisWindow, x.Length - maxLag - 2);
        if (window < 1024)
        {
            maxLag = x.Length / 2 - 2;
            window = x.Length - maxLag - 2;
        }
        if (window < 512 || maxLag <= minLag) return null;

        var nsdf = new double[maxLag + 2];
        for (int lag = minLag; lag <= maxLag + 1; lag++)
        {
            double r = 0, m = 0;
            for (int i = 0; i < window; i++)
            {
                double a = x[i], b = x[i + lag];
                r += a * b;
                m += a * a + b * b;
            }
            nsdf[lag] = m > 0 ? 2 * r / m : 0;
        }

        // Key maxima: the highest value between a positive-going and the next negative-going zero crossing
        var peaks = new List<int>();
        int lagStart = minLag;
        while (lagStart <= maxLag && nsdf[lagStart] > 0) lagStart++; // leave the lobe around lag 0
        int best = -1;
        for (int lag = lagStart; lag <= maxLag; lag++)
        {
            if (nsdf[lag] > 0)
            {
                if (best < 0 || nsdf[lag] > nsdf[best]) best = lag;
            }
            else if (best >= 0)
            {
                peaks.Add(best);
                best = -1;
            }
        }
        if (best >= 0) peaks.Add(best);
        if (peaks.Count == 0) return null;

        double highest = peaks.Max(p => nsdf[p]);
        if (highest < 0.3) return null; // noise, not a pipe
        int chosen = peaks.First(p => nsdf[p] >= 0.9 * highest);

        // Parabolic interpolation around the chosen lag
        double y0 = nsdf[chosen - 1], y1 = nsdf[chosen], y2 = nsdf[chosen + 1];
        double denom = y0 - 2 * y1 + y2;
        double shift = denom == 0 ? 0 : 0.5 * (y0 - y2) / denom;
        double period = chosen + Math.Clamp(shift, -1, 1);
        return period > 0 ? rate / period : null;
    }
}
