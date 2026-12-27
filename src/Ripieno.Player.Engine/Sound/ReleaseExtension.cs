namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Releases cut short by the sample set (the file ends while the sound is still audible, an
/// abrupt stop): measured at load, extended while playing. At the end of the file the voice
/// keeps playing its last 80 ms forwards and backwards (no jump at the turns), flattened to the
/// level of the last frame, and goes on dying away at the rate the release had, down to -60 dB,
/// so the cut becomes a natural tail that blends into the reverb.
/// </summary>
public static class ReleaseExtension
{
    /// <summary>Length of the stretch played back and forth.</summary>
    public const double SegmentSeconds = 0.08;

    /// <summary>Decay used when the release is too short to measure one (a 1.5 s room).</summary>
    public const double DefaultDecaySeconds = 1.5;
    private const double MinDecaySeconds = 0.3, MaxDecaySeconds = 4;

    /// <summary>
    /// <see cref="ReleaseSection.ExtensionDecay"/> for a release: 0 when it ends on its own, has a
    /// compressed tail (those are the long ones) or is too short to judge.
    /// </summary>
    public static float Measure(ReleaseSection release) => Measure(release.Sample, release.Start);

    /// <summary>Where the release of a sample starts when a pipe plays it as one: its cue point (GrandOrgue), its first frame without one.</summary>
    public static int StartOf(Samples.SampleData sample) => Math.Max(0, sample.CuePoint);

    /// <summary>
    /// The same for a sample and the frame its release starts at: an import measures it so, while it has the sample
    /// decoded, and the first load does not decode every sample again for it (25 Dec 2026).
    /// </summary>
    public static float Measure(Samples.SampleData sample, int start)
    {
        if (sample.Tail != null) return 0f;
        var envelope = SampleSetAnalyzer.Envelope(sample, Math.Max(0, start));
        if (envelope.Count < 5 || envelope[^1] <= SampleSetAnalyzer.AudibleEndDb) return 0f;
        double seconds = Math.Clamp(SampleSetAnalyzer.DecaySeconds(envelope) ?? DefaultDecaySeconds, MinDecaySeconds, MaxDecaySeconds);
        return (float)(60.0 / seconds * Math.Log(10) / 20 / sample.SampleRate);
    }

    /// <summary>Measures every release of the organ (on all cores; once per release section) but those <paramref name="known"/> already.</summary>
    public static void MeasureAll(OrganSound organ, CancellationToken cancel = default, int? cores = null, Func<ReleaseSection, bool>? known = null)
    {
        var releases = organ.Pipes.Where(p => p != null && p.NoiseKind == Ripieno.Core.Models.Go.GoNoiseKind.None)
            .SelectMany(p => p!.Releases).Where(r => known?.Invoke(r) != true).ToList();
        Parallel.ForEach(releases, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = cores ?? Environment.ProcessorCount },
            r =>
            {
                // A sample read on demand is decoded for the measure and let go after (SampleData.Hold)
                using var hold = r.Sample.Hold();
                r.ExtensionDecay = Measure(r);
            });
        if (releases.Count > 0) organ.Remeasured();
    }
}
