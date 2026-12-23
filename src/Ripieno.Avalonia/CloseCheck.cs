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
