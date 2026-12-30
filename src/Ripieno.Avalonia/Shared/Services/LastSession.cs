using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Ripieno.Player.Services;

/// <summary>
/// Whether Ripieno closed by itself the last time (29 Dec 2026: a card held by another program closed it without a word, in
/// the public version too, and it was found by chance). A small file is written at the start, kept up to date with what is
/// being done, and taken away by an orderly end: found again at the next start, that end never came. A crash of a native
/// library leaves no other trace, no .NET handler sees it. Nothing leaves the PC: the user is asked, and the words of the
/// question and of the report are here (the report itself is <see cref="SelfCheck"/>'s).
/// </summary>
public static class LastSession
{
    /// <summary>What was going on. Paths and names stay on the PC; the report masks the user's.</summary>
    public sealed record Mark
    {
        public int Process { get; init; }
        public DateTime Started { get; init; }
        public DateTime Last { get; init; }
        public string Version { get; init; } = "";
        public string Page { get; init; } = "";
        public string Organ { get; init; } = "";
        public string Card { get; init; } = "";
        public string Doing { get; init; } = "";
    }

    private static readonly Lock Gate = new();
    private static string? _file;   // null = a tool run or a test: nothing is written
    private static Mark _now = new();

    /// <summary>The session that ended by itself, found at this start; null = the last one ended well.</summary>
    public static Mark? Crashed { get; private set; }

    /// <summary>Called once by the user's own Ripieno, after it knows it is the only one.</summary>
    public static void Begin() => Begin(Path.Combine(PlayerSettings.Folder, "sessione.json"), DateTime.Now, Environment.TickCount64);

    internal static void Begin(string file, DateTime now, long millisecondsSinceBoot)
    {
        lock (Gate)
        {
            _file = file;
            Crashed = Read(file) is { } old && !Rebooted(old, now, millisecondsSinceBoot) ? old : null;
            _now = new Mark { Process = Environment.ProcessId, Started = now, Last = now, Version = AppInfo.Version, Page = "Pagina iniziale" };
            Write();
        }
        if (Crashed is { } was) AudioLoadLog.AppendNote("sessione", "la volta prima Ripieno si è chiuso da solo: " + Line(was));
    }

    /// <summary>The PC itself went off or started again since the file was last written: not Ripieno's doing.</summary>
    private static bool Rebooted(Mark old, DateTime now, long millisecondsSinceBoot) => now.AddMilliseconds(-millisecondsSinceBoot) > old.Last;

    /// <summary>What Ripieno is doing now; null leaves a thing as it was, "" empties it. From any thread; never throws.</summary>
    public static void Note(string? page = null, string? organ = null, string? card = null, string? doing = null)
    {
        lock (Gate)
        {
            if (_file == null) return;
            var next = _now with { Page = page ?? _now.Page, Organ = organ ?? _now.Organ, Card = card ?? _now.Card, Doing = doing ?? _now.Doing };
            if (next == _now) return;
            _now = next with { Last = DateTime.Now };
            Write();
        }
    }

    /// <summary>Says what is being done until it is disposed, then what was said before it.</summary>
    public static IDisposable During(string doing)
    {
        string before;
        lock (Gate) before = _now.Doing;
        Note(doing: doing);
        return new Back(before);
    }

    private sealed class Back(string before) : IDisposable { public void Dispose() => Note(doing: before); }

    /// <summary>An orderly end: nothing will be asked at the next start.</summary>
    public static void End()
    {
        lock (Gate)
        {
            if (_file is not { } file) return;
            _file = null;
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file!)!);
            File.WriteAllText(_file!, JsonSerializer.Serialize(_now));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The mark in the file; one that cannot be read (cut by the crash itself) is still a session that did not end.</summary>
    private static Mark? Read(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Mark>(File.ReadAllText(file)) : null; }
        catch (JsonException) { return new Mark { Last = File.GetLastWriteTime(file) }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------------ the words

    public static string Title => L.T("L'ultima volta Ripieno si è chiuso all'improvviso");
    public static string Question => L.T("Vuoi aiutarci a capire perché? Il rapporto dice che cosa stava facendo Ripieno, il computer e la scheda audio, senza il tuo nome. Non parte niente da solo: lo mandi tu per posta, oppure lo copi e lo incolli nella pagina delle segnalazioni.");
    public static string No => L.T("No, grazie");

    /// <summary>The session in one line, for the log and at the top of the report (in the program's own Italian names, as the log).</summary>
    public static string Line(Mark m) => string.Create(CultureInfo.InvariantCulture,
        $"Ripieno {m.Version}, aperto {m.Started:yyyy-MM-dd HH:mm:ss}, ultima cosa fatta {m.Last:yyyy-MM-dd HH:mm:ss}; pagina «{m.Page}», organo «{m.Organ}», scheda «{m.Card}», stava facendo «{m.Doing}»");

    /// <summary>The report of the sudden end: that session first, then everything <see cref="SelfCheck"/> says of the PC.</summary>
    public static string Report(Mark was, IReadOnlyList<CheckLine> lines) =>
        SelfCheck.Masked(L.T("CHIUSURA IMPROVVISA") + "\n" + Line(was) + "\n\n") + SelfCheck.Report(lines);
}
