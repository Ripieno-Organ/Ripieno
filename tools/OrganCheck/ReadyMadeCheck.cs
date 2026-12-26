using Ripieno.Player.Engine.Model;

namespace Ripieno.OrganCheck;

/// <summary>
/// «pronte»: «Registrazioni pronte» (OrganController.FillReadyMade) pressed on a real organ. The stops of each of the
/// five memories, a chord held on every keyboard of the console with each of them (level, clicks, a WAV to listen to),
/// and the crescendo step by step: how many stops each step draws and how loud a few of them are. A memory with no
/// stop or no sound is a FAIL; a memory softer than the one before, or a crescendo that does not climb, a WARN.
/// </summary>
internal static class ReadyMadeCheck
{
    private const double Settle = 1.0, Window = 2.0;

    public static void Run(OrganRig rig, Report report, string folder)
    {
        var lines = new List<string>();
        var data = new List<object>();
        var all = new List<float>();

        // ---- the five memories
        var levels = new List<double>();
        int count = OrganController.ReadyLevels.Count;
        for (int n = 1; n <= count; n++)
        {
            using var engine = rig.NewEngine(mixThreads: 0);
            var organ = rig.NewController(engine);
            var done = organ.FillReadyMade();
            if (n == 1)
            {
                lines.Add($"- Premuto: memorie riempite {(done.Generals.Count == 0 ? "nessuna" : string.Join(", ", done.Generals))}, crescendo {(done.Crescendo ? "preparato" : "no")}"
                    + (done.NothingRecognised ? " — nessun registro riconosciuto dai nomi" : ""));
                if (done.NothingRecognised) { report.Add(Verdict.Warn, "pronte", "nessun registro riconosciuto dai nomi: le memorie restano vuote"); break; }
                var again = organ.FillReadyMade();
                if (again.Anything) report.Add(Verdict.Fail, "pronte", "premuto una seconda volta ha riempito ancora qualcosa");
            }
            if (!done.Generals.Contains(n)) { lines.Add($"- Memoria {n} ({OrganController.ReadyLevels[n - 1]}): non riempita (nessun registro per questo suono)"); levels.Add(double.NaN); continue; }
            organ.GeneralCancel();
            organ.SetterGenerals.Push(n);
            string drawn = Drawn(organ);
            var audio = Chord(rig, engine, organ);
            var stats = AudioMeasures.Measure(audio, OrganRig.Rate);
            double rms = Rms(audio);
            levels.Add(rms);
            all.AddRange(audio);
            lines.Add($"- **Memoria {n}** ({OrganController.ReadyLevels[n - 1]}): {rms:0.0} dBFS, click {stats.Clicks} — {drawn}");
            data.Add(new { memory = n, sound = OrganController.ReadyLevels[n - 1].ToString(), rmsDb = rms, stats.Clicks, stops = drawn });
            if (drawn.Length == 0) report.Add(Verdict.Fail, "pronte", $"memoria {n}: non tira nessun registro");
            else if (rms < -90) report.Add(Verdict.Fail, "pronte", $"memoria {n}: muta ({drawn})");
            if (stats.Clicks > 0) report.Add(Verdict.Warn, "pronte", $"memoria {n}: {stats.Clicks} click nell'accordo tenuto");
        }
        var heard = levels.Where(l => !double.IsNaN(l)).ToList();
        if (heard.Count > 0)
        {
            string wav = Path.Combine(folder, "pronte-memorie.wav");
            AudioMeasures.WriteWav(wav, all.ToArray(), OrganRig.Rate);
            lines.Add($"- WAV delle memorie una dopo l'altra: `{wav}`");
            double worstDrop = 0;
            for (int i = 1; i < heard.Count; i++) worstDrop = Math.Max(worstDrop, heard[i - 1] - heard[i]);
            if (worstDrop > 1.5) report.Add(Verdict.Warn, "pronte", $"una memoria suona {worstDrop:0.0} dB più piano di quella prima: {string.Join(" → ", heard.Select(l => l.ToString("0.0")))} dBFS");
            else report.Add(Verdict.Ok, "pronte", $"{heard.Count} memorie dalla più dolce al ripieno: {string.Join(" → ", heard.Select(l => l.ToString("0.0")))} dBFS");
        }

        // ---- the crescendo: stops per step on one controller, the level of a few steps
        if (heard.Count > 0)
        {
            var counts = new List<int>();
            var loud = new List<(int Step, double Db)>();
            var sweep = new List<float>();
            bool addsOnly = true, back = false;
            string changed = "";
            using (var engine = rig.NewEngine(mixThreads: 0))
            {
                var organ = rig.NewController(engine);
                organ.FillReadyMade();
                // What the organ holds on by itself (blower, action noises) is there before the pedal moves: closed must give back this, not nothing.
                var atRest = organ.AllDrawstops.Where(d => d.IsEngaged).ToHashSet();
                var before = new HashSet<Drawstop>();
                for (int step = 1; step <= CrescendoControl.Steps; step++)
                {
                    organ.Crescendo.SetStep(step);
                    var now = organ.AllDrawstops.Where(d => d.IsEngaged).ToHashSet();
                    if (!before.IsSubsetOf(now)) addsOnly = false;
                    before = now;
                    counts.Add(now.Count);
                    if (step is 1 or 8 or 16 or 24 or CrescendoControl.Steps)
                    {
                        var audio = Chord(rig, engine, organ);
                        loud.Add((step, Rms(audio)));
                        sweep.AddRange(audio);
                    }
                }
                organ.Crescendo.SetStep(0);
                var closed = organ.AllDrawstops.Where(d => d.IsEngaged).ToHashSet();
                back = closed.SetEquals(atRest);
                changed = string.Join(", ", closed.Except(atRest).Select(d => "+" + d.Name).Concat(atRest.Except(closed).Select(d => "-" + d.Name)));
            }
            string wavC = Path.Combine(folder, "pronte-crescendo.wav");
            AudioMeasures.WriteWav(wavC, sweep.ToArray(), OrganRig.Rate);
            lines.Add($"- **Crescendo**, registri tirati a ogni passo: {string.Join(" ", counts)}");
            lines.Add($"  - livello ai passi {string.Join(", ", loud.Select(l => $"{l.Step}: {l.Db:0.0} dBFS"))}; WAV `{wavC}`");
            lines.Add($"  - chiuso: {(back ? "i registri tornano com'erano" : "NON tornano com'erano: " + changed)}");
            data.Add(new { crescendoStops = counts, crescendoLevels = loud.Select(l => new { l.Step, l.Db }), closedGivesBack = back });
            int distinct = counts.Distinct().Count();
            double fall = 0;
            for (int i = 1; i < loud.Count; i++) fall = Math.Max(fall, loud[i - 1].Db - loud[i].Db);
            if (!addsOnly) report.Add(Verdict.Fail, "pronte", "crescendo: un passo toglie un registro che il passo prima aveva tirato");
            if (!back) report.Add(Verdict.Fail, "pronte", $"crescendo: chiuso, i registri non tornano com'erano ({changed})");
            if (fall > 1.5) report.Add(Verdict.Warn, "pronte", $"crescendo: un passo suona {fall:0.0} dB più piano di quello prima");
            else if (addsOnly && back) report.Add(Verdict.Ok, "pronte", $"crescendo: da {counts[0]} a {counts[^1]} registri in {distinct} gradini, {loud[0].Db:0.0} → {loud[^1].Db:0.0} dBFS, chiuso ridà i registri");
        }
        report.Section("pronte", data);
        report.Text("Registrazioni pronte", lines);
    }

    /// <summary>The stops drawn, keyboard by keyboard.</summary>
    private static string Drawn(OrganController organ) =>
        string.Join(" | ", organ.Manuals.Where(m => m.Stops.Any(s => s.IsEngaged && !s.IsNoise))
            .Select(m => m.Name + ": " + string.Join(", ", m.Stops.Where(s => s.IsEngaged && !s.IsNoise).Select(s => s.Name))));

    /// <summary>C major held on every keyboard of the console, one low C on the pedalboard; the steady part only, then the keys go up.</summary>
    private static float[] Chord(OrganRig rig, Ripieno.Player.Engine.Sound.SoundEngine engine, OrganController organ)
    {
        var held = new List<(ManualControl Manual, int Key)>();
        foreach (int m in organ.ConsoleManualIndexes)
        {
            var manual = organ.Manuals[m];
            if (m == 0 && rig.Loaded.Odf.HasPedals) { held.Add((manual, manual.FirstAccessibleMidiNote)); continue; }
            int c = Math.Max(manual.FirstAccessibleMidiNote, 60);
            foreach (int k in new[] { c, c + 4, c + 7, c + 12 }) held.Add((manual, k));
        }
        foreach (var (manual, key) in held) manual.SetMidiNoteState(key, 100);
        var audio = new List<float>();
        OrganRig.Render(engine, Settle + Window, audio);
        foreach (var (manual, key) in held) manual.SetMidiNoteState(key, 0);
        OrganRig.RenderUntilSilent(engine, 6);
        return audio.Skip((int)(Settle * OrganRig.Rate) * 2).ToArray();
    }

    private static double Rms(float[] stereo)
    {
        double sum = 0;
        foreach (float x in stereo) sum += x * (double)x;
        return 10 * Math.Log10(Math.Max(sum / Math.Max(1, stereo.Length), 1e-20));
    }
}
