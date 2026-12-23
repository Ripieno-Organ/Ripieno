namespace Ripieno.Core.Synthesis;

/// <summary>
/// «Intonazione fine» (23 Nov 2026): what an organ builder does to a pipe, done to the numbers of a stop rebuilt from
/// its harmonics. Seven movements, each from -1 to +1 with 0 = as measured; a sample cannot be moved this way, its
/// harmonics are not apart. Names as the user chose them: Timbro, Corpo, Vento vivo, Pronuncia, Prontezza, Coda,
/// Larghezza.
/// </summary>
public sealed class FineVoicing
{
    /// <summary>Timbro: the high harmonics against the low ones, 3 dB per octave of harmonic at the ends.</summary>
    public double Timbre { get; set; }
    /// <summary>Corpo: the fundamental (6 dB at the ends) and the harmonics next to it, each half the one before.</summary>
    public double Body { get; set; }
    /// <summary>Vento vivo: how much level and pitch move while the key is held, from still to twice as measured.</summary>
    public double Wind { get; set; }
    /// <summary>Pronuncia: how much the pipe overshoots and glides when it speaks, from none to twice as measured.</summary>
    public double Speech { get; set; }
    /// <summary>Prontezza: how fast the pipe comes to its sound, from half to twice as fast.</summary>
    public double Promptness { get; set; }
    /// <summary>Coda: how long the release lasts, from half to twice as long.</summary>
    public double Tail { get; set; }
    /// <summary>Larghezza: how far apart the two sides are, from one sound in the middle to twice as measured.</summary>
    public double Width { get; set; }

    private const double TimbreDb = 3, BodyDb = 6;

    public bool IsNone => Timbre == 0 && Body == 0 && Wind == 0 && Speech == 0 && Promptness == 0 && Tail == 0 && Width == 0;

    /// <summary>A stop's own voicing on top of the whole organ's: summed, kept within the ends.</summary>
    public FineVoicing Plus(FineVoicing? other)
    {
        if (other == null) return this;
        static double Sum(double a, double b) => Math.Clamp(a + b, -1, 1);
        return new FineVoicing
        {
            Timbre = Sum(Timbre, other.Timbre), Body = Sum(Body, other.Body), Wind = Sum(Wind, other.Wind), Speech = Sum(Speech, other.Speech),
            Promptness = Sum(Promptness, other.Promptness), Tail = Sum(Tail, other.Tail), Width = Sum(Width, other.Width),
        };
    }

    public FineVoicing Clamped() => new FineVoicing().Plus(this);

    /// <summary>The pipe voiced: a new copy, the given one is not touched. The loudness of the pipe stays what it was.</summary>
    public PipeCopy Apply(PipeCopy m)
    {
        if (IsNone) return m;
        var made = new PipeCopy
        {
            Note = m.Note, F0 = m.F0, Cents = m.Cents, ReleaseWindow = m.ReleaseWindow,
            PitchSway = Scaled(m.PitchSway, 1 + Wind),
            ReleasePitch = Stretched(m.ReleasePitch, Math.Pow(2, Tail)),
            AmpTogether = m.AmpTogether, PhaseTogether = m.PhaseTogether, BreathTogether = m.BreathTogether,
        };
        foreach (var ch in m.Channels)
        {
            int harmonics = ch.Amp.Length;
            var amp = new double[harmonics];
            for (int k = 0; k < harmonics; k++)
                amp[k] = ch.Amp[k] * Math.Pow(10, (Timbre * TimbreDb * Math.Log2(k + 1) + Body * BodyDb * Math.Pow(0.5, k)) / 20);
            made.Channels.Add(new ChannelCopy
            {
                Amp = amp, Phase = ch.Phase.ToArray(), Breath = ch.Breath, AttackBreath = ch.AttackBreath, ReleaseBreath = ch.ReleaseBreath,
                AmpSway = ch.AmpSway.Select(s => Scaled(s, 1 + Wind)).ToArray(),
                PhaseSway = ch.PhaseSway.Select(s => Scaled(s, 1 + Wind)).ToArray(),
                // What goes over the steady level as the pipe speaks, and how far its pitch is from where it settles
                AttackAmp = ch.AttackAmp.Select(c => Faster(c.Select(v => v > 1 ? 1 + (v - 1) * (1 + Speech) : v).ToArray())).ToArray(),
                AttackPhase = ch.AttackPhase.Select(c => Faster(Scaled(c, 1 + Speech))).ToArray(),
                ReleaseAmp = ch.ReleaseAmp.Select(c => Stretched(c, Math.Pow(2, Tail))).ToArray(),
            });
        }
        if (made.Channels.Count == 2 && Width != 0) Widen(made.Channels[0], made.Channels[1], 1 + Width);
        // Timbre, body and width move the colour, not the loudness: the power of the harmonics stays the pipe's
        double before = Power(m), after = Power(made);
        if (after > 0 && before > 0)
        {
            double scale = Math.Sqrt(before / after);
            foreach (var ch in made.Channels)
                for (int k = 0; k < ch.Amp.Length; k++) ch.Amp[k] *= scale;
        }
        return made;
    }

    private static double Power(PipeCopy m) => m.Channels.Sum(c => c.Amp.Sum(a => a * a));

    private static double[] Scaled(double[] values, double by) => by == 1 ? values : values.Select(v => v * by).ToArray();

    /// <summary>The attack curve run at another speed: the same number of points, its last value held.</summary>
    private double[] Faster(double[] curve)
    {
        if (Promptness == 0 || curve.Length == 0) return curve;
        double speed = Math.Pow(2, Promptness);
        var made = new double[curve.Length];
        for (int h = 0; h < made.Length; h++) made[h] = Synth.Curve(curve, h * speed);
        return made;
    }

    /// <summary>A release curve over <paramref name="by"/> times its length (at most twice the longest measured one).</summary>
    private static double[] Stretched(double[] curve, double by)
    {
        if (by == 1 || curve.Length < 2) return curve;
        var made = new double[Math.Clamp((int)Math.Round(curve.Length * by), 2, 2 * CopyLayout.MaxReleaseHops)];
        for (int h = 0; h < made.Length; h++) made[h] = Synth.Curve(curve, h / by);
        return made;
    }

    /// <summary>
    /// Each harmonic of the two sides as what they share (the middle) and what sets them apart (the side), the side
    /// taken <paramref name="by"/> times: 0 = the same sound on both, 1 = as measured.
    /// </summary>
    private static void Widen(ChannelCopy left, ChannelCopy right, double by)
    {
        for (int k = 0; k < Math.Min(left.Amp.Length, right.Amp.Length); k++)
        {
            var l = System.Numerics.Complex.FromPolarCoordinates(left.Amp[k], k < left.Phase.Length ? left.Phase[k] : 0);
            var r = System.Numerics.Complex.FromPolarCoordinates(right.Amp[k], k < right.Phase.Length ? right.Phase[k] : 0);
            var (middle, side) = ((l + r) / 2, (l - r) / 2 * by);
            (l, r) = (middle + side, middle - side);
            left.Amp[k] = l.Magnitude; right.Amp[k] = r.Magnitude;
            if (k < left.Phase.Length) left.Phase[k] = l.Phase;
            if (k < right.Phase.Length) right.Phase[k] = r.Phase;
        }
    }
}
