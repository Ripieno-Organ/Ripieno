namespace Ripieno.Core.Synthesis;

/// <summary>
/// A new pipe from a <see cref="PipeCopy"/>: every harmonic with its measured attack (level and pitch glide), its own
/// slow movement and its release, and the breath (all that is not a harmonic) shaped band by band through attack,
/// sustain and release. One channel per measured side; with two, each side moves partly with the other and partly on
/// its own, as much as measured, so the image is alive and not one sound filtered twice.
/// The loop is long (<see cref="LoopSeconds"/>) and everything closes a whole number of cycles in it: no seam, and no
/// short pattern the ear can catch.
/// </summary>
public static class CopySynth
{
    public const double LoopSeconds = 6;
    private const int SwayStep = 64, EaseFrames = 25 * CopyLayout.AttackHop;

    /// <summary>One slow sine of a movement: amp * sin(2 pi * Cycles * t / loop + Phase).</summary>
    internal readonly record struct Slow(int Cycles, double Phase, double Amp);

    /// <summary>
    /// What chance decides for one pipe, drawn once: the WAV (<see cref="Make"/>) and the table of the live generator
    /// (<see cref="LiveTable"/>) are made from the same draw, so the two can be compared sample by sample.
    /// </summary>
    internal sealed class Draw
    {
        public double Turn;
        /// <summary>Samples between two points of the slow movements.</summary>
        public int Step = SwayStep;
        public int Loop, Harmonics, Plus, Minus;
        public float[] Pitch = [];
        public List<Slow> PitchParts = new();
        public Side[] Sides = [];

        public sealed class Side
        {
            public int OwnNoise;
            public double[] Phase0 = [];
            public float[][] AmpSway = [], PhaseSway = [];
            public List<Slow>[] AmpParts = [], PhaseParts = [];
        }
    }

    /// <param name="movements">
    /// False = only where the harmonics start (turn, count, first phases): all the light table of the live generator needs.
    /// The long movements of the WAV are thousands of sines per pipe: making them for nothing was most of the first load
    /// of a live organ (23 Nov 2026: 254 s for 2179 pipes).
    /// </param>
    /// <param name="step">
    /// Samples between two points of the slow movements: <see cref="SwayStep"/> for a sound to be made, wider when the
    /// movements are only read (<see cref="Lives"/>). The same sines whatever the step.
    /// </param>
    internal static Draw Plan(PipeCopy m, int note, int rate, int seed, double? hz = null, bool movements = true, int step = SwayStep)
    {
        var rnd = new Random(seed);
        double f = hz ?? 440 * Math.Pow(2, (note - 69) / 12.0);
        int cycles = Math.Max(1, (int)Math.Round(f * LoopSeconds));
        int loop = (int)Math.Round(cycles * (double)rate / f);
        int sides = m.Channels.Count;
        int harmonics = Math.Clamp((int)(Math.Min(19000, 0.45 * rate) / f), 1, Math.Max(1, m.Channels.Min(c => c.Amp.Length)));
        double start = rnd.NextDouble() * 2 * Math.PI;
        int points = loop / step + 2;
        var draw = new Draw { Turn = 2 * Math.PI * cycles / loop, Step = step, Loop = loop, Harmonics = harmonics, Sides = new Draw.Side[sides] };
        if (movements) draw.Pitch = Sway(m.PitchSway, 1, loop, points, rate, step, rnd.Next(), draw.PitchParts);        var shared = Enumerable.Range(0, harmonics * 2).Select(_ => rnd.Next()).ToArray();
        draw.Plus = rnd.Next(); draw.Minus = rnd.Next();
        for (int side = 0; side < sides; side++)
        {
            var ch = m.Channels[side];
            bool second = side > 0;
            var own = Enumerable.Range(0, harmonics * 2).Select(_ => rnd.Next()).ToArray();
            var s = draw.Sides[side] = new Draw.Side
            {
                OwnNoise = rnd.Next(),
                Phase0 = Enumerable.Range(0, harmonics).Select(k => (k + 1) * start + (k < ch.Phase.Length ? ch.Phase[k] : 0)).ToArray(),
                AmpSway = new float[harmonics][], PhaseSway = new float[harmonics][],
                AmpParts = new List<Slow>[harmonics], PhaseParts = new List<Slow>[harmonics],
            };
            if (movements) CopyWork.For(0, harmonics, k =>
            {
                s.AmpParts[k] = new(); s.PhaseParts[k] = new();
                s.AmpSway[k] = Sway(k < ch.AmpSway.Length ? ch.AmpSway[k] : null, Together(m.AmpTogether, k, sides), second, loop, points, rate, step, shared[2 * k], own[2 * k], s.AmpParts[k]);
                s.PhaseSway[k] = Sway(k < ch.PhaseSway.Length ? ch.PhaseSway[k] : null, Together(m.PhaseTogether, k, sides), second, loop, points, rate, step, shared[2 * k + 1], own[2 * k + 1], s.PhaseParts[k]);
            });
        }
        return draw;
    }

    /// <param name="breath">False = harmonics only: what the live generator's first step is checked against.</param>
    public static Synth.Voice Make(PipeCopy m, int note, int rate, int seed, double? hz = null, bool breath = true)
    {
        var draw = Plan(m, note, rate, seed, hz);
        int loop = draw.Loop, harmonics = draw.Harmonics, sides = m.Channels.Count;
        double turn = draw.Turn;
        var pitch = draw.Pitch;
        int attackFrames = CopyLayout.AttackFrames, total = attackFrames + loop;
        int hops = m.Channels[0].ReleaseAmp.Length > 0 ? m.Channels[0].ReleaseAmp[0].Length : 0;
        int length = hops * CopyLayout.ReleaseHop + m.ReleaseWindow / 2, fade = rate / 20;
        var voice = new Synth.Voice { Note = note, Rate = rate, LoopStart = attackFrames, LoopEnd = total - 1, Sustain = new float[sides][], Release = hops > 0 ? new float[sides][] : [] };

        for (int side = 0; side < sides; side++)
        {
            var ch = m.Channels[side];
            bool second = side > 0;
            var phase0 = draw.Sides[side].Phase0;
            var ampSway = draw.Sides[side].AmpSway; var phaseSway = draw.Sides[side].PhaseSway;

            var noise = breath ? Noise(ch.Breath, m.BreathTogether, sides, second, loop, rate, draw.Plus, draw.Minus, draw.Sides[side].OwnNoise) : new double[loop];
            float[] attackBreath = [];
            if (breath)
            {
                var (attackBands, attackRms) = CopyDsp.SplitBands(noise, attackFrames, rate);
                attackBreath = Breath(attackBands, Gains(ch.AttackBreath, attackRms), ch.AttackBreath, 0, CopyLayout.BreathHop, rate);
            }
            int attackK = ch.AttackAmp.Length;
            var sustain = voice.Sustain[side] = new float[total];
            var tones = LoopTones(ch, draw, side);
            CopyWork.For(0, (total + 4095) / 4096, block =>
            {
                int from = block * 4096, to = Math.Min(total, from + 4096);
                for (int n = from; n < to; n++)
                {
                    int pos = n % loop;
                    if (n >= attackFrames) { sustain[n] = (float)(tones[pos] + noise[pos]); continue; }
                    // The measured attack, eased into the steady sound over its last 0.1 s
                    double ease = n < attackFrames ? Math.Clamp((n - (attackFrames - EaseFrames)) / (double)EaseFrames, 0, 1) : 1;
                    double sp = pos / (double)SwayStep;
                    int si = (int)sp; double st = sp - si;
                    double theta = pitch[si] + (pitch[si + 1] - pitch[si]) * st;
                    double hop = n / (double)CopyLayout.AttackHop, arg = turn * pos, v = 0;
                    for (int k = 0; k < harmonics; k++)
                    {
                        double a = Math.Max(0, 1 + ampSway[k][si] + (ampSway[k][si + 1] - ampSway[k][si]) * st);
                        double p = (k + 1) * theta + phaseSway[k][si] + (phaseSway[k][si + 1] - phaseSway[k][si]) * st;
                        if (ease < 1 && attackK > 0)
                        {
                            int c = Math.Min(k, attackK - 1);
                            a = (1 - ease) * Synth.Curve(ch.AttackAmp[c], hop) + ease * a;
                            p = (1 - ease) * Synth.Curve(ch.AttackPhase[c], hop) + ease * p;
                        }
                        v += ch.Amp[k] * a * Math.Cos((k + 1) * arg + phase0[k] + p);
                    }
                    double breath = ease < 1 && attackBreath.Length > 0 ? (1 - ease) * attackBreath[n] + ease * noise[pos] : noise[pos];
                    sustain[n] = (float)(v + breath);
                }
            });

            if (hops == 0) continue;
            int releaseK = ch.ReleaseAmp.Length;
            float[] releaseBreath = [];
            if (breath)
            {
                var (releaseBands, releaseRms) = CopyDsp.SplitBands(noise, length, rate);
                releaseBreath = Breath(releaseBands, Gains(ch.ReleaseBreath, releaseRms), ch.ReleaseBreath, m.ReleaseWindow / 2, CopyLayout.ReleaseHop, rate);
            }
            var release = voice.Release[side] = new float[length];
            CopyWork.For(0, (length + 4095) / 4096, block =>
            {
                int from = block * 4096, to = Math.Min(length, from + 4096);
                for (int n = from; n < to; n++)
                {
                    double hop = Math.Max(0, (n - m.ReleaseWindow / 2) / (double)CopyLayout.ReleaseHop), v = 0;
                    double arg = turn * (n % loop) + (m.ReleasePitch.Length > 0 ? Synth.Curve(m.ReleasePitch, hop) : 0);
                    for (int k = 0; k < harmonics; k++)
                    {
                        double a = Synth.Curve(ch.ReleaseAmp[Math.Min(k, releaseK - 1)], hop);
                        if (a > 1e-7) v += ch.Amp[k] * a * Math.Cos((k + 1) * arg + phase0[k]);
                    }
                    if (releaseBreath.Length > 0) v += releaseBreath[n];
                    release[n] = (float)(v * (n > length - fade ? (length - n) / (double)fade : 1));
                }
            });
        }
        return voice;
    }

    /// <summary>
    /// The harmonics alone over one turn of the loop. Between two points of the slow movements (<see cref="SwayStep"/>
    /// samples) the level and the phase of each harmonic move in a straight line: a phasor turned sample by sample, two
    /// sines per harmonic per run instead of a cosine per sample (25 Nov 2026).
    /// </summary>
    private static double[] LoopTones(ChannelCopy ch, Draw draw, int side)
    {
        int loop = draw.Loop, harmonics = draw.Harmonics, runs = (loop + SwayStep - 1) / SwayStep;
        var s = draw.Sides[side]; var pitch = draw.Pitch;
        var tones = new double[loop];
        CopyWork.For(0, (runs + 63) / 64, block =>
        {
            for (int si = block * 64, last = Math.Min(runs, si + 64); si < last; si++)
            {
                int from = si * SwayStep, len = Math.Min(loop, from + SwayStep) - from;
                double theta = pitch[si], dTheta = (pitch[si + 1] - pitch[si]) / (double)SwayStep;
                for (int k = 0; k < harmonics; k++)
                {
                    double level = ch.Amp[k];
                    if (level == 0) continue;
                    var amp = s.AmpSway[k]; var ph = s.PhaseSway[k];
                    double a = 1 + amp[si], da = (amp[si + 1] - amp[si]) / (double)SwayStep;
                    double g = (k + 1) * (draw.Turn * from + theta) + s.Phase0[k] + ph[si];
                    double dg = (k + 1) * (draw.Turn + dTheta) + (ph[si + 1] - ph[si]) / (double)SwayStep;
                    // The level never under zero: where it stays above, the whole run in one go
                    if (a >= 0 && a + da * len >= 0) { Dsp.AddTurning(tones, from, len, level * a, level * da, g, dg); continue; }
                    var (sn, cs) = Math.SinCos(g);
                    var (dsn, dcs) = Math.SinCos(dg);
                    for (int n = 0; n < len; n++)
                    {
                        tones[from + n] += level * Math.Max(0, a) * cs;
                        double r = cs * dcs - sn * dsn; sn = cs * dsn + sn * dcs; cs = r;
                        a += da;
                    }
                }
            }
        });
        return tones;
    }

    /// <summary>
    /// Only the steady sound of <see cref="Make"/>, one turn of the loop per side, starting where the attack ends
    /// (= Sustain from <see cref="CopyLayout.AttackFrames"/> on): what <see cref="CopyLife"/> listens to. The attack,
    /// its breath and the whole release are not made: they were most of the time of a Fourier measure.
    /// </summary>
    internal static float[][] SteadyLoop(PipeCopy m, int note, int rate, int seed, double? hz = null)
    {
        Draw draw;
        using (CopyTimes.Time("life: movements")) draw = Plan(m, note, rate, seed, hz);
        int loop = draw.Loop, sides = m.Channels.Count;
        var made = new float[sides][];
        for (int side = 0; side < sides; side++)
        {
            var ch = m.Channels[side];
            double[] noise, tones;
            using (CopyTimes.Time("life: breath")) noise = Noise(ch.Breath, m.BreathTogether, sides, side > 0, loop, rate, draw.Plus, draw.Minus, draw.Sides[side].OwnNoise);
            using (CopyTimes.Time("life: harmonics")) tones = LoopTones(ch, draw, side);
            var y = made[side] = new float[loop];
            for (int j = 0, pos = CopyLayout.AttackFrames % loop; j < loop; j++, pos = pos + 1 == loop ? 0 : pos + 1) y[j] = (float)(tones[pos] + noise[pos]);
        }
        return made;
    }

    /// <summary>
    /// <see cref="CopyLife.Lives"/> of one side of <see cref="SteadyLoop"/> without its breath, with no sound made: each
    /// harmonic is its level and phase at the points of the slow movements, read against the pipe's own pitch
    /// <paramref name="f0"/> (the loop closes on a pitch a hair away from it).
    /// </summary>
    internal static double[] Lives(Draw draw, ChannelCopy ch, int side, int count, int rate, double f0)
    {
        int points = draw.Loop / draw.Step, half = Math.Max(1, rate / 4 / draw.Step), slices = (points - 1) / half - 1;
        var lives = new double[Math.Max(0, count)];
        if (slices < 2) return lives;
        var win = new double[2 * half + 1];
        for (int d = -half; d <= half; d++) win[d + half] = 0.5 + 0.5 * Math.Cos(Math.PI * d / half);
        double sum = win.Sum(), off = (draw.Turn - 2 * Math.PI * f0 / rate) * draw.Step;
        var s = draw.Sides[side]; var pitch = draw.Pitch;
        CopyWork.For(0, Math.Min(count, draw.Harmonics), k =>
        {
            if (ch.Amp[k] <= 0) return;
            var re = new double[points]; var im = new double[points];
            var amp = s.AmpSway[k]; var ph = s.PhaseSway[k];
            for (int i = 0; i < points; i++)
            {
                double a = ch.Amp[k] * Math.Max(0, 1 + amp[i]);
                var (sin, cos) = Math.SinCos((k + 1) * (pitch[i] + off * i) + ph[i]);
                re[i] = a * cos; im[i] = a * sin;
            }
            lives[k] = CopyLife.Spread(slices, half, win, sum, re, im);
        });
        return lives;
    }

    /// <summary>How much the two sides share at index <paramref name="i"/>: everything when there is one side only.</summary>
    private static double Together(double[] values, int i, int sides) => sides < 2 ? 1 : i < values.Length ? Math.Clamp(values[i], -1, 1) : 0;

    /// <summary>
    /// The breath of one side: a part made from the same noise as the other side (so the two agree where the original's
    /// did), a part from the same noise turned over (where they opposed each other) and a part all its own.
    /// </summary>
    private static double[] Noise(double[] breath, double[] together, int sides, bool second, int loop, int rate, int plus, int minus, int own)
    {
        var sum = new double[loop];
        void Add(Func<double, double> share, int seed, double sign)
        {
            var psd = breath.Select((v, i) => v * share(Together(together, i, sides))).ToArray();
            if (psd.All(v => v < 1e-21)) return;
            var part = CopyDsp.LoopNoise(CopyLayout.FineCentres, psd, loop, rate, seed);
            for (int i = 0; i < loop; i++) sum[i] += sign * part[i];
        }
        Add(g => Math.Max(g, 0), plus, 1);
        Add(g => Math.Max(-g, 0), minus, second ? -1 : 1);
        Add(g => 1 - Math.Abs(g), own, 1);
        return sum;
    }

    /// <summary>
    /// The breath over time: every band of the noise driven by its gain. A narrow band of noise swells and fades by
    /// chance, so a short event (the chiff) could come out weak or strong: the result is measured as the original was
    /// and the gains corrected, twice, until each band has the measured power at each instant.
    /// </summary>
    private static float[] Breath(float[][] bands, double[][] gain, double[][] target, int first, int hop, int rate)
    {
        if (gain.Length == 0) return [];
        int length = bands[0].Length;
        var breath = new float[length];
        for (int pass = 0; ; pass++)
        {
            CopyWork.For(0, (length + 4095) / 4096, block =>
            {
                int from = block * 4096, to = Math.Min(length, from + 4096);
                for (int n = from; n < to; n++)
                {
                    double at = Math.Max(0, (n - first) / (double)hop), v = 0;
                    for (int b = 0; b < bands.Length; b++) v += bands[b][n] * Synth.Curve(gain[b], at);
                    breath[n] = (float)v;
                }
            });
            if (pass == 2) return breath;
            var made = CopyDsp.BandPowers(breath, first, hop, target.Length, rate);
            for (int h = 0; h < target.Length; h++)
                for (int b = 0; b < gain.Length && b < target[h].Length; b++)
                    if (target[h][b] > 0 && made[h][b] > 1e-30) gain[b][h] *= Math.Clamp(Math.Sqrt(target[h][b] / made[h][b]), 0.5, 2);
        }
    }

    /// <summary>Gain of each band of the noise at each hop, so the band has the measured mean square ([band][hop]).</summary>
    private static double[][] Gains(double[][] breath, double[] rms)
    {
        if (breath.Length == 0) return [];
        var gains = new double[rms.Length][];
        for (int b = 0; b < rms.Length; b++)
        {
            gains[b] = new double[breath.Length];
            if (rms[b] < 1e-12) continue;
            for (int h = 0; h < breath.Length; h++)
                gains[b][h] = b < breath[h].Length ? Math.Min(Math.Sqrt(Math.Max(breath[h][b], 0)) / rms[b], 100) : 0;
        }
        return gains;
    }

    /// <summary>The movement of one side: the part it shares with the other side (same seed on both) plus its own.</summary>
    private static float[] Sway(double[]? bandStd, double together, bool second, int loop, int points, int rate, int step, int sharedSeed, int ownSeed, List<Slow> parts)
    {
        var table = Sway(bandStd, Math.Sqrt(Math.Abs(together)) * (second && together < 0 ? -1 : 1), loop, points, rate, step, sharedSeed, parts);
        var own = Sway(bandStd, Math.Sqrt(1 - Math.Abs(together)), loop, points, rate, step, ownSeed, parts);
        for (int i = 0; i < points; i++) table[i] += own[i];
        return table;
    }

    /// <summary>
    /// A slow random movement with the measured strength in each band of <see cref="CopyLayout.SwayEdges"/> (times
    /// <paramref name="scale"/>), made of components that close whole cycles in the loop, tabled every 64 samples.
    /// The same seed gives the same movement whatever the strengths. Every sine it is made of is added to
    /// <paramref name="parts"/>.
    /// </summary>
    private static float[] Sway(double[]? bandStd, double scale, int loop, int points, int rate, int step, int seed, List<Slow> parts)
    {
        var table = new float[points];
        if (bandStd == null || scale == 0) return table;
        var sum = new double[points];
        var rnd = new Random(seed);
        var edges = CopyLayout.SwayEdges;
        for (int b = 0; b < Math.Min(bandStd.Length, edges.Length - 1); b++)
        {
            int lo = Math.Max(1, (int)Math.Ceiling(edges[b] * loop / rate)), hi = Math.Max(lo, (int)Math.Ceiling(edges[b + 1] * loop / rate) - 1);
            int count = Math.Min(6, hi - lo + 1);
            double amp = scale * bandStd[b] * Math.Sqrt(2.0 / count);
            for (int c = 0; c < count; c++)
            {
                int q = Math.Min(hi, lo + (int)((hi - lo + 1) * (c + rnd.NextDouble()) / count));
                double psi = rnd.NextDouble() * 2 * Math.PI;
                if (amp == 0) continue;
                parts.Add(new Slow(q, psi, amp));
                // Whole cycles in the loop: the angle grows by the same step at every point (sin = cos a quarter turn back)
                Dsp.AddTurning(sum, 0, points, amp, 0, psi - Math.PI / 2, 2 * Math.PI * q * step / loop);
            }
        }
        for (int i = 0; i < points; i++) table[i] = (float)sum[i];
        return table;
    }
}
