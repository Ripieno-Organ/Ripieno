using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Ripieno.Core.Io;

namespace Ripieno.Player.Services;

/// <summary>
/// The newer Ripieno put in the place of the old one on Windows, the one owner (30 Dec 2026). A program cannot replace its own
/// files while it runs, so the new one does it: unpacked in the work folder and started with <see cref="Argument"/>, it waits
/// for the old one to end, changes the files and opens it again from its usual folder, so every link to it stays good.
/// First everything is copied beside (<see cref="Prepare"/>, the slow part, which can fail with no harm), then only renames on
/// the same disk: the old files go into «versione-precedente», from where the old version still opens, and come back if
/// anything goes wrong. Only the files of the program are touched: what else the user keeps in that folder stays.
/// </summary>
public static class UpdateInstall
{
    /// <summary>--completa-aggiornamento &lt;folder of the program&gt; [&lt;process to wait for&gt;]</summary>
    public const string Argument = "--completa-aggiornamento";
    public const string Exe = "Ripieno.exe";

    /// <summary>The files a published program is made of, one per line (written by tools\publish-app.ps1): what the next update takes away.</summary>
    internal const string ListName = "file-del-programma.txt";
    internal const string NewName = "versione-nuova", OldName = "versione-precedente";

    public static string Folder => Path.Combine(OrganSession.WorkFolder, "aggiornamento");
    /// <summary>The new program unpacked, or built from its sources (tools\aggiorna-da-sorgenti.ps1 names it too).</summary>
    public static string Staged => Path.Combine(Folder, "programma");
    private static string OutcomeFile => Path.Combine(Folder, "esito.json");

    internal sealed record Outcome(string Version, string? Error, string Previous);

    /// <summary>The folder can be written in (a program unpacked under C:\Program Files cannot).</summary>
    public static bool CanWrite(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, ".ripieno-prova-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>What an update given up or done left in the work folder and beside the program goes away (never the previous version).</summary>
    public static void Clean(string target)
    {
        foreach (string left in new[] { Folder, Path.Combine(target, NewName), Path.Combine(target, NewName + ".part") })
            if (Directory.Exists(left)) Directory.Delete(left, recursive: true);
    }

    /// <summary>The new program (<see cref="Staged"/>) started to take the place of this one, which must end right after.</summary>
    public static void Start(string program) =>
        Process.Start(new ProcessStartInfo(program)
        {
            UseShellExecute = false, WorkingDirectory = Folder,
            ArgumentList = { Argument, ProgramUpdate.ProgramFolder, Environment.ProcessId.ToString() },
        })?.Dispose();

    /// <summary>The run of the new program that changes the files (Program.Main, no window): 0 = done. The outcome is told by the Ripieno it opens.</summary>
    public static int Run(string[] args)
    {
        int at = Array.IndexOf(args, Argument);
        if (at + 1 >= args.Length) return 2;
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[at + 1]));
        string source = ProgramUpdate.ProgramFolder;
        string? error = null;
        try
        {
            L.Use(PlayerSettings.Load().Language);
            // Only over a Ripieno, and never over itself
            if (!File.Exists(Path.Combine(target, Exe)) || Same(source, target)) return 2;
            if (at + 2 < args.Length && int.TryParse(args[at + 2], out int old) && !Ended(old, TimeSpan.FromMinutes(2)))
                throw new IOException(L.T("Ripieno era ancora aperto."));
            if (!Directory.Exists(Path.Combine(target, NewName))) Prepare(source, target);
            Swap(target, TimeSpan.FromSeconds(20));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("aggiornamento", ex);
            error = ex.Message;
        }
        try
        {
            Directory.CreateDirectory(Folder);
            SafeFile.WriteAllText(OutcomeFile, JsonSerializer.Serialize(new Outcome(AppInfo.Version, error, Path.Combine(target, OldName))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("esito dell'aggiornamento", ex); }
        Process.Start(new ProcessStartInfo(Path.Combine(target, Exe)) { UseShellExecute = false, WorkingDirectory = target, ArgumentList = { Ripieno.Avalonia.SingleInstance.AfterRestart } })?.Dispose();
        return error == null ? 0 : 1;
    }

    private static bool Ended(int process, TimeSpan patience)
    {
        try
        {
            using var old = Process.GetProcessById(process);
            return old.WaitForExit(patience);
        }
        catch (ArgumentException) { return true; }   // already gone
    }

    private static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ the files

    /// <summary>The new files copied whole beside the old ones, in <paramref name="target"/>\versione-nuova: nothing in use is touched yet.</summary>
    public static void Prepare(string source, string target)
    {
        string beside = Path.Combine(target, NewName), part = beside + ".part";
        foreach (string left in new[] { part, beside }) if (Directory.Exists(left)) Directory.Delete(left, recursive: true);
        foreach (string file in Files(source))
        {
            string to = Path.Combine(part, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(source, file), to);
        }
        Directory.Move(part, beside);   // the name says it is whole
    }

    /// <summary>
    /// The files of versione-nuova put in place, the old ones moved to versione-precedente. Any failure puts everything back as
    /// it was and is thrown. A file held for a moment (an antivirus, a process still ending) is waited for.
    /// </summary>
    internal static void Swap(string target, TimeSpan patience)
    {
        string from = Path.Combine(target, NewName), old = Path.Combine(target, OldName);
        var files = Files(from);
        if (!files.Contains(Exe, StringComparer.OrdinalIgnoreCase)) throw new IOException(from);
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
        var done = new Stack<(string From, string To)>();
        var until = Stopwatch.StartNew();
        void Move(string a, string b)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(b)!);
            while (true)
            {
                try { File.Move(a, b); break; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && until.Elapsed < patience) { Thread.Sleep(200); }
            }
            done.Push((a, b));
        }
        try
        {
            // The files of the old program first, those the new one no longer has too; the exe last, so that it opens to the end
            foreach (string file in files.Union(Listed(target), StringComparer.OrdinalIgnoreCase).OrderBy(IsExe))
                if (File.Exists(Path.Combine(target, file))) Move(Path.Combine(target, file), Path.Combine(old, file));
            foreach (string file in files.OrderBy(IsExe)) Move(Path.Combine(from, file), Path.Combine(target, file));
        }
        catch
        {
            foreach (var (a, b) in done)
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(a)!); File.Move(b, a); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("file non rimesso a posto " + a, ex); }
            }
            throw;
        }
        try { Directory.Delete(from, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("cartella non tolta " + from, ex); }
    }

    private static bool IsExe(string file) => file.Equals(Exe, StringComparison.OrdinalIgnoreCase);

    private static List<string> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).ToList();

    /// <summary>The files the program in <paramref name="folder"/> says it is made of; a line that leads out of the folder is not followed.</summary>
    private static IEnumerable<string> Listed(string folder)
    {
        string list = Path.Combine(folder, ListName);
        if (!File.Exists(list)) return [];
        string inside = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        return File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0 && Path.GetFullPath(Path.Combine(folder, l)).StartsWith(inside, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    // ------------------------------------------------------------------ what is told after it

    /// <summary>What the update before this start did, to be told once; null = none. What it left in the work folder goes away.</summary>
    public static (string Title, string Text)? Told()
    {
        try
        {
            if (!File.Exists(OutcomeFile)) return null;
            var outcome = JsonSerializer.Deserialize<Outcome>(File.ReadAllText(OutcomeFile));
            File.Delete(OutcomeFile);
            // The one that changed the files may still be ending: its folder goes behind, or at the next update
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                try { Clean(ProgramUpdate.ProgramFolder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            });
            return outcome == null ? null : Words(outcome);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AudioLoadLog.AppendError("esito dell'aggiornamento", ex);
            return null;
        }
    }

    internal static (string Title, string Text) Words(Outcome outcome) => outcome.Error is { } error
        ? (ProgramUpdate.Failed, L.F("Non sono riuscito a mettere la versione {0}: {1} È rimasta quella di prima.", outcome.Version, error))
        : (L.F("Ripieno è aggiornato alla versione {0}", outcome.Version), L.F("La versione di prima è conservata: se qualcosa non va, apri Ripieno.exe che trovi in {0}", outcome.Previous));
}
