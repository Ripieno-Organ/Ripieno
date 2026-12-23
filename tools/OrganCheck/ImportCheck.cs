using System.Diagnostics;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.OrganCheck;

/// <summary>
/// RipienoCheck importa &lt;file…&gt; [--cache cartella] [--originale organo.organ]: «Importa organo» without the app (GrandOrgue
/// organs, zips, 7-Zip archives; Hauptwerk needs the app's conversion). With --originale every sample of the package is
/// compared with its WAV: they must be the same bit for bit.
/// </summary>
internal static class ImportCheck
{
    public static int Run(string[] args)
    {
        var files = new List<string>();
        string cache = Path.Combine(Path.GetTempPath(), "ripieno-importa-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        string? original = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--cache" && i + 1 < args.Length) cache = args[++i];
            else if (args[i] == "--originale" && i + 1 < args.Length) original = args[++i];
            else files.Add(args[i]);
        }
        if (files.Count == 0) { Console.Error.WriteLine("RipienoCheck importa <file dell'organo o archivi…> [--cache cartella] [--originale organo.organ]"); return 2; }

        var clock = Stopwatch.StartNew();
        string last = "";
        var progress = new Progress<ImportProgress>(p =>
        {
            string line = $"{p.Step} {p.Fraction:P0} {p.Detail}";
            if (line != last) { Console.WriteLine(line); last = line; }
        });
        var importer = new OrganImporter(cache, new HauptwerkForCheck()) { Choose = labels => { Console.WriteLine("Più organi, prendo il primo: " + string.Join(" | ", labels)); return 0; } };
        var result = importer.ImportAsync(files, null, progress, CancellationToken.None).GetAwaiter().GetResult();
        Console.WriteLine($"Esito: {result.Outcome} in {clock.Elapsed.TotalSeconds:0.0} s — {result.Message}");
        foreach (string m in result.Missing) Console.WriteLine("  manca: " + m);
        if (result.Outcome != ImportOutcome.Done) return 1;

        using var pack = WholeOrganPack.TryOpen(result.Package!)!;
        Console.WriteLine($"Pacchetto: {result.Package} — {new FileInfo(result.Package!).Length / 1048576.0:0} MB, {pack.Count} campioni, {pack.Attachments.Count} file d'organo");
        Console.WriteLine("Organo aperto dal pacchetto: " + WholeOrganPack.Unpack(result.Package!, cache));
        if (original == null) return 0;

        string folder = Path.GetDirectoryName(Path.GetFullPath(original))!;
        int same = 0, different = 0, absent = 0;
        foreach (string file in OrganLoader.AllSampleFiles(original))
        {
            string key = WholeOrganPack.KeyFor(folder, file);
            if (!File.Exists(file)) continue;
            var packed = pack.Read(key, fullResolution: true, mono: false);
            if (packed == null) { absent++; Console.WriteLine("  non nel pacchetto: " + key); continue; }
            var wav = WavLoader.Load(file, fullResolution: true, mono: false);
            bool ok = wav.Data.AsSpan().SequenceEqual(packed.Data) && (wav.Low == null) == (packed.Low == null)
                && (wav.Low == null || wav.Low.AsSpan().SequenceEqual(packed.Low!)) && wav.Loops.SequenceEqual(packed.Loops);
            if (ok) same++; else { different++; Console.WriteLine("  diverso: " + key); }
        }
        Console.WriteLine($"Confronto con i WAV: {same} uguali, {different} diversi, {absent} mancanti");
        return different + absent == 0 ? 0 : 1;
    }
}
