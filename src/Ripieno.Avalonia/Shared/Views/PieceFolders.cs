using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// What the touch file picker reads from the disk, without drawing anything: the folders of a folder, the usual places
/// and disks of the PC, the files of the kinds wanted, the line «Archivio › Comunione», how many files a folder holds.
/// The one way Ripieno chooses a file or a folder (5 Dec 2026, user: «tutte le volte che si apre o salva un file in
/// Ripieno usare la stessa modalità di canti»): read by Pages/TouchFilePicker.cs. Only reads: nothing is moved,
/// renamed or deleted. <paramref name="root"/> = the song archive (null = none set); <paramref name="kinds"/> = what
/// the files end with (".wav", "*.Organ.Hauptwerk.xml"; none = only folders are chosen); <paramref name="allInArchive"/>
/// = inside the archive the loose music too, not only the confirmed cantos; <paramref name="byMoments"/> = inside the
/// archive the moments as folders (a piece is opened), not the real folders (a file is saved, a folder chosen).
/// </summary>
internal sealed class PieceFolders(string? root, IReadOnlyCollection<string> kinds, bool allInArchive = false, bool byMoments = false)
{
    public string? Root => root;

    // ------------------------------------------------------------------ the archive by moments
    // 20 Dec 2026, user: «prima avevo le cartelle e andavo in quelli di uscita, ora come faccio a capirlo?» - the archive
    // is one folder since 19 Dec: a picker that opens a piece shows inside it the moments as folders, read from the tags
    // by the same owners as the Canti page (CantoLibrary.All, CantiFolders.Moments/ListFor), organ pieces always in.

    // A moment shown as a folder: the archive + "\?" + its name («?» is never in a real file name); "?" alone = «Senza momento»
    private const char MomentMark = '?';

    // The archive's index, read once while the picker is open (the tile counts read it from other threads too)
    private readonly Lazy<IReadOnlyList<CantoTagged>> _all = new(() => root == null ? [] : CantoLibrary.All(root));

    /// <summary>True when the picker shows the archive by moments: its index must be read before the page is drawn.</summary>
    public bool NeedsArchive => byMoments && root != null;

    /// <summary>Reads the archive's index now (off the screen's thread, inside TouchFilePicker's busy box), so drawing the page waits for nothing.</summary>
    public void ReadArchive()
    {
        if (root != null && Directory.Exists(root)) _ = _moments.Value;
    }

    /// <summary>The place of <paramref name="moment"/> in the archive, opened like a folder.</summary>
    public string MomentPlace(string moment) => Path.Combine(root ?? "", MomentMark + moment);

    /// <summary>The moment a place stands for ("" = «Senza momento»), null for a real folder.</summary>
    public string? MomentIn(string? folder)
    {
        if (!byMoments || folder == null || root == null) return null;
        string name = Path.GetFileName(folder);
        return name.Length > 0 && name[0] == MomentMark && Path.GetDirectoryName(folder) is { } parent && IsRoot(parent) ? name[1..] : null;
    }

    // The pieces of a moment: its confirmed cantos and organ pieces, and (when loose music is wanted) the files to set up
    private List<string> PiecesOfMoment(string moment)
    {
        var listing = CantiFolders.ListFor(_all.Value, root!, moment, organPieces: true);
        return listing.Confirmed.Concat(listing.Loose).Select(p => p.Path).Where(IsWanted).ToList();
    }

    // The moments holding something, in the order of the Mass, «Senza momento» last; worked out once (it lists the
    // archive's folder for the loose files), inside the busy box by ReadArchive
    private IEnumerable<(string Name, string Path)> Moments() => _moments.Value;

    private List<(string Name, string Path)> MomentsNow() =>
        CantiFolders.Moments(_all.Value, root!, null, organPieces: true)
            .Where(m => m.Count > 0 || (allInArchive && PiecesOfMoment(m.Name).Count > 0))
            .Select(m => (CantiFolders.MomentTitle(m.Name), MomentPlace(m.Name))).ToList();

    private Lazy<List<(string Name, string Path)>>? _momentsMade;
    private Lazy<List<(string Name, string Path)>> _moments => _momentsMade ??= new(MomentsNow);

    private bool ByMomentsAt(string folder) => byMoments && IsRoot(folder);

    /// <summary>
    /// Where a piece found by «Cerca» lives, shown after its name: inside the archive opened by moments its moments
    /// («Senza momento» when none), elsewhere the folder it lies in.
    /// </summary>
    public string WhereText(string file)
    {
        if (byMoments && root != null && Inside(file, root) &&
            _all.Value.FirstOrDefault(c => string.Equals(c.Path, file, StringComparison.OrdinalIgnoreCase)) is { } canto)
            return canto.Moments.Count == 0 ? CantiFolders.MomentTitle(CantiFolders.NoMoment) : string.Join(", ", canto.Moments.Select(L.T));
        return L.T(Path.GetFileName(Path.GetDirectoryName(file) ?? ""));
    }

    // What a wanted file ends with: «*.organ» and «.organ» alike, so patterns with two dots (*.Organ.Hauptwerk.xml) work too
    private readonly string[] _suffixes = kinds.Select(k => k.TrimStart('*')).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static readonly string[] MusicKinds = [".cantoRipieno", ".mid", ".midi", ".mxl", ".musicxml", ".xml", ".gabc", ".pdf"];

    /// <summary>Music is asked (counted as «brani», shown with ♪); else any file (counted as «file», shown with its extension).</summary>
    public bool Music => _suffixes.Length > 0 && _suffixes.All(k => MusicKinds.Contains(k, StringComparer.OrdinalIgnoreCase) || k.StartsWith(".png") || k.StartsWith(".jp") || k.StartsWith(".tif") || k.StartsWith(".bmp"));

    /// <summary>Only folders are chosen (no kinds of file asked).</summary>
    public bool FoldersOnly => _suffixes.Length == 0;

    /// <summary>Where the picker opens: <paramref name="start"/> when it is a folder still there, else the archive, else the PC's places.</summary>
    public string? StartAt(string? start) =>
        start != null && Directory.Exists(start) && !(byMoments && Inside(start, root)) ? start : root != null && Directory.Exists(root) ? root : null;

    private bool IsRoot(string folder) =>
        root != null && folder.TrimEnd('\\', '/').Equals(Path.GetFullPath(root).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where «‹ Indietro» leads from <paramref name="folder"/>: the folder above, or null = the PC's list (from the archive's
    /// top or a disk's top). <paramref name="canGoUp"/> is false on the PC's list itself.
    /// </summary>
    public (bool CanGoUp, string? Target) Up(string? folder)
    {
        if (folder == null) return (false, null);
        string? parent = IsRoot(folder) ? null : Path.GetDirectoryName(folder.TrimEnd('\\'));
        // A share's top goes up to its server's shares, a server to the PC's list
        if (parent == null && !IsRoot(folder) && NetworkPlaces.ShareOf(folder) is { } share && share.Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            parent = share[..share.LastIndexOf('\\')];
        return (parent != null || NetworkPlaces.IsNetwork(folder) || Path.GetPathRoot(folder) != null, parent);
    }

    public static bool Inside(string path, string? root)
    {
        if (root == null) return false;
        try
        {
            return SongFolders.IsInside(path, root);   // the owner, with this system's separator (27 Dec 2026: «\» was never found on Linux)
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>
    /// Inside the song archive only the confirmed cantos (15 Nov 2026, user: the ones not confirmed open only from «Canti»),
    /// unless <c>allInArchive</c>; in the other folders of the PC every kind asked.
    /// </summary>
    public bool IsWanted(string file) =>
        !allInArchive && Inside(file, root)
            ? file.EndsWith(Ripieno.Player.Engine.Liturgy.CantoPackage.Extension, StringComparison.OrdinalIgnoreCase)
            : _suffixes.Any(k => file.EndsWith(k, StringComparison.OrdinalIgnoreCase)) && !Engine.Score.Omr.OmrSidecar.IsScanPage(file);

    /// <summary>
    /// A file's tile text: a music piece by its name, any other file with its extension and its size (archives, volumes:
    /// 18 Dec 2026, user: «anche la dimensione del file»).
    /// </summary>
    public string FileText(string file) => Music ? "♪  " + Path.GetFileNameWithoutExtension(file) : "📄  " + Path.GetFileName(file) + SizeOf(file);

    // «  ·  1,2 GB», or nothing when the file cannot be read now
    private static string SizeOf(string file)
    {
        try { return "  ·  " + SizeText.Of(new FileInfo(file).Length); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>The title line of a folder; null = the PC's list.</summary>
    public string Breadcrumb(string? folder)
    {
        if (folder == null) return L.T("Cartelle del PC");
        if (MomentIn(folder) is { } moment)
            return Path.GetFileName(Path.GetFullPath(root!).TrimEnd('\\')) + " › " + CantiFolders.MomentTitle(moment);
        if (root != null && Inside(folder, root))
        {
            string rel = Path.GetRelativePath(root, folder);
            var parts = new[] { Path.GetFileName(Path.GetFullPath(root).TrimEnd('\\')) }
                .Concat(rel == "." ? [] : rel.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(L.T));
            return string.Join(" › ", parts);
        }
        return NetworkPlaces.IsNetwork(folder)
            ? "🌐  " + folder.Trim('\\').Replace("\\", " › ")
            : folder.TrimEnd('\\').Replace("\\", " › ");
    }

    /// <summary>The folders to show (null = the PC's places), without hidden, system and «_» folders.</summary>
    public IEnumerable<(string Name, string Path)> FoldersOf(string? folder) =>
        folder == null ? Places()
        // A server alone («\\SERVER»): its shared folders
        : NetworkPlaces.IsServer(folder) ? NetworkPlaces.SharesOf(folder).Select(s => (Path.GetFileName(s), s))
        // The archive's top as the Canti show it: the moments in the order of the Mass (Ingresso, Kyrie… Uscita)
        // The archive when a piece is opened: its moments, from the tags (a moment holds no folder)
        : MomentIn(folder) != null ? []
        : ByMomentsAt(folder) ? Moments()
        : IsRoot(folder) ? CantiFolders.MomentFolders(folder).Select(d => (L.T(Path.GetFileName(d)), d))
        : Folders(folder);

    /// <summary>The pieces of the kinds wanted directly in <paramref name="folder"/>, by name.</summary>
    public IEnumerable<string> PiecesOf(string folder) =>
        MomentIn(folder) is { } moment ? PiecesOfMoment(moment)
        : ByMomentsAt(folder) ? []   // every piece is under its moment («Senza momento» too)
        : NetworkPlaces.IsServer(folder) ? [] : Directory.EnumerateFiles(folder).Where(IsWanted).OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase);

    /// <summary>Whether a folder tile gets its count of pieces (a whole disk, a server or a whole share is not counted).</summary>
    public static bool Counted(string path) =>
        !NetworkPlaces.IsServer(path) && NetworkPlaces.ShareOf(path)?.Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) != true &&
        Path.GetPathRoot(path)?.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) != true;

    /// <summary>The text of a folder tile, with its count when known.</summary>
    public string FolderText(string name, (int Count, bool Capped)? count) =>
        count is not { } c ? "📁  " + name
            : $"📁  {name}  ({(c.Capped ? c.Count + "+" : c.Count.ToString())} {(Music ? (c.Count == 1 ? L.T("brano") : L.T("brani")) : L.T("file"))})";

    /// <summary>The hint under the picker's title (the song bar's: a piece is played).</summary>
    public static string Hint => L.T("📁 = cartella (tra parentesi quanti brani contiene), ♪ = brano. Tocca una cartella per entrarci, un brano per suonarlo. Da qui non si sposta e non si cancella nulla.");

    /// <summary>The hint when a file is chosen to open.</summary>
    public static string OpenHint => L.T("📁 = cartella: toccala per entrarci, «‹ Indietro» torna su. Tocca il file da aprire.");

    /// <summary>The hint when several files can be chosen.</summary>
    public static string ManyHint => L.T("📁 = cartella: toccala per entrarci. Tocca un file per aprirlo; con «Più file insieme» tocchi i file che servono e poi «Apri i file scelti».");

    /// <summary>The hint when a folder is chosen.</summary>
    public static string FolderHint => L.T("Entra nella cartella che vuoi (toccala), poi premi «Scegli questa cartella». «Nuova cartella…» la crea qui.");

    /// <summary>The hint when a file is saved.</summary>
    public static string SaveHint => L.T("Entra nella cartella dove salvare (toccala), scrivi il nome in basso e premi «Salva qui». Toccando un file già presente ne prendi il nome.");

    private static IEnumerable<(string Name, string Path)> Folders(string folder) =>
        Directory.EnumerateDirectories(folder)
            .Where(d =>
            {
                string n = Path.GetFileName(d);
                if (n.StartsWith('_') || n.StartsWith('.') || n.StartsWith('$')) return false;
                try { return (File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            })
            .OrderBy(d => Path.GetFileName(d), StringComparer.CurrentCultureIgnoreCase)
            .Select(d => (L.T(Path.GetFileName(d)), d));

    /// <summary>
    /// A disk to show: on Linux and macOS .NET lists every mount, the system's own too (/proc, /sys, /snap/…: dozens, 27 Dec
    /// 2026); only the computer's disk and what the user plugged in or mounted are shown.
    /// </summary>
    internal static bool IsUsersDisk(string root) =>
        OperatingSystem.IsWindows() || root == "/" || new[] { "/media/", "/run/media/", "/mnt/", "/Volumes/" }.Any(p => root.StartsWith(p, StringComparison.Ordinal));

    /// <summary>What a disk's tile says: «Disco C: Dati · 120 GB liberi», «Disco Volume · 741 GB liberi», «Disco di sistema».</summary>
    internal static string DiskText(bool network, string name, string label, long freeBytes) =>
        L.F(network ? "Rete {0}" : "Disco {0}", name) + (label.Length > 0 ? " " + label : "")
        + (freeBytes >= 0 ? L.F("  ·  {0} liberi", SizeText.Of(freeBytes)) : "");

    /// <summary>The usual folders, the disks of this PC (mapped network drives as «Rete Z:») and the network folders remembered.</summary>
    private static IEnumerable<(string Name, string Path)> Places()
    {
        var usual = new (string Name, Environment.SpecialFolder Folder)[]
        {
            (L.T("Documenti"), Environment.SpecialFolder.MyDocuments),
            (L.T("Desktop"), Environment.SpecialFolder.DesktopDirectory),
            (L.T("Musica"), Environment.SpecialFolder.MyMusic),
        };
        // Off Windows the disk opens on bin, dev, etc…: the user's own folder has a place of its own (29 Dec 2026)
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!OperatingSystem.IsWindows() && home.Length > 0 && Directory.Exists(home)) yield return (L.T("Cartella personale"), home);
        foreach (var (name, special) in usual)
        {
            string p = Environment.GetFolderPath(special);
            if (p.Length > 0 && Directory.Exists(p)) yield return (name, p);
        }
        string downloads = Ripieno.Core.Io.UserFolders.Downloads;
        if (Directory.Exists(downloads)) yield return (L.T("Download"), downloads);
        foreach (var drive in DriveInfo.GetDrives().Where(d => IsUsersDisk(d.Name)))
        {
            bool ready;
            string label = "";
            long free = -1;
            // Off Windows the label IS the mount point again: the name alone says it (Disk.NameOfRoot: «Volume», «di sistema»)
            try { ready = drive.IsReady; if (ready) { if (OperatingSystem.IsWindows()) label = drive.VolumeLabel; free = drive.AvailableFreeSpace; } }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ready = false; }
            if (ready) yield return (DiskText(drive.DriveType == DriveType.Network, Ripieno.Core.Io.Disk.NameOfRoot(drive.Name), label, free), drive.RootDirectory.FullName);
        }
        // Not checked here: a server switched off would hold the window for seconds; opening it says so
        foreach (string place in NetworkPlaces.Remembered())
            yield return ("🌐  " + place.TrimStart('\\'), place);
    }

    /// <summary>
    /// Pieces inside the folder and its subfolders; stops at 999 so a whole disk does not hang the count. Null when the
    /// reading broke off before any was found: «(0 brani)» would be false (29 Dec 2026, Ubuntu: a home of 185 pieces said 0).
    /// </summary>
    public (int Count, bool Capped)? Count(string folder)
    {
        bool whole = true;
        int n = MomentIn(folder) is { } moment ? PiecesOfMoment(moment).Count : Under(folder, _ => true, out whole).Count;
        return n == 0 && !whole ? null : (n, n >= Cap);
    }

    /// <summary>The folder is the archive of the canti or inside it.</summary>
    public bool InRoot(string folder) => root != null && Inside(folder, root);

    /// <summary>
    /// «Solo preferiti»: the starred pieces inside the folder and its subfolders, by name (which are starred is
    /// <see cref="FavouriteCanti"/>'s).
    /// </summary>
    public List<string> FavouritesIn(string folder, PlayerSettings settings)
    {
        var found = MomentIn(folder) is { } moment ? PiecesOfMoment(moment).Where(f => FavouriteCanti.Is(settings, f)).ToList()
            : Under(folder, f => FavouriteCanti.Is(settings, f));
        found.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        return found;
    }

    /// <summary>
    /// «Cerca»: the pieces inside the folder and its subfolders that match what was typed (the rule is
    /// <see cref="PieceSearch"/>'s, the text looked in is <see cref="CantoLibrary.SearchTextOf"/>: a canto's card and tags too); with <paramref name="favourites"/> only the starred ones. By name, at most 999.
    /// </summary>
    public List<string> Matching(string folder, string typed, PlayerSettings? favourites = null)
    {
        string[] words = PieceSearch.Words(typed);
        var found = Under(folder, f => (favourites == null || FavouriteCanti.Is(favourites, f)) && PieceSearch.Matches(CantoLibrary.SearchTextOf(f), words));
        found.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        return found;
    }

    private const int Cap = 999;

    // The wanted pieces under a folder that pass `keep`, at most Cap of them: a whole disk must not hang the picker
    private List<string> Under(string folder, Func<string, bool> keep) => Under(folder, keep, out _);

    private List<string> Under(string folder, Func<string, bool> keep, out bool whole)
    {
        whole = true;
        var found = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        try
        {
            foreach (string f in Directory.EnumerateFiles(folder, "*", options))
                if (IsWanted(f) && keep(f))
                {
                    found.Add(f);
                    if (found.Count >= Cap) break;
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { whole = false; }
        return found;
    }
}
