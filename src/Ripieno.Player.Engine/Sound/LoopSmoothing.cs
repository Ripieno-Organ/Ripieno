using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Loops that click: where the end of the loop does not run on smoothly into its start, every
/// pass is heard as a tick. Measured at load (<see cref="SampleData.LoopCrossfades"/>); while
/// playing, the last few milliseconds before the jump fade into the frames just before the loop
/// start, so the jump lands on what was already sounding. The sample data are left untouched.
/// </summary>
public static class LoopSmoothing
{
    /// <summary>Crossfade length; shorter on short loops and loops starting near the beginning.</summary>
    public const double CrossfadeSeconds = 0.01;

    /// <summary>A junction this many times rougher than the signal around it clicks.</summary>
    public const double ClickRatio = 4;

    private const int Window = 256;
    private const int MinCrossfade = 32;

    /// <summary>
    /// How rough the jump from the loop end back to its start is, against the signal just before
    /// the end: the second difference across the junction over the typical one (about 1 for a
    /// seamless loop). The worst channel counts; 0 when the loop is too short or silent.
    /// </summary>
    public static double Roughness(SampleData sample, SampleLoop loop)
    {
        int ch = sample.Channels;
        if (loop.Start < 1 || loop.End < Window + 2 || loop.End >= sample.RawFrames || loop.End - loop.Start < Window) return 0;
        double worst = 0;
        for (int c = 0; c < ch; c++)
        {
            float X(int frame) => sample[frame * ch + c];
            double sum = 0;
            for (int f = loop.End - Window + 1; f <= loop.End; f++)
            {
                double d2 = X(f) - 2 * X(f - 1) + X(f - 2);
                sum += d2 * d2;
            }
            double typical = Math.Sqrt(sum / Window);
            if (typical < 1) continue; // silence (below one 16-bit step)
            double junction = Math.Max(Math.Abs(X(loop.Start) - 2 * X(loop.End) + X(loop.End - 1)),
                                       Math.Abs(X(loop.Start + 1) - 2 * X(loop.Start) + X(loop.End)));
            worst = Math.Max(worst, junction / typical);
        }
        return worst;
    }

    /// <summary>Crossfade frames for a loop: 0 when it is seamless or too close to the sample start to fade.</summary>
    public static int CrossfadeFor(SampleData sample, SampleLoop loop)
    {
        if (Roughness(sample, loop) < ClickRatio) return 0;
        int frames = Math.Min((int)(CrossfadeSeconds * sample.SampleRate), Math.Min((loop.End - loop.Start) / 4, loop.Start - 8));
        return frames >= MinCrossfade ? frames : 0;
    }

    /// <summary>Measures the loops of every attack sample of the organ (on all cores, once per sample) not measured yet.</summary>
    /// <summary>The crossfade of every loop of a sample whole in memory (<see cref="SampleData.LoopCrossfades"/>).</summary>
    public static int[] Measure(SampleData sample) => sample.Loops.Select(l => CrossfadeFor(sample, l)).ToArray();

    public static void MeasureAll(OrganSound organ, CancellationToken cancel = default, int? cores = null)
    {
        var samples = organ.Pipes.Where(p => p != null).SelectMany(p => p!.Attacks).Select(a => a.Sample)
            .Where(s => s.Loops.Count > 0 && s.LoopCrossfades == null).Distinct().ToList();
        Parallel.ForEach(samples, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = cores ?? Environment.ProcessorCount },
            s =>
            {
                using var hold = s.Hold();   // a sample read on demand is decoded for the measure (SampleData.Hold)
                s.LoopCrossfades = Measure(s);
            });
        if (samples.Count > 0) organ.Remeasured();
    }
}
