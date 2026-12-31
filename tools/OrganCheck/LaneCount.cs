using System.Globalization;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>
/// `corsie`: how many lanes an organ would make if the wind's pitch were applied once on a lane per windchest instead
/// of on every voice (the trial of 30 Dec 2026, native/ripieno-audio/src/lane_trial.rs; nothing of it is in the
/// engine). It only counts, on the organ as loaded: nothing is played.
/// A lane holds the pipes that get the same pitch from the wind: the same windchest (its tremulants), and on an organ
/// with its own wind the same compartment and the same share of the pitch (<see cref="OrganWind"/>).
/// A pipe can join a lane only if without the wind it copies its frames: 0 cents with the tuning in use (the same sum
/// the keys make, keys.rs: the pipe's cents, «Come registrato» through <see cref="RecordedPitch"/>, the temperament)
/// and a sample at the organ's rate. The others are filtered one by one as today, unless baked at the load.
/// The second table (31 Dec 2026) counts another way for those others, not in the engine: the cents rounded to a step,
/// and one lane for every rounded value on top of the wind's - no baking, a tuning changed at once.
/// </summary>
internal static class LaneCount
{
    public static void Run(OrganRig rig, CheckOptions o, Report report)
    {
        var sound = rig.Loaded.Sound;
        var inv = CultureInfo.InvariantCulture;
        var sampled = Enumerable.Range(0, sound.Pipes.Length).Where(i => sound.Pipes[i] is { Live: null, Attacks.Length: > 0 }).ToArray();
        var lines = new List<string>();
        if (sampled.Length == 0)
        {
            report.Text("Corsie", ["- Nessuna canna campionata."]);
            return;
        }
        // The organ's rate: the one most of its samples have (the engine plays at it, EngineRates)
        int rate = Baking.Rate(sound);
        int otherRate = sampled.Count(i => sound.Pipes[i]!.Attacks[0].Sample.SampleRate != rate);
        var wind = sound.Wind;
        (int Chest, int Compartment, float Share) LaneOf(int i) =>
            (sound.Pipes[i]!.Windchest, wind != null && i < wind.CompartmentOfPipe.Length ? wind.CompartmentOfPipe[i] : -1, wind != null && i < wind.PitchShareOfPipe.Length ? wind.PitchShareOfPipe[i] : 1f);
        lines.Add($"- Canne campionate {sampled.Length}, somieri {sound.WindchestCount}, frequenza dell'organo {rate} Hz" + (otherRate > 0 ? $", {otherRate} canne a un'altra frequenza (sempre filtrate)" : ""));
        lines.Add(wind == null ? "- Vento: classico, ogni canna segue tutta l'altezza del suo somiere"
            : $"- Vento: quello dell'organo; quote d'altezza diverse fra le canne: {string.Join(", ", sampled.GroupBy(i => LaneOf(i).Share).OrderBy(g => g.Key).Select(g => string.Create(inv, $"{g.Key:0.###} ({g.Count()} canne)")))}");

        // The organ as it is, as recorded, and the first temperament of the list that moves a note (any does for this count)
        var tunings = new List<Temperament> { Temperaments.Original, Temperaments.Recorded };
        if (Temperaments.All.FirstOrDefault(t => t.Cents.Any(c => c != 0f)) is { } moving) tunings.Add(moving);
        if (Temperaments.ByName(o.Temperament) is { } asked && tunings.All(t => t.Name != asked.Name)) tunings.Add(asked);
        var json = new List<object>();
        foreach (var tuning in tunings.DistinctBy(t => t.Name))
        {
            // The cents of every pipe with this tuning, and what its sample was baked by: one owner (Baking.Cents)
            var tuned = Baking.Cents(sound.Pipes, tuning);
            bool Copies(int i) => Baking.Left(tuned[i], sound.Pipes[i]!.Attacks[0].Sample) == 0f && sound.Pipes[i]!.Attacks[0].Sample.SampleRate == rate;
            var copying = sampled.Where(Copies).ToArray();
            var lanes = copying.GroupBy(LaneOf).Select(g => g.Count()).OrderBy(n => n).ToArray();
            var allLanes = sampled.GroupBy(LaneOf).Select(g => g.Count()).OrderBy(n => n).ToArray();
            int still = copying.Count(i => LaneOf(i).Share == 0f);
            string Sizes(int[] sizes) => sizes.Length == 0 ? "nessuna" : $"{sizes.Length} (canne per corsia: da {sizes[0]} a {sizes[^1]}, mediana {sizes[sizes.Length / 2]}; con meno di 4 canne: {sizes.Count(n => n < 4)})";
            lines.Add(string.Create(inv, $"- «{tuning.Name}»: copiano {copying.Length} canne su {sampled.Length} ({100.0 * copying.Length / sampled.Length:0} %), non copiano {sampled.Length - copying.Length} (reintonate o a un'altra frequenza); corsie per quelle che copiano: {Sizes(lanes)}{(still > 0 ? $"; di queste {still} non seguono l'altezza del vento" : "")}; corsie se tutte le canne fossero cotte al caricamento: {Sizes(allLanes)}"));
            // Why the others do not copy: what a baking at the load would have to take in
            var others = sampled.Except(copying).ToArray();
            if (others.Length > 0)
            {
                float level = RecordedPitch.Level(sound.Pipes);
                float Cents(int i) => Baking.Left(tuned[i], sound.Pipes[i]!.Attacks[0].Sample);
                int otherRates = others.Count(i => sound.Pipes[i]!.Attacks[0].Sample.SampleRate != rate);
                var offPitch = others.Where(i => sound.Pipes[i]!.Attacks[0].Sample.SampleRate == rate).ToArray();
                int refuse = offPitch.Count(i => sound.Pipes[i] is { AcceptsRetuning: false } or { NoiseKind: not Ripieno.Core.Models.Go.GoNoiseKind.None });
                int kept = offPitch.Count(i => sound.Pipes[i] is { AcceptsRetuning: true, KeptPitchCents: not 0f });
                int borrowed = offPitch.Count(i => sound.Pipes[i] is { AcceptsRetuning: true, OwnPitchCents: not 0f } pipe && Math.Abs(pipe.OwnPitchCents - level) > RecordedPitch.OwnSampleCents);
                var values = offPitch.GroupBy(i => Math.Round(Cents(i), 1)).OrderByDescending(g => g.Count()).ToArray();
                lines.Add(string.Create(inv, $"  - le {others.Length} che non copiano: {otherRates} a un'altra frequenza, {offPitch.Length} con dei cent ({refuse} rumori o canne che rifiutano l'accordatura, {kept} con l'accordatura del rango o del somiere, {borrowed} prese da un campione vicino); valori di cent diversi {values.Length}, i più frequenti: {string.Join(", ", values.Take(6).Select(g => string.Create(inv, $"{g.Key:+0.0;-0.0;0} ({g.Count()})")))}; da {(offPitch.Length > 0 ? offPitch.Min(Cents) : 0):+0.0;-0.0;0} a {(offPitch.Length > 0 ? offPitch.Max(Cents) : 0):+0.0;-0.0;0} cent"));
            }
            json.Add(new { tuning = tuning.Name, pipes = sampled.Length, copying = copying.Length, lanes = lanes.Length, lanesUnderFour = lanes.Count(n => n < 4), lanesIfBaked = allLanes.Length, notFollowingPitch = still });
        }
        lines.Add("- Una corsia conviene da 2 voci che suonano insieme in su; la scordatura casuale (1 cent a ogni nota) qui non è contata: con quella nessuna voce condivide una corsia.");
        report.Text("Corsie", lines);
        report.Section("lanes", new { rate, otherRate, windchests = sound.WindchestCount, ownWind = wind != null, tunings = json });
        report.Section("lanesByCents", ByCents(rig, tunings.DistinctBy(t => t.Name), sampled, rate, LaneOf, report));
        report.Add(Verdict.Ok, "corsie", $"{sampled.Length} canne contate");
    }

    /// <summary>The steps the cents are rounded to: the error of a pipe is half of it at most.</summary>
    private static readonly double[] CentSteps = [0.25, 0.5, 1, 2];
    /// <summary>
    /// Farther than this a pipe is filtered by itself: a lane is read at its cents times the wind's pitch, and room must be
    /// left for the wind (windlane.rs, the lanes by cents of 31 Dec 2026; 165 until round 13).
    /// </summary>
    private const double LaneReachCents = 120;
    /// <summary>The chords counted, one every 250 ms as `perf` plays them, and how many of them still sound in their tails (2 s).</summary>
    private const int Chords = 40, ChordsInTails = 8;

    /// <summary>
    /// The filters a block would run with the cents rounded to a step and a lane for each value: on the whole organ
    /// (the most there can be) and on the chords of `perf` with every stop drawn, alone and with the tails of the ones before.
    /// Today, with the wind lanes on: one filter for each lane plus one for each pipe that does not copy.
    /// </summary>
    private static List<object> ByCents(OrganRig rig, IEnumerable<Temperament> tunings, int[] sampled, int rate,
        Func<int, (int Chest, int Compartment, float Share)> laneOf, Report report)
    {
        var pipes = rig.Loaded.Sound.Pipes;
        var countable = sampled.Where(i => pipes[i]!.Attacks[0].Sample.SampleRate == rate).ToHashSet();
        var chords = new List<int[]>();
        using (var engine = rig.NewEngine())
        {
            var organ = rig.NewController(engine);
            PlayCheck.Register(organ, "all", null);
            var hard = new HardChords(rig, organ);
            for (int c = 0; c < Chords; c++)
            {
                hard.Next();
                chords.Add(organ.SoundingPipes().Where(countable.Contains).ToArray());
            }
        }
        // Where the lane is added is part of its key too (engine.rs, targets): apart what feeds the simulated microphones,
        // and on a surround card the bus of each microphone; here the widest card
        var sound = rig.Loaded.Sound;
        var simulation = rig.Loaded.MicrophoneSimulation;
        var loaded = Enumerable.Range(0, sound.Microphones.Count).Select(m => pipes.Any(p => p?.Microphone == m)).ToArray();
        var wide = SurroundRouting.For(SurroundRouting.MaxOut, false, sound.Microphones, loaded, simulation?.Targets);
        int Place(int i, SurroundRouting routing) =>
            simulation != null && i < simulation.FeedPipes.Length && simulation.FeedPipes[i] ? -1 : pipes[i]!.Microphone >= 0 ? routing.BusOf(pipes[i]!.Microphone) : 0;
        // Tails: the pipes of the chords before still sound with the one held (a pipe struck twice is two voices: counted once)
        var withTails = Enumerable.Range(ChordsInTails - 1, Chords - ChordsInTails + 1)
            .Select(c => chords.Skip(c - ChordsInTails + 1).Take(ChordsInTails).SelectMany(p => p).Distinct().ToArray()).ToList();
        var scenes = new List<(string Name, List<int[]> Pipes, SurroundRouting Routing)>
        {
            ("tutto l'organo insieme", [countable.ToArray()], SurroundRouting.Stereo), ("un accordo", chords, SurroundRouting.Stereo), ("accordo e code di 2 s", withTails, SurroundRouting.Stereo),
        };
        if (countable.Select(i => Place(i, wide)).Distinct().Count() > countable.Select(i => Place(i, SurroundRouting.Stereo)).Distinct().Count())
            scenes.Add(($"accordo e code di 2 s, scheda a {SurroundRouting.MaxOut} canali", withTails, wide));

        var lines = new List<string>
        {
            "Filtri per blocco, mediana (massimo). «oggi»: corsie del vento accese, senza cottura. «a passi di»: cent arrotondati, una corsia per valore (non è nel motore).",
            "Fra parentesi quadre: le stesse corsie con la scordatura casuale di 1 cent sommata prima di arrotondare (sorteggio fisso).",
            "",
            "| accordatura | che cosa suona | canne | filtri oggi | " + string.Join(" | ", CentSteps.Select(s => $"a passi di {s:0.##} (errore fino a {s / 2:0.###})")) + " |",
            "|---|---|---|---|" + string.Concat(CentSteps.Select(_ => "---|")),
        };
        var json = new List<object>();
        foreach (var tuning in tunings)
        {
            var tuned = Baking.Cents(pipes, tuning);
            float Left(int i) => Baking.Left(tuned[i], pipes[i]!.Attacks[0].Sample);
            // One draw for each physical pipe: its microphones are detuned together, as in the engine
            var random = new Random(11);
            var draws = Enumerable.Range(0, pipes.Length).Select(_ => random.NextDouble() * 2 - 1).ToArray();
            double Detune(int i) => draws[pipes[i]!.PhysicalPipe >= 0 ? pipes[i]!.PhysicalPipe : i];
            foreach (var (name, scene, routing) in scenes)
            {
                int Lanes(int[] sounding, double step, bool detuned) =>
                    sounding.Count(i => Math.Abs(Left(i)) > LaneReachCents)
                    + sounding.Where(i => Math.Abs(Left(i)) <= LaneReachCents).Select(i => (laneOf(i), Place(i, routing), Math.Round((Left(i) + (detuned ? Detune(i) : 0)) / step))).Distinct().Count();
                int Today(int[] sounding) => sounding.Count(i => Left(i) != 0f) + sounding.Where(i => Left(i) == 0f).Select(i => (laneOf(i), Place(i, routing))).Distinct().Count();
                (int Median, int Most) Of(Func<int[], int> count)
                {
                    var n = scene.Select(count).Order().ToArray();
                    return (n[n.Length / 2], n[^1]);
                }
                string Say((int Median, int Most) n) => scene.Count == 1 ? $"{n.Most}" : $"{n.Median} ({n.Most})";
                var sounding = Of(p => p.Length);
                var today = Of(Today);
                var steps = CentSteps.Select(s => (Step: s, Plain: Of(p => Lanes(p, s, false)), Detuned: Of(p => Lanes(p, s, true)))).ToArray();
                lines.Add($"| {tuning.Name} | {name} | {Say(sounding)} | {Say(today)} | " + string.Join(" | ", steps.Select(s => $"{Say(s.Plain)} [{Say(s.Detuned)}]")) + " |");
                json.Add(new
                {
                    tuning = tuning.Name, scene = name, pipes = sounding.Median, pipesMost = sounding.Most, today = today.Median, todayMost = today.Most,
                    steps = steps.Select(s => new { cents = s.Step, lanes = s.Plain.Median, lanesMost = s.Plain.Most, detuned = s.Detuned.Median, detunedMost = s.Detuned.Most }),
                });
            }
            int far = countable.Count(i => Math.Abs(Left(i)) > LaneReachCents);
            if (far > 0) lines.Add($"| {tuning.Name} | oltre {LaneReachCents:0} cent (filtrate da sé, contate una per una) | {far} | | " + string.Concat(CentSteps.Select(_ => " |")));
        }
        lines.AddRange(["", "Contati nella corsia: somiere, comparto e quota del vento, bus dell'uscita. Non contati: i posti dello stereo simulato (solo set mono), che moltiplicano le corsie, e le canne a un'altra frequenza (nella prima tabella), sempre filtrate; una canna ribattuta conta una volta. Le corsie del motore: 48 fino alla 0.9.272, 512 con quelle per intonazione."]);
        report.Text("Corsie per intonazione", lines);
        return json;
    }
}
