using System.Globalization;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.OrganCheck;

/// <summary>
/// A big organ made of nothing (13 Nov 2026, user: work on «Su richiesta» «anche senza il sample pesante»): what makes the
/// samples read on demand fail is how many pipes start together and how long their samples are, not what they sound like.
/// Pedal, a great with most of the stops and a swell; every pipe a looped attack and a release of its own file, stereo
/// 16 bit at 48 kHz: tones with a little noise, so the package compresses them about as a real set.
///   RipienoCheck sintetico --out cartella [--registri 34] [--attacco 4] [--rilascio 2.5] [--fondo-scala] [--due-microfoni]
/// Then: RipienoCheck perf cartella\Sintetico.organ --cache cartella\cache --bits 16   (once: writes the package)
///       RipienoCheck perf cartella\Sintetico.organ --cache cartella\cache --bits 16 --solo-inizio [--riserva GB]
/// </summary>
internal static class Synthetic
{
    private const int Rate = 48000;

    public static int Run(string[] args)
    {
        var inv = CultureInfo.InvariantCulture;
        string? folder = null;
        int stops = 34;
        double attack = 4, release = 2.5;
        // 24 bit normalised to positive full scale, as many Hauptwerk sets: the package keeps such samples in its plain layout
        bool fullScale = args.Contains("--fondo-scala");
        // Every stop recorded twice, "Front" and a softer "Rear" whose releases ring longer: only to try what compares microphones
        bool twoMics = args.Contains("--due-microfoni");
        for (int i = 1; i < args.Length - 1; i++)
            switch (args[i])
            {
                case "--out": folder = Path.GetFullPath(args[++i]); break;
                case "--registri": stops = Math.Max(3, int.Parse(args[++i], inv)); break;
                case "--attacco": attack = double.Parse(args[++i], inv); break;
                case "--rilascio": release = double.Parse(args[++i], inv); break;
            }
        if (folder == null) { Console.Error.WriteLine("sintetico: serve --out <cartella>."); return 2; }
        // Three microphones that are one dry sound in a known room each: the bench of the simulated microphones
        if (args.Contains("--sala")) return SyntheticRoom.Run(folder);
        Directory.CreateDirectory(folder);

        var organ = new GoOrgan { ChurchName = "Sintetico", HasPedals = true };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Somiere" });
        int pedalStops = Math.Max(1, stops / 9), swellStops = Math.Max(1, stops / 4), greatStops = Math.Max(1, stops - pedalStops - swellStops);
        var jobs = new List<(string Folder, int Note, int Seed, bool Far)>();
        void Division(string name, int keys, int count)
        {
            var manual = new GoManual { Name = name, NumberOfLogicalKeys = keys, NumberOfAccessibleKeys = keys };
            for (int s = 0; s < count; s++)
            {
                int number = organ.Ranks.Count + 1;
                string dir = "R" + number.ToString("00", inv);
                var stop = new GoStop { Name = $"{name} {s + 1}", NumberOfAccessiblePipes = keys };
                // One recording of the stop's pipes: the same notes, the far one in a folder of its own
                void Rank(string rankName, string rankDir, bool far)
                {
                    var rank = new GoRank { Name = rankName, NumberOfLogicalPipes = keys };
                    for (int k = 0; k < keys; k++)
                    {
                        string file = (36 + k).ToString("000", inv);
                        var pipe = new GoPipe { PipeNumber = k + 1, SamplePath = $"{rankDir}\\{file}.wav", LoadRelease = false };
                        pipe.Releases.Add(new GoPipeRelease { SamplePath = $"{rankDir}\\{file}-ril.wav" });
                        rank.Pipes.Add(pipe);
                        jobs.Add((rankDir, 36 + k, number * 1000 + k, far));
                    }
                    organ.Ranks.Add(rank);
                    stop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count });
                }
                Rank(twoMics ? stop.Name + " Front" : stop.Name, dir, false);
                if (twoMics) Rank(stop.Name + " Rear", dir + "r", true);
                manual.Stops.Add(stop);
            }
            organ.Manuals.Add(manual);
        }
        Division("Pedale", 32, pedalStops);
        Division("Grande", 61, greatStops);
        Division("Recitativo", 61, swellStops);
        foreach (string dir in jobs.Select(j => j.Folder).Distinct()) Directory.CreateDirectory(Path.Combine(folder, dir));

        Console.WriteLine($"Organo sintetico: {organ.Ranks.Count} registri, {jobs.Count} canne, attacco {attack:0.#} s + rilascio {release:0.#} s…");
        Parallel.ForEach(jobs, j =>
        {
            double hz = 440 * Math.Pow(2, (j.Note - 69) / 12.0);
            string name = Path.Combine(folder, j.Folder, j.Note.ToString("000", inv));
            // The loop holds whole periods, from the middle of the attack to near its end
            int period = (int)Math.Round(Rate / hz * 64);
            int loopStart = (int)(attack * 0.4 * Rate), loopEnd = loopStart + Math.Max(1, (int)((attack * 0.5 * Rate) / period)) * period - 1;
            WriteWav(name + ".wav", Tone(hz, (int)(attack * Rate), j.Seed, 0, j.Far ? 0.7 : 1), j.Note, (loopStart, loopEnd), fullScale);
            WriteWav(name + "-ril.wav", Tone(hz, (int)(release * Rate), j.Seed + 500000, release / (j.Far ? 3 : 5), j.Far ? 0.7 : 1), j.Note, null, fullScale);
        });
        string path = Path.Combine(folder, "Sintetico.organ");
        new OdfWriter().Write(organ, path);
        long bytes = new DirectoryInfo(folder).EnumerateFiles("*.wav", SearchOption.AllDirectories).Sum(f => f.Length);
        Console.WriteLine($"Scritto {path} ({bytes / 1048576:N0} MB di campioni).");
        return 0;
    }

    /// <summary>A tone of three partials and a little noise, the two sides a little apart; dying away when <paramref name="decay"/> (seconds) is given.</summary>
    private static short[] Tone(double hz, int frames, int seed, double decay, double gain = 1)
    {
        var data = new short[frames * 2];
        uint noise = (uint)seed * 2654435761u + 1;
        double w = 2 * Math.PI * hz / Rate, phase = seed % 7 * 0.3;
        for (int f = 0; f < frames; f++)
        {
            double level = gain * (decay > 0 ? Math.Exp(-f / (decay * Rate)) : 1);
            double a = Math.Sin(w * f + phase), b = Math.Sin(2 * w * f + phase * 2) * 0.4, c = Math.Sin(3 * w * f) * 0.2;
            noise = noise * 1664525u + 1013904223u;
            double n = ((int)(noise >> 16) - 32768) / 32768.0 * 0.006;
            data[2 * f] = (short)(level * 1600 * (a + b + c + n));
            noise = noise * 1664525u + 1013904223u;
            n = ((int)(noise >> 16) - 32768) / 32768.0 * 0.006;
            data[2 * f + 1] = (short)(level * 1600 * (a * 0.8 + b * 1.1 - c + n));
        }
        return data;
    }

    internal static void WriteWav(string path, short[] stereo, int unityNote, (int Start, int End)? loop, bool fullScale = false)
    {
        using var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16));
        int width = fullScale ? 3 : 2;
        int bytes = stereo.Length * width, smpl = 36 + (loop != null ? 24 : 0);
        w.Write("RIFF"u8); w.Write(4 + 24 + 8 + bytes + 8 + smpl); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 2 * width); w.Write((short)(2 * width)); w.Write((short)(8 * width));
        w.Write("data"u8); w.Write(bytes);
        if (fullScale)
        {
            // The loudest sample lands exactly on the highest 24-bit value
            int peak = 1;
            foreach (short s in stereo) peak = Math.Max(peak, s);
            var data = new byte[bytes];
            for (int i = 0; i < stereo.Length; i++)
            {
                int v = (int)Math.Clamp(Math.Round(stereo[i] * 8388607.0 / peak), -8388608, 8388607);
                data[3 * i] = (byte)v; data[3 * i + 1] = (byte)(v >> 8); data[3 * i + 2] = (byte)(v >> 16);
            }
            w.Write(data);
        }
        else w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(stereo.AsSpan()));
        w.Write("smpl"u8); w.Write(smpl);
        w.Write(0); w.Write(0); w.Write(1000000000 / Rate); w.Write(unityNote); w.Write(0); w.Write(0); w.Write(0);
        w.Write(loop != null ? 1 : 0); w.Write(0);
        if (loop is { } l) { w.Write(0); w.Write(0); w.Write(l.Start); w.Write(l.End); w.Write(0); w.Write(0); }
    }
}
