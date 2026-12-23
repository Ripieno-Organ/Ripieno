namespace Ripieno.Core.Audio;

/// <summary>
/// Measures the pitch a WAV sample actually sounds at, near a hint frequency.
/// Hauptwerk sample sets built with the Custom Organ Design Module mix ranks recorded at their own
/// organ's pitch (a=392, a=465, a=490...) and state only the key in the XML: Hauptwerk finds the
/// real pitch from the audio, GrandOrgue needs it written into PitchTuning.
/// </summary>
public class SamplePitchDetector
{
    /// <summary>How far from the hint the pitch is searched (a fourth would reach 498 cents).</summary>
    public const double SearchRangeCents = 450;

    private const int MaxFrames = 32768;
    private const int MinFrames = 4096;
    private const double HighestHarmonicHz = 6000;
    private const int MaxHarmonics = 24;

    /// <summary>
    /// Pitch in Hz of the sustained part of the file, or null when it cannot be measured. It is the
    /// pitch of the key the sample is drawn on, searched within ±rangeCents of the hint: a mutation
    /// (Tierce 060-C.wav sounds E two octaves up) gives its key. Keep the range narrow when the
    /// organ pitch is known - a wide one can take a Tierce for a key a major third up (5:4) or a
    /// Larigot for one a minor third up (6:5).
    /// </summary>
    public double? Detect(string wavPath, double hintHz, double rangeCents = SearchRangeCents)
    {
        if (hintHz <= 0 || !Ripieno.Core.Io.OrganFiles.Exists(wavPath)) return null;
        try
        {
            var audio = WavAudio.ReadSustain(wavPath, MaxFrames, MinFrames);
            return audio == null ? null : Detect(audio.Value.Samples, audio.Value.SampleRate, hintHz, rangeCents);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Pitch in Hz of a mono signal, searched within ±rangeCents of the hint.</summary>
    public double? Detect(float[] samples, int sampleRate, double hintHz, double rangeCents = SearchRangeCents)
    {
        if (samples.Length < MinFrames || sampleRate <= 0 || hintHz <= 0) return null;

        double energy = 0;
        foreach (float s in samples) energy += s * (double)s;
        if (energy / samples.Length < 1e-10) return null; // silence (-100 dBFS)

        // Hann window, zero-padded twice for finer peak interpolation
        int n = 1;
        while (n < samples.Length * 2) n <<= 1;
        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < samples.Length; i++)
            re[i] = samples[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (samples.Length - 1)));
        Fft(re, im);

        var mag = new double[n / 2];
        for (int i = 0; i < mag.Length; i++) mag[i] = Math.Sqrt(re[i] * re[i] + im[i] * im[i]);
        double binHz = sampleRate / (double)n;
        double nyquist = Math.Min(sampleRate / 2.0, HighestHarmonicHz);

        // Coarse: the candidate whose harmonic series collects the most energy
        double best = 0, bestScore = 0, bestCents = 0;
        for (double c = -rangeCents; c <= rangeCents; c += 2)
        {
            double f = hintHz * Math.Pow(2, c / 1200);
            double score = HarmonicScore(mag, binHz, f, nyquist);
            if (score > bestScore) { bestScore = score; best = f; bestCents = c; }
        }
        if (best <= 0) return null;
        if (bestCents <= -rangeCents + 2 || bestCents >= rangeCents - 2) return null; // the pitch lies outside the range

        // Fine: each strong harmonic peak, interpolated, divided by its rank, weighted by level
        double peakMax = 0;
        var peaks = new List<(double f0, double level)>();
        for (int k = 1; k <= MaxHarmonics && k * best < nyquist; k++)
        {
            var peak = FindPeak(mag, binHz, k * best, 12);
            if (peak == null) continue;
            peaks.Add((peak.Value.hz / k, peak.Value.level));
            peakMax = Math.Max(peakMax, peak.Value.level);
        }
        var strong = peaks.Where(p => p.level >= peakMax * 0.05).ToList();
        if (strong.Count == 0) return null;
        double sum = strong.Sum(p => p.level);
        return strong.Sum(p => p.f0 * p.level) / sum;
    }

    /// <summary>
    /// How much of the sound (0..1, energy from 20 Hz up) lies on the harmonics of <paramref name="f0"/>: near 1 for
    /// the pitch of a pipe (and for an octave below it), low for a pitch the sound does not have. <see cref="Detect"/>
    /// always answers with the best pitch near its hint, also when the hint is wrong: a 16' stop the organ file
    /// gives no footage for is searched an octave too high, where a stopped pipe has next to nothing (17 Dec 2026).
    /// </summary>
    public static double Explained(float[] samples, int sampleRate, double f0)
    {
        if (samples.Length < MinFrames || sampleRate <= 0 || f0 <= 0) return 0;
        int length = Math.Min(samples.Length, MaxFrames), from = (samples.Length - length) / 2, n = 1;
        while (n < length) n <<= 1;
        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < length; i++)
            re[i] = samples[from + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (length - 1)));
        Fft(re, im);
        double binHz = sampleRate / (double)n, total = 0, onHarmonics = 0;
        // As wide as the window smears a steady tone, and 3 % of the pitch for a harmonic that is not quite in tune
        double half = Math.Max(2.5 * binHz, 0.03 * f0);
        for (int b = Math.Max(1, (int)Math.Ceiling(20 / binHz)); b < n / 2; b++)
        {
            double power = re[b] * re[b] + im[b] * im[b], hz = b * binHz;
            total += power;
            if (hz >= f0 - half && Math.Abs(hz - Math.Round(hz / f0) * f0) <= half) onHarmonics += power;
        }
        return total > 0 ? onHarmonics / total : 0;
    }

    private static double HarmonicScore(double[] mag, double binHz, double f0, double nyquist)
    {
        double score = 0;
        for (int k = 1; k <= MaxHarmonics && k * f0 < nyquist; k++)
        {
            double centre = k * f0 / binHz;
            int half = Math.Max(1, (int)Math.Ceiling(centre * 0.0015)); // ±2.5 cents
            int lo = Math.Max(1, (int)centre - half), hi = Math.Min(mag.Length - 2, (int)centre + half + 1);
            double m = 0;
            for (int b = lo; b <= hi; b++) m = Math.Max(m, mag[b]);
            score += m / Math.Sqrt(k);
        }
        return score;
    }

    /// <summary>Strongest bin within ±cents of a frequency, refined by a parabola on log magnitude.</summary>
    private static (double hz, double level)? FindPeak(double[] mag, double binHz, double hz, double cents)
    {
        double ratio = Math.Pow(2, cents / 1200);
        int lo = Math.Max(1, (int)Math.Floor(hz / ratio / binHz));
        int hi = Math.Min(mag.Length - 2, (int)Math.Ceiling(hz * ratio / binHz));
        if (hi <= lo) return null;
        int b = lo;
        for (int i = lo; i <= hi; i++) if (mag[i] > mag[b]) b = i;
        if (b == lo || b == hi || mag[b] <= 0) return null; // not a local maximum
        double a = Math.Log(mag[b - 1] + 1e-30), c = Math.Log(mag[b] + 1e-30), d = Math.Log(mag[b + 1] + 1e-30);
        double denom = a - 2 * c + d;
        double shift = denom == 0 ? 0 : 0.5 * (a - d) / denom;
        return ((b + shift) * binHz, mag[b]);
    }

    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int u = i + k, v = u + len / 2;
                    double tr = re[v] * cr - im[v] * ci, ti = re[v] * ci + im[v] * cr;
                    re[v] = re[u] - tr; im[v] = im[u] - ti;
                    re[u] += tr; im[u] += ti;
                    double ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }
}

/// <summary>Minimal WAV reader: the steady part of a sample as mono floats.</summary>
public static class WavAudio
{
    /// <summary>
    /// Up to maxFrames frames of the sustain: from the first loop start when the file has one,
    /// otherwise from 30% of the length (past the attack). Null when not PCM/float or too short.
    /// </summary>
    public static (float[] Samples, int SampleRate)? ReadSustain(string path, int maxFrames, int minFrames)
    {
        using var stream = Ripieno.Core.Io.OrganFiles.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "RIFF") return null;
        reader.ReadInt32();
        if (new string(reader.ReadChars(4)) != "WAVE") return null;

        int format = 0, channels = 0, rate = 0, bits = 0;
        long dataPos = -1, dataLen = 0;
        int loopStart = -1;
        while (stream.Position <= stream.Length - 8)
        {
            string id = new string(reader.ReadChars(4));
            long size = reader.ReadUInt32();
            long next = stream.Position + size + (size & 1);
            if (id == "fmt ")
            {
                format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                rate = reader.ReadInt32();
                reader.ReadInt32(); reader.ReadUInt16();
                bits = reader.ReadUInt16();
                if (format == 0xFFFE && size >= 26)
                {
                    reader.ReadUInt16(); reader.ReadUInt16(); reader.ReadUInt32();
                    format = reader.ReadUInt16(); // sub-format GUID starts with the format tag
                }
            }
            else if (id == "data")
            {
                dataPos = stream.Position;
                dataLen = Math.Min(size, stream.Length - dataPos);
            }
            else if (id == "smpl" && size >= 36 + 24)
            {
                reader.ReadBytes(28);
                int loops = reader.ReadInt32();
                reader.ReadInt32();
                if (loops > 0) { reader.ReadInt32(); reader.ReadInt32(); loopStart = reader.ReadInt32(); }
            }
            if (next > stream.Length) break;
            stream.Position = next;
        }

        bool pcm = format == 1 && bits is 8 or 16 or 24 or 32;
        bool flt = format == 3 && bits == 32;
        if (dataPos < 0 || channels <= 0 || rate <= 0 || !(pcm || flt)) return null;

        int bytesPerSample = bits / 8, frameBytes = bytesPerSample * channels;
        long totalFrames = dataLen / frameBytes;
        long start = loopStart > 0 && loopStart < totalFrames - minFrames ? loopStart : (long)(totalFrames * 0.3);
        long count = Math.Min(maxFrames, totalFrames - start);
        if (count < minFrames)
        {
            start = Math.Max(0, totalFrames - minFrames);
            count = totalFrames - start;
            if (count < minFrames) return null;
        }

        stream.Position = dataPos + start * frameBytes;
        byte[] raw = reader.ReadBytes((int)(count * frameBytes));
        int frames = raw.Length / frameBytes;
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            double acc = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int o = f * frameBytes + ch * bytesPerSample;
                acc += flt ? BitConverter.ToSingle(raw, o) : bits switch
                {
                    8 => (raw[o] - 128) / 128.0,
                    16 => BitConverter.ToInt16(raw, o) / 32768.0,
                    24 => ((raw[o] | raw[o + 1] << 8 | (sbyte)raw[o + 2] << 16)) / 8388608.0,
                    _ => BitConverter.ToInt32(raw, o) / 2147483648.0,
                };
            }
            mono[f] = (float)(acc / channels);
        }
        return (mono, rate);
    }
}
