using Ripieno.Core.Audio;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Pitch;
using Ripieno.Core.Parsing.Go;
using Ripieno.Core.Synthesis;
using static Ripieno.OrganSynth.ItalianOrgan;

namespace Ripieno.OrganSynth;

/// <summary>
/// The whole «Organo Ripieno Fourier» (22 Nov 2026): pedalboard and three manuals, every stop's samples from its `copia` work folder,
/// the ripieno breaks pipe by pipe, the 16:9 console of <see cref="ConsoleArt"/>. Stops whose copy does not exist (yet) are left out.
///   RipienoSintesi fourier-completo --out cartella [--pacchetto]   (--pacchetto also makes the .ripienoSintesi)
/// </summary>
internal static class FourierFull
{
    private const string Work = @"E:\Collaudo\Sintesi-da-capo\";

    /// <summary>
    /// Composite stops (several pitches in one recording: the copy follows one harmonic series, so the live voice is heard out of tune,
    /// user 23 Nov 2026) stay samples inside the live organ: the WAVs of their copy, the pitch measured from them as in the WAV organ.
    /// </summary>
    private static readonly HashSet<string> SampledInLive = new(StringComparer.OrdinalIgnoreCase) { "copia-L-Cornamusa", "copia-L-EcoCornetto" };

    /// <summary>Semitones each key's sample sounds above the key, as given to `copia --trasponi`, by work folder (the approved stops).</summary>
    private static readonly Dictionary<string, string> Shifts = new()
    {
        ["copia-P16"] = "36=-12", ["copia-sv"] = "0", ["copia-PII8"] = "36=0", ["copia-o4"] = "12", ["copia-XII"] = "36=19",
        ["copia-xv"] = "36=24,48=12", ["copia-XIX"] = "36=31,72=19", ["copia-XXII"] = "36=36,48=24,79=12",
        ["copia-XXVI"] = "36=43,48=31,72=19", ["copia-XXIX"] = "36=48,48=36,60=24,72=12", ["copia-FL8"] = "36=12",
    };

    /// <summary>Stops of Costa Serina: their level is brought to the Principale 8' of Serina plus this many dB (the two sets were recorded apart).</summary>
    private static readonly Dictionary<string, double> CostaDb = new()
    {
        ["copia-P16"] = -2, ["copia-L-XXXIII-XXXVI"] = -10, ["copia-L-VoceCeleste"] = -9, ["copia-L-Viola"] = -8, ["copia-L-FlautoCosta"] = -8,
        ["copia-L-Ottavino"] = -10, ["copia-L-CornoInglese"] = -6, ["copia-L-VoceUmanaCosta"] = -8,
    };

    /// <summary>
    /// The live pipe that plays the copy of key <paramref name="srcKey"/>: named by the note that SOUNDS (key + the shift
    /// given to `copia --trasponi`), and «-2» when a lower key of the copy already sounds that note (a rank of the ripieno
    /// that breaks back: 23 Nov 2026, in 13 stops both keys played the pipe of one of them). <paramref name="copied"/> =
    /// every key the copy holds, in whose order its pipes are written.
    /// </summary>
    internal static string LivePipe(int srcKey, Func<int, int> shift, IEnumerable<int> copied)
    {
        int note = srcKey + shift(srcKey);
        return CompactCopy.PipeName(note, copied.Count(k => k < srcKey && k + shift(k) == note)) + ".vivo";
    }

    /// <summary>The keys a copy holds: one WAV each in its stop folder.</summary>
    internal static List<int> CopiedKeys(string stopDir) =>
        Directory.GetFiles(stopDir, "*.wav").Where(f => !f.Contains("rilascio")).Select(f => int.Parse(Path.GetFileName(f)[..3])).Distinct().Order().ToList();

    private static string StopDir(string family)
    {
        string dir = Work + family;
        if (!Directory.Exists(dir) || !File.Exists(Path.Combine(dir, "copia.json.gz"))) return "";
        return Directory.GetDirectories(dir).FirstOrDefault(d => Directory.GetFiles(d, "*.wav").Length > 0) ?? "";
    }

    /// <summary>The copy exists and holds at least one pipe that is not an empty placeholder.</summary>
    private static bool Usable(string family)
    {
        string dir = StopDir(family);
        return dir.Length > 0 && Directory.GetFiles(dir, "*.wav").Where(f => !f.Contains("rilascio"))
            .Any(f => Dsp.ReadWav(f).Channels.Max(c => c.Max(Math.Abs)) >= 0.003f);
    }

    private static Func<int, int> ShiftOf(string family)
    {
        if (Shifts.TryGetValue(family, out string? known)) return CopyCommand.ParseShift(known);
        string file = Path.Combine(@"E:\Collaudo\Organo-Fourier\registri", family.Replace("copia-L-", ""), "opzioni.txt");
        if (File.Exists(file))
        {
            var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), "--trasponi \"([^\"]*)\"");
            if (m.Success) return CopyCommand.ParseShift(m.Groups[1].Value);
        }
        return _ => 0;
    }

    private static readonly SamplePitchDetector Detector = new();
    private static readonly PitchCalculator PitchCalc = new();

    /// <summary>
    /// Every pipe is measured from its audio, as the composite import does (RankPitchAligner): the pipe's offset from
    /// the rank's median pitch is cancelled with PitchTuning, so each note lands on equal temperament. Needed for the
    /// short-octave pedal sets, whose C#, D#, F#, G# samples really sound a semitone away from their key.
    /// </summary>
    private static void TunePipes(GoRank rank, List<(GoPipe Pipe, int SrcKey, int H, string Path)> pipes)
    {
        if (rank.Name.Contains("Timball", StringComparison.OrdinalIgnoreCase)) return;   // a noise effect: no pitch to correct
        var devs = new double?[pipes.Count];
        Parallel.For(0, pipes.Count, i =>
        {
            var (_, srcKey, h, path) = pipes[i];
            double expected = PitchCalc.MidiToFrequency(srcKey) * h / 8.0;   // where the file should sound, whatever key replays it
            double? hz = Detector.Detect(path, expected, 150);
            if (hz is > 0) devs[i] = 1200 * Math.Log2(hz.Value / expected);
        });
        var known = devs.Where(d => d != null).Select(d => d!.Value).OrderBy(d => d).ToList();
        if (known.Count < 3) return;
        double median = known[known.Count / 2];
        int fixedCount = 0;
        for (int i = 0; i < pipes.Count; i++)
        {
            if (devs[i] is not double d || Math.Abs(d - median) < 8) continue;   // under 8 cents: the copy is already right
            pipes[i].Pipe.PitchTuning += (float)Math.Round(median - d, 1);
            fixedCount++;
        }
        if (fixedCount > 0) Console.WriteLine($"    {rank.Name}: {fixedCount} canne intonate dall'audio (mediana {median:+0;-0} cent)");
    }

    /// <summary>
    /// Mutation ranks as the organ builder tuned them (23 Nov 2026): a copy is made on the tempered note (key + the shift of
    /// `copia --trasponi`), so every fifth of the ripieno came out 2 cents under the pure one of the original and beat with the
    /// octaves; the check read them «-1.7 cent». Each pipe is raised to the harmonic its HarmonicNumber already says.
    /// </summary>
    private static void TunePure(GoRank rank, List<(GoPipe Pipe, int SrcKey, int H, string Path)> pipes, Func<int, int> shift)
    {
        int tuned = 0;
        foreach (var (pipe, srcKey, _, _) in pipes)
        {
            double cents = CopyPitch.PureCents(shift(srcKey));
            if (cents == 0) continue;
            pipe.PitchTuning += (float)Math.Round(cents, 2);
            tuned++;
        }
        if (tuned > 0) Console.WriteLine($"    {rank.Name}: {tuned} canne portate all'armonico puro ({CopyPitch.PureCents(shift(pipes[0].SrcKey)):+0.0;-0.0} cent la prima)");
    }

    /// <summary>--livelli-a-mano: the levels as before 23 Nov 2026 (Costa stops at the hand offsets of <see cref="CostaDb"/>).</summary>
    public static bool HandLevels;

    /// <summary>Stops the two organs both have: what one of Costa Serina and its twin of Serina measure tells how far apart the two recordings are.</summary>
    private static readonly (string Costa, string Serina)[] Twins = [("copia-L-VoceUmanaCosta", "copia-L-VoceUmana"), ("copia-L-FlautoCosta", "copia-FL8")];

    /// <summary>
    /// The level of a stop as its organ had it, from the numbers of its copy (the power of the harmonics of each pipe; the
    /// WAVs cannot tell: `copia` scales each stop on its own to peak at -1 dB). The median over the keys 55-67, where every
    /// stop is compared, or over all its pipes when it has none there (pedal).
    /// </summary>
    private static double TrueLevel(RankCopy copy, Func<int, int> shift)
    {
        double Db(PipeCopy p) => 10 * Math.Log10(p.Channels.Average(c => c.Amp.Sum(a => a * a) / 2) + 1e-20);
        var middle = Enumerable.Range(55, 13).Select(k => copy.Pipes.FirstOrDefault(p => p.Note == k + shift(k))).Where(p => p != null).Select(p => Db(p!)).ToList();
        return MedianOf(middle.Count > 0 ? middle : copy.Pipes.Select(Db));
    }

    /// <summary>
    /// Stops from several organs at one level (user, 22 Nov 2026: «come nei set compositi»): inside each recorded organ the
    /// stops keep the balance its builder gave them; between the two organs there is ONE step, the mean of what their twin
    /// stops say. dB to add to every stop of Costa Serina.
    /// </summary>
    private static double SourceOffset()
    {
        var steps = new List<double>();
        foreach (var (costa, serina) in Twins)
        {
            string a = Path.Combine(Work + costa, "copia.json.gz"), b = Path.Combine(Work + serina, "copia.json.gz");
            if (!File.Exists(a) || !File.Exists(b)) continue;
            double step = TrueLevel(CompactCopy.ReadJson(b), ShiftOf(serina)) - TrueLevel(CompactCopy.ReadJson(a), ShiftOf(costa));
            Console.WriteLine($"  livello tra i due organi: {serina} contro {costa} = {step:+0.0;-0.0} dB");
            steps.Add(step);
        }
        if (steps.Count == 0) { Console.WriteLine("  livello tra i due organi: nessun registro gemello, Costa Serina resta com'è"); return 0; }
        if (steps.Max() - steps.Min() > 4) Console.WriteLine($"  ATTENZIONE: i registri gemelli non concordano ({steps.Min():+0.0;-0.0} e {steps.Max():+0.0;-0.0} dB): da decidere a orecchio, --livelli-a-mano rimette i valori di prima");
        return steps.Average();
    }

    /// <summary>The Principale each recorded organ is tuned by: a beating stop is measured against the one of its own organ.</summary>
    private static string ReferenceOf(string family) => CostaDb.ContainsKey(family) ? "copia-P16" : "copia-sv";

    private static readonly Dictionary<string, List<PipeMeasure>> Measures = new();

    /// <summary>The pitch of each pipe of the original stop, as `copia` measured it before bringing it to equal temperament (misure.json).</summary>
    private static List<PipeMeasure> MeasuresOf(string family)
    {
        if (Measures.TryGetValue(family, out var known)) return known;
        string file = Path.Combine(Work + family, "misure.json");
        var pipes = File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(file))?.Pipes ?? [] : [];
        return Measures[family] = pipes;
    }

    /// <summary>Cents of a measured pipe from the tempered note of its name, whatever octave it was drawn at.</summary>
    private static double OwnCents(PipeMeasure p)
    {
        double cents = 1200 * Math.Log2(p.F0 / PitchCalc.MidiToFrequency(p.Note));
        return cents - 1200 * Math.Round(cents / 1200);
    }

    private static double MedianOf(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    }

    /// <summary>
    /// The beat of Voce umana and Voce celeste (23 Nov 2026): they are stops tuned a little off the Principale on purpose, and
    /// the copies, all brought to equal temperament, had lost it (the check read them at 0.0 cent: two stops that no longer
    /// beat). Each pipe gets back how far the original was from the Principale of its own organ, smoothed over its neighbours
    /// so the tuning slips of single pipes stay out. Nothing is done when the measure is not that of a beating stop.
    /// </summary>
    private static void TuneBeat(GoRank rank, StopDef stop, List<(GoPipe Pipe, int SrcKey, int H, string Path)> pipes)
    {
        if (!stop.Name.StartsWith("Voce", StringComparison.OrdinalIgnoreCase)) return;
        var own = MeasuresOf(stop.Family).Where(p => p.F0 > 0).ToDictionary(p => p.Note, OwnCents);
        var reference = MeasuresOf(ReferenceOf(stop.Family)).Where(p => p.F0 > 0).Select(OwnCents).ToList();
        if (own.Count < 5 || reference.Count < 5) { Console.WriteLine($"    {rank.Name}: battimento non ricostruito, mancano le misure (misure.json)"); return; }
        double organ = MedianOf(reference), beat = MedianOf(own.Values) - organ;
        if (Math.Abs(beat) < 2 || Math.Abs(beat) > 35)
        {
            Console.WriteLine($"    {rank.Name}: battimento non ricostruito, la misura dice {beat:+0.0;-0.0} cent dal Principale (atteso tra 2 e 35)");
            return;
        }
        foreach (var (pipe, srcKey, _, _) in pipes)
        {
            var near = own.Where(kv => Math.Abs(kv.Key - srcKey) <= 2).Select(kv => kv.Value - organ).ToList();
            pipe.PitchTuning += (float)Math.Round(near.Count > 0 ? MedianOf(near) : beat, 1);
        }
        Console.WriteLine($"    {rank.Name}: battimento ridato, {beat:+0.0;-0.0} cent dal Principale del suo organo");
    }

    private sealed record PitchFix(string Rank, int Pipe, double Cents);

    // The live organ plays other numbers than the WAVs (its pipes have their own pitch): its corrections are measured on it, apart
    private const string FixesFile = @"E:\Collaudo\Organo-Fourier\correzioni-fourier.json", FixesFileLive = @"E:\Collaudo\Organo-Fourier\correzioni-fourier-vivo.json";
    private static List<PitchFix>? _fixes;

    /// <summary>
    /// Pipes the check still finds out of tune after every other correction (a few are so in the original samples): the cents it
    /// measured, taken off (user, 22 Nov 2026: «non puoi risolvere anche se sono così dall'originale?»). The file is the
    /// check's own numbers, summed over its rounds; a pipe is the 1-based number of the rank.
    /// </summary>
    private static void ApplyFixes(GoRank rank, bool live)
    {
        string file = live ? FixesFileLive : FixesFile;
        _fixes ??= File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<List<PitchFix>>(File.ReadAllText(file)) ?? [] : [];
        foreach (var fix in _fixes.Where(f => string.Equals(f.Rank, rank.Name, StringComparison.OrdinalIgnoreCase)))
            if (fix.Pipe >= 1 && fix.Pipe <= rank.Pipes.Count && !rank.Pipes[fix.Pipe - 1].IsDummy)
            {
                rank.Pipes[fix.Pipe - 1].PitchTuning += (float)fix.Cents;
                Console.WriteLine($"    {rank.Name}: canna {fix.Pipe} corretta di {fix.Cents:+0.0;-0.0} cent (misurata dal collaudo)");
            }
    }

    /// <summary>
    /// --compatto fedele|ridotto: the live stops written as <see cref="CompactCopy"/> (null = the copies as they are). The two
    /// organs get their own names, to stand side by side in the library and be compared by ear (user, 23 Nov 2026).
    /// </summary>
    public static string? Compact;

    private static string LiveName => OrganName + (Compact == null ? " (completo, dal vivo)" : $" (dal vivo, {Compact})");

    public static int Run(string output, bool pack = false, bool live = false)
    {
        long compactBytes = 0;
        Directory.CreateDirectory(output);
        // keep only the stops that exist, so the console and the organ agree
        var plan = ItalianOrgan.Divisions.Select(d => d with { Stops = d.Stops.Where(s =>
        {
            bool ok = Usable(s.Family);
            if (!ok) Console.WriteLine($"  salto {d.Name} {s.FullName}: nessuna copia in {s.Family}");
            return ok;
        }).ToArray() }).ToArray();
        ItalianOrgan.Divisions = plan;

        var organ = new GoOrgan
        {
            ChurchName = live ? LiveName : OrganName, OrganBuilder = "Ripieno", OrganBuildDate = "2026", HasPedals = true,
            OrganComments = OrganName + ": " + Subtitle + ".",
        };
        foreach (var div in plan)
        {
            organ.Manuals.Add(new GoManual
            {
                Name = div.Name, NumberOfLogicalKeys = div.Keys, NumberOfAccessibleKeys = div.Keys, FirstAccessibleKeyMIDINoteNumber = div.First,
                MIDIInputNumber = div.GoNumber, Displayed = false,
            });
            organ.WindchestGroups.Add(new GoWindchestGroup { Name = div.Name });
        }
        // Espressivo: swell box and tremulant
        organ.Enclosures.Add(new GoEnclosure { Name = "Espressione", AmpMinimumLevel = 25, MIDIInputNumber = 1 });
        organ.Tremulants.Add(new GoTremulant { Name = "Tremolo", Period = 190, AmpModDepth = 14, StartRate = 6, StopRate = 6, Displayed = false });
        organ.WindchestGroups[3].EnclosureRefs.Add(1);
        organ.WindchestGroups[3].TremulantRefs.Add(1);
        organ.Manuals[3].TremulantRefs.Add(1);

        double anchor = FourierOrgan.Level(StopDir("copia-sv"));
        double costaOffset = HandLevels ? 0 : SourceOffset();
        int pipes = 0, borrowed = 0;
        var sampledDirs = new List<string>();
        foreach (var (div, mi) in plan.Select((d, i) => (d, i)))
        {
            var manual = organ.Manuals[mi];
            int last = div.First + div.Keys - 1;
            foreach (var stop in div.Stops)
            {
                string src = StopDir(stop.Family);
                string rel = Path.Combine(Safe(div.Name), Safe(stop.FullName));
                bool sampled = live && SampledInLive.Contains(stop.Family);
                if (sampled) sampledDirs.Add(Path.Combine(output, rel));
                string dest = Path.Combine(output, rel);
                Directory.CreateDirectory(dest);
                var have = new SortedSet<int>();
                // a sample far quieter than the others of its stop is a failed copy (Espressivo Voce celeste, D#6, -51 dBFS: mute in the
                // organ): it counts as missing and is rebuilt from its neighbours like any other missing key
                var peaks = new Dictionary<string, (double Peak, double SustainDb)>();
                foreach (string f in Directory.GetFiles(src, "*.wav").Where(f => !f.Contains("rilascio")))
                {
                    var w = Dsp.ReadWav(f);
                    int from = Math.Min(w.Rate, w.Frames / 2), to = Math.Min(w.Frames, from + w.Rate);
                    double e = 0;
                    foreach (var ch in w.Channels) for (int i = from; i < to; i++) e += ch[i] * (double)ch[i];
                    peaks[f] = (w.Channels.Max(c => c.Max(Math.Abs)), 10 * Math.Log10(e / Math.Max(1, (to - from) * w.Channels.Length) + 1e-20));
                }
                // the sustain of the pipe, the part that sounds while a key is held, against the median of the stop (not the attack peak)
                double medianDb = peaks.Count == 0 ? 0 : peaks.Values.Select(p => p.SustainDb).Order().ElementAt(peaks.Count / 2);
                foreach (string f in Directory.GetFiles(src, "*.wav").Where(f => !f.Contains("rilascio")))
                {
                    int key = int.Parse(Path.GetFileName(f)[..3]);
                    if (peaks[f].Peak < 0.003f) continue;                       // empty placeholder of a short octave
                    if (peaks[f].SustainDb < medianDb - 20) { Console.WriteLine($"    {div.Name} {stop.FullName}: canna {key} troppo debole ({peaks[f].SustainDb:0} dB contro {medianDb:0}), rifatta dai vicini"); continue; }
                    have.Add(key);
                    File.Copy(f, Path.Combine(dest, $"{key:000}.wav"), true);
                    string r = Path.Combine(src, $"{key:000}-rilascio.wav");
                    if (File.Exists(r)) File.Copy(r, Path.Combine(dest, $"{key:000}-rilascio.wav"), true);
                }
                if (have.Count == 0) { Console.WriteLine($"  salto {div.Name} {stop.FullName}: campioni vuoti"); continue; }
                var shift = ShiftOf(stop.Family);
                // Every stop plays on the whole keyboard (user, 22 Nov 2026: «devono suonare tutti i tasti»): the treble stops of the
                // originals (Cornetti, Voce umana, Oboe, Corno inglese... from middle C) get their low keys from the same pipe an
                // octave or two lower by pitch tuning, as the Positivo does
                int first = div.First;
                bool pedalReplica = div.GoNumber == 0 && have.Max() < div.First + 12;   // 12 pipes repeated up the pedalboard
                int count = last - first + 1;
                var rank = new GoRank
                {
                    Name = $"{div.Name} {stop.FullName}", FirstMidiNoteNumber = first, NumberOfLogicalPipes = count, WindchestGroupIndex = mi + 1,
                    HarmonicNumber = Math.Clamp((int)Math.Round(8 * Math.Pow(2, shift(have.Min) / 12.0)), 1, 1024),
                };
                // One copy read for the stop: its level, and its compact writing further down
                var stopCopy = HandLevels && !(live && Compact != null) ? null : CompactCopy.ReadJson(Path.Combine(Work + stop.Family, "copia.json.gz"));
                bool costa = CostaDb.TryGetValue(stop.Family, out double db);
                if (HandLevels)
                {
                    if (costa) rank.Gain = (float)Math.Round(anchor + db - FourierOrgan.Level(dest), 1);
                }
                else
                {
                    // The level the stop had in its own organ (plus the one step between the two organs), against what plays
                    // here: the numbers themselves when live, the WAVs (each stop scaled on its own by `copia`) otherwise
                    double real = TrueLevel(stopCopy!, shift), plays = live && !sampled ? real : FourierOrgan.Level(dest);
                    double gain = Math.Round(real + (costa ? costaOffset : 0) - plays, 1);
                    if (Math.Abs(gain) >= 0.1) rank.Gain = (float)gain;
                    if (costa) Console.WriteLine($"    {div.Name} {stop.FullName}: livello {gain:+0.0;-0.0} dB (a mano era {anchor + db - FourierOrgan.Level(dest):+0.0;-0.0})");
                }
                var measuredPipes = new List<(GoPipe Pipe, int SrcKey, int H, string Path)>();
                // keys given the nearest sample tuned exactly onto them: already on the pure harmonic, but they beat like the others
                var exactPipes = new List<(GoPipe Pipe, int SrcKey, int H, string Path)>();
                // A pedal set of 12 pipes (the short octave of the Serassi pedalboards; its C#, D#, F#, G# samples sound a semitone
                // from their key) used to be repeated every octave, which came out as «one octave, then it starts again» with a few
                // wrong notes (user, 22 Nov 2026: «va suonare tutta la tastiera regolare»). Now each sample's real pitch is measured and
                // every key takes the sample nearest to its pitch, tuned exactly onto the key: a regular chromatic keyboard.
                var regular = new List<(int Key, double Dev, double Hz)>();
                // the same for any other stop that lacks keys (treble stops, short ranks): a key with no sample within two semitones
                bool lacks = Enumerable.Range(first, last - first + 1).Any(k => !have.Contains(k) && have.Min(h => Math.Abs(h - k)) > 2);
                if (pedalReplica || lacks)
                    foreach (int s in have)
                    {
                        int hs = Math.Clamp((int)Math.Round(8 * Math.Pow(2, shift(s) / 12.0)), 1, 1024);
                        double expected = PitchCalc.MidiToFrequency(s) * hs / 8.0;
                        double? hz = Detector.Detect(Path.Combine(dest, $"{s:000}.wav"), expected, 150);
                        if (hz is > 0) regular.Add((s, 1200 * Math.Log2(hz.Value / expected), hz.Value));
                    }
                bool regularKeys = regular.Count >= 3;
                for (int key = first; key <= last; key++)
                {
                    int srcKey = key, tuning = 0; double extra = 0;
                    bool farMissing = !have.Contains(key) && have.Min(h => Math.Abs(h - key)) > 2;
                    if (regularKeys && (pedalReplica || farMissing))
                    {
                        // the harmonic number of the key: the one of the nearest sample's key (the stop's footage at that end)
                        int edge = have.OrderBy(k => Math.Abs(k - key)).First();
                        int hKey = pedalReplica ? rank.HarmonicNumber : Math.Clamp((int)Math.Round(8 * Math.Pow(2, shift(edge) / 12.0)), 1, 1024);
                        double target = PitchCalc.MidiToFrequency(key) * hKey / 8.0;
                        var best = regular.MinBy(c => Math.Abs(Math.Log2(target / c.Hz)));
                        var rp = new GoPipe { PipeNumber = key - first + 1, SamplePath = Path.Combine(rel, $"{best.Key:000}.wav"), LoadRelease = false,
                            // the pipe sounds as the file really does plus its PitchTuning: the whole distance from the file's pitch to the key's
                            PitchTuning = (float)Math.Round(1200 * Math.Log2(target / best.Hz), 1) };
                        if (hKey != rank.HarmonicNumber) rp.HarmonicNumber = hKey;
                        if (File.Exists(Path.Combine(dest, $"{best.Key:000}-rilascio.wav")))
                            rp.Releases.Add(new GoPipeRelease { SamplePath = Path.Combine(rel, $"{best.Key:000}-rilascio.wav") });
                        rank.Pipes.Add(rp);
                        exactPipes.Add((rp, best.Key, hKey, ""));
                        borrowed++;
                        pipes++;
                        continue;
                    }
                    if (pedalReplica) { srcKey = div.First + (key - div.First) % 12; extra = 12 * ((key - div.First) / 12); }
                    else if (!have.Contains(key))
                    {
                        int near = have.OrderBy(k => Math.Abs(k - key)).First();
                        if (Math.Abs(near - key) <= 2) { srcKey = near; tuning = 100 * (key - near); borrowed++; }
                        else if (key < have.Min)
                        {
                            // keys below the lowest sample (the Positivo starts at C3, the other keyboards at C2): the same pipe
                            // an octave (or two) lower, by pitch tuning, so every keyboard has the same keys (user, 22 Nov 2026)
                            int octaves = (have.Min - key + 11) / 12;
                            int lowest = key + 12 * octaves;
                            if (have.Contains(lowest)) { srcKey = lowest; tuning = -1200 * octaves; borrowed++; }
                            else srcKey = -1;
                        }
                        else if (key > have.Max)
                        {
                            // keys above the highest sample: the same pipe an octave (or two) higher
                            int octaves = (key - have.Max + 11) / 12;
                            int highest = key - 12 * octaves;
                            if (have.Contains(highest)) { srcKey = highest; tuning = 1200 * octaves; borrowed++; }
                            else srcKey = -1;
                        }
                        else srcKey = -1;
                    }
                    var pipe = new GoPipe { PipeNumber = key - first + 1 };
                    if (srcKey < 0 || !have.Contains(srcKey)) { pipe.SamplePath = "DUMMY"; rank.Pipes.Add(pipe); continue; }
                    pipe.SamplePath = Path.Combine(rel, $"{srcKey:000}.wav");
                    pipe.LoadRelease = false;
                    if (File.Exists(Path.Combine(dest, $"{srcKey:000}-rilascio.wav")))
                        pipe.Releases.Add(new GoPipeRelease { SamplePath = Path.Combine(rel, $"{srcKey:000}-rilascio.wav") });
                    pipe.PitchTuning = tuning;
                    int h = Math.Clamp((int)Math.Round(8 * Math.Pow(2, (shift(srcKey) + extra) / 12.0)), 1, 1024);
                    if (h != rank.HarmonicNumber) pipe.HarmonicNumber = h;
                    rank.Pipes.Add(pipe);
                    measuredPipes.Add((pipe, srcKey, (int)Math.Round(8 * Math.Pow(2, shift(srcKey) / 12.0)), Path.Combine(dest, $"{srcKey:000}.wav")));
                    pipes++;
                }
                TunePipes(rank, measuredPipes);
                ApplyFixes(rank, live && !sampled);
                TunePure(rank, measuredPipes, shift);
                TuneBeat(rank, stop, [.. measuredPipes, .. exactPipes]);
                if (live && !sampled)
                {
                    // Played from the numbers of the stop's copy, no WAV (LiveStops): «<stop>\<folder of the copy>\NNN.vivo», NNN = the note
                    // that SOUNDS (key + the shift given to `copia --trasponi`); the copy itself sits beside the stop's folder. The
                    // pitch tuning measured above from the WAV stays: it is the same numbers.
                    string inner = Path.GetFileName(src);
                    string copyFile = Path.Combine(Work + stop.Family, "copia.json.gz");
                    if (Compact == null) File.Copy(copyFile, Path.Combine(dest, "copia.json.gz"), true);
                    else
                    {
                        string line = Compacting.Write(stopCopy!, Path.Combine(dest, CompactCopy.FileName),
                            Compact == "ridotto" ? CompactOptions.Reduced : CompactOptions.Faithful, new FileInfo(copyFile).Length);
                        Console.WriteLine("    " + line);
                        compactBytes += new FileInfo(Path.Combine(dest, CompactCopy.FileName)).Length;
                    }
                    var copied = CopiedKeys(src);
                    foreach (var pipe in rank.Pipes.Where(p => !p.IsDummy))
                    {
                        int srcKey = int.Parse(Path.GetFileNameWithoutExtension(pipe.SamplePath));
                        pipe.SamplePath = Path.Combine(rel, inner, LivePipe(srcKey, shift, copied));
                        pipe.Releases.Clear();
                        pipe.LoadRelease = false;
                    }
                }
                organ.Ranks.Add(rank);
                var goStop = new GoStop { Name = stop.FullName, NumberOfAccessiblePipes = count, Displayed = false };
                goStop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count, PipeCount = count, FirstAccessibleKeyNumber = first - div.First + 1 });
                manual.Stops.Add(goStop);
                Console.WriteLine($"  {div.Name,-13} {stop.FullName,-22} tasti {first}-{last}, {have.Count} campioni{(rank.Gain != 0 ? $", livello {rank.Gain:+0.0;-0.0} dB" : "")}");
            }
        }
        AddCouplers(organ);
        Blower.Add(organ, output);
        organ.Panels.Add(ConsoleArt.Build(organ, output));
        string path = Path.Combine(output, (live ? LiveName : OrganName) + ".organ");
        if (compactBytes > 0) Console.WriteLine($"Registri dal vivo compatti ({Compact}): {compactBytes / 1048576.0:0.0} MB in tutto.");
        new OdfWriter().Write(organ, path);
        if (live)
            // nothing is read from the stops' WAVs (they only served to measure the pitch above); the blower is the one recording
            foreach (string wav in Directory.GetFiles(output, "*.wav", SearchOption.AllDirectories).Where(w => !w.Contains(Blower.Folder) && !sampledDirs.Any(d => w.StartsWith(d, StringComparison.OrdinalIgnoreCase))))
                File.Delete(wav);
        Console.WriteLine($"Scritto {path}: {organ.Manuals.Sum(m => m.Stops.Count)} registri, {pipes} canne, {borrowed} prese dal tasto vicino.");
        // The .organ stays a working file in the work folder. The .ripienoSintesi (the whole folder in one file, opened only by
        // Ripieno: a bare .organ could be loaded by GrandOrgue) is made only when asked: it takes minutes and gigabytes.
        if (pack)
        {
            string shipped = Path.Combine(Path.GetDirectoryName(output.TrimEnd(Path.DirectorySeparatorChar))!, OrganName + SynthesizedOrgan.Extension);
            SynthesizedOrgan.Pack(output, shipped);
            Console.WriteLine($"Scritto {shipped}: {new FileInfo(shipped).Length / 1048576.0:0} MB, da importare in Ripieno.");
        }
        return 0;
    }
}
