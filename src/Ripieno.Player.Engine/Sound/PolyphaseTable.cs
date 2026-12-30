namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The polyphase interpolation of the voices: a 16-tap windowed sinc, one set of coefficients per fraction of a
/// sample. For an output sample lying between input frames i and i+1 at fraction t, the taps multiply frames
/// i-7 .. i+8; the sinc is cut at the input's Nyquist and shaped by a Kaiser window (beta 8) over the 16 taps.
/// Each phase is normalised so a constant stays constant.
/// Until 11 Nov 2026 this was GrandOrgue's table (8 taps, Lanczos window): a pure tone came out with its images
/// only 53-57 dB below it between 1 and 4 kHz, 46 dB at 8 kHz, 30 dB at 16 kHz (a 44.1 kHz set on a 48 kHz card),
/// the dirt floor of the whole engine. This one is cleaner at every frequency and flatter at the top (-0.4 dB
/// instead of -1.2 at 18 kHz); the 16 taps are multiplied four at a time (poly_mono / poly_stereo in voice.rs).
/// <para>The fine table (<see cref="FineCoefs"/>, 32 taps, 8 Dec 2026) is for «Massima qualità»
/// (<see cref="LoadGovernor.FineFilter"/>). With 16 taps the filter is clean (-90 dB) for what the sample holds up to
/// about 0.3 of its rate and weak in the last octave: a 16 kHz tone of a 44.1 kHz set on a 48 kHz card left a false
/// one at 19.9 kHz only 51 dB below. With 32 the clean band reaches about 0.4 of the rate (17.5 kHz), as GrandOrgue's
/// «bandlimited» interpolation does with 96; it costs about twice the multiplications per voice.</para>
/// </summary>
internal static class PolyphaseTable
{
    public const int Taps = 16;

    /// <summary>Frames used before and after frame i.</summary>
    public const int Before = Taps / 2 - 1, After = Taps / 2;

    public const int PhaseBits = 12;
    public const int Phases = 1 << PhaseBits;
    public const int FineTaps = 32;
    private const double KaiserBeta = 8;

    /// <summary>
    /// The finest filter («Massima qualità», 29 Dec 2026): 64 taps, and the engine blends the two rows nearest to the
    /// place, so the table has one row more than its phases (the whole frame after). Measured outside the engine on
    /// 24-bit tones from 1 to 18 kHz: with a row taken as it is (the two tables above) what is not the tone is 75-93 dB
    /// under it, with 16, 32 or 64 taps alike, because the place is cut to a 4096th of a frame; with the rows blended
    /// 32 taps give 83-104 dB and 64 (Kaiser 10) give 109-131.
    /// </summary>
    public const int FinestTaps = 64, FinestPhases = 1 << 10;
    private const double FinestKaiserBeta = 10;

    /// <summary>Coefficients, phase-major: <c>Coefs[phase * Taps + k]</c> multiplies frame i + k - <see cref="Before"/>.</summary>
    public static readonly float[] Coefs = Build(Taps);

    /// <summary>The same with <see cref="FineTaps"/> taps: <c>FineCoefs[phase * FineTaps + k]</c> multiplies frame i + k - (FineTaps / 2 - 1).</summary>
    public static readonly float[] FineCoefs = Build(FineTaps);

    /// <summary><see cref="FinestPhases"/> + 1 rows of <see cref="FinestTaps"/>: row p is the place p / FinestPhases of a frame.</summary>
    public static readonly float[] FinestCoefs = Build(FinestTaps, FinestPhases, FinestPhases + 1, FinestKaiserBeta);

    private static float[] Build(int taps) => Build(taps, Phases, Phases, KaiserBeta);

    private static float[] Build(int taps, int phases, int rows, double beta)
    {
        int before = taps / 2 - 1;
        var table = new float[rows * taps];
        var row = new double[taps];
        double i0Beta = BesselI0(beta);
        for (int phase = 0; phase < rows; phase++)
        {
            double t = phase / (double)phases;
            double sum = 0;
            for (int k = 0; k < taps; k++)
            {
                double x = (k - before) - t;                 // distance from the output position, in input frames
                double edge = x / (taps / 2);
                double window = Math.Abs(edge) >= 1 ? 0 : BesselI0(beta * Math.Sqrt(1 - edge * edge)) / i0Beta;
                row[k] = Sinc(x) * window;
                sum += row[k];
            }
            for (int k = 0; k < taps; k++) table[phase * taps + k] = (float)(row[k] / sum);
        }
        return table;
    }

    private static double Sinc(double x) => x == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);

    /// <summary>Modified Bessel function of the first kind, order 0 (power series; exact enough for a window).</summary>
    internal static double BesselI0(double x)
    {
        double sum = 1, term = 1, half = x / 2;
        for (int n = 1; n < 40; n++)
        {
            term *= half / n * (half / n);
            sum += term;
            if (term < sum * 1e-17) break;
        }
        return sum;
    }
}
