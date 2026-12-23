using System.Globalization;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>
/// Does a simulated microphone sound like the real one? The organ is loaded with the closest microphone real and the
/// others simulated; the loader then plays pipes of the real one through each simulation and measures them as it
/// measured the real recordings of that microphone (sustained level per octave, release decay per octave). Faithful =
/// within 3 dB from 125 Hz to 4 kHz and within 20% on the decays.
/// </summary>
internal static class MicCheck
{
    public static void Run(OrganRig rig, Report report)
    {
        Console.WriteLine("Microfoni simulati contro veri…");
        var simulation = rig.Loaded.MicrophoneSimulation;
        if (simulation == null)
        {
            report.Add(Verdict.Fail, "microfoni", "nessun microfono simulato: set con un solo microfono, o profilo non misurabile");
            return;
        }
        var checks = simulation.Checks;
        if (checks.Count == 0)
        {
            report.Add(Verdict.Fail, "microfoni", $"simulati {string.Join(", ", simulation.Targets)} ma nessuna canna confrontabile col vero (file dei microfoni veri mancanti?)");
            return;
        }

        var ci = CultureInfo.InvariantCulture;
        var octaves = PerspectiveAnalyzer.OctaveCentres.Take(checks[0].OctaveDb.Length).Select(Hz).ToList();
        var lines = new List<string>
        {
            $"Sorgente: {simulation.Source} (vero). {simulation.Description}",
            "",
            "| Microfono | canne | " + string.Join(" | ", octaves.Select(o => "timbro " + o)) + " | " + string.Join(" | ", octaves.Select(o => "coda " + o)) + " | esito |",
            "|---|---|" + string.Concat(Enumerable.Repeat("---|", octaves.Count * 2)) + "---|",
        };
        foreach (var c in checks)
            lines.Add($"| {c.Label} | {c.Pipes} | "
                + string.Join(" | ", c.OctaveDb.Select(v => double.IsNaN(v) ? "-" : v.ToString("+0.0;-0.0", ci) + " dB")) + " | "
                + string.Join(" | ", c.DecayRatio.Select(v => double.IsNaN(v) ? "-" : "x" + v.ToString("0.00", ci))) + " | "
                + (c.Faithful ? "fedele" : "si discosta") + " |");
        lines.Add("");
        foreach (var c in checks.Where(c => c.RoomDb != null))
            lines.Add($"Sala sola {c.Label} (50-150 ms dopo lo stacco, simulato meno vero): " + string.Join(", ", c.RoomDb!.Select((v, i) => octaves[i] + " " + (double.IsNaN(v) ? "-" : v.ToString("+0.0;-0.0", ci)))));
        lines.Add("");
        foreach (var c in checks.Where(c => c.OctaveSpreadDb != null))
            lines.Add($"Media di {c.Seeds} rumori di sala diversi per {c.Label}; scarto del timbro tra un rumore e l'altro: " + string.Join(", ", c.OctaveSpreadDb!.Select((v, i) => octaves[i] + " " + (double.IsNaN(v) ? "-" : v.ToString("0.0", ci)))) + " dB");
        lines.Add("");
        lines.Add("Timbro: livello del simulato meno il vero, per ottava. Coda: durata del rilascio simulato diviso il vero (x1.00 = uguale).");
        if (simulation.Mix is { } mix)
        {
            string Row(string name, double[] db) => $"| {name} | " + string.Join(" | ", db.Take(octaves.Count).Select(v => double.IsNaN(v) ? "-" : v.ToString("+0.0;-0.0", ci) + " dB")) + " |";
            lines.Add("");
            lines.Add($"Tutti insieme, come si suona ({mix.Pipes} canne): {simulation.Source} vero più i simulati, contro {simulation.Source} più i veri.");
            lines.Add("");
            lines.Add("| | " + string.Join(" | ", octaves) + " |");
            lines.Add("|---|" + string.Concat(Enumerable.Repeat("---|", octaves.Count)));
            lines.Add(Row("miscela simulata meno la vera", mix.MixDb));
            lines.Add(Row("veri insieme, sulla somma delle potenze", mix.RealTogetherDb));
            lines.Add(Row("simulati insieme, sulla somma delle potenze", mix.SimTogetherDb));
            string[] thirds = ["canne gravi", "canne medie", "canne acute"];
            foreach (var region in mix.Regions)
                lines.Add(Row($"miscela simulata meno la vera, {thirds[region.Third]} ({region.Pipes})", region.MixDb));
            lines.Add("");
            lines.Add("Somma delle potenze: 0 dB = i microfoni si sommano come suoni diversi; sopra = in fase (si rinforzano); sotto = si cancellano.");
            lines.Add("Canne gravi, medie, acute: il terzo basso, centrale e alto di ogni registro. Se alla stessa ottava le righe vanno in versi opposti, un solo equalizzatore per tutto l'organo non basta: il timbro va corretto lungo la tastiera.");
        }
        report.Text("Microfoni simulati contro veri", lines);
        report.Section("mix", simulation.Mix);
        report.Section("microphones", new
        {
            source = simulation.Source,
            description = simulation.Description,
            octaveHz = PerspectiveAnalyzer.OctaveCentres,
            checks = checks.Select(c => new { c.Label, c.Pipes, c.OctaveDb, c.DecayRatio, c.Faithful }),
        });
        foreach (var c in checks)
            report.Add(c.Faithful ? Verdict.Ok : Verdict.Fail, "microfoni", $"{c.Label} simulato {(c.Faithful ? "fedele al vero" : "si discosta dal vero")} ({Worst(c)})");
    }

    /// <summary>
    /// The invented microphones (<see cref="InventedMicrophones"/>) on a set that has the real ones: for each real
    /// microphone beyond the closest, the one the recipe invents for its place (Diffuso, Distante, Posteriore) is built
    /// from the closest one alone, as if the others were not there, then compared with it. An invented microphone cannot
    /// be a given real one: what is read is how far its timbre (the level difference taken out: the real ones differ
    /// among themselves) and its tails are from what a real one hears.
    /// </summary>
    public static void RunFar(OrganRig rig, Report report)
    {
        Console.WriteLine("Microfoni inventati dal microfono vicino contro i veri dello stesso posto…");
        var profile = rig.Loaded.Perspectives;
        var source = profile?.All.Measures.FirstOrDefault(m => m.Label == profile.Reference);
        if (profile == null || source == null)
        {
            RunInventedAlone(rig, report);
            return;
        }
        var groups = PerspectiveFinder.Find(rig.Loaded.Odf, rig.Ranks);
        var ordered = PerspectiveFinder.ClosestFirst(groups);
        var kinds = PerspectiveFinder.KindsOf(ordered);
        int KindOf(string label) => ordered.IndexOf(label) is >= 0 and var at ? kinds[at] : PerspectiveFinder.Direct;
        var from = InventedMicrophones.Of(KindOf(source.Label));
        var PipeOf = LoadedPipes(rig);

        var ci = CultureInfo.InvariantCulture;
        var octaves = PerspectiveAnalyzer.OctaveCentres.Select(Hz).ToList();
        string Share(PerspectiveMeasure m) => double.IsNaN(m.ReverberantShare) ? "-" : (m.ReverberantShare * 100).ToString("0", ci) + "%";
        var lines = new List<string>
        {
            $"Sorgente: {source.Label} (vero, il più vicino, al posto «{from.Name}»: sala {Share(source)} del suono, decadimento {source.DecaySeconds.ToString("0.00", ci)} s).",
            "",
            "| inventato | contro | canne | livello | " + string.Join(" | ", octaves.Select(o => "timbro " + o)) + " | " + string.Join(" | ", octaves.Select(o => "coda " + o)) + " | esito |",
            "|---|---|---|---|" + string.Concat(Enumerable.Repeat("---|", octaves.Count * 2)) + "---|",
        };
        var rooms = new List<string>();
        int compared = 0;
        foreach (string target in profile.Labels.Where(l => l != source.Label && KindOf(l) > from.Kind))
        {
            var to = InventedMicrophones.Of(KindOf(target));
            var asTarget = MicrophoneSimulator.InventAs(source, from, to, target, rig.Ranks);
            rooms.Add(asTarget.Description);
            if (PerspectiveAnalyzer.Check(asTarget, groups, rig.Ranks, PipeOf).FirstOrDefault() is not { } c) continue;
            compared++;
            // The level of an invented microphone is a choice (and a slider in the player): the timbre is read without it
            var heard = c.OctaveDb.Take(6).Where(v => !double.IsNaN(v)).ToList();
            double level = heard.Count == 0 ? 0 : heard.Average();
            var shape = c.OctaveDb.Select(v => v - level).ToArray();
            var aligned = c with { OctaveDb = shape };
            var real = profile.All.Measures.FirstOrDefault(m => m.Label == target);
            lines.Add($"| {to.Name} | {target} | {c.Pipes} | {level.ToString("+0.0;-0.0", ci)} dB | "
                + string.Join(" | ", shape.Select(v => double.IsNaN(v) ? "-" : v.ToString("+0.0;-0.0", ci) + " dB")) + " | "
                + string.Join(" | ", c.DecayRatio.Select(v => double.IsNaN(v) ? "-" : "x" + v.ToString("0.00", ci))) + " | "
                + (aligned.Faithful ? "come un vero" : "si discosta") + " |");
            if (real != null)
                rooms.Add($"{target} vero: livello {real.LevelDb.ToString("+0.0;-0.0", ci)} dB sul vicino, ritardo {real.DelayMs.ToString("0", ci)} ms, sala {Share(real)} del suono, decadimento {real.DecaySeconds.ToString("0.00", ci)} s, stereo {real.StereoCorrelation.ToString("0.00", ci)}"
                    + (c.RoomDb == null ? "" : $"; sala sola del «{to.Name}» meno la sua (50-150 ms dopo lo stacco): " + string.Join(", ", c.RoomDb.Select((v, i) => octaves[i] + " " + (double.IsNaN(v) ? "-" : (v - level).ToString("+0.0;-0.0", ci))))));
            report.Add(aligned.Faithful ? Verdict.Ok : Verdict.Warn, "lontano", $"«{to.Name}» inventato contro {target} vero: {(aligned.Faithful ? "timbro e code come un microfono vero" : "si discosta")} (livello {level.ToString("+0.0;-0.0", ci)} dB, {Worst(aligned)})");
        }
        if (compared == 0)
        {
            report.Add(Verdict.Fail, "lontano", "nessuna canna confrontabile: i microfoni lontani veri non sono in memoria");
            return;
        }
        lines.Add("");
        lines.AddRange(rooms);
        lines.Add("");
        lines.Add("Livello: l'inventato meno il vero, media 125 Hz-4 kHz. Timbro: lo stesso per ottava, tolto il livello. Coda: durata del rilascio dell'inventato diviso il vero.");
        report.Text("Microfoni inventati contro i veri dello stesso posto", lines);
    }

    /// <summary>
    /// On a set recorded with one microphone there is no real far one to compare with: each invented microphone is
    /// played alone from pipes of the real one and measured against that same real one, as the recipe was measured on
    /// the surround sets (level, timbre and release decay per octave). What comes out must be the recipe's own numbers
    /// (<see cref="InventedMicrophones.All"/>): the check that the simulator builds what the recipe asks.
    /// </summary>
    private static void RunInventedAlone(OrganRig rig, Report report)
    {
        Console.WriteLine("Set a un microfono: ogni inventato misurato contro il microfono vero e confrontato con la ricetta…");
        var source = PerspectiveAnalyzer.MeasureSingle(rig.Loaded.Sound, rig.Ranks);
        if (source == null)
        {
            report.Add(Verdict.Fail, "lontano", "nessuna canna misurabile del microfono vero");
            return;
        }
        var ci = CultureInfo.InvariantCulture;
        var octaves = PerspectiveAnalyzer.OctaveCentres;
        // The real microphone stands for the «real target» too: what is read is the invented one against its own source
        var groups = rig.Ranks.Ranks.Select((r, i) => new PerspectiveGroup(r.Rank.Name, false, [new PerspectiveMember(i, source.Label)])).ToList();
        var PipeOf = LoadedPipes(rig);
        string Db(double v) => double.IsNaN(v) ? "-" : v.ToString("+0.0;-0.0", ci);
        string X(double v) => double.IsNaN(v) ? "-" : "x" + v.ToString("0.00", ci);
        var lines = new List<string>
        {
            $"Microfono vero: sala {(double.IsNaN(source.ReverberantShare) ? "-" : (source.ReverberantShare * 100).ToString("0", ci) + "%")} del suono, decadimento {source.DecaySeconds.ToString("0.00", ci)} s, stereo {source.StereoCorrelation.ToString("0.00", ci)}; code per ottava " + string.Join(", ", source.OctaveDecaySeconds.Select((d, o) => $"{Hz(octaves[o])} {d.ToString("0.00", ci)} s")) + ".",
            "",
            "| inventato | canne | livello (ricetta) | " + string.Join(" | ", octaves.Select(o => "timbro " + Hz(o))) + " | " + string.Join(" | ", octaves.Select(o => "coda " + Hz(o) + " (ricetta)")) + " | esito |",
            "|---|---|---|" + string.Concat(Enumerable.Repeat("---|", octaves.Length * 2)) + "---|",
        };
        var said = new List<string>();
        SimulationCheck? Heard(MicrophoneRecipe recipe)
        {
            var alone = MicrophoneSimulator.InventAs(source, InventedMicrophones.Direct, recipe, source.Label, rig.Ranks);
            if (recipe.Kind != PerspectiveFinder.Direct) said.Add(alone.Description.Replace($"microfono {source.Label} simulato", $"microfono {recipe.Name} inventato", StringComparison.Ordinal));
            return PerspectiveAnalyzer.Check(alone, groups, rig.Ranks, PipeOf).FirstOrDefault();
        }
        // The control: the «direct» recipe is a plain late copy with no room, yet the measure does not read it at 0 dB in
        // the octaves the pipes hardly have (7 Dec 2026, Pibrac: +9 dB at 4 kHz, +5 at 8 kHz, while the burst of the direct
        // part is flat within 1 dB there). Every invented microphone is read against it, so what is left is the recipe
        var control = Heard(InventedMicrophones.Direct);
        if (control == null)
        {
            report.Add(Verdict.Fail, "lontano", "nessuna canna confrontabile");
            return;
        }
        lines.Insert(1, "Controllo (copia senza sala attraverso la stessa misura, tolta da ogni riga): timbro " + string.Join(", ", control.OctaveDb.Select((v, o) => $"{Hz(octaves[o])} {Db(v)}")) + " dB.");
        foreach (var recipe in InventedMicrophones.All)
        {
            if (Heard(recipe) is not { } raw)
            {
                report.Add(Verdict.Fail, "lontano", $"«{recipe.Name}»: nessuna canna confrontabile");
                continue;
            }
            var c = raw with { OctaveDb = raw.OctaveDb.Select((v, o) => v - control.OctaveDb[o]).ToArray(), DecayRatio = raw.DecayRatio.Select((v, o) => v / control.DecayRatio[o]).ToArray() };
            var heard = c.OctaveDb.Take(4).Where(v => !double.IsNaN(v)).ToList();   // 125 Hz-1 kHz: where the recipe's timbre is flat
            double level = heard.Count == 0 ? double.NaN : heard.Average();
            var shape = c.OctaveDb.Select(v => v - level).ToArray();
            var wanted = InventedMicrophones.DecayRatios(source, InventedMicrophones.Direct, recipe);
            // Against the recipe: the highs within 3 dB, the tails within 20% (the same bounds as a simulated microphone against its real one)
            bool timbre = Enumerable.Range(0, 6).All(o => double.IsNaN(shape[o]) || Math.Abs(shape[o] - InventedMicrophones.Highs(recipe, octaves[o])) <= 3);
            bool tails = Enumerable.Range(0, 6).All(o => double.IsNaN(c.DecayRatio[o]) || Math.Abs(c.DecayRatio[o] / wanted[o] - 1) <= 0.2);
            bool loud = double.IsNaN(level) || Math.Abs(level - recipe.LevelDb) <= 3;
            bool ok = timbre && tails && loud;
            lines.Add($"| {recipe.Name} | {c.Pipes} | {Db(level)} dB ({Db(recipe.LevelDb)}) | "
                + string.Join(" | ", shape.Select((v, o) => $"{Db(v)} ({Db(InventedMicrophones.Highs(recipe, octaves[o]))})")) + " | "
                + string.Join(" | ", c.DecayRatio.Select((v, o) => $"{X(v)} ({X(wanted[o])})")) + " | "
                + (ok ? "come la ricetta" : "si discosta") + " |");
            report.Add(ok ? Verdict.Ok : Verdict.Warn, "lontano", $"«{recipe.Name}» inventato: {(ok ? "livello, timbro e code come la ricetta" : "si discosta dalla ricetta" + (loud ? "" : ", livello") + (timbre ? "" : ", timbro") + (tails ? "" : ", code"))} (livello {Db(level)} dB)");
        }
        lines.Add("");
        lines.AddRange(said);
        lines.Add("");
        lines.Add("Ogni inventato da solo contro il microfono vero; tra parentesi il numero della ricetta (InventedMicrophones). Livello: media 125 Hz-1 kHz. Timbro: per ottava, tolto il livello. Coda: durata del rilascio dell'inventato diviso quella del vero.");
        report.Text("Microfoni inventati contro la ricetta", lines);
    }

    /// <summary>
    /// The recipe for inventing the microphones a set lacks (7 Dec 2026, user: «ricavare anche gli altri da uno solo»):
    /// a set loaded with every microphone real, each one measured against the closest (the reference of
    /// <see cref="PerspectiveAnalyzer.Analyze"/>): level, delay, stereo width, timbre per third of an octave, release
    /// decay per octave, share and colour of the room, by family of stops and along the compass. Numbers only, written to
    /// ricetta-microfoni.json beside the report: no audio and no response of the set leaves it.
    /// </summary>
    public static void RunRecipe(OrganRig rig, Report report, string folder)
    {
        Console.WriteLine("Ricetta dei microfoni: ogni microfono vero contro il più vicino…");
        var profile = rig.Loaded.Perspectives;
        if (profile == null)
        {
            report.Add(Verdict.Fail, "ricetta", "serve un set con più microfoni, tutti caricati veri");
            return;
        }
        var ci = CultureInfo.InvariantCulture;
        var octaves = PerspectiveAnalyzer.OctaveCentres;
        string Db(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "-" : (Math.Round(v, 1) + 0.0).ToString("+0.0;-0.0;0.0", ci);
        static double Ratio(double a, double b) => a > 0 && b > 0 ? 10 * Math.Log10(a / b) : double.NaN;
        static double Clean(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Round(v, 3);
        static double[]? CleanAll(IEnumerable<double>? v) => v?.Select(Clean).ToArray();
        // The sustained timbre on octave centres, from the third-octave bands
        double[] OctaveEq(PerspectiveMeasure m) => octaves.Select(hz => m.EqDb[PerspectiveAnalyzer.BandOf(hz)]).ToArray();
        // Room against sustained sound per octave: how much of each octave is room, for this microphone
        double[] RoomToSustain(PerspectiveMeasure m) => m.RoomOctaves == null || m.SustainOctaves == null
            ? octaves.Select(_ => double.NaN).ToArray()
            : octaves.Select((_, b) => b < m.RoomOctaves.Length && b < m.SustainOctaves.Length ? Ratio(m.RoomOctaves[b], m.SustainOctaves[b]) : double.NaN).ToArray();

        // Level along the compass: the measured pipes of every rank, by third of the rank (bass, middle, treble)
        var groups = PerspectiveFinder.Find(rig.Loaded.Odf, rig.Ranks);
        var labelOf = groups.SelectMany(g => g.Members).ToDictionary(m => m.RankIndex, m => m.Label);
        var thirds = profile.Labels.ToDictionary(l => l, _ => new[] { new List<double>(), new List<double>(), new List<double>() });
        foreach (var (rank, levels) in profile.RankLevels)
        {
            if (!labelOf.TryGetValue(rank, out var label) || !thirds.TryGetValue(label, out var lists)) continue;
            int count = rig.Ranks.Ranks[rank].Rank.Pipes.Count;
            foreach (var p in levels)
                lists[Math.Clamp(3 * p.Pipe / Math.Max(1, count), 0, 2)].Add(p.Db);
        }
        static double Median(List<double> v) { if (v.Count == 0) return double.NaN; var s = v.OrderBy(x => x).ToList(); return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }

        var lines = new List<string>
        {
            $"Riferimento: {profile.Reference} (il microfono che sente meno sala). Registri misurati con tutti i microfoni: {profile.Groups}.",
        };
        foreach (var family in profile.Families.Prepend(profile.All))
        {
            lines.Add("");
            lines.Add($"**{family.Name}** ({family.Groups} registri)");
            lines.Add("");
            lines.Add("| Microfono | canne | livello | ritardo | stereo | sala | decadimento | " + string.Join(" | ", octaves.Select(o => "timbro " + Hz(o))) + " | " + string.Join(" | ", octaves.Select(o => "coda " + Hz(o))) + " | " + string.Join(" | ", octaves.Select(o => "sala/tenuto " + Hz(o))) + " |");
            lines.Add("|---|---|---|---|---|---|---|" + string.Concat(Enumerable.Repeat("---|", octaves.Length * 3)));
            foreach (var m in family.Measures)
                lines.Add($"| {m.Label}{(m.Label == profile.Reference ? " (rif.)" : "")} | {m.Pipes} | {Db(m.LevelDb)} dB | {m.DelayMs.ToString("0.0", ci)} ms{(m.DelayReliable ? "" : " ?")} | {m.StereoCorrelation.ToString("0.00", ci)} | "
                    + $"{(double.IsNaN(m.ReverberantShare) ? "-" : (m.ReverberantShare * 100).ToString("0", ci) + "%")} | {m.DecaySeconds.ToString("0.00", ci)} s | "
                    + string.Join(" | ", OctaveEq(m).Select(v => Db(v))) + " | "
                    + string.Join(" | ", m.OctaveDecaySeconds.Select(v => double.IsNaN(v) ? "-" : v.ToString("0.00", ci) + " s")) + " | "
                    + string.Join(" | ", RoomToSustain(m).Select(v => Db(v))) + " |");
        }
        lines.Add("");
        lines.Add("**Lungo la tastiera** (livello contro il riferimento, mediana delle canne misurate di ogni registro)");
        lines.Add("");
        lines.Add("| Microfono | gravi | medie | acute |");
        lines.Add("|---|---|---|---|");
        foreach (var label in profile.Labels)
            lines.Add($"| {label} | " + string.Join(" | ", thirds[label].Select(l => Db(Median(l)) + $" dB ({l.Count})")) + " |");
        lines.Add("");
        lines.Add("Livello e timbro: contro il riferimento (timbro tolto il livello). Coda: durata del rilascio per ottava. Sala/tenuto: potenza della sala 50-150 ms dopo lo stacco meno quella del suono tenuto, per ottava.");
        report.Text("Ricetta dei microfoni", lines);

        var recipe = new
        {
            organ = Path.GetFileNameWithoutExtension(rig.Loaded.Odf.ChurchName is { Length: > 0 } church ? church : "organo"),
            reference = profile.Reference,
            microphones = profile.Labels,
            stopsMeasured = profile.Groups,
            octaveHz = octaves,
            thirdOctaveHz = PerspectiveAnalyzer.BandCentres,
            families = profile.Families.Prepend(profile.All).Select(f => new
            {
                name = f.Name,
                stops = f.Groups,
                microphones = f.Measures.Select(m => new
                {
                    label = m.Label,
                    pipes = m.Pipes,
                    levelDb = Clean(m.LevelDb),
                    delayMs = Clean(m.DelayMs),
                    delayReliable = m.DelayReliable,
                    stereoCorrelation = Clean(m.StereoCorrelation),
                    roomDb = Clean(m.RoomDb),
                    reverberantShare = Clean(m.ReverberantShare),
                    decaySeconds = Clean(m.DecaySeconds),
                    octaveDecaySeconds = CleanAll(m.OctaveDecaySeconds),
                    thirdOctaveEqDb = CleanAll(m.EqDb),
                    roomToSustainDb = CleanAll(RoomToSustain(m)),
                }),
            }),
            compass = profile.Labels.Select(l => new { label = l, bassDb = Clean(Median(thirds[l][0])), middleDb = Clean(Median(thirds[l][1])), trebleDb = Clean(Median(thirds[l][2])), pipes = thirds[l].Select(x => x.Count) }),
        };
        string path = Path.Combine(folder, "ricetta-microfoni.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(recipe, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Ricetta scritta: " + path);
        report.Add(Verdict.Ok, "ricetta", $"{profile.Labels.Count} microfoni misurati contro {profile.Reference}: {path}");
    }

    /// <summary>The pipes in memory by rank and place in the rank, as <see cref="PerspectiveAnalyzer.Check"/> asks for them.</summary>
    private static Func<int, int, PipeSound?> LoadedPipes(OrganRig rig) => (rank, pipe) =>
    {
        int index = rig.Ranks.Ranks[rank].FirstGlobalPipe + pipe;
        var pipes = rig.Loaded.Sound.Pipes;
        return (uint)index < (uint)pipes.Length ? pipes[index] : null;
    };

    /// <summary>The largest deviations, for the verdict line.</summary>
    private static string Worst(SimulationCheck c)
    {
        var ci = CultureInfo.InvariantCulture;
        int o = Enumerable.Range(0, c.OctaveDb.Length).Where(i => !double.IsNaN(c.OctaveDb[i])).DefaultIfEmpty(0).MaxBy(i => Math.Abs(c.OctaveDb[i]));
        int d = Enumerable.Range(0, c.DecayRatio.Length).Where(i => !double.IsNaN(c.DecayRatio[i])).DefaultIfEmpty(0).MaxBy(i => Math.Abs(Math.Log(c.DecayRatio[i])));
        return $"timbro {c.OctaveDb[o].ToString("+0.0;-0.0", ci)} dB a {Hz(PerspectiveAnalyzer.OctaveCentres[o])}, "
            + (double.IsNaN(c.DecayRatio[d]) ? "code non misurate" : $"coda x{c.DecayRatio[d].ToString("0.00", ci)} a {Hz(PerspectiveAnalyzer.OctaveCentres[d])}");
    }

    private static string Hz(double hz) => hz >= 1000 ? (hz / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " kHz" : hz.ToString("0", CultureInfo.InvariantCulture) + " Hz";
}
