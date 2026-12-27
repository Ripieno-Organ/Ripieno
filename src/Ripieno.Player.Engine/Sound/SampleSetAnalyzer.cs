using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>How much room the release samples carry.</summary>
public enum SetAcoustics { Unknown, Dry, Medium, Wet }

/// <summary>
/// What a loaded sample set lacks, measured once at load: the first step of the automatic sound
/// enrichment, which adds simulated stereo to a mono set, a reverb to a dry one and an extension
/// to releases cut short.
/// </summary>
/// <param name="StereoCorrelation">Median L/R correlation of the sustained sound, 1 = mono.</param>
/// <param name="ReverbSeconds">Median decay time of the releases extrapolated to -60 dB, 0 when not measured.</param>
/// <param name="TruncatedShare">Share of the measured releases that end while still audible.</param>
/// <param name="ClickyLoops">Loops of the whole set that click (LoopSmoothing; measured before the analysis).</param>
public sealed record SampleSetAnalysis(int PipesMeasured, double StereoCorrelation, int ReleasesMeasured,
    double ReverbSeconds, double TruncatedShare, int ClickyLoops = 0)
{
    public const double MonoCorrelation = 0.98;
    public const double DrySeconds = 0.8, WetSeconds = 2.0;
    public const double TruncatedShareLimit = 0.3;

    public bool IsMono => PipesMeasured > 0 && StereoCorrelation >= MonoCorrelation;

    public SetAcoustics Acoustics => ReleasesMeasured == 0 ? SetAcoustics.Unknown
        : ReverbSeconds < DrySeconds ? SetAcoustics.Dry
        : ReverbSeconds > WetSeconds ? SetAcoustics.Wet
        : SetAcoustics.Medium;

    public bool HasTruncatedReleases => ReleasesMeasured > 0 && TruncatedShare >= TruncatedShareLimit;

    public override string ToString() =>
        $"{PipesMeasured} pipes: {(IsMono ? "mono" : "stereo")} (L/R correlation {StereoCorrelation:0.00}), " +
        $"{ReleasesMeasured} releases: {Acoustics} (decay {ReverbSeconds:0.0} s), {TruncatedShare:P0} cut short, {ClickyLoops} clicking loops";
}

/// <summary>Measures <see cref="SampleSetAnalysis"/> on a spread of the organ's pipes; reads only, allocates little.</summary>
public static class SampleSetAnalyzer
{
    private const int MaxPipes = 64;
    private const double WindowSeconds = 0.01;
    private const double SustainSeconds = 0.5;
    private const double FitFromDb = -10, FitToDb = -40;   // the room's decay, past the pipe's own cut-off
    internal const double AudibleEndDb = -45;              // a release still this loud at its last frame is cut short

    /// <summary>The spread of pipes the set is judged on.</summary>
    private static List<PipeSound> Picked(OrganSound organ)
    {
        var pipes = organ.Pipes
            .Where(p => p != null && p.NoiseKind == Ripieno.Core.Models.Go.GoNoiseKind.None && !p.Percussive && p.Attacks.Length > 0)
            .Select(p => p!)
            .ToList();
        int n = Math.Min(MaxPipes, pipes.Count);
        return Enumerable.Range(0, n).Select(i => pipes[n == 1 ? 0 : i * (pipes.Count - 1) / (n - 1)]).ToList();
    }

    /// <summary>
    /// Names what <see cref="Analyze"/> would measure: the same pipes with the same samples (other microphones loaded,
    /// mono instead of stereo, a changed set = another name). A measure kept under this name needs no sample decoded.
    /// </summary>
    public static string Shape(OrganSound organ)
    {
        var hash = new HashCode64();
        foreach (var pipe in Picked(organ))
        {
            var attack = pipe.Attacks[0].Sample;
            hash.Add(attack.Frames); hash.Add(attack.Channels); hash.Add(attack.SampleRate); hash.Add(attack.Tail != null ? 1 : 0);
            hash.Add(attack.Loops.Count > 0 ? attack.Loops[0].Start : -1);
            if (pipe.Releases.Length == 0) { hash.Add(-1); continue; }
            var release = pipe.Releases[0];
            hash.Add(release.Sample.Frames); hash.Add(release.Start); hash.Add(release.Sample.Tail != null ? 1 : 0);
        }
        return hash.Value.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>FNV-1a over numbers: the same on every run and every PC (string.GetHashCode is not).</summary>
    private struct HashCode64
    {
        public ulong Value = 14695981039346656037;
        public HashCode64() { }
        public void Add(long number)
        {
            for (int i = 0; i < 8; i++) Value = (Value ^ (byte)(number >> (8 * i))) * 1099511628211;
        }
    }

    /// <summary>A measure kept from an earlier load, with the clicking loops of the samples loaded now.</summary>
    public static SampleSetAnalysis Refreshed(SampleSetAnalysis kept, OrganSound organ) => kept with { ClickyLoops = ClickyLoopsOf(organ) };

    /// <param name="cores">How many pipes are measured at once (25 Dec 2026: one at a time, an organ read on demand waited
    /// here for 128 samples decoded one after the other); null = every core.</param>
    public static SampleSetAnalysis Analyze(OrganSound organ, int? cores = null)
    {
        var picked = Picked(organ);

        var measured = new (double Correlation, bool Release, double? Decay, bool Truncated)[picked.Count];
        Parallel.For(0, picked.Count, new ParallelOptions { MaxDegreeOfParallelism = cores ?? Environment.ProcessorCount }, i =>
        {
            var pipe = picked[i];
            // Samples read on demand are decoded for the measure and let go after (SampleData.Hold)
            using (pipe.Attacks[0].Sample.Hold()) measured[i].Correlation = Correlation(pipe.Attacks[0].Sample);
            if (pipe.Releases.Length == 0) return;
            var release = pipe.Releases[0];
            using var hold = release.Sample.Hold();
            var envelope = Envelope(release.Sample, Math.Max(0, release.Start));
            if (envelope.Count < 5) return;
            // A compressed tail goes on beyond the raw frames: its end is not the release's end
            measured[i] = (measured[i].Correlation, true, DecaySeconds(envelope), release.Sample.Tail == null && envelope[^1] > AudibleEndDb);
        });
        var correlations = measured.Select(m => m.Correlation).ToList();
        var decays = measured.Where(m => m.Decay != null).Select(m => m.Decay!.Value).ToList();
        int releases = measured.Count(m => m.Release), truncated = measured.Count(m => m.Truncated);
        return new SampleSetAnalysis(correlations.Count, correlations.Count == 0 ? 0 : Median(correlations),
            decays.Count, decays.Count == 0 ? 0 : Median(decays), releases == 0 ? 0 : truncated / (double)releases,
            ClickyLoopsOf(organ));
    }

    /// <summary>Loops of all the attack samples that LoopSmoothing found clicking (each sample once).</summary>
    private static int ClickyLoopsOf(OrganSound organ) =>
        organ.Pipes.Where(p => p != null).SelectMany(p => p!.Attacks).Select(a => a.Sample).Distinct()
            .Sum(s => s.LoopCrossfades?.Count(x => x > 0) ?? 0);

    /// <summary>Pearson correlation of the channels over the sustain (the loop, else the middle); 1 for mono.</summary>
    internal static double Correlation(SampleData sample)
    {
        if (sample.Channels < 2) return 1;
        int length = Math.Min((int)(SustainSeconds * sample.SampleRate), sample.RawFrames);
        int start = sample.Loops.Count > 0 ? sample.Loops[0].Start : (sample.RawFrames - length) / 2;
        start = Math.Clamp(start, 0, sample.RawFrames - length);

        double sl = 0, sr = 0, sll = 0, srr = 0, slr = 0;
        for (int f = start; f < start + length; f++)
        {
            double l = sample.Top(f * sample.Channels), r = sample.Top(f * sample.Channels + 1);
            sl += l; sr += r; sll += l * l; srr += r * r; slr += l * r;
        }
        double varL = sll - sl * sl / length, varR = srr - sr * sr / length;
        if (varL <= 0 || varR <= 0) return varL == varR ? 1 : 0; // silence on one side
        return (slr - sl * sr / length) / Math.Sqrt(varL * varR);
    }

    /// <summary>Level in dB of each 10 ms window from <paramref name="start"/>, relative to the loudest of the first 50 ms.</summary>
    internal static List<double> Envelope(SampleData sample, int start)
    {
        int window = Math.Max(1, (int)(WindowSeconds * sample.SampleRate));
        var power = new List<double>();
        // Whole in its array (an import, a load not on demand): read straight from it, the same sums in the same order
        short[]? plain = sample.Resident == null && sample.Demand == null ? sample.Data : null;
        int channels = sample.Channels;
        for (int w = start; w + window <= sample.RawFrames; w += window)
        {
            double sum = 0;
            if (plain != null)
            {
                var frames = plain.AsSpan(w * channels, window * channels);
                for (int i = 0; i < frames.Length; i += channels)
                {
                    int total = 0;
                    for (int c = 0; c < channels; c++) total += frames[i + c];
                    double s = total;
                    sum += s * s;
                }
            }
            else
                for (int f = w; f < w + window; f++)
                {
                    double s = sample.FrameSum(f);
                    sum += s * s;
                }
            power.Add(sum / window);
        }
        double reference = power.Take(5).DefaultIfEmpty(0).Max();
        if (reference <= 0) return [];
        return power.Select(p => 10 * Math.Log10(Math.Max(p / reference, 1e-12))).ToList();
    }

    /// <summary>
    /// Seconds to fall 60 dB, from a straight line fitted to the envelope between -10 and -40 dB
    /// (or the end of the sample); null when the release does not decay that far.
    /// </summary>
    internal static double? DecaySeconds(List<double> envelopeDb)
    {
        int first = envelopeDb.FindIndex(db => db <= FitFromDb);
        if (first < 0) return null;
        int last = envelopeDb.FindIndex(first, db => db <= FitToDb);
        if (last < 0) last = envelopeDb.Count - 1;
        int count = last - first + 1;
        if (count < 3) return null;

        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = first; i <= last; i++)
        {
            double x = (i - first) * WindowSeconds, y = envelopeDb[i];
            sx += x; sy += y; sxx += x * x; sxy += x * y;
        }
        double slope = (count * sxy - sx * sy) / (count * sxx - sx * sx); // dB per second
        return slope < 0 ? -60 / slope : null;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }
}
