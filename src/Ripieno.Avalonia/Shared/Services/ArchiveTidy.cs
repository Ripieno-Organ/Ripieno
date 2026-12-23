using System.IO;
using System.Text;
using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Services;

/// <summary>A canto to bring into the archive's one folder: its package, the files that go with it, the tags it gets.</summary>
public sealed record TidyMove(string Package, IReadOnlyList<string> Files, IReadOnlyList<string> Moments, string? Season);

/// <summary>
/// What «Sistema l'archivio» would do: the cantos to move, those left where they are because a file of the same name is
/// already in the one folder or two of them share a name (<see cref="Clashes"/>), the packages that cannot be read
/// (<see cref="Unread"/>) and the files that are no confirmed canto yet (<see cref="Loose"/>, left in their folder)./// </summary>
public sealed record TidyPlan(string Root, IReadOnlyList<TidyMove> Moves, IReadOnlyList<string> Clashes, IReadOnlyList<string> Unread,
    IReadOnlyList<string> Loose);

/// <summary>What was done: cantos moved, those that failed with the reason, the moment folders left empty and removed.</summary>
public sealed record TidyOutcome(int Moved, IReadOnlyList<string> Failed, IReadOnlyList<string> FoldersRemoved);

/// <summary>
/// «Sistema l'archivio» (19 Dec 2026, user: «unica cartella canti con il tag all'interno del canto», «mettiamo tutto
/// nella cartella principale»): every confirmed canto under a moment folder gets its moments and its season written
/// inside as tags and moves to the archive's one folder with the files that go with it. The names stay unique: two
/// files of one name are never solved here, they are left and told. The ONE owner of that move; what the moments of a
/// canto are is CantoLibrary's (<see cref="CantoLibrary.MomentsOf(CantoPackage.Tags, string?)"/>).
/// </summary>
public static class ArchiveTidy
{
    /// <summary>The dry run: reads the archive and says what <see cref="Apply"/> would do, changing nothing.</summary>
    public static TidyPlan Plan(string root)
    {
        root = Path.GetFullPath(root).TrimEnd('\\', '/');
        var wanted = new List<TidyMove>();
        var unread = new List<string>();
        var loose = new List<string>();
        foreach (string folder in Directory.EnumerateDirectories(root).Order(StringComparer.CurrentCultureIgnoreCase))
        {
            string name = Path.GetFileName(folder);
            if (!CantoLibrary.IsShownFolder(name)) continue;   // the bin, Ripieno's work folders
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => CantoLibrary.Place(root, f).Group != null).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (string package in files.Where(CantoPackage.IsPackage))
            {
                var (moment, group) = CantoLibrary.Place(root, package);
                if (!Readable(package)) { unread.Add(package); taken.Add(package); continue; }
                var tags = CantoLibrary.TagsOf(package);
                var with = CantoLibrary.FilesOf(package);
                // A folder that is no moment (Musica) says no moment; an organ piece has no season: its card says composer and collection
                wanted.Add(new TidyMove(package, with, CantoLibrary.MomentsOf(tags, CantoLibrary.IsMomentName(name) ? moment : null),
                    tags.Season ?? (tags.MusicOnly || group is not { Length: > 0 } ? null : group)));
                taken.UnionWith(with);
            }
            loose.AddRange(files.Where(f => !taken.Contains(f)));
        }

        // Unique names: a file already in the one folder, or two cantos bringing a file of the same name
        var names = wanted.SelectMany(m => m.Files).GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key!, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        bool Clashes(TidyMove move) => move.Files.Any(f => names[Path.GetFileName(f)] > 1 || File.Exists(Path.Combine(root, Path.GetFileName(f))));
        return new TidyPlan(root, wanted.Where(m => !Clashes(m)).ToList(), wanted.Where(Clashes).Select(m => m.Package).ToList(), unread, loose);
    }

    private static bool Readable(string package)
    {
        try { CantoPackage.Music(package); CantoPackage.ReadCanto(package); return true; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Does what the plan says: the tags written into each canto where it lies, then the canto and its files moved (never
    /// over a file already there). A canto that fails stays where it was, with its tags; the moment folders left without
    /// any file are removed.
    /// </summary>
    public static TidyOutcome Apply(TidyPlan plan)
    {
        int moved = 0;
        var failed = new List<string>();
        foreach (var move in plan.Moves)
        {
            try
            {
                if (move.Files.Any(f => File.Exists(Path.Combine(plan.Root, Path.GetFileName(f)))))
                    throw new IOException(L.F("In «{0}» c'è già «{1}».", Path.GetFileName(plan.Root), Path.GetFileName(move.Package)));
                CantoPackage.SetTags(move.Package, move.Moments, move.Season);
                foreach (string file in move.Files) File.Move(file, Path.Combine(plan.Root, Path.GetFileName(file)));
                moved++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                failed.Add($"{move.Package}: {ex.Message}");
            }
        }
        var removed = new List<string>();
        foreach (string folder in plan.Moves.Select(m => TopFolder(plan.Root, m.Package)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { if (RemoveIfEmpty(folder)) removed.Add(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add($"{folder}: {ex.Message}"); }
        }
        return new TidyOutcome(moved, failed, removed);
    }

    private static string TopFolder(string root, string path) =>
        Path.Combine(root, Path.GetRelativePath(root, path).Split('\\', '/')[0]);

    // A folder holding no file at any depth goes, with its empty subfolders; true when it went
    private static bool RemoveIfEmpty(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        bool empty = true;
        foreach (string sub in Directory.GetDirectories(folder)) empty &= RemoveIfEmpty(sub);
        if (!empty || Directory.EnumerateFiles(folder).Any()) return false;
        Directory.Delete(folder);
        return true;
    }

    /// <summary>The plan told in words (for the command line and, later, the box of the Canti page).</summary>
    public static string Describe(TidyPlan plan)
    {
        var text = new StringBuilder();
        string Short(string path) => Path.GetRelativePath(plan.Root, path);
        text.AppendLine($"Archivio: {plan.Root}");
        text.AppendLine($"Canti da portare nella cartella principale: {plan.Moves.Count}");
        foreach (var m in plan.Moves)
            text.AppendLine($"  {Short(m.Package)}  ->  momenti: {string.Join(", ", m.Moments)}{(m.Season != null ? $"; stagione: {m.Season}" : "")}");
        List(text, "Nomi doppi, NON spostati (rinomina o togli uno dei due, poi rilancia)", plan.Clashes.Select(Short));
        List(text, "Canti che non si leggono, NON spostati", plan.Unread.Select(Short));
        List(text, "File da sistemare (non ancora canti confermati), lasciati dove sono", plan.Loose.Select(Short));
        return text.ToString();
    }

    /// <summary>What was done, told in words.</summary>
    public static string Describe(TidyOutcome outcome)
    {
        var text = new StringBuilder();
        text.AppendLine($"Canti spostati: {outcome.Moved}");
        List(text, "Non riusciti", outcome.Failed);
        List(text, "Cartelle rimaste vuote e tolte", outcome.FoldersRemoved);
        return text.ToString();
    }

    private static void List(StringBuilder text, string title, IEnumerable<string> lines)
    {
        var all = lines.ToList();
        if (all.Count == 0) return;
        text.AppendLine($"{title}: {all.Count}");
        foreach (string line in all) text.AppendLine("  " + line);
    }

    /// <summary>
    /// The command line of Ripieno itself: «--sistema-archivio [cartella] [--davvero]». Without «--davvero» it is the dry
    /// run; the folder is the archive of the settings when not given. The report goes to the console and to a text file
    /// in the temporary folder (Ripieno is a window program: a console may show nothing). 0 = done, 1 = something was
    /// left (doubles, unread, failed), 2 = no archive.
    /// </summary>
    public static int Run(string[] args)
    {
        int at = Array.IndexOf(args, "--sistema-archivio");
        string? root = at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : CantoLibrary.Root(PlayerSettings.Load());
        var text = new StringBuilder();
        int code = 2;
        if (root == null || !Directory.Exists(root)) text.AppendLine("Nessuna cartella dei canti: scrivila dopo --sistema-archivio o impostala in Impostazioni > Cartelle.");
        else
        {
            try
            {
                var plan = Plan(CantoLibrary.ArchiveFor(root));
                text.Append(Describe(plan));
                code = plan.Clashes.Count + plan.Unread.Count > 0 ? 1 : 0;
                if (args.Contains("--davvero"))
                {
                    var outcome = Apply(plan);
                    text.AppendLine().Append(Describe(outcome));
                    if (outcome.Failed.Count > 0) code = 1;
                }
                else text.AppendLine().AppendLine("Prova a vuoto: non ho spostato niente. Per farlo davvero aggiungi --davvero.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                text.AppendLine(ex.Message);
                code = 1;
            }
        }
        string report = Path.Combine(Path.GetTempPath(), "ripieno-sistema-archivio.txt");
        try { File.WriteAllText(report, text.ToString()); text.AppendLine($"Rapporto: {report}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Console.Write(text.ToString());
        return code;
    }
}
