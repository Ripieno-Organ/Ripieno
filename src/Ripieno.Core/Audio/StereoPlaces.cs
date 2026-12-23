namespace Ripieno.Core.Audio;

/// <summary>
/// The recipe of the simulated stereo «with the room» for sounds recorded in mono (21 Nov 2026; tried on WAVs with
/// <c>RipienoSintesi stereosim</c>, heard by the user: «molto buono»). The pipes fall into <see cref="Count"/> places
/// from left to right. Each place has the pan of its middle; the side away from it hears the direct sound a little
/// later (two microphones apart); and each side of each place has a long, thin, dense tail of its own (random pulses
/// dying away), which gives every harmonic of a held note its own level on the two sides, as a real room does.
/// One owner of the numbers: the WAV trial, the engine's lanes and the level of each pipe all read them from here.
/// </summary>
public static class StereoPlaces
{
    public const int Count = 8;
    public const double FarMs = 1.6, FirstMs = 3, PulsesPerSecond = 1500;
    /// <summary>Energy of the tail against the direct sound (1 = as much), and how long it lasts.</summary>
    public const double Strength = 1.0, TailMs = 250;

    /// <summary>The place of a pan (-1 left .. +1 right).</summary>
    public static int Of(double pan) => Math.Clamp((int)((pan + 1) / 2 * Count), 0, Count - 1);

    /// <summary>Where the middle of a place is, -1 .. +1.</summary>
    public static double Middle(int place) => (place + 0.5) / Count * 2 - 1;

    /// <summary>Constant-power gains of a place's two sides (the sum of powers is 2).</summary>
    public static double[] Pan(int place)
    {
        double angle = (Middle(place) + 1) * Math.PI / 4;
        return [Math.Cos(angle) * Math.Sqrt(2), Math.Sin(angle) * Math.Sqrt(2)];
    }

    /// <summary>Frames the direct sound waits on a side: none on the side of the place, up to <see cref="FarMs"/> on the other.</summary>
    public static int Late(int place, int side, int rate)
    {
        double middle = Middle(place);
        return (side == 0 ? middle > 0 : middle < 0) ? (int)Math.Round(Math.Abs(middle) * FarMs / 1000 * rate) : 0;
    }

    /// <summary>The tail of one side of one place: pulses (delay in frames, gain), energy <paramref name="strength"/> squared against the direct sound.</summary>
    public static (int Delay, float Gain)[] Tail(int place, int side, int rate, double strength = Strength, double tailMs = TailMs)
    {
        var rnd = new Random(7001 + place * 2 + side);
        double cell = rate / PulsesPerSecond, decay = tailMs / 1000 * rate / 3;   // 60 dB down at about the tail's end
        var taps = new List<(int, float)>();
        for (double at = FirstMs / 1000 * rate; at < tailMs / 1000 * rate; at += cell)
        {
            int delay = (int)(at + rnd.NextDouble() * cell);
            taps.Add((delay, (float)(Math.Exp(-delay / decay) * (rnd.Next(2) == 0 ? -1 : 1))));
        }
        double scale = strength / Math.Sqrt(taps.Sum(t => t.Item2 * (double)t.Item2));
        return taps.Select(t => (t.Item1, (float)(t.Item2 * scale))).ToArray();
    }

    /// <summary>How much a side of a place raises the power of a steady tone at <paramref name="hz"/> (1 = unchanged).</summary>
    public static double Power(int late, (int Delay, float Gain)[] tail, double hz, int rate)
    {
        double w = 2 * Math.PI * hz / rate, re = Math.Cos(w * late), im = -Math.Sin(w * late);
        foreach (var (delay, gain) in tail)
        {
            var (sin, cos) = Math.SinCos(w * delay);
            re += gain * cos;
            im -= gain * sin;
        }
        return re * re + im * im;
    }

    /// <summary>
    /// The tail changes the level of each harmonic by chance, so a pipe would come out louder or softer than its
    /// neighbours (heard 21 Nov 2026: one key 6 dB low). This is the gain of a side that puts the pipe back at its own
    /// loudness: what the place does to each of its tones (<paramref name="hz"/>), weighed by their power.
    /// </summary>
    public static double Trim(int late, (int Delay, float Gain)[] tail, ReadOnlySpan<double> hz, ReadOnlySpan<double> power, int rate)
    {
        double dry = 0, wet = 0;
        for (int k = 0; k < hz.Length; k++)
        {
            dry += power[k];
            wet += power[k] * Power(late, tail, hz[k], rate);
        }
        return wet > 0 ? Math.Clamp(Math.Sqrt(dry / wet), 0.25, 4) : 1;
    }
}
