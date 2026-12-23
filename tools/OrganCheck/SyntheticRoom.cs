using System.Globalization;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.OrganCheck;

/// <summary>
/// An organ whose far microphones are KNOWN (20 Nov 2026: the simulated microphones read +2 dB at 2 kHz and short of
/// bass on a piece on three real sets, and the sets are not on every PC): every pipe is one dry sound, rich in
/// harmonics, heard by three microphones, each one a direct part (level, delay, timbre) plus a room of decaying noise
/// with its own decay per octave - the close one little room dying soon, the far ones more room dying later, most of
/// all in the bass (the numbers are Noordbroek's). The far ones also hear the upper harmonics of a pipe less than the
/// close one, which stands in front of its mouth (<see cref="Microphone.HarmonicDb"/>): at one frequency a treble pipe's
/// fundamental and the eighth harmonic of a middle one do not reach them alike, so no single equaliser turns the close
/// microphone into a far one. Attack and release are cut from the same take, as a real recording.
///   RipienoCheck sintetico --sala --out cartella
/// Then `microfoni`, `play --mics all|first|solo` and `confronta` as on a real set: what the simulation gets wrong here
/// is wrong in the method, not in a set.
/// </summary>
internal static class SyntheticRoom
{
    private const int Rate = 48000, Size = 1 << 19;
    private const double AttackSeconds = 3, ReleaseSeconds = 4, RoomSeconds = 4.5;
    private static readonly double[] Octaves = [125, 250, 500, 1000, 2000, 4000, 8000];

    /// <param name="HarmonicDb">What the microphone loses of a harmonic for every doubling of its number, dB (0 = hears the pipe as the close one).</param>
    private sealed record Microphone(string Name, double DirectDb, double DelayMs, double RoomRatio, double[] Decays, Func<double, double> TimbreDb, double HarmonicDb = 0);

    private static readonly Microphone[] Microphones =
    [
        new("Direct", 0, 0, 0.07, [1.7, 2.4, 3.1, 3.4, 3.0, 2.3, 1.2], _ => 0),
        new("Diffuse", -5.5, 3, 0.32, [2.6, 3.5, 3.6, 3.9, 3.3, 2.4, 1.4], hz => hz > 2000 ? -2 * Math.Log2(hz / 2000) : 0, 1.0),
        new("Distant", -3.3, 7, 0.33, [3.1, 4.1, 4.0, 4.2, 3.5, 2.5, 1.6],
            hz => hz > 2000 ? -3 * Math.Log2(hz / 2000) : hz < 250 ? Math.Min(4, 2 * Math.Log2(250 / Math.Max(hz, 1))) : 0, 1.5),
    ];

    /// <summary>How fast the harmonics fall (amplitude 1 / n^slope) and the level of each stop, in turn: principals, a bright one, a flute...</summary>
    private static readonly (double Slope, double Db)[] Voices = [(1.3, 0), (0.8, -3), (2.0, -6), (1.0, 2), (1.6, -4)];

    public static int Run(string folder)
    {
        var inv = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(folder);
        var organ = new GoOrgan { ChurchName = "Sintetico con sala", HasPedals = true };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Somiere" });
        var jobs = new List<(string Folder, int Note, int Seed, int Voice)>();
        void Division(string name, int keys, int count)
        {
            var manual = new GoManual { Name = name, NumberOfLogicalKeys = keys, NumberOfAccessibleKeys = keys };
            for (int s = 0; s < count; s++)
            {
                int number = jobs.Select(j => j.Folder).Distinct().Count() + 1;
                string dir = "R" + number.ToString("00", inv);
                var stop = new GoStop { Name = $"{name} {s + 1}", NumberOfAccessiblePipes = keys };
                foreach (var mic in Microphones)
                {
                    var rank = new GoRank { Name = $"{stop.Name} {mic.Name}", NumberOfLogicalPipes = keys };
                    for (int k = 0; k < keys; k++)
                    {
                        string file = (36 + k).ToString("000", inv);
                        var pipe = new GoPipe { PipeNumber = k + 1, SamplePath = $"{dir}{mic.Name}\\{file}.wav", LoadRelease = false };
                        pipe.Releases.Add(new GoPipeRelease { SamplePath = $"{dir}{mic.Name}\\{file}-ril.wav" });
                        rank.Pipes.Add(pipe);
                    }
                    organ.Ranks.Add(rank);
                    stop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count });
                    Directory.CreateDirectory(Path.Combine(folder, dir + mic.Name));
                }
                for (int k = 0; k < keys; k++) jobs.Add((dir, 36 + k, number * 1000 + k, number - 1));
                manual.Stops.Add(stop);
            }
            organ.Manuals.Add(manual);
        }
        Division("Pedale", 32, 2);
        Division("Grande", 61, 5);
        Division("Recitativo", 61, 3);

        Console.WriteLine($"Organo sintetico con sala: {organ.Ranks.Count} ranghi, {jobs.Count} canne per {Microphones.Length} microfoni…");
        var fft = new Fourier(Size);
        // What each microphone does to the dry sound, per channel: the same for every pipe, as a place in a church
        var heard = new (double[] Re, double[] Im)[Microphones.Length, 2];
        for (int m = 0; m < Microphones.Length; m++)
            for (int c = 0; c < 2; c++)
                heard[m, c] = Response(fft, Microphones[m], 100 + m * 10 + c);

        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, j =>
        {
            double hz = 440 * Math.Pow(2, (j.Note - 69) / 12.0);
            var (slope, db) = Voices[j.Voice % Voices.Length];
            int period = (int)Math.Round(Rate / hz * 64);
            int loopStart = (int)(1.6 * Rate), loopEnd = loopStart + Math.Max(1, (int)(1.3 * Rate / period)) * period - 1;
            int attack = (int)(AttackSeconds * Rate), release = (int)(ReleaseSeconds * Rate);
            var spectra = new (double[] Re, double[] Im)[2];
            var re = new double[Size];
            var im = new double[Size];
            var takes = new double[2][];
            for (int m = 0; m < Microphones.Length; m++)
            {
                // The same pipe (same seed: same phases, same noise), its harmonics as this microphone gets them
                var dry = Dry(hz, slope, Math.Pow(10, db / 20), j.Seed, Microphones[m].HarmonicDb);
                for (int c = 0; c < 2; c++)
                {
                    spectra[c] = (dry[c], new double[Size]);
                    fft.Forward(spectra[c].Re, spectra[c].Im);
                }
                for (int c = 0; c < 2; c++)
                {
                    var (hr, hi) = heard[m, c];
                    var (dr, di) = spectra[c];
                    for (int k = 0; k < Size; k++)
                    {
                        re[k] = dr[k] * hr[k] - di[k] * hi[k];
                        im[k] = dr[k] * hi[k] + di[k] * hr[k];
                    }
                    fft.Inverse(re, im);
                    takes[c] = (double[])re.Clone();
                }
                string name = Path.Combine(folder, j.Folder + Microphones[m].Name, j.Note.ToString("000", inv));
                Synthetic.WriteWav(name + ".wav", Cut(takes, 0, attack, 0), j.Note, (loopStart, loopEnd));
                Synthetic.WriteWav(name + "-ril.wav", Cut(takes, attack, release, Rate / 20), j.Note, null);
            }
        });
        string path = Path.Combine(folder, "Sintetico con sala.organ");
        new OdfWriter().Write(organ, path);
        long bytes = new DirectoryInfo(folder).EnumerateFiles("*.wav", SearchOption.AllDirectories).Sum(f => f.Length);
        Console.WriteLine($"Scritto {path} ({bytes / 1048576:N0} MB di campioni).");
        return 0;
    }

    /// <summary>The pipe with no room: harmonics up to 14 kHz, the two sides a little apart, sounding for <see cref="AttackSeconds"/> and stopped in 30 ms.</summary>
    private static double[][] Dry(double hz, double slope, double gain, int seed, double harmonicDb)
    {
        var random = new Random(seed);
        var dry = new[] { new double[Size], new double[Size] };
        int frames = (int)((AttackSeconds + 0.03) * Rate);
        for (int h = 1; h * hz < 14000; h++)
        {
            double amplitude = Math.Pow(h, -slope) * (0.85 + 0.3 * random.NextDouble()) * Math.Pow(10, -harmonicDb * Math.Log2(h) / 20), phase = random.NextDouble() * 2 * Math.PI;
            double side = Math.Pow(10, (random.NextDouble() * 2 - 1) / 20), turn = (random.NextDouble() * 2 - 1) * 0.6;
            double w = 2 * Math.PI * h * hz / Rate;
            for (int f = 0; f < frames; f++)
            {
                dry[0][f] += amplitude * Math.Sin(w * f + phase);
                dry[1][f] += amplitude * side * Math.Sin(w * f + phase + turn);
            }
        }
        // The level is the one of the pipe heard from its mouth, whatever this microphone loses of its harmonics
        double energy = 0;
        for (int h = 1; h * hz < 14000; h++) energy += Math.Pow(h, -2 * slope) / 2;
        double scale = gain * 0.035 / Math.Sqrt(energy);
        int fadeIn = Rate / 50, fadeOut = Rate * 3 / 100;
        for (int c = 0; c < 2; c++)
            for (int f = 0; f < frames; f++)
            {
                double envelope = f < fadeIn ? (double)f / fadeIn : f >= frames - fadeOut ? (double)(frames - f) / fadeOut : 1;
                dry[c][f] = (dry[c][f] * scale + (random.NextDouble() * 2 - 1) * 0.0002) * envelope;
            }
        return dry;
    }

    /// <summary>The spectrum of what a microphone hears of a click: the direct part and its room.</summary>
    private static (double[] Re, double[] Im) Response(Fourier fft, Microphone mic, int seed)
    {
        double direct = Math.Pow(10, mic.DirectDb / 20), delay = mic.DelayMs * Rate / 1000;
        var random = new Random(seed);
        int frames = (int)(RoomSeconds * Rate), start = (int)delay + Rate / 100;
        var room = new double[Size];
        var re = new double[Size];
        var im = new double[Size];
        for (int o = 0; o < Octaves.Length; o++)
        {
            double from = o == 0 ? 20 : Octaves[o] / Math.Sqrt(2), to = o == Octaves.Length - 1 ? 16000 : Octaves[o] * Math.Sqrt(2);
            Array.Clear(im);
            for (int i = 0; i < Size; i++) re[i] = random.NextDouble() * 2 - 1;
            fft.Forward(re, im);
            for (int k = 0; k <= Size / 2; k++)
            {
                double hz = k * (double)Rate / Size;
                if (hz >= from && hz < to) continue;
                re[k] = im[k] = 0;
                if (k > 0) re[Size - k] = im[Size - k] = 0;
            }
            fft.Inverse(re, im);
            double tau = mic.Decays[o] / 6.9078 * Rate;
            for (int i = 0; i < frames; i++) room[start + i] += re[i] * Math.Exp(-i / tau);
        }
        int fadeIn = Rate / 50, fadeOut = Rate / 10;
        double energy = 0;
        for (int i = 0; i < frames; i++)
        {
            room[start + i] *= i < fadeIn ? (double)i / fadeIn : i >= frames - fadeOut ? (double)(frames - i) / fadeOut : 1;
            energy += room[start + i] * room[start + i];
        }
        // The room's power over the direct part's, inside the band the noise fills (20 Hz - 16 kHz of the 24 kHz there are)
        double scale = Math.Sqrt(mic.RoomRatio * direct * direct * (15980.0 / 24000) / energy);
        for (int i = 0; i < frames; i++) room[start + i] *= scale;
        Array.Clear(im);
        fft.Forward(room, im);
        for (int k = 0; k <= Size / 2; k++)
        {
            double gain = direct * Math.Pow(10, mic.TimbreDb(k * (double)Rate / Size) / 20), angle = -2 * Math.PI * k * delay / Size;
            double r = gain * Math.Cos(angle), i = gain * Math.Sin(angle);
            room[k] += r; im[k] += i;
            if (k > 0 && k < Size / 2) { room[Size - k] += r; im[Size - k] -= i; }
        }
        return (room, im);
    }

    private static short[] Cut(double[][] takes, int from, int frames, int fadeOut)
    {
        var data = new short[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            double fade = f >= frames - fadeOut ? (double)(frames - f) / fadeOut : 1;
            for (int c = 0; c < 2; c++) data[2 * f + c] = (short)Math.Clamp(Math.Round(takes[c][from + f] * fade * 32767), -32768, 32767);
        }
        return data;
    }

    /// <summary>Radix-2 transform with its table of turns made once (half a million points, thousands of times).</summary>
    private sealed class Fourier
    {
        private readonly int _n;
        private readonly double[] _cos, _sin;

        public Fourier(int n)
        {
            _n = n;
            _cos = new double[n / 2];
            _sin = new double[n / 2];
            for (int k = 0; k < n / 2; k++) { _cos[k] = Math.Cos(-2 * Math.PI * k / n); _sin[k] = Math.Sin(-2 * Math.PI * k / n); }
        }

        public void Forward(double[] re, double[] im)
        {
            int n = _n;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int length = 2; length <= n; length <<= 1)
            {
                int step = n / length, half = length / 2;
                for (int i = 0; i < n; i += length)
                    for (int k = 0; k < half; k++)
                    {
                        double wr = _cos[k * step], wi = _sin[k * step];
                        int a = i + k, b = a + half;
                        double xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi;
                        re[a] += xr; im[a] += xi;
                    }
            }
        }

        public void Inverse(double[] re, double[] im)
        {
            Forward(im, re);
            for (int i = 0; i < _n; i++) { re[i] /= _n; im[i] /= _n; }
        }
    }
}
