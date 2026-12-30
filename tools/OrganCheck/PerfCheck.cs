using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>
/// The real organ at full registration, played the hard way (a nine-key chord every 250 ms on the biggest manual, the
/// bass on the pedal), with blocks asked for at the pace of an audio card. A block that takes longer than its period
/// is a crackle on a real card. Same measures as tools/RenderBench, on a real set instead of a synthetic one.
/// </summary>
internal static class PerfCheck
{
    public static void Run(OrganRig rig, CheckOptions o, Report report)
    {
        var inv = CultureInfo.InvariantCulture;
        if (OperatingSystem.IsWindows()) timeBeginPeriod(1);
        AudioThreads.DisablePowerThrottling();
        var oldMode = GCSettings.LatencyMode;
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        var lines = new List<string>
        {
            "| buffer | ms | voci med/max | med us | p99 us | max us | carico p99 | in ritardo | ridotto | voci rubate | GC | allocati MB/s (blocchi) | allocati MB/s (processo) | pausa GC max ms |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|",
        };
        var runs = new List<object>();
        var costs = new List<string> { VoiceCost.Header, "|---|---|---|---|---|---|---|---|" };
        // Samples read on demand: the perf test plays in real time, so the decoders work as in the player
        bool offline = Ripieno.Player.Engine.Loading.DemandSamples.Offline;
        Ripieno.Player.Engine.Loading.DemandSamples.Offline = false;
        long missedBefore = Interlocked.Read(ref Ripieno.Player.Engine.Loading.DemandSamples.MissedFrames);
        long cutBefore = Interlocked.Read(ref Ripieno.Player.Engine.Loading.DemandSamples.CutReleases);
        long heldBefore = Interlocked.Read(ref Ripieno.Player.Engine.Loading.DemandSamples.HeldOnStart);
        // This thread stands for the card's: in the player that one is above everything (13 Nov 2026: at normal priority
        // it was below the decoders of the samples read on demand, and lost its core to them for a tenth of a second)
        var oldPriority = Thread.CurrentThread.Priority;
        // Linux refuses to raise a running thread without a permission (27 Dec 2026, the test stopped here): it goes on, and says so
        bool raised = false;
        try { Thread.CurrentThread.Priority = ThreadPriority.Highest; raised = true; }
        catch (ThreadStateException) { Console.WriteLine("Il sistema non lascia alzare la priorita' della prova: i blocchi in ritardo possono essere piu' che nel programma"); }
        try
        {
            foreach (int frames in o.Frames)
            {
                SoundEngine.LaneCounts(true);
                var r = RunOne(rig, o, frames);
                var lanes = SoundEngine.LaneCounts(false);
                runs.Add(r);
                lines.Add(string.Format(inv, "| {0} | {1:0.0} | {2}/{3} | {4:0} | {5:0} | {6:0} | {7:P0} | {8} ({9:P2}) | {10:P0} | {11} | {12} | {13:0.000} | {14:0.000} | {15:0.0} |",
                    frames, r.PeriodMs, r.VoicesMean, r.VoicesMax, r.MeanUs, r.P99Us, r.MaxUs, r.P99Load, r.Late, r.LateFraction, r.Reduced, r.Stolen, r.GcCount,
                    r.RenderMBps, r.ProcessMBps, r.MaxPauseMs));
                costs.Add(VoiceCost.Row(frames, r.Cost));
                Console.WriteLine(string.Format(inv, "  costo di una voce: {0:0.0} ns per voce e campione di processore ({1:0.0} sulla durata del blocco), {2:0} % di un processore con {3:0} voci ({6:0} senza i rumori), {4} fili{5}",
                    r.Cost.ProcessorNs, r.Cost.BlockNs, r.Cost.CoresUsed * 100, r.Cost.VoicesMean, r.Cost.Threads,
                    (r.Cost.ClockMean == 0 ? "" : string.Format(inv, "; processore a {0}/{1}/{2} MHz su {3}", r.Cost.ClockMin, r.Cost.ClockMean, r.Cost.ClockMax, r.Cost.ClockTop))
                    + (r.Cost.Cycles <= 0 ? "" : string.Format(inv, "; {0:0} cicli per voce e campione", r.Cost.Cycles)),
                    r.Cost.NotesMean));
                if (lanes is { } c && c[0] + c[1] + c[2] + c[4] + c[5] + c[6] > 0)
                {
                    // Where the frames of the voices went: what copies is cheap, what is filtered costs several times as much
                    double all = c[0] + c[1] + c[2] + c[4] + c[5] + c[6];
                    string Part(int at) => string.Format(inv, "copiati {0:P1}, filtrati {1:P1}, uno per uno {2:P1} (livello fermo {3:P1})", c[at] / all, c[at + 1] / all, c[at + 2] / all, c[at + 3] / all);
                    string line = string.Format(inv, "  campioni delle voci: attacchi {0:P1} = {1}; code {2:P1} = {3}", (c[0] + c[1] + c[2]) / all, Part(0), (c[4] + c[5] + c[6]) / all, Part(4));
                    Console.WriteLine(line);
                    Console.WriteLine(string.Format(inv, "  tempo dei blocchi nel motore: {0:0.00} ns per voce e campione, di cui le voci {1:0.00} e il resto (vento, tasti, regolatore, riverbero, limitatore) {2:0.00}", c[8] / all, c[9] / all, (c[8] - c[9]) / all));
                }
                if (r.LateFraction > 0.005)
                    report.Add(Verdict.Fail, "prestazioni", $"buffer {frames}: {r.Late} blocchi in ritardo su {r.Blocks} ({r.LateFraction:P1}), crepitii sicuri");
                else if (r.Late > 0)
                    report.Add(Verdict.Warn, "prestazioni", $"buffer {frames}: {r.Late} blocchi in ritardo su {r.Blocks}");
                else if (r.P99Load > 0.8)
                    report.Add(Verdict.Warn, "prestazioni", $"buffer {frames}: nessun ritardo ma carico p99 {r.P99Load:P0}, poco margine");
                else
                    report.Add(Verdict.Ok, "prestazioni", $"buffer {frames}: nessun ritardo, carico p99 {r.P99Load:P0}, {r.VoicesMax} voci al massimo");
            }
        }
        finally
        {
            if (raised) Thread.CurrentThread.Priority = oldPriority;
            Ripieno.Player.Engine.Loading.DemandSamples.Offline = offline;
            if (rig.Loaded.Demand != null)
            {
                long missed = Interlocked.Read(ref Ripieno.Player.Engine.Loading.DemandSamples.MissedFrames) - missedBefore;
                report.Add(missed == 0 ? Verdict.Ok : Verdict.Fail, "su richiesta", missed == 0
                    ? "prestazioni in tempo reale: ogni campione chiesto era decodificato prima che finisse il suo inizio"
                    : $"prestazioni in tempo reale: {missed} frame suonati muti in attesa della decodifica");
                long heldOnStart = Interlocked.Read(ref Ripieno.Player.Engine.Loading.DemandSamples.HeldOnStart) - heldBefore;
                if (heldOnStart > 0)
                    report.Add(Verdict.Warn, "su richiesta", $"prestazioni in tempo reale: {heldOnStart} frame di note tenute suonati sull'inizio del campione (la canna resta ferma, non muta) in attesa della decodifica: {heldOnStart / (double)OrganRig.Rate:0.0} s di voce in tutto");
                long cut = Interlocked.Read(ref Ripieno.Player.Engine.Loading.DemandSamples.CutReleases) - cutBefore;
                if (cut > 0) report.Add(Verdict.Warn, "su richiesta", $"prestazioni in tempo reale: {cut} rilasci accorciati (finiti sfumando dopo mezzo secondo: il resto non era decodificato in tempo)");
                if (Ripieno.Player.Engine.Loading.DemandSamples.LockStarts)
                {
                    // Counted at their most: the organ of each run has left its engine by now, and its starts with it
                    var (_, most, refused) = Ripieno.Player.Engine.Loading.DemandSamples.LockedStarts();
                    report.Add(refused == 0 && most > 0 ? Verdict.Ok : Verdict.Warn, "su richiesta",
                        $"inizi dei campioni bloccati in RAM: {most / 1048576.0:0} MB, rifiutati dal sistema {refused / 1048576.0:0} MB in tutte le prove");
                }
            }
            GCSettings.LatencyMode = oldMode;
            if (OperatingSystem.IsWindows()) timeEndPeriod(1);
        }
        report.Section("perf", new { cpu = Environment.ProcessorCount, threads = o.Threads, quality = o.Quality.ToString(), seconds = o.Seconds, runs });
        report.Text($"Prestazioni (tutto l'organo, accordi di 9 tasti ogni {o.ChordMs} ms, {o.Seconds:0} s a prova, qualità {o.Quality})", lines);
        report.Text("Costo di una voce", costs.Concat(VoiceCost.Notes).ToList());
    }

    private sealed record Measured(int Frames, double PeriodMs, int Blocks, long VoicesMean, int VoicesMax, double MeanUs, double P99Us, double MaxUs,
        double P99Load, int Late, double LateFraction, double Reduced, long Stolen, string GcCount,
        double RenderMBps, double ProcessMBps, double MaxPauseMs, VoiceCost.Result Cost);

    private static Measured RunOne(OrganRig rig, CheckOptions o, int frames)
    {
        Console.WriteLine($"Prestazioni con buffer {frames}…");
        using var engine = rig.NewEngine(o.Threads, o.Quality);
        var organ = rig.NewController(engine);
        PlayCheck.Register(organ, "all", null);
        if (o.AtOnce)
            Console.WriteLine("Accordo subito, senza aspettare la lettura in anticipo dei registri tirati (--subito)");
        else if (rig.Loaded.Demand is { } demand)
        {
            // As a player does: the stops are drawn, then the hands go to the keys. The reading of the stops drawn
            // (OrganController.ReadAhead) is given the time to end, and how long it took is said
            var reading = System.Diagnostics.Stopwatch.StartNew();
            while (demand.ReadingAhead && reading.Elapsed.TotalSeconds < 120) Thread.Sleep(20);
            Console.WriteLine($"Lettura in anticipo dei registri tirati: {reading.Elapsed.TotalSeconds:0.0} s" + (demand.ReadingAhead ? " (non finita)" : ""));
        }
        bool pedals = rig.Loaded.Odf.HasPedals;
        int main = Enumerable.Range(pedals ? 1 : 0, organ.Manuals.Count - (pedals ? 1 : 0)).DefaultIfEmpty(0)
            .MaxBy(i => organ.Manuals[i].Stops.Count);
        var manual = organ.Manuals[main];
        var pedal = pedals && organ.Manuals.Count > 1 ? organ.Manuals[0] : null;

        var block = new float[frames * 2];
        // `frames` is the card's buffer: at its own rate when that is not the engine's (--scheda-hz)
        double period = (double)frames / (o.CardRate > 0 ? o.CardRate : OrganRig.Rate);
        var rnd = new Random(7);
        var held = new List<int>();
        int bass = -1;
        double nextChord = 0;
        void Advance(double now)
        {
            if (now < nextChord) return;
            nextChord = now + o.ChordMs / 1000.0;
            foreach (int k in held) manual.SetMidiNoteState(k, 0);
            held.Clear();
            int low = manual.FirstAccessibleMidiNote, keys = Math.Max(12, manual.AccessibleKeyCount);
            while (held.Count < 9) { int k = low + rnd.Next(keys); if (!held.Contains(k)) held.Add(k); }
            foreach (int k in held) manual.SetMidiNoteState(k, 100);
            if (pedal != null)
            {
                if (bass >= 0) pedal.SetMidiNoteState(bass, 0);
                bass = pedal.FirstAccessibleMidiNote + rnd.Next(Math.Max(1, pedal.AccessibleKeyCount));
                pedal.SetMidiNoteState(bass, 100);
            }
        }

        // Warm-up: one second with notes, so the mixing loops are compiled before measuring
        // At the pace of a card too (13 Nov 2026): rendered as fast as the PC could, the voices of samples read on demand
        // used up their starts in a fraction of the time the decoders are given, and the frames missed were of the test
        long warm = Stopwatch.GetTimestamp();
        for (int i = 0; i < (int)(1 / period); i++)
        {
            Advance(i * period);
            engine.Render(block);
            double due = warm + (i + 1) * period * Stopwatch.Frequency;
            while (Stopwatch.GetTimestamp() < due) Thread.Sleep(1);
        }

        int blocks = (int)(o.Seconds / period);
        var times = new double[blocks];
        long voiceSum = 0, stolen0 = engine.StolenVoices, taken0 = engine.VoicesTakenForTime;
        int voiceMax = 0, late = 0, reduced = 0;
        var atLevel = new int[LoadGovernor.MaxLevel + 1];
        // Collections of generation 0 count every collection (one of generation 2 is also one of 1 and of 0): until 17 Nov
        // 2026 the three counters were summed, so a full collection counted three times
        int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
        // The player's own garbage (redraws, status bar): the engine makes none, so without it no collection is seen
        using var stopGarbage = new CancellationTokenSource();
        var garbage = o.UiGarbageMBps <= 0 ? null : new Thread(() =>
        {
            var keep = new object[4096];   // a few survivors, like the visuals WPF keeps for a while
            var rng = new Random(3);
            long perTick = (long)(o.UiGarbageMBps * 1048576 / 60);
            while (!stopGarbage.IsCancellationRequested)
            {
                for (long made = 0; made < perTick;)
                {
                    var piece = new byte[64 + rng.Next(512)];
                    made += piece.Length + 24;
                    if (rng.Next(50) == 0) keep[rng.Next(keep.Length)] = piece;
                }
                Thread.Sleep(16);
            }
        }) { IsBackground = true, Name = "rifiuti come la UI" };
        garbage?.Start();
        // Allocations of the render calls on this thread (the card's) and of the whole process (decoders, mixers)
        long renderAlloc = 0, processAlloc0 = GC.GetTotalAllocatedBytes(false);
        using var watch = o.WhoAllocates ? new AllocationWatch() : null;
        watch?.Start();
        double maxPause = 0;
        long lastGc = GC.GetGCMemoryInfo(GCKind.Any).Index;
        int seenGc = gc0;
        var cost = new VoiceCost();
        long start = Stopwatch.GetTimestamp();
        // As the program plays with the native engine: the blocks are asked from native code at the card's pace, on a
        // thread that never enters .NET; this one only presses the keys and looks at how it goes
        using var card = o.NativeCard ? engine.Detach(frames, 2, o.CardRate) : null;
        if (o.NativeCard && card == null) throw new InvalidOperationException("--scheda-nativa: ripieno_audio.dll non c'e' accanto al programma");
        if (card != null)
        {
            long late0 = engine.NativeLateBlocks;
            var player = new Thread(() => card.Run(default, frames, blocks, (int)Math.Round(period * 1e6))) { Priority = ThreadPriority.Highest, Name = "scheda" };
            long played = engine.FramesPlayed;
            void Look()
            {
                long now = engine.FramesPlayed;
                cost.Look(engine.ActiveVoices, engine.NotesSounding, engine.MixThreadsUsed, now - played, engine.Load * period * 1e6);
                played = now;
            }
            player.Start();
            // Past the time of the test when the blocks are late: the card plays every one of them, and the keys go on
            // as before until it has (the table's own figures stay those of the time of the test)
            for (int b = 0; b < blocks || player.IsAlive; b++)
            {
                Advance(1 + b * period);
                Look();
                if (b < blocks)
                {
                    times[b] = engine.Load * period * 1e6;
                    voiceSum += engine.ActiveVoices;
                    voiceMax = Math.Max(voiceMax, engine.ActiveVoices);
                    if (engine.QualityLevel > 0) reduced++;
                    atLevel[Math.Clamp(engine.QualityLevel, 0, atLevel.Length - 1)]++;
                }
                double due = start + (b + 1) * period * Stopwatch.Frequency;
                while (Stopwatch.GetTimestamp() < due) Thread.Sleep(1);
            }
            player.Join();
            Look();
            late = (int)(engine.NativeLateBlocks - late0);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  scheda nativa: blocco piu' lungo {0:0.00} ms su {1:0.00}; pause del programma scavalcate {2} (la piu' lunga {3} ms), tasti arrivati in una pausa {4}",
                engine.NativeWorstBlockMs, period * 1000, engine.PausesCovered, engine.LongestPauseMs, engine.KeysAfterPause));
        }
        else for (int b = 0; b < blocks; b++)
        {
            Advance(1 + b * period);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            engine.Render(block);
            renderAlloc += GC.GetAllocatedBytesForCurrentThread() - a0;
            if (GC.CollectionCount(0) != seenGc)
            {
                var gcInfo = GC.GetGCMemoryInfo(GCKind.Any);
                if (gcInfo.Index != lastGc)
                {
                    lastGc = gcInfo.Index;
                    seenGc = GC.CollectionCount(0);
                    foreach (var p in gcInfo.PauseDurations) maxPause = Math.Max(maxPause, p.TotalMilliseconds);
                }
            }
            double us = (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency;
            times[b] = us;
            voiceSum += engine.ActiveVoices;
            voiceMax = Math.Max(voiceMax, engine.ActiveVoices);
            cost.Look(engine.ActiveVoices, engine.NotesSounding, engine.MixThreadsUsed, frames, us);
            if (us > period * 1e6) late++;
            if (engine.QualityLevel > 0) reduced++;
            atLevel[Math.Clamp(engine.QualityLevel, 0, atLevel.Length - 1)]++;
            // Like a card: the next block is asked for one period after the previous one
            double due = start + (b + 1) * period * Stopwatch.Frequency;
            while (Stopwatch.GetTimestamp() < due - 0.0015 * Stopwatch.Frequency) Thread.Sleep(1);
            long spin = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(20);
            cost.Spun(Stopwatch.GetTimestamp() - spin);
        }
        // A card at another rate asks the engine for more or fewer frames than its own buffer has
        var voiceCost = cost.Stop(o.CardRate > 0 ? (double)frames * OrganRig.Rate / o.CardRate : frames);
        stopGarbage.Cancel();
        garbage?.Join();
        double seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
        long processAlloc = GC.GetTotalAllocatedBytes(false) - processAlloc0;
        if (watch != null)
        {
            Console.WriteLine("  chi alloca (tipo, MB/s; [grande] = oggetti da 85 KB in su):");
            foreach (var (type, mbps) in watch.Stop(seconds))
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "    {0,8:0.000}  {1}", mbps, type));
        }
        Console.WriteLine("  lato di controllo del motore nativo: " + engine.NativeControlCost);
        Console.WriteLine("  blocchi per livello del regolatore (0-" + LoadGovernor.MaxLevel + "): " + string.Join(" / ", atLevel));
        if (engine.RealWind) Console.WriteLine("  vento: quello dell'organo (i suoi compartimenti)");
        Console.WriteLine("  voci tolte per mancanza di tempo: " + (engine.VoicesTakenForTime - taken0) + "; altezza del vento " + (engine.WindPitchHeld ? "FERMA" : "libera")
            + (engine.WindPitchHeldByLoad ? " (fermata perché il PC non teneva il passo)" : ""));
        // What the engine saw of its late blocks (the last 128): a collection, a pause of the system
        var seen = new LateBlock[128];
        long cursor = 0;
        int n = engine.ReadLateBlocks(ref cursor, seen);
        if (n > 0)
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  blocchi in ritardo visti dal motore (ultimi {0}): {1} con una raccolta di memoria, {2} pause del sistema, voci medie {3:0}, carico medio {4:P0}; prima del mix (tasti, voci nuove, regolatore) medio {5:0} us, massimo {6:0} us; mix medio {7:0} us",
                n, seen.Take(n).Count(b => b.GcDuringBlock), seen.Take(n).Count(b => b.Stall), seen.Take(n).Average(b => b.Voices),
                seen.Take(n).Average(b => b.Load),
                seen.Take(n).Average(b => b.EventsMicros), seen.Take(n).Max(b => b.EventsMicros), seen.Take(n).Average(b => b.MixMicros)));
        var sorted = times.Order().ToArray();
        double p99 = sorted[Math.Min(sorted.Length - 1, (int)(0.99 * sorted.Length))];
        return new Measured(frames, period * 1000, blocks, voiceSum / blocks, voiceMax, times.Average(), p99, sorted[^1], p99 / (period * 1e6),
            late, (double)late / blocks, (double)reduced / blocks, engine.StolenVoices - stolen0,
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{GC.CollectionCount(0) - gc0} (gen1 {GC.CollectionCount(1) - gc1}, gen2 {GC.CollectionCount(2) - gc2})"),
            renderAlloc / 1048576.0 / seconds, processAlloc / 1048576.0 / seconds, maxPause, voiceCost);
    }

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
}
