namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The swell box as a real one sounds: closing the shutters does not only make the division softer (the gain of the
/// enclosure, all GrandOrgue does), it takes the highs away more than the lows, so the sound gets darker and farther,
/// as Hauptwerk models it. Every voice of an enclosed windchest is mixed with its own low-passed copy, the more the
/// box is closed: a high shelf that leaves the bass alone. With the shutters open nothing is touched.
/// Fully closed, at 48 kHz: -0.4 dB at 250 Hz, -2.6 dB at 800 Hz, -6.3 dB at 2 kHz, -8.4 dB at 4 kHz, -9.2 dB at 8 kHz.
/// </summary>
public static class SwellBox
{
    /// <summary>Where the shutters start to hold the sound back.</summary>
    public const double CornerHz = 800;

    /// <summary>Share of the low-passed copy with the box shut: the highs fall towards 1 - this.</summary>
    public const float ClosedMix = 0.7f;

    /// <summary>The one-pole coefficient of the low-pass at the card's rate.</summary>
    public static float Coefficient(int sampleRate) => (float)(1 - Math.Exp(-2 * Math.PI * CornerHz / sampleRate));

    /// <summary>
    /// The level left at <paramref name="hz"/> with the box closed by <paramref name="closed"/> (0 open .. 1 shut), in dB:
    /// the response of the filter the voices run at <paramref name="sampleRate"/>.
    /// </summary>
    public static double ResponseDb(double hz, double closed, int sampleRate = 48000)
    {
        double m = ClosedMix * Math.Clamp(closed, 0, 1), a = Coefficient(sampleRate), w = 2 * Math.PI * hz / sampleRate;
        // Low-pass a / (1 - (1 - a) z^-1), mixed with the signal: 1 - m + m x low-pass
        double dre = 1 - (1 - a) * Math.Cos(w), dim = (1 - a) * Math.Sin(w), d = dre * dre + dim * dim;
        double re = 1 - m + m * a * dre / d, im = -m * a * dim / d;
        return 10 * Math.Log10(re * re + im * im);
    }
}
