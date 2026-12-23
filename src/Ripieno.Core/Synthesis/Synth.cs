namespace Ripieno.Core.Synthesis;

/// <summary>How one rank is made from a measure: a microphone further away, a deliberate detune (Voce celeste), the level.</summary>
public sealed record SynthOptions
{
    /// <summary>The far microphone: more room, later and softer attack, darker, the two sides less alike.</summary>
    public bool Far { get; init; }
    /// <summary>Whole rank tuned this many cents off (a Voce celeste beats against the Viola).</summary>
    public double Cents { get; init; }
    /// <summary>Whole rank level, dB.</summary>
    public double GainDb { get; init; }
}

/// <summary>
/// One new pipe from the measured numbers: harmonics with their own attack, release and slow sway, wind noise shaped as
/// measured, small differences from pipe to pipe. Nothing of the original samples is copied.
/// The sustained part repeats exactly over its loop: every harmonic, the noise and every sway close a whole number of
/// cycles in it, so the loop has no seam.
/// </summary>
public static class Synth
{
    public const int AttackFrames = SynthLayout.AttackHop * SynthLayout.AttackHops; // 1.5 s at 48 kHz
    /// <summary>Length of the loop, seconds: long enough for the slowest sway to close a cycle.</summary>
    public const double LoopSeconds = 1.5;
    /// <summary>Longest release kept, seconds (the far microphone stretches it).</summary>
    public const double MaxReleaseSeconds = 3.5;
    private const int SwayStep = 64;

    public sealed class Voice
    {
        public int Note, Rate;
        public float[][] Sustain = [];
        public int LoopStart, LoopEnd;
        public float[][] Release = [];
    }

    /// <summary>The measure of <paramref name="note"/>: interpolated between the two measured neighbours, the nearest beyond them.</summary>
    public static PipeMeasure At(RankMeasure rank, int note)
    {
        var pipes = rank.Pipes;
        var exact = pipes.FirstOrDefault(p => p.Note == note);
        if (exact != null) return exact;
        var below = pipes.LastOrDefault(p => p.Note < note);
        var above = pipes.FirstOrDefault(p => p.Note > note);
        if (below == null || above == null)
        {
            var edge = below ?? above!;
            // Level trend of the last measured octave, carried on for at most 6 dB
            var side = below != null ? pipes.TakeLast(12).ToList() : pipes.Take(12).ToList();
            double slope = Slope(side.Select(p => (double)p.Note).ToArray(), side.Select(p => 20 * Math.Log10(Rms(p.AmpL) + 1e-12)).ToArray());
            double gain = Math.Pow(10, Math.Clamp(slope * (note - edge.Note), -6, 6) / 20);
            return Scaled(edge, note, gain);
        }
        double t = (note - below.Note) / (double)(above.Note - below.Note);
        return Blend(below, above, t, note);
    }

    private static PipeMeasure Scaled(PipeMeasure p, int note, double gain) => new()
    {
        Note = note, F0 = p.F0, Cents = p.Cents,
        AmpL = p.AmpL.Select(a => a * gain).ToArray(), AmpR = p.AmpR.Select(a => a * gain).ToArray(),
        PhaseLR = p.PhaseLR, Noise = p.Noise.Select(v => v * gain * gain).ToArray(),
        Attack = p.Attack, AttackNoise = p.AttackNoise, Release = p.Release, ReleaseNoise = p.ReleaseNoise,
        ReleaseWindow = p.ReleaseWindow, AmpWobble = p.AmpWobble, PitchWobbleCents = p.PitchWobbleCents,
        HarmonicWobble = p.HarmonicWobble,
    };

    private static PipeMeasure Blend(PipeMeasure a, PipeMeasure b, double t, int note)
    {
        double[] Db(double[] x, double[] y)
        {
            int n = Math.Min(x.Length, y.Length);
            return Enumerable.Range(0, n).Select(i => Math.Exp((1 - t) * Math.Log(x[i] + 1e-12) + t * Math.Log(y[i] + 1e-12))).ToArray();
        }
        double[] Lin(double[] x, double[] y)
        {
            int n = Math.Min(x.Length, y.Length);
            return Enumerable.Range(0, n).Select(i => (1 - t) * x[i] + t * y[i]).ToArray();
        }
        double[][] Curves(double[][] x, double[][] y) =>
            Enumerable.Range(0, Math.Min(x.Length, y.Length)).Select(k => Lin(x[k], y[k])).ToArray();
        return new PipeMeasure
        {
            Note = note, F0 = 0, Cents = (1 - t) * a.Cents + t * b.Cents,
            AmpL = Db(a.AmpL, b.AmpL), AmpR = Db(a.AmpR, b.AmpR),
            PhaseLR = (t < 0.5 ? a : b).PhaseLR, Noise = Db(a.Noise, b.Noise),
            Attack = Curves(a.Attack, b.Attack), AttackNoise = Lin(a.AttackNoise, b.AttackNoise),
            Release = Curves(a.Release, b.Release), ReleaseNoise = Lin(a.ReleaseNoise, b.ReleaseNoise),
            ReleaseWindow = (int)((1 - t) * a.ReleaseWindow + t * b.ReleaseWindow),
            AmpWobble = (1 - t) * a.AmpWobble + t * b.AmpWobble,
            PitchWobbleCents = (1 - t) * a.PitchWobbleCents + t * b.PitchWobbleCents,
            HarmonicWobble = Lin(a.HarmonicWobble, b.HarmonicWobble),
        };
    }

    /// <summary>
    /// Equal temperament at A = 440, <paramref name="detuneCents"/> off (Ripieno applies the temperament); the loop holds a
    /// whole number of cycles of about <see cref="LoopSeconds"/>.
    /// </summary>
    private static (double F, int Cycles, int Loop) Pitch(int note, int rate, double detuneCents, double? hz = null)
    {
        double f = (hz ?? 440 * Math.Pow(2, (note - 69) / 12.0)) * Math.Pow(2, detuneCents / 1200);
        int cycles = Math.Max(1, (int)Math.Round(f * LoopSeconds));
        return (f, cycles, (int)Math.Round(cycles * (double)rate / f));
    }

    private static int ReleaseLength(PipeMeasure m, bool far)
    {
        if (m.Release.Length == 0 || m.ReleaseNoise.Length == 0) return 0;
        double stretch = far ? FarStretch : 1;
        int length = (int)(m.ReleaseNoise.Length * SynthLayout.ReleaseHop * stretch) + m.ReleaseWindow / 2;
        return Math.Min(length, (int)(MaxReleaseSeconds * 48000));
    }

    private const double FarStretch = 1.35;

    /// <summary>Frames of the sustained sample and of the release <see cref="Make"/> will write, without making them.</summary>
    public static (int Sustain, int Release) Frames(PipeMeasure m, int note, int rate, int seed, SynthOptions? options = null, double? hz = null)
    {
        options ??= new SynthOptions();
        var rnd = new Random(seed);
        int loop = Pitch(note, rate, options.Cents - 0.3 + 0.6 * rnd.NextDouble(), hz).Loop;
        return (AttackFrames + loop, ReleaseLength(m, options.Far));
    }

    public static Voice Make(PipeMeasure m, int note, int rate, int seed, SynthOptions? options = null, double? hz = null)
    {
        options ??= new SynthOptions();
        bool far = options.Far;
        var rnd = new Random(seed);
        double U(double lo, double hi) => lo + (hi - lo) * rnd.NextDouble();
        var (f, cycles, loop) = Pitch(note, rate, options.Cents + U(-0.3, 0.3), hz);
        double cyclesPerSample = (double)cycles / loop;
        int harmonics = Math.Max(1, Math.Min(m.AmpL.Length, (int)(19000 / f)));
        double level = Math.Pow(10, (U(-0.4, 0.4) + options.GainDb + (far ? -3 : 0)) / 20);
        var ampL = new double[harmonics]; var ampR = new double[harmonics];
        for (int k = 0; k < harmonics; k++)
        {
            double g = level * (k == 0 ? 1 : Math.Pow(10, U(-0.8, 0.8) / 20));
            // Far away the upper harmonics fade into the room: -2.5 dB an octave above 800 Hz
            double fk = (k + 1) * f;
            if (far && fk > 800) g *= Math.Pow(10, -2.5 * Math.Log2(fk / 800) / 20);
            ampL[k] = m.AmpL[k] * g; ampR[k] = m.AmpR[k] * g;
        }
        var phaseL = Enumerable.Range(0, harmonics).Select(_ => U(0, 2 * Math.PI)).ToArray();
        // The far microphone hears the two sides of the room unlike each other
        var phaseR = Enumerable.Range(0, harmonics).Select(k => far ? U(0, 2 * Math.PI) : phaseL[k] + (k < m.PhaseLR.Length ? m.PhaseLR[k] : 0)).ToArray();
        var cosL = phaseL.Select(Math.Cos).ToArray(); var sinL = phaseL.Select(Math.Sin).ToArray();
        var cosR = phaseR.Select(Math.Cos).ToArray(); var sinR = phaseR.Select(Math.Sin).ToArray();

        // Slow unsteadiness of the whole pipe (pitch and level): four components, whole cycles in the loop
        int Cycles(double lo, double hi) => Math.Max(1, (int)Math.Round(U(lo, hi) * loop / rate));
        const int parts = 4;
        double pitchHz = f * (Math.Pow(2, Math.Min(m.PitchWobbleCents, 3) / 1200) - 1);
        double ampDev = Math.Min(m.AmpWobble, 0.03);
        var wob = new (int Q, double B, double Psi, int P, double D, double Chi)[parts];
        for (int j = 0; j < parts; j++)
        {
            int q = Cycles(0.7, 5), p = Cycles(0.7, 4);
            wob[j] = (q, pitchHz * Math.Sqrt(2.0 / parts) * loop / (q * (double)rate), U(0, 2 * Math.PI), p, ampDev * Math.Sqrt(2.0 / parts), U(0, 2 * Math.PI));
        }

        // Each harmonic sways on its own, differently on the two sides, by as much as measured (18 Nov 2026, user: the first
        // Principale was «un po' elettrico»: every harmonic stood perfectly still). Tabled every 64 samples, read interpolated.
        int points = loop / SwayStep + 2;
        var swayL = new float[harmonics][]; var swayR = new float[harmonics][];
        for (int k = 0; k < harmonics; k++)
        {
            double depth = Math.Min(k < m.HarmonicWobble.Length ? m.HarmonicWobble[k] : (m.HarmonicWobble.Length > 0 ? m.HarmonicWobble[^1] : 0.05), 0.3) * (far ? 1.3 : 1);
            swayL[k] = Sway(depth, loop, points, rate, rnd);
            swayR[k] = Sway(depth, loop, points, rate, rnd);
        }

        double noiseGain = level * (far ? 0.6 : 1);
        var noiseL = Noise(m.Noise, loop, rate, rnd.Next());
        var noiseR = Noise(m.Noise, loop, rate, rnd.Next());

        // The far microphone: the attack arrives 16 ms later and smoother
        var attackCurves = far ? m.Attack.Select(c => Later(c, 4, 7)).ToArray() : m.Attack;
        var attackNoise = far ? Later(m.AttackNoise, 4, 7) : m.AttackNoise;

        int total = AttackFrames + loop;
        var voice = new Voice { Note = note, Rate = rate, LoopStart = AttackFrames, LoopEnd = total - 1, Sustain = [new float[total], new float[total]] };
        int attackK = Math.Max(1, attackCurves.Length);
        Parallel.For(0, (total + 4095) / 4096, block =>
        {
            int from = block * 4096, to = Math.Min(total, from + 4096);
            for (int n = from; n < to; n++)
            {
                int pos = n % loop;
                double theta = 0, mu = 0;
                foreach (var w in wob)
                {
                    theta += w.B * Math.Sin(2 * Math.PI * w.Q * (double)pos / loop + w.Psi);
                    mu += w.D * Math.Sin(2 * Math.PI * w.P * (double)pos / loop + w.Chi);
                }
                double phi = 2 * Math.PI * cyclesPerSample * pos + theta;
                double zr = Math.Cos(phi), zi = Math.Sin(phi), kr = zr, ki = zi;
                double hop = n / (double)SynthLayout.AttackHop;
                // The measured attack, eased into the steady sound over its last 0.1 s
                double ease = n < AttackFrames ? Math.Clamp((hop - (SynthLayout.AttackHops - 25)) / 25.0, 0, 1) : 1;
                double sp = pos / (double)SwayStep;
                int si = (int)sp; double st = sp - si;
                double l = 0, r = 0;
                for (int k = 0; k < harmonics; k++)
                {
                    double env = ease >= 1 ? 1 : (1 - ease) * (attackCurves.Length > 0 ? Curve(attackCurves[Math.Min(k, attackK - 1)], hop) : 1) + ease;
                    double a = env * (1 + mu);
                    double gl = 1 + swayL[k][si] + (swayL[k][si + 1] - swayL[k][si]) * st;
                    double gr = 1 + swayR[k][si] + (swayR[k][si + 1] - swayR[k][si]) * st;
                    l += ampL[k] * a * gl * (kr * cosL[k] - ki * sinL[k]);
                    r += ampR[k] * a * gr * (kr * cosR[k] - ki * sinR[k]);
                    double nr = kr * zr - ki * zi; ki = kr * zi + ki * zr; kr = nr;
                }
                double ne = ease >= 1 ? 1 : (1 - ease) * Math.Sqrt(Math.Min(Curve(attackNoise, hop), 150)) + ease;
                voice.Sustain[0][n] = (float)(l + noiseL[pos] * ne * noiseGain);
                voice.Sustain[1][n] = (float)(r + noiseR[pos] * ne * noiseGain);
            }
        });

        // Release: the same harmonics dying as measured (pipe and room), then a short fade to silence
        int length = ReleaseLength(m, far);
        if (length > 0)
        {
            int fade = rate / 20;
            double stretch = far ? FarStretch : 1;
            voice.Release = [new float[length], new float[length]];
            int releaseK = m.Release.Length;
            Parallel.For(0, (length + 4095) / 4096, block =>
            {
                int from = block * 4096, to = Math.Min(length, from + 4096);
                for (int n = from; n < to; n++)
                {
                    double hop = Math.Max(0, (n - m.ReleaseWindow / 2) / (double)SynthLayout.ReleaseHop / stretch);
                    // Far away the room keeps more of the sound after the key is let go
                    double room = far ? 1 + 0.5 * Math.Min(1, hop / 15) : 1;
                    int pos = n % loop;
                    double phi = 2 * Math.PI * cyclesPerSample * pos;
                    double zr = Math.Cos(phi), zi = Math.Sin(phi), kr = zr, ki = zi;
                    double l = 0, r = 0;
                    for (int k = 0; k < harmonics; k++)
                    {
                        double a = Curve(m.Release[Math.Min(k, releaseK - 1)], hop) * room;
                        if (a > 1e-7)
                        {
                            l += ampL[k] * a * (kr * cosL[k] - ki * sinL[k]);
                            r += ampR[k] * a * (kr * cosR[k] - ki * sinR[k]);
                        }
                        double nr = kr * zr - ki * zi; ki = kr * zi + ki * zr; kr = nr;
                    }
                    double ne = Math.Sqrt(Math.Min(Curve(m.ReleaseNoise, hop), 400)) * noiseGain * room;
                    double tail = n > length - fade ? (length - n) / (double)fade : 1;
                    voice.Release[0][n] = (float)((l + noiseL[pos] * ne) * tail);
                    voice.Release[1][n] = (float)((r + noiseR[pos] * ne) * tail);
                }
            });
        }
        return voice;
    }

    /// <summary>A slow sway of standard deviation <paramref name="depth"/>, three components between 0.7 and 3 Hz closing in the loop, tabled every 64 samples.</summary>
    private static float[] Sway(double depth, int loop, int points, int rate, Random rnd)
    {
        var table = new float[points];
        if (depth <= 0) return table;
        const int parts = 3;
        for (int j = 0; j < parts; j++)
        {
            int q = Math.Max(1, (int)Math.Round((0.7 + 2.3 * rnd.NextDouble()) * loop / rate));
            double psi = rnd.NextDouble() * 2 * Math.PI, amp = depth * Math.Sqrt(2.0 / parts);
            for (int i = 0; i < points; i++)
                table[i] += (float)(amp * Math.Sin(2 * Math.PI * q * (i * (double)SwayStep % loop) / loop + psi));
        }
        return table;
    }

    /// <summary>The curve moved <paramref name="delay"/> hops later and smoothed over <paramref name="smooth"/> hops.</summary>
    private static double[] Later(double[] c, int delay, int smooth)
    {
        if (c.Length == 0) return c;
        var shifted = new double[c.Length];
        for (int i = 0; i < c.Length; i++) shifted[i] = i < delay ? c[0] * 0.2 : c[i - delay];
        var result = new double[c.Length];
        for (int i = 0; i < c.Length; i++)
        {
            double acc = 0; int n = 0;
            for (int j = Math.Max(0, i - smooth / 2); j <= Math.Min(c.Length - 1, i + smooth / 2); j++) { acc += shifted[j]; n++; }
            result[i] = acc / n;
        }
        return result;
    }

    internal static double Curve(double[] c, double pos)
    {
        if (c.Length == 0) return 1;
        if (pos <= 0) return c[0];
        int i = (int)pos;
        if (i >= c.Length - 1) return c[^1];
        double t = pos - i;
        return c[i] * (1 - t) + c[i + 1] * t;
    }

    /// <summary>
    /// White noise of exactly <paramref name="length"/> samples, filtered to the measured power per Hz with a circular
    /// convolution, so it repeats without a seam.
    /// </summary>
    private static double[] Noise(double[] bands, int length, int rate, int seed)
    {
        const int taps = 2048;
        // Zero-phase filter from the band levels: |H|^2 = P * fs / 2 for unit-variance white noise
        var re = new double[taps]; var im = new double[taps];
        var logF = SynthLayout.BandCentres.Select(v => Math.Log(v)).ToArray();
        var logP = bands.Select(v => Math.Log(v)).ToArray();
        for (int b = 0; b <= taps / 2; b++)
        {
            double fHz = Math.Max(1, b * (double)rate / taps), lf = Math.Log(fHz), lp;
            if (lf <= logF[0]) lp = logP[0];
            else if (lf >= logF[^1]) lp = logP[^1];
            else
            {
                int i = 0;
                while (logF[i + 1] < lf) i++;
                double t = (lf - logF[i]) / (logF[i + 1] - logF[i]);
                lp = logP[i] * (1 - t) + logP[i + 1] * t;
            }
            double mag = fHz < 20 ? 0 : Math.Sqrt(Math.Exp(lp) * rate / 2);
            re[b] = mag;
            if (b > 0 && b < taps / 2) re[taps - b] = mag;
        }
        Dsp.Fft(re, im, inverse: true);
        var h = new double[taps];
        var win = Dsp.Hann(taps);
        for (int i = 0; i < taps; i++) h[i] = re[(i + taps / 2) % taps] / taps * win[i];

        var rnd = new Random(seed);
        int n = Dsp.NextPow2(length + taps);
        var xr = new double[n]; var xi = new double[n]; var hr = new double[n]; var hi = new double[n];
        for (int i = 0; i < length; i++)
        {
            // Gaussian, unit variance
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            xr[i] = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
        Array.Copy(h, hr, taps);
        Dsp.Fft(xr, xi); Dsp.Fft(hr, hi);
        for (int i = 0; i < n; i++) { double a = xr[i] * hr[i] - xi[i] * hi[i]; xi[i] = xr[i] * hi[i] + xi[i] * hr[i]; xr[i] = a; }
        Dsp.Fft(xr, xi, inverse: true);
        // Fold the linear convolution onto one period (the filter's centre delay rotates the noise, which does not matter)
        var y = new double[length];
        for (int i = 0; i < length + taps - 1; i++) y[i % length] += xr[i] / n;
        return y;
    }

    private static double Rms(double[] a) => Math.Sqrt(a.Sum(x => x * x) / 2);

    private static double Slope(double[] x, double[] y)
    {
        double mx = x.Average(), my = y.Average(), num = 0, den = 0;
        for (int i = 0; i < x.Length; i++) { num += (x[i] - mx) * (y[i] - my); den += (x[i] - mx) * (x[i] - mx); }
        return den > 0 ? num / den : 0;
    }
}
