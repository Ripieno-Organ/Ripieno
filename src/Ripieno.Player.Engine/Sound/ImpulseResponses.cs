namespace Ripieno.Player.Engine.Sound;

/// <summary>A stereo impulse response, one float per frame per channel, at its own sample rate.</summary>
public sealed record ImpulseResponse(float[] Left, float[] Right, int SampleRate)
{
    public int Frames => Left.Length;
}

/// <summary>
/// Synthetic rooms, so a dry sample set can sound in a church without any IR file: exponentially
/// decaying noise, one decay per octave band (highs die faster, as in real stone rooms), a few
/// early reflections in the first 80 ms, a pre-delay that grows with the room, independent noise
/// on the two channels. Deterministic: the same kind and rate always give the same response.
/// Normalised to unit energy, so a sustained note through it is about as loud as the dry one.
/// </summary>
public static class ImpulseResponses
{
    /// <summary>Name, nominal RT60 in seconds, pre-delay in ms.</summary>
    private static readonly (string Kind, double Rt60, double PreDelayMs)[] Rooms =
    [
        ("Cappella", 1.2, 15),
        ("Chiesa", 2.5, 22),
        ("Abbazia", 4.0, 30),
        ("Cattedrale", 6.5, 40),
    ];

    public static IReadOnlyList<string> Kinds { get; } = Rooms.Select(r => r.Kind).ToArray();

    public static bool IsKnown(string kind) => Rooms.Any(r => string.Equals(r.Kind, kind, StringComparison.OrdinalIgnoreCase));

    public static double NominalRt60(string kind) => Room(kind).Rt60;

    private static (string Kind, double Rt60, double PreDelayMs) Room(string kind)
    {
        foreach (var r in Rooms) if (string.Equals(r.Kind, kind, StringComparison.OrdinalIgnoreCase)) return r;
        throw new ArgumentException($"Riverbero sintetico sconosciuto: {kind}", nameof(kind));
    }

    // Octave band centres and how much longer/shorter than the nominal RT60 each one rings
    private static readonly (double Hz, double RtFactor)[] Bands =
    [
        (63, 1.25), (125, 1.15), (250, 1.05), (500, 1.0), (1000, 1.0),
        (2000, 0.9), (4000, 0.7), (8000, 0.5), (16000, 0.35),
    ];

    public static ImpulseResponse Create(string kind, int sampleRate)
    {
        var room = Room(kind);
        int seed = Array.FindIndex(Rooms, r => r.Kind == room.Kind) * 2 + 1;

        // The sum of bands with different decays does not measure exactly the nominal RT60:
        // generate, measure (Schroeder) and correct the time scale, twice
        double scale = 1.0;
        float[] left = [], right = [];
        for (int pass = 0; pass < 3; pass++)
        {
            left = Channel(room.Rt60 * scale, room.Rt60, room.PreDelayMs, sampleRate, seed);
            double measured = MeasureRt60(left, sampleRate);
            if (Math.Abs(measured - room.Rt60) < room.Rt60 * 0.02) break;
            scale *= room.Rt60 / measured;
        }
        right = Channel(room.Rt60 * scale, room.Rt60, room.PreDelayMs, sampleRate, seed + 1);
        Normalise(left, right);
        return new ImpulseResponse(left, right, sampleRate);
    }

    /// <summary>Scales both channels by the same factor so the louder one has unit energy.</summary>
    public static void Normalise(float[] left, float[] right)
    {
        double e = Math.Max(Energy(left), Energy(right));
        if (e <= 0) return;
        float g = (float)(1 / Math.Sqrt(e));
        for (int i = 0; i < left.Length; i++) left[i] *= g;
        for (int i = 0; i < right.Length; i++) right[i] *= g;
    }

    public static double Energy(ReadOnlySpan<float> h)
    {
        double e = 0;
        foreach (float v in h) e += (double)v * v;
        return e;
    }

    private static float[] Channel(double rt60, double nominalRt60, double preDelayMs, int rate, int seed)
    {
        int preDelay = (int)(preDelayMs * rate / 1000);
        // Cut at 1.1 x RT60 (the slowest band is then at -53 dB, the rest far below) with a short
        // fade at the end, and never beyond 1.2 x the nominal RT60: the time-scale correction
        // stretched the cathedral to 10.5 s (30% of a core), the extra tail being inaudible
        int decayFrames = (int)(Math.Min(rt60 * 1.1, nominalRt60 * 1.2) * rate);
        int frames = preDelay + decayFrames;
        var h = new float[frames];
        var random = new Random(seed);
        var noise = new float[decayFrames];
        var band = new float[decayFrames];

        foreach (var (hz, factor) in Bands)
        {
            if (hz * 1.42 > rate / 2.0) continue;
            for (int i = 0; i < decayFrames; i++) noise[i] = (float)(random.NextDouble() * 2 - 1);
            BandPass(noise, band, hz, rate);
            BandPass(band, noise, hz, rate);   // twice: 24 dB/oct skirts, so the bands overlap only at their edges
            double tau = rt60 * factor / 6.9078;   // 60 dB = e^-6.9078
            float weight = (float)Math.Sqrt(hz / 1000.0 * 0.5 + 0.5) / 2; // a little less low rumble
            for (int i = 0; i < decayFrames; i++)
                h[preDelay + i] += noise[i] * weight * (float)Math.Exp(-i / (tau * rate));
        }

        // Early reflections: 8 discrete arrivals within 80 ms of the pre-delay, fading with distance,
        // smoothed over 3 frames so they do not click
        double rms = 0;
        int startWindow = Math.Min(decayFrames, rate / 50);
        for (int i = 0; i < startWindow; i++) rms += (double)h[preDelay + i] * h[preDelay + i];
        rms = Math.Sqrt(rms / Math.Max(1, startWindow));
        var early = new Random(seed * 7 + 3);
        for (int n = 0; n < 8; n++)
        {
            double ms = 5 + early.NextDouble() * 75;
            int at = preDelay + (int)(ms * rate / 1000);
            float amp = (float)(rms * 3.0 * Math.Exp(-ms / 50.0)) * (early.Next(2) == 0 ? 1 : -1);
            if (at + 2 >= frames) continue;
            h[at] += amp * 0.5f; h[at + 1] += amp; h[at + 2] += amp * 0.5f;
        }

        int fade = Math.Min(decayFrames, rate / 20);   // 50 ms
        for (int i = 0; i < fade; i++) h[frames - 1 - i] *= (float)i / fade;
        return h;
    }

    /// <summary>Second-order band-pass (constant skirt gain), Q = 1.41 for an octave.</summary>
    internal static void BandPass(float[] input, float[] output, double hz, int rate)
    {
        double w0 = 2 * Math.PI * hz / rate, q = 1.41;
        double alpha = Math.Sin(w0) / (2 * q), cos = Math.Cos(w0);
        double a0 = 1 + alpha;
        double b0 = alpha / a0, b2 = -alpha / a0, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < input.Length; i++)
        {
            double x = input[i];
            double y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            output[i] = (float)y;
        }
    }

    /// <summary>
    /// RT60 by Schroeder's backward integration: the energy decay curve, fitted by least squares
    /// between -5 and -25 dB, extrapolated to 60 dB.
    /// </summary>
    public static double MeasureRt60(ReadOnlySpan<float> h, int rate)
    {
        int n = h.Length;
        var edc = new double[n];
        double sum = 0;
        for (int i = n - 1; i >= 0; i--) { sum += (double)h[i] * h[i]; edc[i] = sum; }
        if (sum <= 0) return 0;
        int from = -1, to = -1;
        for (int i = 0; i < n; i++)
        {
            double db = 10 * Math.Log10(edc[i] / sum);
            if (from < 0 && db <= -5) from = i;
            if (db <= -25) { to = i; break; }
        }
        if (from < 0 || to <= from) return 0;

        // Least-squares line of dB over frames between the two points
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        int count = to - from + 1;
        for (int i = from; i <= to; i++)
        {
            double x = i - from, y = 10 * Math.Log10(edc[i] / sum);
            sx += x; sy += y; sxx += x * x; sxy += x * y;
        }
        double slope = (count * sxy - sx * sy) / (count * sxx - sx * sx);   // dB per frame, negative
        return slope >= 0 ? 0 : -60 / slope / rate;
    }
}
