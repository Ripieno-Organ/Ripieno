using System.Text.Json;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// Stereo for the synthetic copy of a stop (21 Nov 2026, user: the real stereo image of the original is better than the
/// simulated one). From the NUMBERS measured on the real stop (level and phase of every harmonic on the left and on the
/// right, never samples) the one-channel copy is filtered into two channels:
///   RipienoSintesi stereocopia "<cartella copia: misure.json + cartella del registro>" --out cartella [--misure misure-reali.json]
/// Every harmonic of the copy gets the left/right gain and phase its real model has; what lies between harmonics (breath) takes those of the
/// nearest harmonic. The sustain is filtered over a periodic extension of its loop so the loop stays seamless.
/// </summary>
internal static class StereoCopy
{
    public static int Run(string copyFolder, string measureFile, string output)
    {
        var real = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(measureFile))!;
        string stopDir = Directory.GetDirectories(copyFolder)[0];
        string outStop = Path.Combine(output, Path.GetFileName(stopDir));
        Directory.CreateDirectory(outStop);
        File.Copy(Path.Combine(copyFolder, "misure.json"), Path.Combine(output, "misure.json"), true);
        var ratios = new System.Collections.Concurrent.ConcurrentBag<double>();
        Parallel.ForEach(Directory.GetFiles(stopDir, "*.wav"), file =>
        {
            string name = Path.GetFileName(file);
            int note = int.Parse(name[..3]);
            bool release = name.Contains("rilascio");
            var pipe = real.Pipes.FirstOrDefault(p => p.Note == note);
            var w = Dsp.ReadWav(file);
            if (pipe == null) { File.Copy(file, Path.Combine(outStop, name), true); return; }
            double f0 = 440 * Math.Pow(2, (note - 69) / 12.0);   // the copy is made at equal temperament
            var x = w.Channels[0];
            int attack = CopyLayout.AttackFrames, loop = x.Length - attack;
            float[][] stereo;
            if (release) stereo = [Filter(x, w.Rate, f0, pipe, left: true), Filter(x, w.Rate, f0, pipe, left: false)];
            else
            {
                // attack + three loops: the filtered middle one is exactly periodic and becomes the new loop
                var ext = new float[attack + 3 * loop];
                Array.Copy(x, 0, ext, 0, x.Length);
                for (int r = 1; r < 3; r++) Array.Copy(x, attack, ext, attack + r * loop, loop);
                stereo = new float[2][];
                for (int c = 0; c < 2; c++)
                {
                    var y = Filter(ext, w.Rate, f0, pipe, left: c == 0);
                    var o = new float[x.Length];
                    Array.Copy(y, 0, o, 0, attack);
                    Array.Copy(y, attack + loop, o, attack, loop);
                    stereo[c] = o;
                }
            }
            Dsp.WriteWav24(Path.Combine(outStop, name), stereo, w.Rate, note, release ? null : (attack, x.Length - 1));
            if (!release)
            {
                // per-channel level of the copy against the mono one: a power-preserving split keeps them level
                double Rms(float[] a) { double e = 0; int n = Math.Min(a.Length, w.Rate * 2); for (int i = attack; i < attack + n && i < a.Length; i++) e += a[i] * (double)a[i]; return Math.Sqrt(e / n); }
                ratios.Add((Rms(stereo[0]) + Rms(stereo[1])) / 2 / (Rms(x) + 1e-12));
            }
        });
        Console.WriteLine($"Stereo fatto: {Directory.GetFiles(outStop, "*.wav").Length} file; livello del canale / mono: mediana {ratios.OrderBy(r => r).ElementAt(ratios.Count / 2):0.00}");
        return 0;
    }

    private static float[] Filter(float[] x, int rate, double f0, PipeMeasure pipe, bool left)
    {
        int n = Dsp.NextPow2(x.Length + rate);
        var re = new double[n]; var im = new double[n];
        for (int i = 0; i < x.Length; i++) re[i] = x[i];
        Dsp.Fft(re, im);
        double sign = left ? -0.5 : 0.5;
        for (int k = 1; k < n / 2; k++)
        {
            double f = k * rate / (double)n;
            int h = (int)Math.Round(f / f0) - 1;
            double gain = 1, phase = 0;
            if (h >= 0 && h < pipe.AmpL.Length && h < pipe.AmpR.Length)
            {
                double l = pipe.AmpL[h], r = pipe.AmpR[h], m = Math.Sqrt((l * l + r * r) / 2);
                if (m > 1e-9) gain = Math.Clamp((left ? l : r) / m, 0.35, 2.8);
                phase = sign * (h < pipe.PhaseLR.Length ? pipe.PhaseLR[h] : 0);
            }
            double c = Math.Cos(phase) * gain, s = Math.Sin(phase) * gain;
            double a = re[k], b = im[k];
            re[k] = a * c - b * s; im[k] = a * s + b * c;
            re[n - k] = re[k]; im[n - k] = -im[k];
        }
        Dsp.Fft(re, im, inverse: true);
        var y = new float[x.Length];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(re[i] / n);
        return y;
    }
}
