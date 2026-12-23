using System.IO.Compression;
using System.Text.Json;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// Ripieno's own Italian organ (18 Nov 2026, user: three manuals and pedal, every Italian stop, two microphones, a full sound,
/// a console worthy of an Italian organ). Only numbers measured from free sets (Grabowski's Azzio and Giubiasco) go into it:
/// each stop folder holds a sintesi.json and the import makes the pipes.
///   RipienoSintesi organo --out cartella [--rimisura]
/// </summary>
internal static class ItalianOrgan
{
    public const string OrganName = "Organo Ripieno Fourier";
    /// <summary>Line under the name (user, 21 Nov 2026): what the sound is made of.</summary>
    public const string Subtitle = "suono ricostruito dalle armoniche";
    private const string Refs = @"E:\Collaudo\Riferimenti";
    private const string MeasureCache = @"E:\Collaudo\Misure";
    private const string Giub = @"Giubiasco\Data - Giubiasco\", Azz = @"Azzio\Data - Azzio\";

    /// <summary>A measured stop of a free set; <c>Transpose</c> = semitones its pipes sound above their key.</summary>
    private sealed record Ref(string Key, string Folder, int Transpose);

    private static readonly Ref[] Sources =
    [
        new("giub-p8", Giub + "GO Principale 8", 0), new("giub-o4", Giub + "GO Ottava 4", 12), new("giub-xv", Giub + "GO Quintadecima 2", 24),
        new("giub-pt2", Giub + "PT Principale 2", 24), new("giub-camino", Giub + "GO Flauto a camino 8", 0), new("giub-conico4", Giub + "GO Flauto conico 4", 12),
        new("giub-ptflauto4", Giub + "PT Flauto 4", 12), new("giub-viola", Giub + "GO Viola da Gamba 8", 0), new("giub-cello", Giub + "GO Violoncello 8", 0),
        new("giub-vu", Giub + "GO Voce umana 8", 0), new("giub-cornetto", Giub + "GO Cornetto", 0), new("giub-ptbordone", Giub + "PT Bordone 8", 0),
        new("giub-regale", Giub + "PT Regale 8", 0), new("giub-terza", Giub + "PT Terza 1 35", 28), new("giub-quinta", Giub + "PT Quinta 2 23", 19),
        new("giub-larigot", Giub + "PT Larigot 1 13", 31), new("giub-fagotto", Giub + "P Contro Fagotto 16", -12), new("giub-pflauto8", Giub + "P Flauto 8", 0),
        new("giub-potta4", Giub + "P Ottava 4", 12), new("giub-subbasso", Giub + "P Subbasso 16", -12),
        new("azz-p8", Azz + "GO Principale 8", 0), new("azz-o4", Azz + "GO Ottava 4", 12), new("azz-xv", Azz + "POS Quintadecima 2", 24),
        new("azz-camino", Azz + "GO Flauto camino 8", 0), new("azz-bordone", Azz + "POS Bordone 8", 0), new("azz-conico4", Azz + "POS Flauto conico 4", 12),
        new("azz-nazardo", Azz + "POS Nazardo 3", 19), new("azz-subbasso", Azz + "PED Subbasso 16", -12), new("azz-trombone", Azz + "PED Trombone 16", -12),
    ];

    /// <summary>Families by sounding pitch: the first source that has a note gives it, the others fill what it lacks.</summary>
    private static readonly Dictionary<string, string[]> Families = new()
    {
        ["principale"] = ["giub-p8", "giub-o4", "giub-xv", "giub-pt2"],
        ["principalino"] = ["azz-p8", "azz-o4", "azz-xv"],
        ["flauto"] = ["giub-camino", "giub-conico4", "giub-ptflauto4"],
        ["traverso"] = ["azz-camino", "azz-conico4"],
        ["bordone"] = ["azz-bordone", "giub-ptbordone"],
        ["bordone2"] = ["giub-ptbordone", "azz-bordone"],
        ["subbasso"] = ["giub-subbasso", "azz-subbasso"],
        ["pedflauto"] = ["giub-pflauto8", "giub-potta4"],
        ["viola"] = ["giub-viola"],
        ["voceumana"] = ["giub-vu"],
        ["cornetto"] = ["giub-cornetto"],
        ["regale"] = ["giub-regale"],
        ["tromba"] = ["azz-trombone", "giub-regale"],
        ["oboe"] = ["giub-fagotto", "giub-regale"],
        ["trombone"] = ["azz-trombone", "giub-fagotto"],
        ["nazardo"] = ["azz-nazardo", "giub-quinta"],
        ["terza"] = ["giub-terza"],
    };

    /// <summary>Kind of stop: the colour of its name on the knob.</summary>
    public enum Kind { Principale, Flauto, Mutazione, Ancia, Unione, Accessorio }

    /// <param name="Db">Level against the Principale 8' of the Grand'Organo, measured at the key of middle C.</param>
    /// <param name="From">First key (MIDI) of a stop for the treble only (soprani); 0 = the whole keyboard.</param>
    public sealed record StopDef(string Name, string Feet, string Family, int Offset, double Db, Kind Kind, bool Breaks = false, int From = 0, double Cents = 0)
    {
        public string FullName => Feet.Length > 0 ? $"{Name} {Feet}" : Name;
    }

    public sealed record Division(string Name, string Short, int GoNumber, int First, int Keys, StopDef[] Stops);

    /// <summary>
    /// The disposition of «Organo Ripieno Fourier» (22 Nov 2026): three manuals and a pedalboard, stops from Serina Dry and Costa Serina.
    /// <c>Family</c> = the `copia` work folder of the stop, <c>From</c> = first key of a treble stop (0 = the whole keyboard).
    /// Set by <see cref="FourierFull"/> to the stops whose copy exists, so the console and the organ always agree.
    /// </summary>
    public static Division[] Divisions =
    [
        new("Pedale", "Ped", 0, 36, 30,
        [
            new("Contrabbassi", "16'", "copia-L-PedContrabbassi", 0, 0, Kind.Principale),
            new("Principale", "16'", "copia-P16", 0, 0, Kind.Principale),
            new("Violone", "8'", "copia-L-PedViolone", 0, 0, Kind.Principale),
            new("Trombone", "8'", "copia-L-PedTrombone", 0, 0, Kind.Ancia),
            new("Clarone", "4'", "copia-L-PedClarone", 0, 0, Kind.Ancia),
            // «Timballi» 4' left out 23 Nov 2026 (user: odd things on the low notes; a noise effect with no pitch to hold)
            // new("Timballi", "4'", "copia-L-PedTimballi", 0, 0, Kind.Accessorio),
        ]),
        new("Positivo", "I", 1, 36, 54,
        [
            new("Principale", "8'", "copia-L-EcoPrincipale", 0, 0, Kind.Principale),
            new("Ottava", "4'", "copia-L-EcoOttava", 0, 0, Kind.Principale),
            new("Quintadecima", "2'", "copia-L-EcoQuintadecima", 0, 0, Kind.Principale),
            new("Decimanona", "1 1/3'", "copia-L-EcoDecimanona", 0, 0, Kind.Principale),
            new("Vigesimaseconda", "1'", "copia-L-EcoVigesimaseconda", 0, 0, Kind.Principale),
            // «Due di pieno» 1/2' left out 22 Nov 2026 (user: «suono molto strano»): a mixture whose samples hold several pitches at once,
            // the copy follows one harmonic series and its sustain is 10-25 dB off above 2 kHz (verifica.md). Back when it is rebuilt.
            // new("Due di pieno", "1/2'", "copia-L-EcoDueDiPieno", 0, 0, Kind.Principale),
            new("Flauto", "4'", "copia-L-EcoFlautoVIII", 0, 0, Kind.Flauto, From: 60),
            new("Flauto in XII", "2 2/3'", "copia-L-EcoFlautoXII", 0, 0, Kind.Mutazione),
            new("Cornetto", "2'", "copia-L-EcoCornetto", 0, 0, Kind.Mutazione, From: 60),
            new("Clarino", "8'", "copia-L-EcoClarino", 0, 0, Kind.Ancia, From: 60),
        ]),
        new("Grand'Organo", "II", 2, 36, 54,
        [
            new("Principale", "16'", "copia-P16", 0, 0, Kind.Principale),
            new("Principale", "8'", "copia-sv", 0, 0, Kind.Principale),
            new("Principale II", "8'", "copia-PII8", 0, 0, Kind.Principale),
            new("Ottava", "4'", "copia-o4", 0, 0, Kind.Principale),
            new("Duodecima", "2 2/3'", "copia-XII", 0, 0, Kind.Principale),
            new("Quintadecima", "2'", "copia-xv", 0, 0, Kind.Principale),
            new("Decimanona", "1 1/3'", "copia-XIX", 0, 0, Kind.Principale),
            new("Vigesimaseconda", "1'", "copia-XXII", 0, 0, Kind.Principale),
            new("Vigesimasesta", "2/3'", "copia-XXVI", 0, 0, Kind.Principale),
            new("Vigesimanona", "1/2'", "copia-XXIX", 0, 0, Kind.Principale),
            new("XXXIII-VI", "", "copia-L-XXXIII-XXXVI", 0, 0, Kind.Principale),
            new("Flauto", "4'", "copia-FL8", 0, 0, Kind.Flauto),
            new("Flutta", "8'", "copia-L-Flutta", 0, 0, Kind.Flauto, From: 60),
            new("Cornetto I", "4'", "copia-L-CornettoI", 0, 0, Kind.Mutazione, From: 60),
            new("Cornetto II", "2'", "copia-L-CornettoII", 0, 0, Kind.Mutazione, From: 60),
            new("Sesquialtera", "", "copia-L-Sesquialtera", 0, 0, Kind.Mutazione),
            new("Corno", "8'", "copia-L-Corno", 0, 0, Kind.Ancia, From: 48),
            new("Fagotto e Tromba", "8'", "copia-L-Fagotto", 0, 0, Kind.Ancia),
            new("Voce umana", "8'", "copia-L-VoceUmana", 0, 0, Kind.Principale, From: 60),
        ]),
        new("Espressivo", "III", 3, 36, 54,
        [
            new("Voce celeste", "8'", "copia-L-VoceCeleste", 0, 0, Kind.Principale, From: 48),
            new("Viola", "8'", "copia-L-Viola", 0, 0, Kind.Principale),
            new("Flauto", "4'", "copia-L-FlautoCosta", 0, 0, Kind.Flauto, From: 48),
            new("Ottavino", "2'", "copia-L-Ottavino", 0, 0, Kind.Flauto, From: 60),
            new("Corno inglese", "16'", "copia-L-CornoInglese", 0, 0, Kind.Ancia, From: 60),
            new("Voce umana", "8'", "copia-L-VoceUmanaCosta", 0, 0, Kind.Principale, From: 60),
            new("Oboe", "8'", "copia-L-Oboe", 0, 0, Kind.Ancia, From: 60),
            new("Cornamusa", "2'", "copia-L-Cornamusa", 0, 0, Kind.Ancia),
            new("Violoncello", "4'", "copia-L-Violoncello", 0, 0, Kind.Principale),
        ]),
    ];

    /// <summary>Couplers: on the manual (GrandOrgue number) that receives them, the manual they bring.</summary>
    public static readonly (string Name, int On, int From)[] Couplers =
    [
        ("Unione I-II", 2, 1), ("Unione III-II", 2, 3), ("Unione III-I", 1, 3),
        ("Unione I-Ped", 0, 1), ("Unione II-Ped", 0, 2), ("Unione III-Ped", 0, 3),
    ];

    public static int Run(string[] args, string output)
    {
        bool remeasure = args.Contains("--rimisura");
        Directory.CreateDirectory(MeasureCache);
        var measures = new Dictionary<string, RankMeasure>();
        foreach (var r in Sources)
        {
            string cache = Path.Combine(MeasureCache, r.Key + ".json");
            if (!remeasure && File.Exists(cache)) { measures[r.Key] = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(cache))!; continue; }
            string folder = Path.Combine(Refs, r.Folder);
            if (!Directory.Exists(folder)) { Console.Error.WriteLine($"manca il riferimento {folder}"); return 2; }
            Console.WriteLine($"Misuro {r.Key} ({Path.GetFileName(folder)}, {r.Transpose:+0;-0;0} semitoni)…");
            var m = Measure.Rank(folder, r.Transpose);
            File.WriteAllText(cache, JsonSerializer.Serialize(m));
            measures[r.Key] = m;
        }
        var families = Families.ToDictionary(f => f.Key, f => Merge(f.Value.Select(k => measures[k]).ToList(), f.Key));
        foreach (var (family, reference) in Tamed) Tame(families[family], families[reference], family);

        // Levels: every stop set against the Grand'Organo Principale 8' at middle C
        double anchor = Enumerable.Range(54, 13).Select(k => Level(families["principale"], k)).Order().ElementAt(6);
        Directory.CreateDirectory(output);
        // One shared measure per family: every rank of the family reads it (the organ ships it once)
        string measuresDir = Path.Combine(output, "Misure");
        Directory.CreateDirectory(measuresDir);
        foreach (var (name, fam) in families)
            using (var gz = new GZipStream(File.Create(Path.Combine(measuresDir, name + ".json.gz")), CompressionLevel.SmallestSize))
                JsonSerializer.Serialize(gz, Lean(fam));
        var organ = new GoOrgan
        {
            ChurchName = OrganName, OrganBuilder = "Ripieno", OrganBuildDate = "2026",
            OrganComments = "Organo sintetico italiano di Ripieno: suono generato da parametri misurati, nessun campione registrato.",
            HasPedals = true,
        };
        var layout = new List<(Division Div, int Manual, StopDef Stop)>();
        foreach (var div in Divisions)
        {
            organ.Manuals.Add(NewManual(div));
            organ.WindchestGroups.Add(new GoWindchestGroup { Name = div.Name });
        }
        // Espressivo: swell box and tremulant on its windchest
        organ.Enclosures.Add(new GoEnclosure { Name = "Espressione", AmpMinimumLevel = 25, MIDIInputNumber = 1 });
        organ.Tremulants.Add(new GoTremulant { Name = "Tremolo", Period = 190, AmpModDepth = 14, StartRate = 6, StopRate = 6, Displayed = false });
        organ.WindchestGroups[3].EnclosureRefs.Add(1);
        organ.WindchestGroups[3].TremulantRefs.Add(1);
        organ.Manuals[3].TremulantRefs.Add(1);

        int pipes = 0;
        long jsonBytes = 0;
        foreach (var (div, mi) in Divisions.Select((d, i) => (d, i)))
        {
            var manual = organ.Manuals[mi];
            foreach (var stop in div.Stops)
            {
                var fam = families[stop.Family];
                int first = stop.From switch { 0 => div.First, -1 => Math.Max(div.First, fam.Pipes.Min(p => p.Note) - stop.Offset), _ => stop.From };
                int last = div.First + div.Keys - 1, count = last - first + 1;
                var sounding = new Dictionary<int, int>();
                for (int key = first; key <= last; key++) sounding[key] = Sounding(key, stop);
                // the median level over an octave around middle C (one pipe alone can be off by several dB)
                int centre = div.GoNumber == 0 ? 48 : 60;
                var around = Enumerable.Range(centre - 6, 13).Where(k => k >= first && k <= last).Select(k => Level(fam, sounding[k])).Order().ToList();
                if (around.Count == 0) around = [Level(fam, sounding[first])];
                double gain = stop.Db - (around[around.Count / 2] - anchor) - 3;

                var goStop = new GoStop { Name = stop.FullName, NumberOfAccessiblePipes = div.Keys, Displayed = false };
                foreach (bool far in new[] { false, true })
                {
                    string mic = far ? "Lontano" : "Vicino";
                    string rankName = $"{stop.FullName} {mic}";
                    string rel = Path.Combine(Safe(div.Name), Safe($"{stop.FullName} {mic}"));
                    string dir = Path.Combine(output, rel);
                    Directory.CreateDirectory(dir);
                    foreach (string old in Directory.GetFiles(dir)) File.Delete(old);
                    var synth = new SynthRank
                    {
                        Name = $"{div.Name} {rankName}", Sounding = sounding, Far = far, Cents = stop.Cents, GainDb = Math.Round(gain, 2), Bits = 16,
                        MeasureFile = Path.Combine("..", "..", "Misure", stop.Family + ".json.gz"),
                    };
                    // The loudest pipes are made once here: a rank that would clip (a reed bass) is lowered to peak at -1 dBFS
                    synth.Measure = fam;
                    double peak = new[] { first, Math.Min(last, first + 5), Math.Min(last, first + 12), (first + last) / 2 }.Distinct()
                        .Max(k => SynthesizedSamples.Voice(synth, k).Sustain.Max(c => c.Max(Math.Abs)));
                    if (peak > 0.89) synth.Scale = Math.Round(0.89 / peak, 4);
                    synth.Measure = new RankMeasure();
                    string json = Path.Combine(dir, SynthesizedSamples.FileName);
                    using (var gz = new GZipStream(File.Create(json), CompressionLevel.SmallestSize))
                        JsonSerializer.Serialize(gz, synth);
                    jsonBytes += new FileInfo(json).Length;

                    var rank = new GoRank
                    {
                        Name = rankName, FirstMidiNoteNumber = first, NumberOfLogicalPipes = count, WindchestGroupIndex = mi + 1,
                        HarmonicNumber = synth.HarmonicOf(first),
                    };
                    for (int key = first; key <= last; key++)
                    {
                        var pipe = new GoPipe { PipeNumber = key - first + 1, SamplePath = Path.Combine(rel, $"{key:000}.wav"), LoadRelease = false };
                        int h = synth.HarmonicOf(key);
                        if (h != rank.HarmonicNumber) pipe.HarmonicNumber = h;
                        pipe.Releases.Add(new GoPipeRelease { SamplePath = Path.Combine(rel, $"{key:000}{SynthesizedSamples.ReleaseSuffix}.wav") });
                        rank.Pipes.Add(pipe);
                        pipes++;
                    }
                    organ.Ranks.Add(rank);
                    goStop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count, PipeCount = count, FirstAccessibleKeyNumber = first - div.First + 1 });
                }
                manual.Stops.Add(goStop);
                layout.Add((div, mi, stop));
                Console.WriteLine($"  {div.Name,-13} {stop.FullName,-26} tasti {first}-{last}, livello {gain:+0.0;-0.0} dB");
            }
        }
        AddCouplers(organ);

        organ.Panels.Add(ConsoleArt.Build(organ, output));
        string path = Path.Combine(output, OrganName + ".organ");
        new OdfWriter().Write(organ, path);
        System.Console.WriteLine($"Scritto {path}: {organ.Manuals.Sum(m => m.Stops.Count)} registri, {organ.Ranks.Count} ranghi (vicino + lontano), {pipes} canne, dati {jsonBytes / 1048576.0:0.0} MB.");
        // The file that ships: the whole folder in one .ripienoSintesi beside it, opened only by Ripieno's import
        string shipped = Path.Combine(Path.GetDirectoryName(output)!, OrganName + SynthesizedOrgan.Extension);
        SynthesizedOrgan.Pack(output, shipped);
        System.Console.WriteLine($"Scritto {shipped}: {new FileInfo(shipped).Length / 1048576.0:0.0} MB, da importare in Ripieno con «Carica nuovo organo…».");
        return 0;
    }

    private static GoManual NewManual(Division div) => new()
    {
        Name = div.Name, NumberOfLogicalKeys = div.Keys, NumberOfAccessibleKeys = div.Keys, FirstAccessibleKeyMIDINoteNumber = div.First,
        MIDIInputNumber = div.GoNumber, Displayed = false,
    };

    internal static void AddCouplers(GoOrgan organ)
    {
        foreach (var (name, on, from) in Couplers)
        {
            var target = organ.Manuals[on];
            target.Couplers.Add(new GoCoupler
            {
                Name = name, DestinationManual = from, FirstMIDINoteNumber = target.FirstAccessibleKeyMIDINoteNumber,
                NumberOfKeys = target.NumberOfAccessibleKeys, CoupleToSubsequentUnisonIntermanualCouplers = false,
            });
        }
    }

    /// <summary>Draws only the console (pictures + anteprima.png) from the disposition, without any measure or sample:
    /// lets the console be looked at on a PC that lacks the reference sets.</summary>
    public static int ConsoleOnly(string output)
    {
        var organ = new GoOrgan { ChurchName = OrganName, HasPedals = true };
        foreach (var div in Divisions)
        {
            var manual = NewManual(div);
            foreach (var stop in div.Stops) manual.Stops.Add(new GoStop { Name = stop.FullName, NumberOfAccessiblePipes = div.Keys, Displayed = false });
            organ.Manuals.Add(manual);
        }
        organ.Enclosures.Add(new GoEnclosure { Name = "Espressione", AmpMinimumLevel = 25, MIDIInputNumber = 1 });
        organ.Tremulants.Add(new GoTremulant { Name = "Tremolo", Displayed = false });
        AddCouplers(organ);
        Directory.CreateDirectory(output);
        ConsoleArt.Build(organ, output);
        Console.WriteLine($"Console disegnata in {Path.Combine(output, "Immagini")}");
        return 0;
    }

    /// <summary>
    /// Puts the knob pictures of today's drawing into an organ already made (20 Nov 2026, user: the lit knobs «già dentro
    /// al file creato»): only Immagini/Registri/* and the preview are replaced inside the .ripienoSintesi zip, nothing of
    /// the sound is touched, so the organ needs no new measure and keeps its disposition.
    /// </summary>
    public static int RedrawKnobs(string file)
    {
        if (!File.Exists(file)) { Console.Error.WriteLine("File non trovato: " + file); return 2; }
        string temp = Path.Combine(Path.GetTempPath(), "ripieno-registri-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (ConsoleOnly(temp) != 0) return 1;
            int replaced = 0;
            using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Update))
                foreach (var entry in zip.Entries.ToList())
                {
                    string name = entry.FullName.Replace('\\', '/');
                    bool knob = name.StartsWith("Immagini/Registri/", StringComparison.OrdinalIgnoreCase);
                    if (!knob && !name.Equals("Immagini/anteprima.png", StringComparison.OrdinalIgnoreCase)) continue;
                    string fresh = Path.Combine(temp, name.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fresh)) { Console.Error.WriteLine("Nel disegno di oggi manca " + name); continue; }
                    entry.Delete();
                    zip.CreateEntryFromFile(fresh, name, System.IO.Compression.CompressionLevel.SmallestSize);
                    if (knob) replaced++;
                }
            Console.WriteLine($"{replaced} immagini dei registri sostituite in {file}");
            return replaced > 0 ? 0 : 1;
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }

    /// <summary>The note the key's pipe sounds; the ripieno ranks break back an octave high up, as Italian ripieni do.</summary>
    private static int Sounding(int key, StopDef stop)
    {
        int s = key + stop.Offset;
        if (stop.Breaks)
            while (s > 98 && s - 12 >= key + 24) s -= 12;
        return s;
    }

    /// <summary>
    /// Families measured from Giubiasco, held to the treble of the same stop at Azzio (19 Nov 2026, user: «i suoni sono molto
    /// metallici»). Giubiasco's Principale had 8-25 dB more above 5 kHz than Azzio's at the same note, and up to 24 dB more
    /// air noise there, and it gave the whole Grand'Organo with its nine ripieno ranks; the Positivo (Azzio) was fine.
    /// </summary>
    private static readonly (string Family, string Reference)[] Tamed = [("principale", "principalino"), ("flauto", "traverso")];

    private static readonly double[] OctaveEdges = [44, 88, 177, 354, 707, 1414, 2828, 5657, 11314, 24000];
    private const double TameFrom = 1414;

    /// <summary>
    /// Per octave above <see cref="TameFrom"/>: where a pipe of <paramref name="family"/> holds more of its sound (harmonics,
    /// and air noise against the harmonics) than the pipe of <paramref name="reference"/> at the same note, it is brought down
    /// to it. Never raised: below 1.4 kHz and wherever it is darker the family keeps its own character.
    /// </summary>
    private static void Tame(RankMeasure family, RankMeasure reference, string name)
    {
        if (reference.Pipes.Count == 0) return;
        double worst = 0;
        foreach (var p in family.Pipes)
        {
            var r = Synth.At(reference, p.Note);
            double f0 = 440 * Math.Pow(2, (p.Note - 69) / 12.0);
            double Total(PipeMeasure m) => Enumerable.Range(0, m.AmpL.Length).Sum(k => m.AmpL[k] * m.AmpL[k] + m.AmpR[k] * m.AmpR[k]) + 1e-20;
            double Band(PipeMeasure m, int o) => Enumerable.Range(0, m.AmpL.Length)
                .Where(k => (k + 1) * f0 >= OctaveEdges[o] && (k + 1) * f0 < OctaveEdges[o + 1]).Sum(k => m.AmpL[k] * m.AmpL[k] + m.AmpR[k] * m.AmpR[k]);
            double NoiseBand(PipeMeasure m, int o) => Enumerable.Range(0, m.Noise.Length)
                .Where(i => Measure.BandCentres[i] >= OctaveEdges[o] && Measure.BandCentres[i] < OctaveEdges[o + 1]).Sum(i => m.Noise[i]);
            double tp = Total(p), tr = Total(r);
            double carry = 1, carryNoise = 1; // an octave the reference does not reach takes the cut of the one below
            for (int o = 0; o + 1 < OctaveEdges.Length; o++)
            {
                if (OctaveEdges[o] < TameFrom) continue;
                double bp = Band(p, o) / tp, br = Band(r, o) / tr;
                double gain = bp > 0 && br > 0 ? Math.Min(1, br / bp) : carry;
                carry = gain;
                double np = NoiseBand(p, o) / tp, nr = NoiseBand(r, o) / tr;
                double noiseGain = np > 0 && nr > 0 ? Math.Min(1, nr / np) : carryNoise;
                carryNoise = noiseGain;
                worst = Math.Min(worst, 10 * Math.Log10(gain));
                double a = Math.Sqrt(gain);
                for (int k = 0; k < p.AmpL.Length; k++)
                    if ((k + 1) * f0 >= OctaveEdges[o] && (k + 1) * f0 < OctaveEdges[o + 1]) { p.AmpL[k] *= a; p.AmpR[k] *= a; }
                for (int i = 0; i < p.Noise.Length; i++)
                    if (Measure.BandCentres[i] >= OctaveEdges[o] && Measure.BandCentres[i] < OctaveEdges[o + 1]) p.Noise[i] *= noiseGain;
            }
        }
        Console.WriteLine($"  {name}: acuti tenuti a «{reference.Source}» sopra {TameFrom:0} Hz (taglio massimo {worst:0.0} dB)");
    }

    private static RankMeasure Merge(List<RankMeasure> sources, string name)
    {
        var merged = new RankMeasure { Source = name, Rate = sources[0].Rate };
        var taken = new HashSet<int>();
        foreach (var s in sources)
            foreach (var p in s.Pipes)
                if (taken.Add(p.Note)) merged.Pipes.Add(p);
        merged.Pipes = merged.Pipes.OrderBy(p => p.Note).ToList();
        // A measured pipe far from its neighbours (more than 10 dB off the median of four a side) is a failed measure, not a
        // pipe: the top of Giubiasco's Terza came out 35-50 dB low. It is dropped and the synthesis interpolates over it.
        var levels = merged.Pipes.Select(p => PipeLevel(p)).ToList();
        var keep = new List<PipeMeasure>();
        for (int i = 0; i < merged.Pipes.Count; i++)
        {
            var near = Enumerable.Range(i - 4, 9).Where(j => j >= 0 && j < levels.Count && j != i).Select(j => levels[j]).Order().ToList();
            double median = near.Count > 0 ? near[near.Count / 2] : levels[i];
            if (Math.Abs(levels[i] - median) <= 10) keep.Add(merged.Pipes[i]);
            else System.Console.WriteLine($"  {name}: scartata la misura della nota {merged.Pipes[i].Note} ({levels[i] - median:+0;-0} dB dalle vicine)");
        }
        merged.Pipes = keep;
        return merged;
    }

    /// <summary>Only the measured pipes a rank needs (and their neighbours), so its description stays small.</summary>
    private static RankMeasure Trim(RankMeasure m, int lo, int hi)
    {
        var inside = m.Pipes.Where(p => p.Note >= lo && p.Note <= hi).ToList();
        var below = m.Pipes.LastOrDefault(p => p.Note < lo);
        var above = m.Pipes.FirstOrDefault(p => p.Note > hi);
        var list = new List<PipeMeasure>();
        // the edge trend needs up to an octave of measured pipes
        if (inside.Count < 12)
        {
            list.AddRange(m.Pipes.Where(p => p.Note < lo).TakeLast(12 - inside.Count));
            list.AddRange(m.Pipes.Where(p => p.Note > hi).Take(12 - inside.Count));
        }
        if (below != null) list.Add(below);
        if (above != null) list.Add(above);
        list.AddRange(inside);
        return new RankMeasure { Source = m.Source, Rate = m.Rate, Pipes = list.DistinctBy(p => p.Note).OrderBy(p => p.Note).ToList() };
    }

    /// <summary>The measure with its numbers rounded to what matters (4 significant digits): a third of the size.</summary>
    private static RankMeasure Lean(RankMeasure m)
    {
        static double R(double v) => v == 0 ? 0 : Math.Round(v, Math.Clamp(3 - (int)Math.Floor(Math.Log10(Math.Abs(v))), 0, 12));
        static double[] A(double[] a) => a.Select(R).ToArray();
        return new RankMeasure
        {
            Source = m.Source, Rate = m.Rate,
            Pipes = m.Pipes.Select(p => new PipeMeasure
            {
                Note = p.Note, F0 = p.F0, Cents = p.Cents, AmpL = A(p.AmpL), AmpR = A(p.AmpR), PhaseLR = A(p.PhaseLR), Noise = A(p.Noise),
                Attack = p.Attack.Select(A).ToArray(), AttackNoise = A(p.AttackNoise), Release = p.Release.Select(A).ToArray(),
                ReleaseNoise = A(p.ReleaseNoise), ReleaseWindow = p.ReleaseWindow, AmpWobble = p.AmpWobble, PitchWobbleCents = p.PitchWobbleCents,
                HarmonicWobble = A(p.HarmonicWobble),
            }).ToList(),
        };
    }

    private static double PipeLevel(PipeMeasure p)
    {
        double e = 0;
        for (int k = 0; k < p.AmpL.Length; k++) e += p.AmpL[k] * p.AmpL[k] + p.AmpR[k] * p.AmpR[k];
        return 10 * Math.Log10(e / 4 + 1e-20);
    }

    /// <summary>Steady level (dB, both sides) of the family's pipe at a sounding note.</summary>
    private static double Level(RankMeasure fam, int sounding)
    {
        var p = Synth.At(fam, sounding);
        double e = 0;
        for (int k = 0; k < p.AmpL.Length; k++) e += p.AmpL[k] * p.AmpL[k] + p.AmpR[k] * p.AmpR[k];
        return 10 * Math.Log10(e / 4 + 1e-20);
    }

    public static string Safe(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Replace("'", "").Replace("/", "-");
    }
}
