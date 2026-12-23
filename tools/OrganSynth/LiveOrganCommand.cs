using System.IO.Compression;
using System.Text.Json;
using Ripieno.Core.Building;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// RipienoSintesi ab-vivo "cartella di una copia (copia.json.gz + cartella del registro)" --out cartella [--seme N] [--da 36] [--tasti 50]
/// An organ to listen to the live generator against the WAVs (22 Nov 2026): one keyboard, two stops of the same pipes,
/// «… copia (WAV)» = the copy's WAVs as «copia» wrote them, «… dal vivo» = the same pipes played live by the native
/// engine from copia.json.gz, harmonics only (Ripieno's LiveStops: the pipes named «NNN.vivo»). The live stop gets the
/// level of the WAVs (the one scale «copia» gave the whole rank, measured back here). Listening only.
/// </summary>
internal static class LiveOrganCommand
{
    public static int Run(string copyFolder, string output, int seedShift, int firstKey, int keys)
    {
        string copyFile = Path.Combine(copyFolder, "copia.json.gz");
        if (!File.Exists(copyFile)) { Console.Error.WriteLine("Manca copia.json.gz in " + copyFolder + ": prima «RipienoSintesi copia»"); return 1; }
        string? stopFolder = Directory.GetDirectories(copyFolder).FirstOrDefault(d => Directory.GetFiles(d, "*.wav").Length > 0);
        if (stopFolder == null) { Console.Error.WriteLine("Nessuna cartella con i WAV della copia in " + copyFolder); return 1; }
        RankCopy rank;
        using (var gz = new GZipStream(File.OpenRead(copyFile), CompressionMode.Decompress))
            rank = JsonSerializer.Deserialize<RankCopy>(gz)!;

        // The copy's folder as it is: the WAVs in the stop's folder, the numbers beside it
        string stopName = Path.GetFileName(stopFolder);
        string seedName = SeedName(stopName);
        string targetStop = Path.Combine(output, stopName);
        Directory.CreateDirectory(targetStop);
        foreach (string f in Directory.GetFiles(stopFolder, "*.wav")) File.Copy(f, Path.Combine(targetStop, Path.GetFileName(f)), true);
        File.Copy(copyFile, Path.Combine(output, "copia.json.gz"), true);

        var notes = rank.Pipes.Select(p => p.Note).Where(n => File.Exists(Path.Combine(targetStop, $"{n:000}.wav"))).Order().ToList();
        if (notes.Count == 0) { Console.Error.WriteLine("Nessuna canna della copia ha il suo WAV in " + stopFolder); return 1; }
        double gainDb = LevelOfWavs(rank, stopFolder, seedName, seedShift, notes);

        var spec = new SampleOrganSpec { RootFolder = output, OrganName = $"Confronto {stopName} copia - dal vivo", CorrectDetectedPitch = false, BorrowNearestSample = true, MaxBorrowSemitones = 6 };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = firstKey, KeyCount = keys });
        foreach (bool live in new[] { false, true })
        {
            double? feet = double.TryParse(stopName[seedName.Length..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double f) ? f : null;
            var scanned = new ScannedRank { Name = seedName + (live ? " dal vivo" : " copia"), FootageText = "", Footage = feet, FolderPath = targetStop };
            foreach (int n in notes)
            {
                var note = new ScannedNote { MidiNote = n, AttackPath = Path.Combine(targetStop, $"{n:000}.wav"), Source = SampleNoteSource.FileName, CentsOffset = 0 };
                string release = Path.Combine(targetStop, $"{n:000}{SynthesizedSamples.ReleaseSuffix}.wav");
                if (!live && File.Exists(release)) note.ReleasePaths.Add(release);
                scanned.Notes[n] = note;
            }
            spec.Stops.Add(new SampleOrganStopSpec { Rank = scanned, ManualIndex = 0, Name = $"{stopName}' {(live ? "dal vivo" : "copia (WAV)")}" });
        }
        var built = SampleFolderOrganBuilder.Build(spec);
        // The second rank plays live: its pipes name «NNN.vivo» (no file), no release file, the level of the WAVs
        var liveRank = built.Organ.Ranks[1];
        liveRank.Gain = (float)Math.Round(gainDb, 2);
        foreach (var pipe in liveRank.Pipes.Where(p => !p.IsDummy))
        {
            pipe.SamplePath = Path.ChangeExtension(pipe.SamplePath, ".vivo");
            pipe.Releases.Clear();
            pipe.LoadRelease = false;
        }
        built.Organ.OrganComments = "Solo per ascolto: prova del registro dal vivo, non distribuire.";
        string organ = SampleFolderOrganBuilder.Save(built.Organ, output, spec.OrganName);
        foreach (string w in built.Warnings) Console.WriteLine("  " + w);
        Console.WriteLine($"  canne: {string.Join(", ", notes)}; livello del registro dal vivo {gainDb:+0.00;-0.00;0.00} dB (quello dei WAV)");
        Console.WriteLine("Scritto " + organ);
        return 0;
    }

    /// <summary>«Principale 8» = «Principale», as «copia» names the stop's folder ($"{nome} {piedi}").</summary>
    private static string SeedName(string stopName)
    {
        int space = stopName.LastIndexOf(' ');
        return space > 0 && double.TryParse(stopName[(space + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)
            ? stopName[..space] : stopName;
    }

    /// <summary>
    /// The one scale «copia» gave the whole rank (so its loudest pipe peaks at -1 dB), found again: a pipe's WAV against
    /// the same pipe made now from the numbers with the same seed (the WAV is that, times the scale).
    /// </summary>
    private static double LevelOfWavs(RankCopy rank, string stopFolder, string seedName, int seedShift, List<int> notes)
    {
        int note = notes[notes.Count / 2];
        var copy = rank.Pipes.First(p => p.Note == note);
        var made = CopySynth.Make(copy, note, rank.Rate, SynthesizedSamples.Seed(seedName, note) + seedShift).Sustain[0];
        var wav = Dsp.ReadWav(Path.Combine(stopFolder, $"{note:000}.wav")).Channels[0];
        double both = 0, own = 0, theirs = 0;
        for (int i = 0; i < Math.Min(made.Length, wav.Length); i++)
        {
            both += made[i] * (double)wav[i];
            own += made[i] * (double)made[i];
            theirs += wav[i] * (double)wav[i];
        }
        double scale = both / Math.Max(own, 1e-30);
        double residual = theirs - scale * both;
        Console.WriteLine($"  livello dei WAV misurato sulla canna {note}: scala {scale:0.0000}, resto {10 * Math.Log10(Math.Max(residual, 1e-30) / Math.Max(theirs, 1e-30)):0} dB" +
                          (residual > 1e-4 * theirs ? " (ALTO: seme diverso da quello della copia? prova --seme)" : ""));
        return 20 * Math.Log10(Math.Max(scale, 1e-9));
    }
}
