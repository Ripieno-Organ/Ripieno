namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>
/// One moment of a sung take, every <see cref="VoiceTrack.HopMs"/> ms: the pitch heard (MIDI, fractional; NaN where no
/// voiced sound is), the loudness (dB) and how clearly a new syllable starts there (0..1: the voice coming back after a
/// consonant or a breath, or rising sharply).
/// </summary>
public readonly record struct VoiceFrame(double Ms, double Midi, double LevelDb, double Attack)
{
    public bool Voiced => !double.IsNaN(Midi);
}

/// <summary>
/// The voice of a take followed moment by moment (19 Dec 2026, dictation review: the times Whisper gives a sung word are
/// tenths of a second off; the voice itself says when each note was sung and where a syllable was held). Pitch by YIN
/// (de Cheveigné and Kawahara, 2002), 70-1100 Hz, which covers a bass to a soprano.
/// </summary>
public static class VoiceTrack
{
    public const int HopMs = 10;
    private const double LowHz = 70, HighHz = 1100;
    private const double Threshold = 0.15, Unvoiced = 0.35;

    public static VoiceFrame[] Of(float[] samples, int rate)
    {
        int hop = rate * HopMs / 1000;
        int window = rate / 32;                       // ~31 ms summed per lag
        int tauMin = (int)(rate / HighHz), tauMax = (int)Math.Ceiling(rate / LowHz);
        int span = window + tauMax + 2;           // the last lag looked at reaches one sample past the window
        int count = samples.Length < span ? 0 : (samples.Length - span) / hop + 1;
        var midi = new double[count];
        var level = new double[count];
        Parallel.For(0, count, f =>
        {
            int start = f * hop;
            level[f] = Level(samples, start, span);
            midi[f] = Pitch(samples, start, window, tauMin, tauMax, rate);
        });
        // a pitch where the sound is too quiet to be the voice (the room, the organ heard faintly) is not one
        double loud = count == 0 ? 0 : level.Order().ElementAt((int)(0.95 * (count - 1)));
        double floor = Math.Max(-55, loud - 35);
        for (int f = 0; f < count; f++) if (level[f] < floor) midi[f] = double.NaN;
        // a lone voiced or unvoiced frame is a flicker of the pitch finder
        for (int f = 1; f + 1 < count; f++)
        {
            bool before = !double.IsNaN(midi[f - 1]), here = !double.IsNaN(midi[f]), after = !double.IsNaN(midi[f + 1]);
            if (here && !before && !after) midi[f] = double.NaN;
        }
        // the attack is a moment, not a stretch: only the strongest of its neighbours keeps its value
        var raw = new double[count];
        for (int f = 0; f < count; f++) raw[f] = Attack(midi, level, f);
        var frames = new VoiceFrame[count];
        for (int f = 0; f < count; f++)
        {
            bool peak = true;
            for (int k = Math.Max(0, f - 3); k <= Math.Min(count - 1, f + 3) && peak; k++)
                peak = k == f || raw[k] < raw[f] || (raw[k] == raw[f] && k > f);
            frames[f] = new VoiceFrame((f * hop + span / 2.0) * 1000.0 / rate, midi[f], level[f], peak ? raw[f] : 0);
        }
        return frames;
    }

    /// <summary>How clearly a syllable starts at frame <paramref name="f"/>: the voice back right after silence or a
    /// consonant, or the loudness rising sharply from the moment just before.</summary>
    private static double Attack(double[] midi, double[] level, int f)
    {
        int n = midi.Length;
        bool voicedNow = !double.IsNaN(midi[f]) && f + 1 < n && !double.IsNaN(midi[f + 1]);
        if (!voicedNow) return 0;
        double back = f == 0 ? 0 : double.IsNaN(midi[f - 1]) ? 1 : f >= 2 && double.IsNaN(midi[f - 2]) ? 0.7 : 0;
        double low = double.MaxValue;
        for (int k = Math.Max(0, f - 8); k <= f; k++) low = Math.Min(low, level[k]);
        double peak = level[Math.Min(n - 1, f + 3)];
        double rise = Math.Clamp((peak - low - 4) / 10, 0, 1);
        return Math.Max(back, rise);
    }

    private static double Level(float[] x, int start, int length)
    {
        double sum = 0;
        for (int i = start; i < start + length; i++) sum += x[i] * x[i];
        return 10 * Math.Log10(sum / length + 1e-12);
    }

    /// <summary>YIN on one window: the MIDI pitch, NaN when no clear period.</summary>
    private static double Pitch(float[] x, int start, int window, int tauMin, int tauMax, int rate)
    {
        Span<double> d = stackalloc double[tauMax + 2];
        d[0] = 1;
        double running = 0;
        for (int tau = 1; tau <= tauMax + 1; tau++)
        {
            double sum = 0;
            for (int i = start; i < start + window; i++)
            {
                double diff = x[i] - x[i + tau];
                sum += diff * diff;
            }
            running += sum;
            d[tau] = running > 0 ? sum * tau / running : 1;   // the cumulative mean normalised difference
        }
        int best = -1;
        for (int tau = tauMin; tau <= tauMax; tau++)
            if (d[tau] < Threshold)
            {
                while (tau + 1 <= tauMax && d[tau + 1] < d[tau]) tau++;
                best = tau;
                break;
            }
        if (best < 0)
        {
            best = tauMin;
            for (int tau = tauMin + 1; tau <= tauMax; tau++) if (d[tau] < d[best]) best = tau;
            if (d[best] > Unvoiced) return double.NaN;
        }
        // the minimum between the lags, by the parabola through three points
        double a = d[best - 1], b = d[best], c = d[best + 1];
        double shift = a + c - 2 * b is var den && Math.Abs(den) > 1e-12 ? 0.5 * (a - c) / den : 0;
        double period = best + Math.Clamp(shift, -1, 1);
        return 69 + 12 * Math.Log2(rate / period / 440.0);
    }
}
