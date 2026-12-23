using System.Text;

namespace Ripieno.OrganCheck;

/// <summary>
/// Compares renderings of the same piece: the reference (real microphones), the simulation and, as a baseline, the
/// source microphone alone. Sample by sample means nothing (a simulated room is other noise), so the measures are
/// spectra over half-second stretches, the level aligned first. The simulation is worth having if it lands closer to
/// the reference than the baseline does.
/// </summary>
internal static class PieceCompare
{
    private const int Size = 8192, FramesPerStretch = 5;
    private static readonly double[] Octaves = [125, 250, 500, 1000, 2000, 4000, 8000];

    public static int Run(IReadOnlyList<string> wavs)
    {
        if (wavs.Count < 2) throw new ArgumentException("confronta: servono il WAV di riferimento e almeno un altro.");
        var referenceWav = ReadWav(wavs[0]);
        var reference = Spectra(referenceWav);
        var referenceFine = Spectra(referenceWav, 1).Stretches;
        var text = new StringBuilder();
        text.AppendLine($"Riferimento: {wavs[0]}");
        text.AppendLine($"Correlazione L/R riferimento {reference.Correlation:0.00}");
        var distances = new List<double>();
        foreach (string wav in wavs.Skip(1))
        {
            var otherWav = ReadWav(wav);
            var other = Spectra(otherWav);
            int stretches = Math.Min(reference.Stretches.Count, other.Stretches.Count);
            double offset = Db(reference.Stretches.Take(stretches).Sum(Total) / other.Stretches.Take(stretches).Sum(Total));
            double top = reference.Stretches.Max(Total);
            var meanDiff = new double[Octaves.Length];
            var absDiff = new double[Octaves.Length];
            var tailDiff = new double[Octaves.Length];
            int tail = Math.Max(1, stretches - 6);   // the rendering ends 4 s after the last note: the room alone, more or less
            for (int o = 0; o < Octaves.Length; o++)
            {
                double r = 0, x = 0, rTail = 0, xTail = 0;
                int count = 0;
                for (int s = 0; s < stretches; s++)
                {
                    double a = reference.Stretches[s][o], b = other.Stretches[s][o];
                    r += a;
                    x += b;
                    if (s >= tail) { rTail += a; xTail += b; }
                    if (Total(reference.Stretches[s]) < top * 1e-5 || a <= 0 || b <= 0) continue;
                    absDiff[o] += Math.Abs(Db(b / a) + offset);
                    count++;
                }
                meanDiff[o] = Db(x / r) + offset;
                tailDiff[o] = rTail > 0 && xTail > 0 ? Db(xTail / rTail) + offset : double.NaN;
                absDiff[o] /= Math.Max(1, count);
            }
            double distance = absDiff.Average();
            distances.Add(distance);
            text.AppendLine();
            text.AppendLine(wav);
            text.AppendLine($"  livello riallineato di {offset:+0.0;-0.0} dB, correlazione L/R {other.Correlation:0.00}, distanza media {distance:0.00} dB");
            text.AppendLine("  ottave:   " + string.Join(" ", Octaves.Select(h => h.ToString("0").PadLeft(6))));
            text.AppendLine("  media:    " + Row(meanDiff));
            text.AppendLine("  distanza: " + Row(absDiff));
            text.AppendLine("  coda:     " + Row(tailDiff));
            Breakdown(text, referenceFine, Spectra(otherWav, 1).Stretches, offset, referenceWav.Rate);
        }
        if (distances.Count >= 2)
            text.AppendLine().AppendLine($"Primo confrontato {(distances[0] < distances[1] ? "piu' vicino" : "NON piu' vicino")} al riferimento: {distances[0]:0.00} contro {distances[1]:0.00} dB.");
        Console.WriteLine(text);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(wavs[0]))!, "confronto.txt"), text.ToString());
        return 0;
    }

    /// <summary>
    /// 19 Nov 2026: where in the piece the difference sits. Every 85 ms window of the reference is an attack (level up by
    /// more than 1.5 dB on the window before), a release (down by more), held sound, or the room after the last note; per
    /// kind the mean per octave and the distance, then the distance every few seconds to find the passage it comes from.
    /// </summary>
    private static void Breakdown(StringBuilder text, List<double[]> reference, List<double[]> other, double offset, int rate)
    {
        int n = Math.Min(reference.Count, other.Count);
        double hop = Size / 2.0 / rate, top = reference.Take(n).Max(Total);
        int tailStart = n - (int)(4 / hop);
        string[] kinds = ["attacchi", "tenuto", "rilasci", "coda finale"];
        var kindOf = new int[n];
        for (int s = 0; s < n; s++)
        {
            if (Total(reference[s]) < top * 1e-5) { kindOf[s] = -1; continue; }
            double step = s > 0 ? Db(Total(reference[s]) / Math.Max(Total(reference[s - 1]), 1e-30)) : 0;
            kindOf[s] = s >= tailStart ? 3 : step > 1.5 ? 0 : step < -1.5 ? 2 : 1;
        }
        text.AppendLine("  parti del brano (finestre di 85 ms):");
        for (int k = 0; k < kinds.Length; k++)
        {
            var (mean, distance, count) = Compare(reference, other, offset, Enumerable.Range(0, n).Where(s => kindOf[s] == k));
            if (count == 0) continue;
            text.AppendLine($"    {kinds[k],-12} {count,4}  media: {Row(mean)}   distanza: {Row(distance)}  ({distance.Average():0.00})");
        }
        int block = (int)Math.Round(3 / hop);
        text.AppendLine("  ogni 3 s:  secondo  distanza  livello  125 Hz  2 kHz  livello rif.");
        for (int from = 0; from < n; from += block)
        {
            var (mean, distance, count) = Compare(reference, other, offset, Enumerable.Range(from, Math.Min(block, n - from)).Where(s => kindOf[s] >= 0));
            if (count == 0) continue;
            var span = Enumerable.Range(from, Math.Min(block, n - from)).ToList();
            double level = Db(span.Average(s => Total(reference[s])) / top);
            double gap = Db(span.Sum(s => Total(other[s])) / span.Sum(s => Total(reference[s]))) + offset;
            text.AppendLine($"    {from * hop,8:0} {distance.Average(),9:0.00} {gap,8:+0.0;-0.0} {mean[0],7:+0.0;-0.0} {mean[4],6:+0.0;-0.0} {level,9:0} dB");
        }
    }

    private static (double[] Mean, double[] Distance, int Count) Compare(List<double[]> reference, List<double[]> other, double offset, IEnumerable<int> stretches)
    {
        var r = new double[Octaves.Length];
        var x = new double[Octaves.Length];
        var distance = new double[Octaves.Length];
        var counted = new int[Octaves.Length];
        int count = 0;
        foreach (int s in stretches)
        {
            count++;
            for (int o = 0; o < Octaves.Length; o++)
            {
                double a = reference[s][o], b = other[s][o];
                r[o] += a;
                x[o] += b;
                if (a <= 0 || b <= 0) continue;
                distance[o] += Math.Abs(Db(b / a) + offset);
                counted[o]++;
            }
        }
        var mean = new double[Octaves.Length];
        for (int o = 0; o < Octaves.Length; o++)
        {
            mean[o] = r[o] > 0 && x[o] > 0 ? Db(x[o] / r[o]) + offset : double.NaN;
            distance[o] /= Math.Max(1, counted[o]);
        }
        return (mean, distance, count);
    }

    private static string Row(double[] values) => string.Join(" ", values.Select(v => (double.IsNaN(v) ? "-" : v.ToString("+0.0;-0.0")).PadLeft(6)));
    private static double Total(double[] octaves) => octaves.Sum();
    private static double Db(double ratio) => 10 * Math.Log10(Math.Max(ratio, 1e-12));

    private static (float[] Stereo, int Rate) ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // As AudioMeasures.WriteWav writes it: 44 bytes of header, 32-bit float stereo
        var stereo = new float[(bytes.Length - 44) / 4];
        Buffer.BlockCopy(bytes, 44, stereo, 0, stereo.Length * 4);
        return (stereo, BitConverter.ToInt32(bytes, 24));
    }

    private static (List<double[]> Stretches, double Correlation) Spectra((float[] Stereo, int Rate) wav, int framesPerStretch = FramesPerStretch)
    {
        var (stereo, rate) = wav;
        int frames = stereo.Length / 2;
        var stretches = new List<double[]>();
        var re = new double[Size];
        var im = new double[Size];
        var sum = new double[Octaves.Length];
        int count = 0;
        for (int at = 0; at + Size <= frames; at += Size / 2)
        {
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < Size; i++)
                {
                    re[i] = stereo[2 * (at + i) + c] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size));
                    im[i] = 0;
                }
                Transform(re, im);
                for (int o = 0; o < Octaves.Length; o++)
                {
                    int from = (int)(Octaves[o] / Math.Sqrt(2) * Size / rate), to = (int)(Octaves[o] * Math.Sqrt(2) * Size / rate);
                    for (int k = Math.Max(1, from); k < to && k < Size / 2; k++) sum[o] += re[k] * re[k] + im[k] * im[k];
                }
            }
            if (++count == framesPerStretch)
            {
                stretches.Add(sum);
                sum = new double[Octaves.Length];
                count = 0;
            }
        }
        double ll = 0, rr = 0, lr = 0;
        for (int f = 0; f < frames; f++)
        {
            ll += stereo[2 * f] * (double)stereo[2 * f];
            rr += stereo[2 * f + 1] * (double)stereo[2 * f + 1];
            lr += stereo[2 * f] * (double)stereo[2 * f + 1];
        }
        return (stretches, ll > 0 && rr > 0 ? lr / Math.Sqrt(ll * rr) : 0);
    }

    internal static void Transform(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int length = 2; length <= n; length <<= 1)
        {
            double angle = -2 * Math.PI / length;
            for (int i = 0; i < n; i += length)
                for (int k = 0; k < length / 2; k++)
                {
                    double wr = Math.Cos(angle * k), wi = Math.Sin(angle * k);
                    int a = i + k, b = a + length / 2;
                    double xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                }
        }
    }
}
