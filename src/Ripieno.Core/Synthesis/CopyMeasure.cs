using System.Globalization;
using System.Numerics;

namespace Ripieno.Core.Synthesis;

/// <summary>
/// Measures the <see cref="PipeCopy"/> of a real pipe. Every harmonic is followed in time along the pitch the pipe
/// really has at each instant; the «breath» is then all the power of the sound the harmonics do not account for, band
/// by band: so harmonics + breath add up to the whole sound by construction, in attack, sustain and release.
/// Lives in Core since 23 Nov 2026: «RipienoSintesi copia» and the Fourier import of any organ (FourierCache) share it.
/// </summary>
public static class CopyMeasure
{
    /// <summary>Where the parts of the sustained file are, for the check afterwards.</summary>
    /// <param name="Lives">
    /// Only from a measure without the breath: how much the level of each harmonic of the steady sound moves from one half
    /// second to the next ([side][harmonic], dB), read from the harmonics already followed (<see cref="CopyLife"/>).
    /// </param>
    public sealed record Regions(int AttackStart, int SteadyStart, int SteadyEnd, double[][]? Lives = null);

    /// <summary>
    /// Harmonics followed in time at First + h * Hop: amplitude and unwrapped phase, x = A cos((k+1)(w n + Pitch) + phase),
    /// where Pitch is the movement of the pitch all harmonics share (radians of the fundamental, per hop).
    /// </summary>
    private sealed record Tracks(double[][] Amp, double[][] Phase, int First, int Hop, double[]? Pitch);

    /// <summary>The sides of a recording: left and right, or one when it is mono (or asked as such).</summary>
    public static float[][] Sides(Dsp.Wav wav, bool mono) => mono || wav.Channels.Length < 2 ? [wav.Mono()] : [wav.Channels[0], wav.Channels[1]];

    /// <summary>
    /// How many seconds of the steady sound are measured at most. The «misura rapida» with half of it is gone (17 Dec 2026, user:
    /// «lasciamo solo una scelta e lasciamo quella fedele»): since 0.9.137 the whole measure takes minutes.
    /// </summary>
    public const double SteadySeconds = 10;

    public static PipeCopy Pipe(string attackFile, string? releaseFile, int note, double f0, bool mono, out Regions regions) =>
        Pipe(Dsp.ReadWav(attackFile), releaseFile == null ? null : Dsp.ReadWav(releaseFile), note, f0, mono, out regions);

    /// <summary>The same from recordings already in memory (a sample read from a cache).</summary>
    /// <param name="breath">
    /// False = the harmonics alone (15 Dec 2026): what a stop played live needs, since the live generator makes no breath
    /// and <see cref="CompactCopy"/> does not write it. Listening to the harmonics again to take them off the sound, in
    /// the steady part, the attack and the release, was half of the work of a Fourier import.
    /// </param>
    public static PipeCopy Pipe(Dsp.Wav wav, Dsp.Wav? rel, int note, double f0, bool mono, out Regions regions, bool breath = true)
    {
        int fs = wav.Rate;
        var x = wav.Mono();
        var sides = Sides(wav, mono);
        int frames = x.Length;

        // Onset and steady part: the same rule as Measure.Pipe
        double steadyRms = Math.Sqrt(RangePower(x, frames / 2, (int)(frames * 0.9)));
        int onset = 0;
        for (int i = 0; i + 96 < frames; i += 48)
            if (Math.Sqrt(RangePower(x, i, i + 96)) > steadyRms * 0.00316) { onset = i; break; }
        int steadyStart = onset + fs * 16 / 10, steadyEnd = frames - fs / 20;
        if (steadyEnd - steadyStart < fs * 6 / 10) steadyStart = onset + fs / 2;
        steadyEnd = Math.Min(steadyEnd, steadyStart + (int)(SteadySeconds * fs));
        int attackStart = Math.Max(0, onset - 96);
        if (frames < attackStart + CopyLayout.AttackFrames + fs / 10) throw new InvalidDataException("campione troppo corto");
        int harmonics = Math.Clamp((int)(Math.Min(19000, 0.45 * fs) / f0), 1, 150);

        var pipe = new PipeCopy { Note = note, Channels = sides.Select(_ => new ChannelCopy()).ToList() };
        double[][]? lives;
        using (CopyTimes.Time("steady")) lives = Steady(pipe, x, sides, steadyStart, steadyEnd, ref f0, harmonics, fs, breath);
        regions = new Regions(attackStart, steadyStart, steadyEnd, lives);
        pipe.F0 = Math.Round(f0, 4);
        pipe.Cents = Math.Round(1200 * Math.Log2(f0 / (440 * Math.Pow(2, (note - 69) / 12.0))), 2);
        using (CopyTimes.Time("attack")) Attack(pipe, x, sides, attackStart, f0, harmonics, fs, breath);
        if (rel != null)
        {
            var relSides = Sides(rel, mono);
            if (rel.Rate == fs && relSides.Length == sides.Length)
                using (CopyTimes.Time("release")) Release(pipe, rel.Mono(), relSides, f0, harmonics, fs, steadyRms, breath);
        }
        return pipe;
    }

    /// <summary>The steady sound: level, phase and slow movement of every harmonic, then the spectrum of the rest.</summary>
    private static double[][]? Steady(PipeCopy pipe, float[] x, float[][] sides, int from, int to, ref double f0, int harmonics, int fs, bool breath)
    {
        var lives = breath ? null : new double[sides.Length][];
        int hop = CopyLayout.SwayHop, low = Math.Min(harmonics, 8), window = 0, hops = 0;
        double[] theta = [];
        using (CopyTimes.Time("steady: pitch")) for (int pass = 0; pass < 5; pass++)
        {
            // About 30 Hz wide: the slow life of the harmonic stays in, the neighbours fall on the zeros of the window
            window = Window(f0, fs, fs / 15);
            hops = (to - from - window) / hop;
            if (hops < 40) throw new InvalidDataException("parte ferma troppo corta");
            theta = Common(Track(x, from + window / 2, hop, hops, window, f0, low, fs), 0);
            // A steady drift of the shared phase = the pitch was a hair off: correct it and follow again
            double drift = Slope(theta) * fs / (2 * Math.PI * hop);
            if (pass < 4 && Math.Abs(drift) > 1e-7 * f0) f0 += drift; else break;
        }
        double trackRate = fs / (double)hop, pitch = f0, reference = 0;
        pipe.PitchSway = BandStd(theta, trackRate);
        int start = from + window / 2, end = start + (hops - 1) * hop;
        int size = 16384;
        while (size > 1024 && size * 2 > end - start) size /= 2;
        var tracks = new Tracks[sides.Length]; var rests = new float[sides.Length][];
        for (int side = 0; side < sides.Length; side++)
        {
            // Followed along the moving pitch: a high harmonic that wanders by a few Hz would otherwise read too weak
            Tracks t;
            using (CopyTimes.Time("steady: track")) t = tracks[side] = Track(sides[side], start, hop, hops, window, pitch, harmonics, fs, theta);
            using var rest = CopyTimes.Time("steady: rest");
            var ch = pipe.Channels[side];
            ch.Amp = new double[harmonics]; ch.Phase = new double[harmonics];
            ch.AmpSway = new double[harmonics][]; ch.PhaseSway = new double[harmonics][];
            var settled = new double[harmonics];
            CopyWork.For(0, harmonics, k =>
            {
                double mean = t.Amp[k].Average();
                ch.Amp[k] = Math.Round(mean, 9);
                ch.AmpSway[k] = BandStd(t.Amp[k].Select(a => a / Math.Max(mean, 1e-12)).ToArray(), trackRate);
                ch.PhaseSway[k] = BandStd(t.Phase[k].Select(p => p - t.Phase[k][0]).ToArray(), trackRate);
                double sin = 0, cos = 0;
                for (int j = 0; j < t.Amp[k].Length; j++) { sin += t.Amp[k][j] * Math.Sin(t.Phase[k][j]); cos += t.Amp[k][j] * Math.Cos(t.Phase[k][j]); }
                settled[k] = Math.Atan2(sin, cos);
            });
            // Phases against the fundamental of the first side: the delay between the two sides stays in
            if (side == 0) reference = settled[0];
            for (int k = 0; k < harmonics; k++) ch.Phase[k] = Math.Round(Dsp.Wrap(settled[k] - (k + 1) * reference), 4);
            if (lives != null) { lives[side] = Lives(t, theta, fs); continue; }

            float[] rebuilt;
            using (CopyTimes.Time("steady: rebuilt")) rebuilt = Rebuilt(t, pitch, fs, start, end);
            var whole = Fine(CopyDsp.Psd(sides[side], start, end, size, fs), fs);
            var tones = Fine(CopyDsp.Psd(rebuilt, 0, rebuilt.Length, size, fs), fs);
            ch.Breath = whole.Select((v, i) => Short(Math.Max(v - tones[i], 1e-22))).ToArray();
            for (int i = 0; i < rebuilt.Length; i++) rebuilt[i] = sides[side][start + i] - rebuilt[i];
            rests[side] = rebuilt;
        }
        if (sides.Length < 2) return lives;
        // How much the two sides move together: one sound filtered twice would give 1 everywhere, and sound flat
        pipe.AmpTogether = Enumerable.Range(0, harmonics).Select(k => Corr(tracks[0].Amp[k], tracks[1].Amp[k])).ToArray();
        pipe.PhaseTogether = Enumerable.Range(0, harmonics).Select(k => Corr(tracks[0].Phase[k], tracks[1].Phase[k])).ToArray();
        if (breath) pipe.BreathTogether = Together(rests[0], rests[1], size, fs);
        return lives;
    }

    /// <summary>
    /// How much the level of each followed harmonic moves from one half second to the next (standard deviation, dB), as
    /// <see cref="CopyLife.Lives"/> reads it from the sound at the harmonic's fixed frequency: here from the track, which
    /// already holds that sound around the harmonic, so the pipe is not listened to a second time.
    /// </summary>
    private static double[] Lives(Tracks t, double[] theta, int fs)
    {
        int harmonics = t.Amp.Length, hops = t.Amp[0].Length, half = Math.Max(1, (int)Math.Round(fs / 4.0 / t.Hop));
        var win = new double[2 * half + 1];
        for (int d = -half; d <= half; d++) win[d + half] = 0.5 + 0.5 * Math.Cos(Math.PI * d / half);
        double sum = win.Sum();
        var lives = new double[harmonics];
        int slices = (hops - 1) / half - 1;
        if (slices < 2) return lives;
        CopyWork.For(0, harmonics, k =>
        {
            var re = new double[hops]; var im = new double[hops];
            for (int j = 0; j < hops; j++)
            {
                var (sin, cos) = Math.SinCos(t.Phase[k][j] + (k + 1) * theta[j]);
                re[j] = t.Amp[k][j] * cos; im[j] = t.Amp[k][j] * sin;
            }
            lives[k] = CopyLife.Spread(slices, half, win, sum, re, im);
        });
        return lives;
    }

    private static void Attack(PipeCopy pipe, float[] x, float[][] sides, int start, double f0, int harmonics, int fs, bool breath)
    {
        // Short enough for the timing, long enough not to fold what lies between the hops
        int window = Window(f0, fs, 384), hop = CopyLayout.AttackHop, hops = CopyLayout.AttackHops;
        // The pitch glide of the attack, from the low harmonics, counted back from the end of the attack
        var theta = Common(Track(x, start, hop, hops, window, f0, Math.Min(harmonics, 8), fs), hops - 1);
        int breathHops = CopyLayout.AttackFrames / CopyLayout.BreathHop;
        for (int side = 0; side < sides.Length; side++)
        {
            var ch = pipe.Channels[side];
            var t = Track(sides[side], start, hop, hops, window, f0, harmonics, fs, theta);
            ch.AttackAmp = new double[harmonics][]; ch.AttackPhase = new double[harmonics][];
            for (int k = 0; k < harmonics; k++)
            {
                double steady = Math.Max(ch.Amp[k], 1e-9), last = t.Phase[k][^1];
                ch.AttackAmp[k] = t.Amp[k].Select(a => Math.Round(Math.Min(a / steady, 100), 4)).ToArray();
                ch.AttackPhase[k] = t.Phase[k].Select((p, h) => Math.Round(p - last + (k + 1) * theta[h], 3)).ToArray();
            }
            if (!breath) continue;
            var rebuilt = Rebuilt(t, f0, fs, start, start + CopyLayout.AttackFrames);
            ch.AttackBreath = Rest(CopyDsp.BandPowers(sides[side], start, CopyLayout.BreathHop, breathHops, fs), CopyDsp.BandPowers(rebuilt, 0, CopyLayout.BreathHop, breathHops, fs));
        }
    }

    private static void Release(PipeCopy pipe, float[] rel, float[][] sides, double f0, int harmonics, int fs, double steadyRms, bool breath)
    {
        int window = Window(f0, fs, 960), hop = CopyLayout.ReleaseHop;
        int hops = Math.Min(CopyLayout.MaxReleaseHops, (rel.Length - window) / hop);
        if (hops < 5) return;
        // The pitch often sags while the wind leaves the pipe: counted from the first instant of the release
        var theta = Common(Track(rel, window / 2, hop, hops, window, f0, Math.Min(harmonics, 8), fs), 0);
        // Cut where the sound is 75 dB under the steady one
        var level = CopyDsp.BandPowers(rel, window / 2, hop, hops, fs);
        double floor = steadyRms * steadyRms * Math.Pow(10, -7.5);
        int last = hops;
        while (last > 10 && level[last - 1].Sum() < floor) last--;
        for (int side = 0; side < sides.Length; side++)
        {
            var ch = pipe.Channels[side];
            // Without the breath nothing is read beyond the cut: a dry pipe's release is over in a fraction of the file
            var t = Track(sides[side], window / 2, hop, breath ? hops : last, window, f0, harmonics, fs, theta);
            ch.ReleaseAmp = new double[harmonics][];
            for (int k = 0; k < harmonics; k++)
            {
                double steady = Math.Max(ch.Amp[k], 1e-9);
                ch.ReleaseAmp[k] = t.Amp[k].Take(last).Select(a => Math.Round(Math.Min(a / steady, 100), 5)).ToArray();
            }
            if (!breath) continue;
            var rebuilt = Rebuilt(t, f0, fs, 0, window / 2 + (hops - 1) * hop);
            ch.ReleaseBreath = Rest(CopyDsp.BandPowers(sides[side], window / 2, hop, hops, fs), CopyDsp.BandPowers(rebuilt, window / 2, hop, hops, fs))[..last];
        }
        pipe.ReleasePitch = theta.Take(last).Select(v => Math.Round(v, 4)).ToArray();
        pipe.ReleaseWindow = window;
    }

    /// <summary>How alike two slow series move, their straight trends taken off: 1 together, 0 each on its own, -1 against.</summary>
    private static double Corr(double[] a, double[] b)
    {
        double sa = Slope(a), sb = Slope(b), ma = a.Average(), mb = b.Average(), mid = (a.Length - 1) / 2.0, ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double u = a[i] - ma - sa * (i - mid), v = b[i] - mb - sb * (i - mid);
            ab += u * v; aa += u * u; bb += v * v;
        }
        return aa > 0 && bb > 0 ? Math.Round(ab / Math.Sqrt(aa * bb), 3) : 0;
    }

    /// <summary>
    /// How alike the breath of the two sides is at each of <see cref="CopyLayout.FineCentres"/>: the real part of their
    /// coherence, 1 the same noise, 0 two unrelated noises, below zero opposed.
    /// </summary>
    private static double[] Together(float[] a, float[] b, int size, int fs)
    {
        int bands = CopyLayout.FineCentres.Length;
        var aa = new double[bands]; var bb = new double[bands]; var ab = new double[bands];
        var win = Dsp.Hann(size);
        var ar = new double[size]; var ai = new double[size]; var br = new double[size]; var bi = new double[size];
        for (int s = 0; s + size <= Math.Min(a.Length, b.Length); s += size / 2)
        {
            Array.Clear(ai); Array.Clear(bi);
            for (int i = 0; i < size; i++) { ar[i] = a[s + i] * win[i]; br[i] = b[s + i] * win[i]; }
            Dsp.Fft(ar, ai); Dsp.Fft(br, bi);
            for (int k = 1; k < size / 2; k++)
            {
                double hz = k * (double)fs / size;
                if (hz < 18) continue;
                int band = Math.Clamp((int)Math.Round(12 * Math.Log2(hz / 20)), 0, bands - 1);
                aa[band] += ar[k] * ar[k] + ai[k] * ai[k]; bb[band] += br[k] * br[k] + bi[k] * bi[k];
                ab[band] += ar[k] * br[k] + ai[k] * bi[k];
            }
        }
        return Enumerable.Range(0, bands).Select(i => aa[i] > 0 && bb[i] > 0 ? Math.Round(Math.Clamp(ab[i] / Math.Sqrt(aa[i] * bb[i]), -1, 1), 3) : 0).ToArray();
    }

    /// <summary>What the harmonics do not account for: the power of the whole sound less theirs, never below zero.</summary>
    private static double[][] Rest(double[][] whole, double[][] tones) =>
        whole.Select((row, h) => row.Select((v, b) => v - tones[h][b] < 1e-22 ? 0 : Short(v - tones[h][b])).ToArray()).ToArray();

    /// <summary>A whole number of periods (at least four) not shorter than <paramref name="minimum"/> samples, even.</summary>
    private static int Window(double f0, int fs, int minimum)
    {
        double period = fs / f0;
        int periods = Math.Max(4, (int)Math.Ceiling(minimum / period));
        return (int)Math.Round(periods * period) & ~1;
    }

    /// <summary>
    /// The movement of the pitch the harmonics share (radians of the fundamental, zero at hop <paramref name="reference"/>):
    /// their phases, each divided by its number, weighted by their strength at that instant. Where there is no sound to
    /// tell it from, the nearest instant that has one is kept.
    /// </summary>
    private static double[] Common(Tracks t, int reference)
    {
        // Steps of phase from one hop to the next, not the phases themselves: when the strongest harmonic changes (the
        // chiff, the tail of a release) the phases of two harmonics differ by an arbitrary turn and the pitch would jump
        int hops = t.Amp[0].Length;
        var step = new double[hops]; var weight = new double[hops];
        for (int h = 1; h < hops; h++)
            for (int k = 0; k < t.Amp.Length; k++)
            {
                double a = (k + 1) * Math.Min(t.Amp[k][h], t.Amp[k][h - 1]), w = a * a;
                weight[h] += w;
                step[h] += w * (t.Phase[k][h] - t.Phase[k][h - 1]) / (k + 1);
            }
        double enough = weight.Max() * 1e-3;
        var theta = new double[hops];
        for (int h = 1; h < hops; h++) theta[h] = theta[h - 1] + (weight[h] >= enough ? step[h] / weight[h] : 0);
        double zero = theta[reference];
        for (int h = 0; h < hops; h++) theta[h] -= zero;
        return theta;
    }

    /// <summary>True = the old window-by-window sums (kept only to check the running sums against them).</summary>
    public static bool Slow;

    private static Tracks Track(float[] x, int first, int hop, int hops, int window, double f0, int harmonics, int fs, double[]? pitch = null)
    {
        var win = Dsp.Hann(window);
        double sum = win.Sum(), w = 2 * Math.PI * f0 / fs;
        int from = first - window / 2, length = (hops - 1) * hop + window;
        // The reference phase of the fundamental at every sample, moving pitch included
        var reference = new double[length];
        for (int n = 0; n < length; n++) reference[n] = w * (from + n) + Lerp(pitch, (from + n - first) / (double)hop);
        var amp = new double[harmonics][]; var phase = new double[harmonics][];
        if (!Slow)
        {
            // Hann = 0.5 - 0.5 cos: every windowed sum is three differences of running sums, one pass over the signal
            // instead of one per window (the steady windows overlap 13 times). c^m = e^(i 2 pi m / window).
            var cr = new double[window]; var ci = new double[window];
            for (int m = 0; m < window; m++) (ci[m], cr[m]) = Math.SinCos(2 * Math.PI * m / window);
            var (hs, hc) = Math.SinCos(Math.PI / window);
            // The fundamental's phasor e^(-i ref) once per sample: harmonic k+1 is the one before times it (no sine per harmonic)
            var ur = new double[length]; var ui = new double[length];
            for (int n = 0; n < length; n++) { var (sn, cs) = Math.SinCos(reference[n]); ur[n] = cs; ui[n] = -sn; }
            const int Q = 6; // running sums kept per harmonic: plain, times c^m, times c^-m, each re/im
            // One piece per core, or all the harmonics in one go when the pipes themselves are spread over the cores
            int pieces = CopyWork.Plain ? 1 : Environment.ProcessorCount;
            int chunk = Math.Max(1, (harmonics + pieces - 1) / pieces);
            var starts = new double[harmonics][]; var ends = new double[harmonics][];
            for (int k = 0; k < harmonics; k++) { starts[k] = new double[hops * Q]; ends[k] = new double[hops * Q]; }
            CopyWork.For(0, (harmonics + chunk - 1) / chunk, block =>
            {
                int k0 = block * chunk, k1 = Math.Min(harmonics, k0 + chunk), count = k1 - k0;
                var q = new double[count * Q];
                // The signal between two instants where the sums are noted down (never more than a hop), harmonic by
                // harmonic, four samples at a time (25 Nov 2026): vr/vi = e^(-i (k+1) ref) of each sample, turned to the
                // next harmonic in place; pa/pb = the sample times c^m
                var vr = new double[hop]; var vi = new double[hop]; var xs = new double[hop]; var pa = new double[hop]; var pb = new double[hop];
                int lanes = Vector<double>.Count;
                for (int n0 = 0; ;)
                {
                    if (n0 % hop == 0 && n0 / hop < hops)
                        for (int k = 0; k < count; k++) Array.Copy(q, k * Q, starts[k0 + k], n0 / hop * Q, Q);
                    int e = n0 - window;
                    if (e >= 0 && e % hop == 0 && e / hop < hops)
                        for (int k = 0; k < count; k++) Array.Copy(q, k * Q, ends[k0 + k], e / hop * Q, Q);
                    if (n0 >= length) break;
                    int nextEnd = n0 < window ? window : window + ((n0 - window) / hop + 1) * hop;
                    int n1 = Math.Min(length, Math.Min((n0 / hop + 1) * hop, nextEnd)), len = n1 - n0;
                    bool sound = false;
                    for (int i = 0, m = n0 % window; i < len; i++, m = m + 1 == window ? 0 : m + 1)
                    {
                        int s = from + n0 + i;
                        double v = s >= 0 && s < x.Length ? x[s] : 0;
                        xs[i] = v; pa[i] = v * cr[m]; pb[i] = v * ci[m];
                        sound |= v != 0;
                    }
                    if (sound)
                    {
                        if (k0 == 0) { Array.Copy(ur, n0, vr, 0, len); Array.Copy(ui, n0, vi, 0, len); }
                        else for (int i = 0; i < len; i++) { var (sn, cs) = Math.SinCos((k0 + 1) * reference[n0 + i]); vr[i] = cs; vi[i] = -sn; }
                        for (int k = 0, o = 0; k < count; k++, o += Q)
                        {
                            Vector<double> a0 = Vector<double>.Zero, a1 = a0, a2 = a0, a3 = a0, a4 = a0, a5 = a0;
                            int i = 0;
                            for (; i <= len - lanes; i += lanes)
                            {
                                var r = new Vector<double>(vr, i); var im = new Vector<double>(vi, i);
                                var xv = new Vector<double>(xs, i); var av = new Vector<double>(pa, i); var bv = new Vector<double>(pb, i);
                                a0 += xv * r; a1 += xv * im; a2 += r * av; a3 += im * bv; a4 += r * bv; a5 += im * av;
                                var br = new Vector<double>(ur, n0 + i); var bi = new Vector<double>(ui, n0 + i);
                                (r * br - im * bi).CopyTo(vr, i); (r * bi + im * br).CopyTo(vi, i);
                            }
                            double z0 = Vector.Sum(a0), z1 = Vector.Sum(a1), p = Vector.Sum(a2), pq = Vector.Sum(a3), pr = Vector.Sum(a4), pt = Vector.Sum(a5);
                            for (; i < len; i++)
                            {
                                double r = vr[i], im = vi[i];
                                z0 += xs[i] * r; z1 += xs[i] * im; p += r * pa[i]; pq += im * pb[i]; pr += r * pb[i]; pt += im * pa[i];
                                vr[i] = r * ur[n0 + i] - im * ui[n0 + i]; vi[i] = r * ui[n0 + i] + im * ur[n0 + i];
                            }
                            // z = x e^(-i (k+1) ref): plain, times c^m, times c^-m
                            q[o] += z0; q[o + 1] += z1;
                            q[o + 2] += p - pq; q[o + 3] += pr + pt;
                            q[o + 4] += p + pq; q[o + 5] += pt - pr;
                        }
                    }
                    n0 = n1;
                }
            });
            CopyWork.For(0, harmonics, k =>
            {
                var st = starts[k]; var en = ends[k];
                var a = new double[hops]; var p = new double[hops];
                for (int h = 0; h < hops; h++)
                {
                    int m = (h * hop) % window, back = (window - m) % window;
                    // Sum z[n0+j] c^j = c^-n0 (Q+ end - Q+ start); Sum z[n0+j] c^-j = c^n0 (Q- end - Q- start)
                int o = h * Q;
                double d0r = en[o] - st[o], d0i = en[o + 1] - st[o + 1];
                double dpr = en[o + 2] - st[o + 2], dpi = en[o + 3] - st[o + 3], dmr = en[o + 4] - st[o + 4], dmi = en[o + 5] - st[o + 5];
                    double pr = dpr * cr[back] - dpi * ci[back], pi = dpr * ci[back] + dpi * cr[back];
                    double mr = dmr * cr[m] - dmi * ci[m], mi = dmr * ci[m] + dmi * cr[m];
                    // w[j] = 0.5 - 0.25 (e^(i pi/N) c^j + e^(-i pi/N) c^-j)
                    double r = 0.5 * d0r - 0.25 * (hc * pr - hs * pi + hc * mr + hs * mi);
                    double i = 0.5 * d0i - 0.25 * (hc * pi + hs * pr + hc * mi - hs * mr);
                    a[h] = 2 * Math.Sqrt(r * r + i * i) / sum;
                    double angle = Math.Atan2(i, r);
                    p[h] = h == 0 ? angle : p[h - 1] + Dsp.Wrap(angle - p[h - 1]);
                }
                amp[k] = a; phase[k] = p;
            });
            return new Tracks(amp, phase, first, hop, pitch);
        }
        CopyWork.For(0, harmonics, k =>
        {
            // The signal turned back by the harmonic's own phase: what is left moves slowly and is averaged window by window
            var re = new double[length]; var im = new double[length];
            for (int n = 0; n < length; n++)
            {
                int s = from + n;
                if (s < 0 || s >= x.Length || x[s] == 0) continue;
                var (sin, cos) = Math.SinCos((k + 1) * reference[n]);
                re[n] = x[s] * cos; im[n] = -x[s] * sin;
            }
            var a = new double[hops]; var p = new double[hops];
            for (int h = 0; h < hops; h++)
            {
                double r = 0, i = 0;
                for (int j = 0, n = h * hop; j < window; j++, n++) { r += re[n] * win[j]; i += im[n] * win[j]; }
                a[h] = 2 * Math.Sqrt(r * r + i * i) / sum;
                double angle = Math.Atan2(i, r);
                p[h] = h == 0 ? angle : p[h - 1] + Dsp.Wrap(angle - p[h - 1]);
            }
            amp[k] = a; phase[k] = p;
        });
        return new Tracks(amp, phase, first, hop, pitch);
    }

    /// <summary>The followed harmonics alone, played again over [from..to).</summary>
    private static float[] Rebuilt(Tracks t, double f0, int fs, int from, int to)
    {
        var made = new float[Math.Max(0, to - from)];
        int hops = t.Amp[0].Length, harmonics = t.Amp.Length;
        if (!Slow)
        {
            // Between two hop instants every harmonic's phase and level move in a straight line: one run per hop, a phasor
            // turned sample by sample, two sines per harmonic per run instead of one per sample
            var runs = new List<(int A, int B)>();
            for (int a = 0; a < made.Length;)
            {
                int s = from + a, off = ((s - t.First) % t.Hop + t.Hop) % t.Hop;
                int b = Math.Min(made.Length, a + (t.Hop - off));
                runs.Add((a, b)); a = b;
            }
            (double Amp, double Angle) At(int k, int s)
            {
                double hp = Math.Clamp((s - t.First) / (double)t.Hop, 0, hops - 1);
                int i = Math.Min((int)hp, Math.Max(0, hops - 2)), j = Math.Min(i + 1, hops - 1);
                double u = hp - i, turn = 2 * Math.PI * f0 * s / fs + Lerp(t.Pitch, hp);
                return (t.Amp[k][i] + (t.Amp[k][j] - t.Amp[k][i]) * u, (k + 1) * turn + t.Phase[k][i] + (t.Phase[k][j] - t.Phase[k][i]) * u);
            }
            CopyWork.For(0, runs.Count, at =>
            {
                var run = runs[at];
                int len = run.B - run.A;
                var acc = new double[len];
                int s0 = from + run.A;
                for (int k = 0; k < harmonics; k++)
                {
                    var (a0, g0) = At(k, s0);
                    var (a1, g1) = At(k, s0 + 1);
                    Dsp.AddTurning(acc, 0, len, a0, a1 - a0, g0, g1 - g0);
                }
                for (int n = 0; n < len; n++) made[run.A + n] = (float)acc[n];
            });
            return made;
        }
        CopyWork.For(0, (made.Length + 4095) / 4096, block =>
        {
            int a = block * 4096, b = Math.Min(made.Length, a + 4096);
            for (int n = a; n < b; n++)
            {
                int s = from + n;
                double hp = Math.Clamp((s - t.First) / (double)t.Hop, 0, hops - 1);
                int i = Math.Min((int)hp, Math.Max(0, hops - 2)), j = Math.Min(i + 1, hops - 1);
                double u = hp - i, turn = 2 * Math.PI * f0 * s / fs + Lerp(t.Pitch, hp), v = 0;
                for (int k = 0; k < harmonics; k++)
                    v += (t.Amp[k][i] + (t.Amp[k][j] - t.Amp[k][i]) * u) * Math.Cos((k + 1) * turn + t.Phase[k][i] + (t.Phase[k][j] - t.Phase[k][i]) * u);
                made[n] = (float)v;
            }
        });
        return made;
    }

    private static double Lerp(double[]? c, double pos)
    {
        if (c == null || c.Length == 0) return 0;
        if (pos <= 0) return c[0];
        int i = (int)pos;
        if (i >= c.Length - 1) return c[^1];
        return c[i] + (c[i + 1] - c[i]) * (pos - i);
    }

    /// <summary>Standard deviation of a slow series in each band of <see cref="CopyLayout.SwayEdges"/>, its straight trend taken off.</summary>
    private static double[] BandStd(double[] series, double rate)
    {
        int count = series.Length;
        double slope = Slope(series), mean = series.Average();
        int n = Dsp.NextPow2(count);
        var re = new double[n]; var im = new double[n];
        var win = Dsp.Hann(count);
        double sumSq = 0;
        for (int i = 0; i < count; i++)
        {
            re[i] = (series[i] - mean - slope * (i - (count - 1) / 2.0)) * win[i];
            sumSq += win[i] * win[i];
        }
        Dsp.Fft(re, im);
        var edges = CopyLayout.SwayEdges;
        var result = new double[edges.Length - 1];
        for (int b = 1; b < n / 2; b++)
        {
            double f = b * rate / n;
            for (int e = 0; e < result.Length; e++)
                if (f >= edges[e] && f < edges[e + 1]) result[e] += 2 * (re[b] * re[b] + im[b] * im[b]) / (n * sumSq);
        }
        return result.Select(v => Math.Round(Math.Sqrt(v), 5)).ToArray();
    }

    /// <summary>Power per Hz at the twelfth-octave centres, from a spectrum of <see cref="CopyDsp.Psd"/>.</summary>
    private static double[] Fine(double[] psd, int fs)
    {
        double binHz = fs / (2.0 * psd.Length);
        return CopyLayout.FineCentres.Select(c =>
        {
            if (c >= fs / 2.0) return 0;
            int lo = (int)Math.Ceiling(c * Math.Pow(2, -1 / 24.0) / binHz), hi = Math.Min(psd.Length - 1, (int)(c * Math.Pow(2, 1 / 24.0) / binHz));
            if (hi < lo) lo = hi = Math.Clamp((int)Math.Round(c / binHz), 1, psd.Length - 1);
            double acc = 0;
            for (int b = lo; b <= hi; b++) acc += psd[b];
            return acc / (hi - lo + 1);
        }).ToArray();
    }

    /// <summary>Four significant figures: the file stays small.</summary>
    private static double Short(double v) => double.Parse(v.ToString("E3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static double Slope(double[] y)
    {
        double mx = (y.Length - 1) / 2.0, my = y.Average(), num = 0, den = 0;
        for (int i = 0; i < y.Length; i++) { num += (i - mx) * (y[i] - my); den += (i - mx) * (i - mx); }
        return den > 0 ? num / den : 0;
    }

    /// <summary>Mean power of x[from..to).</summary>
    public static double RangePower(float[] x, int from, int to)
    {
        double acc = 0;
        to = Math.Min(to, x.Length);
        for (int i = Math.Max(0, from); i < to; i++) acc += x[i] * (double)x[i];
        return acc / Math.Max(1, to - from);
    }
}
