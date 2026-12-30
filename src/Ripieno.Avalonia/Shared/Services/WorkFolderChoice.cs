using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;

namespace Ripieno.Player.Services;

/// <summary>
/// Where Ripieno keeps its working files (<see cref="OrganSession.WorkFolder"/>) when the user wants them on another disk,
/// the one owner (28 Dec 2026, a clean Ubuntu on a partition of 8.7 GB: the organs opened for their pictures, the measures
/// and FFmpeg filled the system's disk though the caches were on a big one). The choice is one small file beside the
/// settings, read before anything else needs the folder; a change is done at the next start, when nothing is open: what is
/// in the old folder is copied to the new one, the saved paths that pointed into it are rewritten, then the old is emptied.
/// The rule of 13 Nov 2026 stays: never inside a folder of organs (there «ci devono essere solo i .ripieno»).
/// </summary>
public static class WorkFolderChoice
{
    /// <summary>First line: the folder chosen. The lines after it, while a move waits for the next start: the folders to empty.</summary>
    private static string ChoiceFile => Path.Combine(DataFolderMove.SettingsFolder, "cartella-lavoro.txt");

    /// <summary>%LocalAppData%\Ripieno, ~/.local/share/Ripieno: where they are unless chosen otherwise.</summary>
    public static string Default => Path.Combine(Ripieno.Core.Io.UserFolders.LocalData, AppInfo.FolderName);

    /// <summary>Folders of the default work folder that are a developer's, never moved (the native builds live there).</summary>
    private static bool IsDevelopers(string name) =>
        name.StartsWith("native-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("bench-", StringComparison.OrdinalIgnoreCase) || name.Equals("build", StringComparison.OrdinalIgnoreCase);

    /// <summary>The work folder of this run: the one chosen when it can be reached, else the default (a disk unplugged: said in the log).</summary>
    public static string Current() => Current(ChoiceFile, Default);

    internal static string Current(string choiceFile, string @default)
    {
        string? chosen = null;
        try
        {
            if (!File.Exists(choiceFile) || (chosen = File.ReadLines(choiceFile).FirstOrDefault()?.Trim()) is not { Length: > 0 }) return @default;
            Directory.CreateDirectory(chosen);
            return chosen;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AudioLoadLog.AppendError("cartella di lavoro scelta non raggiungibile, uso quella predefinita", ex);
            Notice = L.F("La cartella di lavoro che hai scelto, {0}, non si raggiunge: forse il suo disco è scollegato. Le composizioni e le memorie degli organi che stanno lì oggi non si vedono, ma non sono perse. Collega il disco e riavvia Ripieno.", chosen);
            return @default;
        }
    }

    /// <summary>What went wrong with the folder at this start, to be told once the window is there; null = nothing.</summary>
    public static string? Notice { get; private set; }

    public static string Title => L.T("Cartella di lavoro");
    public static string Hint => L.T("I file di lavoro di Ripieno (organi aperti dalle cache, misure, FFmpeg): si rifanno da soli, ma occupano spazio. Se il disco del sistema è piccolo, mettili su un altro disco. Non dentro una cartella di organi.");
    public static string Changed => L.T("Dal prossimo avvio Ripieno lavora lì e ci sposta quello che c'è già. Riavvio ora?");
    public static string RestartNow => L.T("Riavvia ora");

    /// <summary>
    /// The user's choice (null or the default = back to the default): written for the next start. The answer is why not, or
    /// null when it is taken.
    /// </summary>
    public static string? Change(string? folder, string now, IEnumerable<string> organFolders) => Change(folder, now, organFolders, ChoiceFile, Default);

    internal static string? Change(string? folder, string now, IEnumerable<string> organFolders, string choiceFile, string @default)
    {
        try
        {
            string wanted = Full(string.IsNullOrWhiteSpace(folder) ? @default : folder);
            if (Same(wanted, now)) return L.T("È già la cartella di lavoro.");
            if (organFolders.Any(o => Inside(wanted, o) || Inside(o, wanted)))
                return L.T("Questa è una cartella di organi (o la contiene): lì stanno solo le cache. Scegli o crea un'altra cartella, per esempio «Ripieno lavoro» sullo stesso disco.");
            Directory.CreateDirectory(wanted);
            string probe = Path.Combine(wanted, ".ripieno-prova-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            if (!SameDisk(wanted, now) && Ripieno.Core.Io.Disk.FreeBytes(wanted) is { } free && Entries(now).Sum(Bytes) is var needed && free < needed + 200_000_000L)
                return L.F("Su quel disco non c'è posto: servono {0:0.0} GB, ce ne sono {1:0.0} liberi.", needed / 1e9, free / 1e9);
            Directory.CreateDirectory(Path.GetDirectoryName(choiceFile)!);
            // A move still to be finished keeps its folders to empty too (30 Dec 2026: a second choice forgot them, compositions inside)
            var toEmpty = Pending(choiceFile).Prepend(now).Where(f => !Same(f, wanted)).DistinctBy(Full, StringComparer.FromComparison(Case));
            File.WriteAllLines(choiceFile, [Same(wanted, @default) ? "" : wanted, .. toEmpty]);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return L.F("Ripieno non riesce a scrivere in quella cartella: {0}", ex.Message);
        }
    }

    private static List<string> Pending(string choiceFile) =>
        File.Exists(choiceFile) ? File.ReadAllLines(choiceFile).Skip(1).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : [];

    /// <summary>A move waits, and this run works in the folder it goes to: <see cref="FinishMove(string)"/> has something to do.</summary>
    public static bool MovePending(string workFolder)
    {
        try { return Pending(ChoiceFile).Count > 0 && Same(File.ReadLines(ChoiceFile).First().Trim() is { Length: > 0 } chosen ? chosen : Default, workFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>
    /// At the start, before the settings are read and anything is opened (App.cs, with a window that says so): the move a
    /// change asked for. True when it was done. What cannot be moved stays where it is and the move is tried again at the
    /// next start: first everything is copied whole, then the saved names follow, only then the old folder is emptied.
    /// </summary>
    public static bool FinishMove(string workFolder) => FinishMove(workFolder, ChoiceFile, DataFolderMove.SettingsFolder);

    internal static bool FinishMove(string workFolder, string choiceFile, string settingsFolder)
    {
        try
        {
            if (Pending(choiceFile) is not { Count: > 0 } olds) return false;
            string chosen = File.ReadLines(choiceFile).First().Trim();
            // the disk chosen is not there today and this run works in the default: the move waits for it
            if (chosen.Length > 0 && !Same(chosen, workFolder)) return false;
            foreach (string old in olds.Where(o => !Same(o, workFolder) && Directory.Exists(o)))
            {
                // The compositions are the user's own work, all the rest can be made again: they go first
                var entries = Entries(old).OrderBy(e => Path.GetFileName(e) == Compositions ? 0 : 1).ToList();
                foreach (string entry in entries)
                {
                    string dest = Path.Combine(workFolder, Path.GetFileName(entry));
                    if (Directory.Exists(entry)) CopyMissing(entry, dest); else Ripieno.Core.Io.SafeFile.CopyMissing(entry, dest);
                }
                FollowOrgans(settingsFolder, old, workFolder);
                foreach (string entry in entries)
                    if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true); else File.Delete(entry);
                AudioLoadLog.AppendNote("cartelle", "cartella di lavoro spostata da " + old + " a " + workFolder);
            }
            File.WriteAllLines(choiceFile, [chosen]);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartella di lavoro non spostata", ex);
            Notice = L.F("La cartella di lavoro non è stata spostata del tutto: {0}\nNiente è andato perso: Ripieno ci riprova al prossimo avvio.", ex.Message);
            return false;
        }
    }

    private const string Compositions = "Composizioni";

    /// <summary>
    /// What the user set on the organs opened in the old folder follows them: the paths inside the settings files, the memories
    /// and the voicing (named by the organ's path), and for a composition the code of its own path in the name of its folder.
    /// </summary>
    /// <param name="justOpened">Only «Aperti» moves (from beside the packages, <see cref="WorkFolderMove"/>): the other paths stay.</param>
    internal static void FollowOrgans(string settingsFolder, string old, string now, bool justOpened = false)
    {
        if (justOpened) DataFolderMove.RewritePaths(settingsFolder, Path.Combine(old, SampleCache.OpenedFolder), Path.Combine(now, SampleCache.OpenedFolder));
        else DataFolderMove.RewritePaths(settingsFolder, old, now);
        string opened = Path.Combine(old, SampleCache.OpenedFolder);
        if (Directory.Exists(opened))
            foreach (string organ in Directory.EnumerateFiles(opened, "*.organ", SearchOption.AllDirectories))
                CombinationStore.Follow(settingsFolder, organ, Path.Combine(now, Path.GetRelativePath(old, organ)));
        string compositions = Path.Combine(old, Compositions);
        if (!Directory.Exists(compositions)) return;
        foreach (string file in Directory.EnumerateFiles(compositions, "*" + OrganComposition.Extension))
            try
            {
                var c = OrganComposition.Read(file);
                string moved = Path.Combine(now, Path.GetRelativePath(old, file));
                string before = CompositionBuilder.OrganPathOf(file, c, old), halfway = Path.Combine(now, Path.GetRelativePath(old, before)), after = CompositionBuilder.OrganPathOf(moved, c, now);
                DataFolderMove.RewritePaths(settingsFolder, Path.GetDirectoryName(halfway)!, Path.GetDirectoryName(after)!);
                CombinationStore.Follow(settingsFolder, before, after);
                CombinationStore.Follow(settingsFolder, halfway, after);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("composizione non letta nello spostamento " + file, ex);
            }
    }

    /// <summary>What of a work folder is moved: all but a developer's builds.</summary>
    private static IEnumerable<string> Entries(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFileSystemEntries(folder).Where(e => !IsDevelopers(Path.GetFileName(e))) : [];

    private static long Bytes(string entry) =>
        File.Exists(entry) ? new FileInfo(entry).Length : new DirectoryInfo(entry).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    /// <summary>Copies every file not already there, keeping the dates (another disk: a move would be a copy anyway).</summary>
    internal static void CopyMissing(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            Ripieno.Core.Io.SafeFile.CopyMissing(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }

    /// <summary>On Windows the drive letter tells; elsewhere it cannot be known, and the room is always looked at.</summary>
    private static bool SameDisk(string a, string b) => OperatingSystem.IsWindows() && string.Equals(Path.GetPathRoot(Full(a)), Path.GetPathRoot(Full(b)), Case);

    private static string Full(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static StringComparison Case => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool Same(string a, string b) => string.Equals(Full(a), Full(b), Case);

    /// <summary>True when <paramref name="folder"/> is <paramref name="parent"/> or inside it.</summary>
    private static bool Inside(string folder, string parent) =>
        Same(folder, parent) || Full(folder).StartsWith(Full(parent) + Path.DirectorySeparatorChar, Case);
}
