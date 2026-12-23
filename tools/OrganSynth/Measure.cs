using System.Text.RegularExpressions;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

internal static class Measure
{
    public const int AttackHop = SynthLayout.AttackHop, AttackHops = SynthLayout.AttackHops, ReleaseHop = SynthLayout.ReleaseHop, MaxReleaseHops = SynthLayout.MaxReleaseHops, AttackHarmonics = SynthLayout.AttackHarmonics, ReleaseHarmonics = SynthLayout.ReleaseHarmonics;
    public static readonly double[] BandCentres = SynthLayout.BandCentres;

    /// <summary>
    /// A rank folder in the Grabowski layout (A0\036-c.wav attacks, R0\036-c.wav releases) or WAVs straight in the
    /// folder with the MIDI number at the start of the name (releases, if any, in R0).
    /// </summary>
    public static RankMeasure Rank(string folder, int transpose = 0, Func<int, int>? shift = null)
    {
        string attacks = Directory.Exists(Path.Combine(folder, "A0")) ? Path.Combine(folder, "A0") : folder;
        string releases = Path.Combine(folder, "R0");
        var files = Directory.GetFiles(attacks, "*.wav")
            .Where(f => !Path.GetFileName(f).Contains("rilascio")).Select(f => (File: f, Note: NoteOf(f))).Where(f => f.Note > 0).OrderBy(f => f.Note).ToList();
        var result = new RankMeasure { Source = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) };
        var pipes = new PipeMeasure?[files.Count];
        Parallel.For(0, files.Count, i =>
        {
            string? rel = Directory.Exists(releases) ? Path.Combine(releases, Path.GetFileName(files[i].File)) : null;
            try { pipes[i] = Pipe(files[i].File, rel != null && File.Exists(rel) ? rel : null, files[i].Note + (shift?.Invoke(files[i].Note) ?? transpose), out int rate); if (shift != null) pipes[i]!.Note = files[i].Note; result.Rate = rate; }
            catch (Exception e) { Console.Error.WriteLine($"{Path.GetFileName(files[i].File)}: {e.Message}"); }
        });
        result.Pipes = pipes.Where(p => p != null).Select(p => p!).ToList();
        return result;
    }

    private static int NoteOf(string file)
    {
        var m = Regex.Match(Path.GetFileName(file), @"^(\d{2,3})");
        return m.Success ? int.Parse(m.Value) : 0;
    }

    public static PipeMeasure Pipe(string attackFile, string? releaseFile, int note, out int rate)
    {
        var wav = Dsp.ReadWav(attackFile);
        rate = wav.Rate;
        int fs = wav.Rate;
        var mono = wav.Mono();
        int frames = mono.Length;
        double nominal = 440 * Math.Pow(2, (note - 69) / 12.0);

        // Onset: the first 2 ms whose level passes -50 dB of the steady sound
        double steadyRms = Math.Sqrt(RangePower(mono, frames / 2, (int)(frames * 0.9)));
        int onset = 0;
        for (int i = 0; i + 96 < frames; i += 48)
            if (Math.Sqrt(RangePower(mono, i, i + 96)) > steadyRms * 0.00316) { onset = i; break; }
        int steadyStart = onset + fs * 16 / 10, steadyEnd = frames - fs / 20;
        if (steadyEnd - steadyStart < fs * 6 / 10) steadyStart = onset + fs / 2;
        int avail = steadyEnd - steadyStart;
        if (avail < fs / 4) throw new InvalidDataException("campione troppo corto");

        // Pitch: the strongest of the first four harmonics, followed by its phase over 0.1 s and then the whole steady part
        // Start from Ripieno's own detector: sets are often far from 440 (Azzio sits about 80 cents low)
        var steadyPart = mono[steadyStart..steadyEnd];
        nominal = new Ripieno.Core.Audio.SamplePitchDetector().Detect(steadyPart, fs, nominal, 300) ?? nominal;
        var probe = Dsp.Hann(fs / 10);
        int mid = steadyStart + avail / 2, kStar = 1;
        double best = 0;
        for (int k = 1; k <= 4; k++)
        {
            double a = Dsp.Project(mono, mid, probe, k * nominal, fs).Amp;
            if (a > best) { best = a; kStar = k; }
        }
        double fk = kStar * nominal;
        foreach (int gap in new[] { fs / 10, avail - fs / 10 })
        {
            int c1 = steadyStart + fs / 20, c2 = c1 + gap;
            double p1 = Dsp.Project(mono, c1, probe, fk, fs).Phase, p2 = Dsp.Project(mono, c2, probe, fk, fs).Phase;
            // Phases are referred to sample 0 at fk: a tone exactly at fk keeps the same phase
            fk += Dsp.Wrap(p2 - p1) * fs / (2 * Math.PI * gap);
        }
        double f0 = fk / kStar;
        int harmonics = Math.Clamp((int)(19000 / f0), 1, 150);

        // Steady spectrum, each side
        var steadyWin = Dsp.Hann(Math.Min(avail, (int)(fs * 1.2)));
        var ampL = new double[harmonics]; var ampR = new double[harmonics]; var phaseLR = new double[harmonics]; var ampMono = new double[harmonics];
        var left = wav.Channels[0]; var right = wav.Channels[Math.Min(1, wav.Channels.Length - 1)];
        Parallel.For(0, harmonics, k =>
        {
            double f = (k + 1) * f0;
            var l = Dsp.Project(left, mid, steadyWin, f, fs);
            var r = Dsp.Project(right, mid, steadyWin, f, fs);
            ampL[k] = l.Amp; ampR[k] = r.Amp; phaseLR[k] = Dsp.Wrap(r.Phase - l.Phase);
            ampMono[k] = Dsp.Project(mono, mid, steadyWin, f, fs).Amp;
        });

        var noise = NoiseBands(wav, mid, avail, f0, fs);

        // Amplitudes again from many short windows (eight periods) averaged in power: a long window loses the upper
        // harmonics of a pipe whose pitch wavers by a cent or two. The noise falling in the window's band is taken off.
        var wobble = new double[harmonics];
        {
            int len = Math.Max((int)Math.Round(8.0 * fs / f0), fs / 50) & ~1;
            var win = Dsp.Hann(len);
            const int spots = 40;
            double enbw = 1.5 * fs / len;
            double NoiseAt(double f) => noise[Math.Clamp((int)Math.Round(3 * Math.Log2(f / 1000)) + 16, 0, noise.Length - 1)];
            Parallel.For(0, harmonics, k =>
            {
                double f = (k + 1) * f0, pl = 0, pr = 0, pm = 0, sl = 0;
                for (int i = 0; i < spots; i++)
                {
                    int c = steadyStart + len / 2 + (int)((long)i * (avail - len) / (spots - 1));
                    double l = Dsp.Project(left, c, win, f, fs).Amp, r = Dsp.Project(right, c, win, f, fs).Amp, m = Dsp.Project(mono, c, win, f, fs).Amp;
                    pl += l * l / spots; pr += r * r / spots; pm += m * m / spots; sl += l / spots;
                }
                double n = 2 * NoiseAt(f) * enbw;
                // How much this harmonic sways on its own (wind, room): the spread of its amplitude from window to window, noise taken off
                double sway = Math.Sqrt(Math.Max(pl - sl * sl - n / 2, 0)) / Math.Max(sl, 1e-12);
                wobble[k] = Math.Round(pl < 2 * n ? 0.15 : Math.Min(sway, 0.3), 4);
                ampL[k] = Math.Sqrt(Math.Max(pl - n, pl * 0.05));
                ampR[k] = Math.Sqrt(Math.Max(pr - n, pr * 0.05));
                ampMono[k] = Math.Sqrt(Math.Max(pm - n / 2, pm * 0.05));
            });
        }

        // Short window that still tells the harmonics apart: four periods, at least 6 ms
        int shortLen = Math.Max((int)Math.Round(4.0 * fs / f0), 288) & ~1;
        var shortWin = Dsp.Hann(shortLen);
        // Noise measured half-way between the harmonics (eight periods, so the harmonics leak little there), against the
        // same in the steady sound: the residual after taking off the harmonics counted the growing harmonics as noise
        int midLen = Math.Max((int)Math.Round(8.0 * fs / f0), 576) & ~1;
        var midWin = Dsp.Hann(midLen);
        int mids = Math.Max(1, Math.Min(harmonics, (int)(16000 / f0 - 0.5)));
        double Residual(float[] x, int center)
        {
            double acc = 0;
            for (int k = 0; k < mids; k++) { double a = Dsp.Project(x, center, midWin, (k + 1.5) * f0, fs).Amp; acc += a * a; }
            return acc;
        }
        double steadyResidual = 0;
        for (int i = 0; i < 16; i++) steadyResidual += Residual(mono, steadyStart + midLen + i * (avail - 2 * midLen) / 16) / 16;
        steadyResidual = Math.Max(steadyResidual, 1e-16);

        // Slow unsteadiness of the strongest harmonic over the steady part
        var amps = new List<double>(); var phases = new List<double>();
        for (int c = steadyStart + shortLen; c < steadyEnd - shortLen; c += fs / 100)
        {
            var p = Dsp.Project(mono, c, shortWin, fk, fs);
            amps.Add(p.Amp); phases.Add(p.Phase);
        }
        double ampWobble = Std(amps) / Math.Max(amps.Average(), 1e-12);
        var dev = new List<double>();
        for (int i = 0; i + 1 < phases.Count; i++) dev.Add(Dsp.Wrap(phases[i + 1] - phases[i]) * 100 / (2 * Math.PI)); // Hz
        var smooth = dev.Select((_, i) => dev.Skip(Math.Max(0, i - 2)).Take(5).Average()).ToList();
        double pitchWobble = 1200 * Math.Log2(1 + Std(smooth) / fk);

        // Attack: from 2 ms before the onset, every 4 ms for 1.5 s (real pipes bloom 3-4 dB for about a second in the room)
        int attackK = Math.Min(harmonics, AttackHarmonics);
        var attack = new double[attackK][];
        for (int k = 0; k < attackK; k++) attack[k] = new double[AttackHops];
        var attackNoise = new double[AttackHops];
        int start = Math.Max(0, onset - 96);
        Parallel.For(0, AttackHops, h =>
        {
            int c = start + h * AttackHop;
            for (int k = 0; k < attackK; k++)
                attack[k][h] = Math.Round(ampMono[k] > 1e-9 ? Dsp.Project(mono, c, shortWin, (k + 1) * f0, fs).Amp / ampMono[k] : 1, 4);
            attackNoise[h] = Math.Round(Math.Min(Residual(mono, c) / steadyResidual, 1000), 3);
        });

        var pipe = new PipeMeasure
        {
            Note = note, F0 = Math.Round(f0, 4), Cents = Math.Round(1200 * Math.Log2(f0 / (440 * Math.Pow(2, (note - 69) / 12.0))), 2),
            AmpL = ampL.Select(a => Math.Round(a, 8)).ToArray(), AmpR = ampR.Select(a => Math.Round(a, 8)).ToArray(),
            PhaseLR = phaseLR.Select(a => Math.Round(a, 3)).ToArray(), Noise = noise,
            Attack = attack, AttackNoise = attackNoise,
            AmpWobble = Math.Round(ampWobble, 5), PitchWobbleCents = Math.Round(pitchWobble, 3), HarmonicWobble = wobble,
            ReleaseWindow = shortLen,
        };

        if (releaseFile != null)
        {
            var rel = Dsp.ReadWav(releaseFile).Mono();
            int hops = Math.Min(MaxReleaseHops, (rel.Length - shortLen) / ReleaseHop);
            int releaseK = Math.Min(harmonics, ReleaseHarmonics);
            var release = new double[releaseK][];
            for (int k = 0; k < releaseK; k++) release[k] = new double[hops];
            var releaseNoise = new double[hops];
            Parallel.For(0, hops, h =>
            {
                int c = shortLen / 2 + h * ReleaseHop;
                for (int k = 0; k < releaseK; k++)
                    release[k][h] = Math.Round(ampMono[k] > 1e-9 ? Dsp.Project(rel, c, shortWin, (k + 1) * f0, fs).Amp / ampMono[k] : 0, 5);
                releaseNoise[h] = Math.Round(Math.Min(Residual(rel, c) / steadyResidual, 1000), 4);
            });
            // Cut where the fundamental and the noise are both 70 dB down
            int last = hops;
            while (last > 10 && release.All(r => r[last - 1] < 3e-4) && releaseNoise[last - 1] < 1e-7) last--;
            pipe.Release = release.Select(r => r[..last]).ToArray();
            pipe.ReleaseNoise = releaseNoise[..last];
        }
        return pipe;
    }

    /// <summary>Power per Hz in third-octave bands, only from the bins far from every harmonic, both sides averaged.</summary>
    private static double[] NoiseBands(Dsp.Wav wav, int mid, int avail, double f0, int fs)
    {
        int n = 4096;
        while (n * 2 <= Math.Min(avail, 32768)) n *= 2;
        var win = Dsp.Hann(n);
        double sumSq = win.Sum(w => w * w);
        var power = new double[n / 2];
        foreach (var ch in wav.Channels)
        {
            var re = new double[n]; var im = new double[n];
            for (int i = 0; i < n; i++) re[i] = ch[mid - n / 2 + i] * win[i];
            Dsp.Fft(re, im);
            for (int b = 0; b < n / 2; b++) power[b] += 2 * (re[b] * re[b] + im[b] * im[b]) / (fs * sumSq) / wav.Channels.Length;
        }
        double binHz = (double)fs / n, guard = Math.Max(0.25 * f0, 15);
        var bands = new double[BandCentres.Length];
        for (int i = 0; i < bands.Length; i++)
        {
            double lo = BandCentres[i] / Math.Pow(2, 1 / 6.0), hi = BandCentres[i] * Math.Pow(2, 1 / 6.0), acc = 0;
            int count = 0;
            for (int b = (int)Math.Ceiling(lo / binHz); b <= Math.Min(n / 2 - 1, (int)(hi / binHz)); b++)
            {
                double f = b * binHz, near = Math.Abs(f - Math.Max(1, Math.Round(f / f0)) * f0);
                if (f < 20 || near < guard) continue;
                acc += power[b]; count++;
            }
            bands[i] = count > 0 ? acc / count : double.NaN;
        }
        // Bands without a free bin take the log-mean of their neighbours
        for (int i = 0; i < bands.Length; i++)
            if (double.IsNaN(bands[i]))
            {
                int a = i - 1, b = i + 1;
                while (a >= 0 && double.IsNaN(bands[a])) a--;
                while (b < bands.Length && double.IsNaN(bands[b])) b++;
                bands[i] = a >= 0 && b < bands.Length ? Math.Sqrt(bands[a] * bands[b]) : a >= 0 ? bands[a] : b < bands.Length ? bands[b] : 1e-14;
            }
        return bands.Select(v => Math.Max(v, 1e-16)).Select(v => double.Parse(v.ToString("E4"))).ToArray();
    }

    internal static double RangePower(float[] x, int from, int to)
    {
        double acc = 0;
        to = Math.Min(to, x.Length);
        for (int i = Math.Max(0, from); i < to; i++) acc += x[i] * (double)x[i];
        return acc / Math.Max(1, to - from);
    }

    private static double Std(IReadOnlyList<double> v)
    {
        if (v.Count < 2) return 0;
        double m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
    }
}
