namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// «Come registrato» (28 Dec 2026): every pipe sounds at the pitch its sample was recorded at. The import of a
/// Hauptwerk organ writes into each pipe the cents that bring its sample to equal temperament at 440 Hz
/// (PitchCalculator.CalculatePipePitchTuning) and into the organ those of its declared diapason (LoadHwOdfStep), so
/// «Originale» there is the organ pulled to equal temperament pipe by pipe, and no voice can play its frames as they
/// are: every one is filtered (Azzio: 552 pipes of 720). This takes those corrections away again while playing; the
/// samples and the organ's file are not touched.
/// Owner of which pipes it holds for, of the cents taken away and of the pitch the organ then has.
/// </summary>
public static class RecordedPitch
{
    /// <summary>
    /// A pipe's own tuning this far from the organ's level is not a correction of its own sample: the pipe plays a
    /// neighbour's sample moved by semitones.
    /// </summary>
    public const float OwnSampleCents = 50f;

    /// <summary>
    /// The organ's level: the median of the own tunings of the sampled pipes that have one, when they are at least
    /// half of the sampled pipes; else 0 (a set whose maker corrected a few pipes has no level of its own). An organ
    /// recorded at A = 420 Hz has every pipe near +80 cents.
    /// </summary>
    public static float Level(IReadOnlyList<PipeSound?> pipes)
    {
        int sampled = 0;
        var own = new List<float>();
        foreach (var pipe in pipes)
        {
            if (!Sampled(pipe)) continue;
            sampled++;
            if (pipe!.OwnPitchCents != 0) own.Add(pipe.OwnPitchCents);
        }
        if (own.Count == 0 || own.Count * 2 < sampled) return 0f;
        own.Sort();
        return own[own.Count / 2];
    }

    /// <summary>The A the organ was recorded at, in Hz (440 when nothing says otherwise).</summary>
    public static double Diapason(IReadOnlyList<PipeSound?> pipes) => 440.0 * Math.Pow(2, -Level(pipes) / 1200.0);

    /// <summary>The A the organ has with every other temperament: 440 Hz moved by the tuning of the whole organ.</summary>
    public static double TunedDiapason(IReadOnlyList<PipeSound?> pipes) =>
        440.0 * Math.Pow(2, (pipes.FirstOrDefault(Sampled) is { } pipe ? OrganCents(pipe) : 0) / 1200.0);

    /// <summary>
    /// For every pipe the cents to add to its tuning so that the organ sounds as recorded. The tuning of the whole
    /// organ goes for every pipe that has a pitch; of its own tuning:
    /// - a sampled pipe on its own sample (within <see cref="OwnSampleCents"/> of the level), or with no tuning of
    ///   its own: all of it, so that it plays its frames as they are (what is left is the tuning of its rank and
    ///   windchest: a rank tuned sharp on purpose keeps its beat);
    /// - a pipe borrowed from a neighbour and a synthetic one: the LEVEL, so that it stays in tune with the others
    ///   (28 Dec 2026, Azzio on the laptop: its six borrowed pipes kept their whole tuning and stood 80 cents sharp
    ///   over an organ gone down to its 420 Hz);
    /// - a noise and a pipe that refuses retuning: nothing, 0.
    /// </summary>
    public static float[] Offsets(IReadOnlyList<PipeSound?> pipes)
    {
        var offsets = new float[pipes.Count];
        float level = Level(pipes);
        for (int i = 0; i < offsets.Length; i++)
        {
            var pipe = pipes[i];
            if (!Pitched(pipe)) continue;
            bool ownSample = Sampled(pipe) && (pipe!.OwnPitchCents == 0 || Math.Abs(pipe.OwnPitchCents - level) <= OwnSampleCents);
            // Written from what stays, not from what goes: with nothing kept the pipe's cents and this one sum to an
            // exact 0, and only an exact 0 lets the voice copy its frames
            offsets[i] = ownSample ? pipe!.KeptPitchCents - pipe.PitchCents : -OrganCents(pipe!) - level;
        }
        return offsets;
    }

    /// <summary>The offsets with the organist's own tuning of each pipe (<see cref="SoundEngine.SetVoicing"/>) on top.</summary>
    public static float[] With(IReadOnlyList<PipeSound?> pipes, float[] voicingCents)
    {
        var cents = Offsets(pipes);
        for (int i = 0; i < Math.Min(cents.Length, voicingCents.Length); i++) cents[i] += voicingCents[i];
        return cents;
    }

    /// <summary>The tuning of the whole organ inside the pipe's cents.</summary>
    private static float OrganCents(PipeSound pipe) => pipe.PitchCents - pipe.OwnPitchCents - pipe.KeptPitchCents;

    private static bool Pitched(PipeSound? pipe) =>
        pipe is { AcceptsRetuning: true, NoiseKind: Ripieno.Core.Models.Go.GoNoiseKind.None };

    private static bool Sampled(PipeSound? pipe) => Pitched(pipe) && pipe!.Live == null && pipe.Attacks.Length > 0;
}
