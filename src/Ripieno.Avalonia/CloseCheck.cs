using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// --prova-chiusura &lt;organo&gt; [volte]: no window. The organ is loaded with the real sound card and played (keys held,
/// collections forced meanwhile), closed and loaded again, several times; sessions are also left behind without
/// Dispose, as a preview may do, and the card is opened and closed again after them. That is how the program died on
/// closing an organ (18 Nov 2026, «Internal CLR error 0x80131506»: Windows calling the device watcher of a session
/// .NET had collected, see AudioDeviceWatcher). Exit code 0 = it got to the end.
/// </summary>
internal static class CloseCheck
{
    private static readonly int[] Chord = [48, 52, 55, 60, 64, 67, 72];

    public static int Run(string organ, int rounds)
    {
        var settings = PlayerSettings.Load();
        L.Use(settings.Language);
        // As the shots do: the session made and the card opened on a pool thread, closed on this one
        OrganSession? session = Task.Run(() => { var made = new OrganSession(touchUserFiles: false); made.StartAudio(); return made; }).GetAwaiter().GetResult();
        Console.WriteLine($"audio: {session.AudioError ?? session.Audio.Description}");
        string file = OrganSession.OrganFileOf(organ);
        for (int round = 1; round <= rounds; round++)
        {
            session.LoadAsync(file, new Progress<Ripieno.Player.Engine.Loading.LoadProgress>(), default).GetAwaiter().GetResult();
            Console.WriteLine($"{round}: caricato {session.Organ!.Name}, {session.Loaded!.SampleBytes / 1048576} MB");
            Play(session, round % 2 == 0);
            Abandon();
            session.Unload();
            Collect();
            Console.WriteLine($"{round}: chiuso");
        }
        session.Dispose();
        session = null;
        // Windows tells the property changes of a device (dozens) when a stream on it opens and closes: they reach
        // whatever callback was left registered
        for (int i = 0; i < 4; i++)
        {
            Collect();
            using (var probe = new OrganSession(touchUserFiles: false)) { probe.StartAudio(); Thread.Sleep(300); }
            Collect();
            Thread.Sleep(300);
        }
        Console.WriteLine("fine: nessun crash");
        return 0;
    }

    /// <summary>
    /// --prova-memoria &lt;organo&gt; &lt;brano&gt; [volte] [secondi]: does the memory of an organ come back once it is closed (29 Dec 2026, the
    /// laptop with 7 GB: after two organs played and closed the third no longer fitted). Loaded, the piece played, closed as the home page
    /// does, over and over; no card needed, the engine is played by a thread of ours. A figure a round, and whether the organ is still held.
    /// </summary>
    public static int Memory(string organ, string piece, int rounds, double seconds)
    {
        var settings = PlayerSettings.Load();
        L.Use(settings.Language);
        AudioOutput.Filmed = "nessuna";
        var session = Task.Run(() => { var made = new OrganSession(touchUserFiles: false); made.StartAudio(); return made; }).GetAwaiter().GetResult();
        string file = OrganSession.OrganFileOf(organ);
        Collect();
        Say("avvio", null);
        long empty = Environment.WorkingSet, worst = 0;
        for (int round = 1; round <= rounds; round++)
        {
            var held = Round(session, file, piece, seconds, round);
            var freeing = System.Diagnostics.Stopwatch.StartNew();
            Task.Run(() => session.UnloadAndFreeAsync()).Wait();
            Say($"{round} chiuso", held);
            worst = Math.Max(worst, Environment.WorkingSet - empty);
            Console.WriteLine($"   liberato in {freeing.ElapsedMilliseconds} ms");
        }
        // RIPIENO_ASPETTA=<seconds>: time to look inside from outside (dotnet-dump)
        if (int.TryParse(Environment.GetEnvironmentVariable("RIPIENO_ASPETTA"), out int wait)) Thread.Sleep(wait * 1000);
        session.Dispose();
        bool fine = worst < 200L << 20;
        Console.WriteLine($"{(fine ? "tutto ok" : "NON VA")}: a organo chiuso restano al massimo {worst / 1048576} MB in più dell'avvio");
        return fine ? 0 : 1;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference Round(OrganSession session, string file, string piece, double seconds, int round)
    {
        Task.Run(() => session.LoadAsync(file, new Progress<Ripieno.Player.Engine.Loading.LoadProgress>(), default)).Wait();
        if (seconds > 0)
        {
            session.LoadSong(piece);
            session.PlaySong();
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
        }
        Say($"{round} suonato", null);
        return new WeakReference(session.Loaded);
    }

    private static void Say(string when, WeakReference? held)
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var gc = GC.GetGCMemoryInfo();
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{when,-12} programma {me.WorkingSet64 / 1048576,6} MB, privata {me.PrivateMemorySize64 / 1048576,6} MB; .NET in uso {GC.GetTotalMemory(false) / 1048576,5} MB, tenuta {gc.TotalCommittedBytes / 1048576,5} MB{(held == null ? "" : held.IsAlive ? "; ORGANO ANCORA TENUTO" : "; organo lasciato")}"));
    }

    /// <summary>Every stop drawn, a chord held on the top keyboard, compacting collections while it sounds.</summary>
    private static void Play(OrganSession session, bool letGo)
    {
        session.Do(o => { foreach (var m in o.Manuals) foreach (var s in m.Stops) s.Set(true); });
        session.Do(o => { foreach (int n in Chord) o.Manuals[^1].SetMidiNoteState(n, 100); });
        var junk = new List<object[]>();
        for (var until = DateTime.UtcNow.AddSeconds(3); DateTime.UtcNow < until;)
        {
            for (int i = 0; i < 300; i++) junk.Add(new object[200]);
            if (junk.Count > 6000) junk.RemoveRange(0, 3000);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Thread.Sleep(5);
        }
        // Half the rounds close with the keys still down (as the shots did), the others after letting them go
        if (!letGo) return;
        session.Do(o => { foreach (int n in Chord) o.Manuals[^1].SetMidiNoteState(n, 0); });
        Thread.Sleep(200);
    }

    /// <summary>Sessions left without Dispose, on this thread and on a pool thread.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Abandon()
    {
        _ = new OrganSession(touchUserFiles: false);
        Task.Run(() => { _ = new OrganSession(touchUserFiles: false); }).Wait();
    }

    private static void Collect()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
