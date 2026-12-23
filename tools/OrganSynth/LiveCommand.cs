using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// RipienoSintesi vivo "cartella di una copia (copia.json.gz)" --out cartella [--nome Principale] [--solo 48,60]
/// What the live generator of the native engine is checked against (native/ripieno-audio/src/synth.rs): for every
/// pipe the table the generator reads (NNN.tavola) and the same pipe made by <see cref="CopySynth"/> without the
/// breath, as raw floats (NNN.f32, NNN-rilascio.f32: interleaved, not scaled). Then, from native\ripieno-audio:
///   $env:RIPIENO_SYNTH_CHECK = "cartella"; cargo test --release synth -- --nocapture
/// </summary>
internal static class LiveCommand
{
    /// <summary>--leggero [dB]: the light endless movements for playing, only for the harmonics within so many dB of the strongest.</summary>
    public static double? FloorDb;
    /// <summary>--confronta: after the cargo test has played the light tables (NNN.vivo.f32), how alive and how wide they are against the WAV.</summary>
    public static bool Compare;

    public static int Run(string folder, string output, string name, string? only)
    {
        string file = Path.Combine(folder, "copia.json.gz");
        if (!File.Exists(file)) { Console.Error.WriteLine("Manca copia.json.gz in " + folder + ": prima «RipienoSintesi copia»"); return 1; }
        RankCopy rank;
        using (var gz = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
            rank = JsonSerializer.Deserialize<RankCopy>(gz)!;
        var wanted = only?.Split(',').Select(int.Parse).ToHashSet();
        Directory.CreateDirectory(output);
        foreach (var copy in rank.Pipes.Where(p => wanted == null || wanted.Contains(p.Note)))
        {
            int seed = SynthesizedSamples.Seed(name, copy.Note) + CopyCommand.SeedShift;
            if (Compare) { Against(output, copy, rank.Rate); continue; }
            byte[] table = LiveTable.Make(copy, copy.Note, rank.Rate, seed, floorDb: FloorDb);
            var voice = CopySynth.Make(copy, copy.Note, rank.Rate, seed, breath: false);
            File.WriteAllBytes(Path.Combine(output, $"{copy.Note:000}.tavola"), table);
            // Up to the first return to the loop start: after it the WAV repeats, the live sound does not
            int frames = Math.Min(voice.Sustain[0].Length, voice.LoopEnd + 1 - voice.LoopStart);
            Raw(Path.Combine(output, $"{copy.Note:000}.f32"), voice.Sustain, frames);
            if (voice.Release.Length > 0) Raw(Path.Combine(output, $"{copy.Note:000}-rilascio.f32"), voice.Release, voice.Release[0].Length);
            Console.WriteLine($"  {copy.Note}: {copy.Channels.Count} canal{(copy.Channels.Count > 1 ? "i" : "e")}, tabella {table.Length / 1024} KB, {frames / (double)rank.Rate:0.0} s + rilascio {(voice.Release.Length > 0 ? voice.Release[0].Length : 0) / (double)rank.Rate:0.0} s");
        }
        Console.WriteLine("Scritto in " + output);
        return 0;
    }

    /// <summary>
    /// The light movements cannot be compared sample by sample (they are other sines by design): what must match is how
    /// much the level of a harmonic moves from one half second to the next and how alike the two sides are.
    /// </summary>
    private static void Against(string output, PipeCopy copy, int rate)
    {
        string wav = Path.Combine(output, $"{copy.Note:000}.f32"), live = Path.Combine(output, $"{copy.Note:000}.vivo.f32");
        if (!File.Exists(wav) || !File.Exists(live)) { Console.WriteLine($"  {copy.Note}: manca {(File.Exists(wav) ? live : wav)}"); return; }
        int sides = copy.Channels.Count;
        float[][] Read(string path)
        {
            var all = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(path)).ToArray();
            return Enumerable.Range(0, sides).Select(s => Enumerable.Range(0, all.Length / sides).Select(i => all[i * sides + s]).ToArray()).ToArray();
        }
        float[][] a = Read(wav), b = Read(live);
        int from = CopyLayout.AttackFrames, to = Math.Min(a[0].Length, b[0].Length);
        double f = 440 * Math.Pow(2, (copy.Note - 69) / 12.0);
        string life = string.Join(" · ", new[] { 1, 2, 4, 8 }.Where(k => k * f < 0.45 * rate && k <= copy.Channels[0].Amp.Length).Select(k =>
            $"{k}ª {CopyCommand.Life(a[0], from, to, k * f, rate):0.00}/{CopyCommand.Life(b[0], from, to, k * f, rate):0.00}"));
        string image = sides < 2 ? "mono" : $"somiglianza {StereoSim.Alike(a[0], a[1], from, to):+0.00;-0.00}/{StereoSim.Alike(b[0], b[1], from, to):+0.00;-0.00}, " +
                                             $"equilibrio che si muove di {StereoSim.Moving(a[0], a[1], from, to, rate):0.00}/{StereoSim.Moving(b[0], b[1], from, to, rate):0.00} dB";
        Console.WriteLine($"  {copy.Note}: vita (dB, WAV/vivo) {life} | lati: {image}");
    }

    private static void Raw(string path, float[][] sides, int frames)
    {
        var all = new float[frames * sides.Length];
        for (int s = 0; s < sides.Length; s++)
            for (int i = 0; i < frames; i++) all[i * sides.Length + s] = sides[s][i];
        File.WriteAllBytes(path, MemoryMarshal.AsBytes(all.AsSpan()).ToArray());
    }
}
