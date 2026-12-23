using Ripieno.Core.Building;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// A listening organ made of the approved synthetic stops (22 Nov 2026, user: «fammene uno con i campioni sintetici approvati»):
/// one keyboard, every stop's WAVs from its `copia` work folder, breaks of the ripieno set pipe by pipe (HarmonicNumber),
/// levels of the stops of the second source aligned to the first.
///   RipienoSintesi fourier --out cartella
/// </summary>
internal static class FourierOrgan
{
    private const string Work = @"E:\Collaudo\Sintesi-da-capo\";

    /// <param name="Folder">The `copia` work folder (the stop folder is inside it).</param>
    /// <param name="Shift">Semitones each key's sample sounds above the key, as given to `copia --trasponi`.</param>
    /// <param name="Second">True for the stops of Costa Serina: their level is aligned to the Principale 8'.</param>
    private const string LiveStopsFile = "copia.json.gz";

    private sealed record Stop(string Name, double Feet, string Folder, string Shift, bool Second = false, int From = 36, int Keys = 54);

    private static readonly Stop[] Stops =
    [
        new("Principale 16'", 16, "copia-P16", "36=-12", Second: true),
        new("Principale 8'", 8, "copia-sv", "0"),
        new("Principale II 8'", 8, "copia-PII8", "36=0"),
        new("Ottava 4'", 4, "copia-o4", "12"),
        new("Duodecima 2 2/3'", 2.667, "copia-XII", "36=19"),
        new("Quintadecima 2'", 2, "copia-xv", "36=24,48=12"),
        new("Decimanona 1 1/3'", 1.33, "copia-XIX", "36=31,72=19"),
        new("Vigesimaseconda 1'", 1, "copia-XXII", "36=36,48=24,79=12"),
        new("Vigesimasesta 2/3'", 0.67, "copia-XXVI", "36=43,48=31,72=19"),
        new("Vigesimanona 1/2'", 0.5, "copia-XXIX", "36=48,48=36,60=24,72=12"),
        new("Flauto 4'", 4, "copia-FL8", "36=12"),
        new("Flutta 8'", 8, "copia-FLUTTA", "60=0", From: 60, Keys: 30),
    ];

    public static int Run(string output, bool live = false)
    {
        Directory.CreateDirectory(output);
        var spec = new SampleOrganSpec { RootFolder = output, OrganName = live ? "Organo Ripieno Fourier (dal vivo)" : "Organo Ripieno Fourier (prova)", BorrowNearestSample = true, MaxBorrowSemitones = 2 };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = 36, KeyCount = 54 });
        var shifts = new List<Func<int, int>>();
        var levels = new List<double>();
        var used = new List<Stop>();
        var innerNames = new List<string>(); var copyFolders = new List<string>();
        foreach (var s in Stops)
        {
            string stopDir = Directory.Exists(Work + s.Folder) ? Directory.GetDirectories(Work + s.Folder).FirstOrDefault(d => Directory.GetFiles(d, "*.wav").Length > 0) ?? "" : "";
            if (stopDir.Length == 0) { Console.WriteLine($"  salto {s.Name}: nessuna copia in {s.Folder}"); continue; }
            string dest = Path.Combine(output, s.Name.Replace("'", "").Replace("/", "-"));
            Directory.CreateDirectory(dest);
            var rank = new ScannedRank { Name = s.Name.Replace("'", "").Replace("/", "-"), FootageText = "", Footage = s.Feet, FolderPath = dest };
            foreach (string f in Directory.GetFiles(stopDir, "*.wav"))
            {
                File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), true);
                if (f.Contains("rilascio")) continue;
                if (Dsp.ReadWav(f).Channels.Max(c => c.Max(Math.Abs)) < 0.003f) { File.Delete(Path.Combine(dest, Path.GetFileName(f))); continue; }   // empty placeholder of a short octave
                int key = int.Parse(Path.GetFileName(f)[..3]);
                string a = Path.Combine(dest, Path.GetFileName(f)), r = Path.Combine(dest, $"{key:000}-rilascio.wav");
                var note = new ScannedNote { MidiNote = key, AttackPath = a, Source = SampleNoteSource.FileName };
                if (File.Exists(Path.Combine(stopDir, $"{key:000}-rilascio.wav"))) note.ReleasePaths.Add(r);
                rank.Notes[key] = note;
            }
            spec.Stops.Add(new SampleOrganStopSpec { Rank = rank, ManualIndex = 0, Name = s.Name, HarmonicNumber = (int)Math.Round(64 / s.Feet) });
            shifts.Add(CopyCommand.ParseShift(s.Shift));
            levels.Add(Level(dest));
            used.Add(s);
            innerNames.Add(Path.GetFileName(stopDir));
            copyFolders.Add(Work + s.Folder);
            Console.WriteLine($"  {s.Name}: {rank.Notes.Count} canne, livello {levels[^1]:0.0} dB");
        }
        var built = SampleFolderOrganBuilder.Build(spec);
        double principal8 = levels[used.FindIndex(s => s.Name == "Principale 8'")];
        for (int i = 0; i < used.Count; i++)
        {
            var rank = built.Organ.Ranks[i];
            // the second source's stops are brought to the first's balance: the 16' a little under the 8'
            if (used[i].Second) rank.Gain = (float)Math.Round(principal8 - 2 - levels[i], 1);
            for (int k = 0; k < rank.Pipes.Count; k++)
            {
                int key = rank.FirstMidiNoteNumber + k;
                int h = (int)Math.Round(8 * Math.Pow(2, shifts[i](key) / 12.0));
                if (h != rank.HarmonicNumber) rank.Pipes[k].HarmonicNumber = h;
            }
        }
        if (live)
        {
            // Every stop plays from the numbers of its copy (LiveStops): <stop>pia.json.gz beside <stop><name of the copy folder>NNN.vivo, no WAV
            for (int i = 0; i < used.Count; i++)
            {
                string safe = used[i].Name.Replace("'", "").Replace("/", "-");
                File.Copy(Path.Combine(copyFolders[i], LiveStopsFile), Path.Combine(output, safe, LiveStopsFile), true);
                var copied = FourierFull.CopiedKeys(Path.Combine(copyFolders[i], innerNames[i]));
                foreach (var pipe in built.Organ.Ranks[i].Pipes.Where(p => !p.IsDummy))
                {
                    int srcKey = int.Parse(Path.GetFileNameWithoutExtension(pipe.SamplePath));
                    // the copy names its pipes by the note that SOUNDS (key + the shift given to `copia --trasponi`)
                    pipe.SamplePath = Path.Combine(safe, innerNames[i], FourierFull.LivePipe(srcKey, shifts[i], copied));
                    pipe.Releases.Clear();
                    pipe.LoadRelease = false;
                }
            }
        }
        built.Organ.OrganComments = "Organo Ripieno Fourier: suono ricostruito dalle armoniche (prova da ascoltare).";
        Blower.Add(built.Organ, output);
        string path = SampleFolderOrganBuilder.Save(built.Organ, output, spec.OrganName);
        foreach (string w in built.Warnings) Console.WriteLine("  avviso: " + w);
        if (live)
        {
            foreach (string wav in Directory.GetFiles(output, "*.wav", SearchOption.AllDirectories)) File.Delete(wav);   // nothing is read from them...
            Blower.WriteSamples(Path.Combine(output, Blower.Folder));                                                       // ...except the blower, the only sound that is a recording
        }
        Console.WriteLine("Scritto " + path);
        return 0;
    }

    /// <summary>Loudness of a stop around middle C: median RMS (dB) of the sustain of the keys 55-67.</summary>
    internal static double Level(string folder)
    {
        var files = Directory.GetFiles(folder, "*.wav").Where(f => !f.Contains("rilascio")).ToList();
        bool inBand = files.Any(f => int.Parse(Path.GetFileName(f)[..3]) is >= 55 and <= 67);
        var db = new List<double>();
        foreach (string f in files)
        {
            int key = int.Parse(Path.GetFileName(f)[..3]);
            if (inBand && (key < 55 || key > 67)) continue;   // a stop without that band (pedal): all its pipes
            var w = Dsp.ReadWav(f);
            double e = 0; int from = Math.Min(w.Rate, w.Frames / 2), to = Math.Min(w.Frames, from + w.Rate);
            foreach (var ch in w.Channels) for (int i = from; i < to; i++) e += ch[i] * (double)ch[i];
            db.Add(10 * Math.Log10(e / Math.Max(1, (to - from) * w.Channels.Length) + 1e-20));
        }
        return db.Count == 0 ? -40 : db.OrderBy(x => x).ElementAt(db.Count / 2);
    }
}
