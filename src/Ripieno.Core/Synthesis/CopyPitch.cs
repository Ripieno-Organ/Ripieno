namespace Ripieno.Core.Synthesis;

/// <summary>
/// Where a pipe played from its copy really sounds, read from the numbers alone (23 Nov 2026: no sample is made, no
/// sound is measured). The steady sound of a copy is exactly on its note by construction; what can pull the ear away
/// is in three places: the attack (the measured glide of the first second and a half), the slow wandering of the
/// pitch (played live as endless slow sines: a pipe that sagged once while it was recorded wanders for ever) and the
/// sag of the release.
/// </summary>
public static class CopyPitch
{
    /// <param name="AttackCents">Mean pitch of the sounding part of the attack against the steady pitch.</param>
    /// <param name="DriftCents">How far the pitch wanders slower than once a second (one standard deviation).</param>
    /// <param name="FlutterCents">The same for the quicker movements, heard as life and not as a wrong note.</param>
    /// <param name="ReleaseCents">Mean pitch of the first half second of the release against the steady pitch.</param>
    public readonly record struct Reading(double AttackCents, double DriftCents, double FlutterCents, double ReleaseCents)
    {
        /// <summary>The largest of what is heard as a pitch and not as life.</summary>
        public double Worst => Math.Max(Math.Abs(AttackCents), Math.Max(DriftCents, Math.Abs(ReleaseCents)));
    }

    public static Reading Read(PipeCopy m, int rate)
    {
        double f = 440 * Math.Pow(2, (m.Note - 69) / 12.0);
        double Cents(double hz) => 1200 * Math.Log2(Math.Max(1e-6, 1 + hz / f));
        var first = m.Channels[0];

        // The attack: the turn of the fundamental from where it starts to sound to where it is eased into the steady sound
        double attack = 0;
        if (first.AttackAmp.Length > 0 && first.AttackPhase.Length > 0)
        {
            double[] amp = first.AttackAmp[0], phase = first.AttackPhase[0];
            int to = Math.Min(amp.Length, phase.Length) - 26, from = 0;
            while (from < to && amp[from] < 0.5) from++;
            if (to - from >= 10) attack = Cents((phase[to] - phase[from]) / (2 * Math.PI) * rate / ((to - from) * CopyLayout.AttackHop));
        }

        // The slow movements: a sine of strength s (radians) at r Hz moves the pitch by s * r Hz
        var edges = CopyLayout.SwayEdges;
        double drift = 0, flutter = 0;
        void Add(double[] bandStd)
        {
            for (int b = 0; b < Math.Min(bandStd.Length, edges.Length - 1); b++)
            {
                double hz = bandStd[b] * (edges[b] + edges[b + 1]) / 2;
                if (edges[b + 1] <= 1) drift += hz * hz; else flutter += hz * hz;
            }
        }
        Add(m.PitchSway);
        if (first.PhaseSway.Length > 0) Add(first.PhaseSway[0]);

        double release = 0;
        int hops = Math.Min(m.ReleasePitch.Length - 1, rate / 2 / CopyLayout.ReleaseHop);
        if (hops >= 5) release = Cents((m.ReleasePitch[hops] - m.ReleasePitch[0]) / (2 * Math.PI) * rate / (hops * CopyLayout.ReleaseHop));

        return new Reading(attack, Cents(Math.Sqrt(drift)), Cents(Math.Sqrt(flutter)), release);
    }

    /// <summary>
    /// Cents a rank drawn <paramref name="semitones"/> above its key must be raised to be the pure harmonic the organ
    /// builder tuned it to (a copy is made on the tempered note): a fifth 2 cents up, a major third 14 down, an octave
    /// none. 0 where the interval is no harmonic (nothing within 16 cents).
    /// </summary>
    public static double PureCents(int semitones)
    {
        double harmonic = Math.Round(8 * Math.Pow(2, semitones / 12.0));
        if (harmonic < 1) return 0;
        double cents = 1200 * Math.Log2(harmonic / 8) - 100 * semitones;
        return Math.Abs(cents) < 16 ? cents : 0;
    }
}
