using System.IO;
using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Services;

/// <summary>
/// A confirmed canto of the archive: its package, the name shown and the subfolder it sits in (Tutto l'anno, Natale...).
/// <paramref name="From"/> = the moment whose folder holds it, when it is listed under another moment by «Anche per».
/// </summary>
public sealed record CantoEntry(string Path, string Title, string Group, string? From = null)
{
    /// <summary>What «Cerca» looks in (<see cref="CantoTagged.SearchText"/> for a canto of the archive's index); the title when nothing more is known.</summary>
    public string SearchText { get; init; } = Title;
}

/// <summary>
/// A confirmed canto of the archive with its tags read: its moments (main one first), its season, the moment folder it
/// still lies under (null in the archive's one folder), whether its moments are tags inside it, whether it is an organ piece.
/// </summary>
public sealed record CantoTagged(string Path, string Title, IReadOnlyList<string> Moments, string Season, string? FolderMoment, bool Tagged, bool MusicOnly, PieceCard Card)
{
    /// <summary>Everything «Cerca» looks in: the title, the card (composer, form, collection, catalogue, labels), the moments, the season.</summary>
    public string SearchText { get; } = CantoLibrary.SearchWords(Title, Card, Season, Moments);

    /// <summary>What it is listed under, in every list (Canti, «Scegli canto…», Prove): a canto its season, an organ piece its composer.</summary>
    public string Group => MusicOnly ? Card.Composer : Season;

    /// <summary>This canto as a row of «Scegli canto…».</summary>
    public CantoEntry Entry(string? from = null) => new(Path, Title, Group, from) { SearchText = SearchText };
}

/// <summary>
/// The confirmed cantos (6 Nov 2026, user: what the Liturgia picks must already be set up with stanzas and refrain; the
/// import and the changes are made in «Canti», saved as confirmed in the canto folder). A confirmed canto is a
/// .cantoRipieno package in the moment's folder of the archive (Impostazioni › Cartelle › Canti), in any subfolder.
/// </summary>
public static partial class CantoLibrary
{
    /// <summary>The archive root, when it is set and reachable.</summary>
    public static string? Root(PlayerSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.SongsFolder) && Directory.Exists(settings.SongsFolder) ? settings.SongsFolder : null;

    /// <summary>The folder of <paramref name="moment"/> in the archive, null when the archive has none.</summary>
    public static string? MomentFolder(PlayerSettings settings, string moment) =>
        Root(settings) is { } root ? SongFolders.MomentFolder(root, moment) : null;

    /// <summary>The subfolders of a moment's folder (the seasons: Tutto l'anno, Natale...), by name.</summary>
    public static IReadOnlyList<string> Groups(string momentFolder)
    {
        try
        {
            return Directory.EnumerateDirectories(momentFolder).Select(Path.GetFileName).OfType<string>()
                .Where(IsShownFolder).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A folder the organist sees: the hidden ones («.git») and Ripieno's own («_Cestino») are not. The ONE rule, for every list of folders.</summary>
    public static bool IsShownFolder(string name) => !name.StartsWith('.') && !name.StartsWith('_');

    /// <summary>
    /// Where a canto of this name is now in the archive (7 Nov 2026: moved with «Sposta…», the repertoire still had the
    /// old folder), also under the name it was given later with «Nome…» (<see cref="NoteRename"/>); null when the archive has none.
    /// </summary>
    public static string? Find(PlayerSettings settings, string fileName)
    {
        if (Root(settings) is not { } root || fileName.Length == 0) return null;
        try
        {
            // The name itself, then the names it took one after the other (a chain never longer than the renames kept)
            for (int step = 0; step <= settings.RenamedCanti.Count; step++)
            {
                if (Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories)
                        // never one in the bin (30 Dec 2026: the canto thrown away came back in the Mass for the renamed one)
                        .FirstOrDefault(f => Place(root, f).Group != null) is { } found) return found;
                if (!settings.RenamedCanti.TryGetValue(fileName, out string? later) || later.Length == 0) return null;
                fileName = later;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// A canto renamed with «Nome…»: the repertoires of the Liturgia know it by its old file name, so the new one is kept
    /// for <see cref="Find"/> (19 Dec 2026: a canto renamed was «non letto» in the Mass it was already in). Without saving;
    /// true when something changed (the caller saves the settings).
    /// </summary>
    public static bool NoteRename(PlayerSettings settings, string oldPath, string newPath)
    {
        string was = Path.GetFileName(oldPath), now = Path.GetFileName(newPath);
        if (was.Length == 0 || now.Length == 0 || string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) return false;
        settings.RenamedCanti.Remove(now);   // the name is taken again: it no longer points elsewhere
        settings.RenamedCanti[was] = now;
        return true;
    }

    /// <summary>
    /// The confirmed cantos of <paramref name="moment"/>, by season then name: every package of the archive whose moments
    /// (<see cref="MomentsOf(PlayerSettings, string)"/>: its tags, or its folder and «Anche per») hold it, wherever it lies,
    /// under its season (Natale stays Natale); the bin and the hidden folders are not looked at. Empty without archive.
    /// One sent back «Da sistemare» is not among them (24 Dec 2026, user: «in liturgia solo quelli confermati»).
    /// </summary>
    public static IReadOnlyList<CantoEntry> For(PlayerSettings settings, string moment)
    {
        string wanted = CatalogueName(moment);
        return All(settings).Where(c => !c.Card.ToFix && c.Moments.Any(m => Same(m, wanted)))
            // «da …» only for a canto of before the tags that lies under another moment and is here by «Anche per»
            .Select(c => c.Entry(!c.Tagged && c.FolderMoment != null && !Same(c.FolderMoment, wanted) ? c.FolderMoment : null))
            .OrderBy(e => e.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Every confirmed canto and organ piece of the archive as rows of «Scegli canto…» (Prove), by group then title; null without archive.</summary>
    public static IReadOnlyList<CantoEntry>? Whole(PlayerSettings settings) =>
        Root(settings) == null ? null
        : All(settings).Select(c => c.Entry()).OrderBy(e => e.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// The ONE text «Cerca» looks in for a piece, wherever it is searched (Canti, «Scegli canto…» of Liturgia and Prove,
    /// the picker of «Suona MIDI»): title, card (composer, form, collection, catalogue, labels), season, moments.
    /// </summary>
    internal static string SearchWords(string title, PieceCard card, string season, IEnumerable<string> moments) =>
        string.Join(" ", new[] { title, card.Words, season }.Concat(moments).Where(w => w.Length > 0));

    /// <summary>
    /// The same text for a file met while walking folders (the file picker): a canto package says its card and tags
    /// (read once per version of the file), any other file only its name.
    /// </summary>
    public static string SearchTextOf(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (!CantoPackage.IsPackage(path)) return name;
        var tags = TagsOf(path);
        return name + " " + SearchWords(TitleOf(path), CardOf(tags, path), tags.Season ?? "", MomentsOf(tags, null));
    }

    /// <summary>
    /// Every confirmed canto of the archive with what it says of itself (19 Dec 2026: the archive is one folder, the
    /// Canti page and the Liturgia filter this list): its moments (<see cref="MomentsOf(PlayerSettings, string)"/>), its
    /// season, whether it is an organ piece. The bin and the hidden folders are not looked at; by title. The tags are
    /// read once per version of each file and kept on the disk (CantoLibrary.Index.cs), so only a package that changed is
    /// opened again. Reads the network: off the UI thread when the archive may be big (the Canti page shows <see cref="Known"/> first).
    /// </summary>
    public static IReadOnlyList<CantoTagged> All(PlayerSettings settings) =>
        Root(settings) is { } root ? All(root) : [];

    /// <summary>The same for the archive at <paramref name="root"/> (the file picker knows the archive, not the settings).</summary>
    public static IReadOnlyList<CantoTagged> All(string root)
    {
        var listed = Packages(root, out bool wasListed);
        var all = Build(root, listed.Select(p => (p.Path, TagsOf(p.Path, p.Written))));
        if (wasListed) KeepOnly(root, listed);   // (the server gone in the middle: nothing is forgotten)
        SaveIndex();
        return all;
    }

    /// <summary>The index made from packages whose tags are known: the bin and the hidden folders left out, by title.</summary>
    private static List<CantoTagged> Build(string root, IEnumerable<(string Path, CantoPackage.Tags Tags)> packages)
    {
        var all = new List<CantoTagged>();
        foreach (var (path, tags) in packages)
        {
            var (folderMoment, group) = Place(root, path);
            if (group == null) continue;   // in the bin or in a hidden folder
            all.Add(new CantoTagged(path, TitleOf(path), MomentsOf(tags, folderMoment), tags.Season ?? group, folderMoment, tags.Moments.Count > 0, tags.MusicOnly, CardOf(tags, path)));
        }
        all.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Title, b.Title));
        return all;
    }

    /// <summary>The card of a piece: what is written in it, each empty field read off its title (PieceCard.Recognise).</summary>
    private static PieceCard CardOf(CantoPackage.Tags tags, string path) => (tags.Card ?? PieceCard.Empty).Or(PieceCard.Recognise(TitleOf(path)));

    /// <summary>The card of the piece at <paramref name="path"/> as the archive lists it (written fields first, the rest off the title).</summary>
    public static PieceCard CardOf(string path) => CardOf(TagsOf(path), path);

    /// <summary>The moments chosen for a canto in the order they are written: its main one first while it is still among them.</summary>
    public static List<string> MainFirst(IEnumerable<string> chosen, string? main) =>
        chosen.OrderBy(m => main != null && Same(m, main) ? 0 : 1).ToList();

    /// <summary>
    /// The moments of a confirmed canto written into it as tags (the «Momenti» box of the Canti page), its season kept;
    /// the error to tell, or null. The editor writes them with its own «Salva» (CantoEditing.SetMoments).
    /// </summary>
    public static string? SetMoments(PlayerSettings settings, string package, IReadOnlyList<string> moments) =>
        SetMoments(settings, package, moments, TagsOf(package).Season);

    /// <summary>The same with the season chosen too (the «Momenti» box): null = «Tutto l'anno», no season written.</summary>
    public static string? SetMoments(PlayerSettings settings, string package, IReadOnlyList<string> moments, string? season)
    {
        if (moments.Count == 0) return null;
        try
        {
            CantoPackage.SetTags(package, MainFirst(moments, MomentOf(settings, package)), season);
            Forget(package);
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>
    /// A confirmed canto sent back among those «Da sistemare» (<paramref name="on"/>) or confirmed again: the
    /// <see cref="PieceCard.ToFixLabel"/> label written into it, everything else kept (PieceCard owns the mark); the error
    /// to tell, or null.
    /// </summary>
    public static string? SetToFix(string package, bool on)
    {
        try
        {
            CantoPackage.Change(package, canto => canto.Card = canto.Card.WithToFix(on));
            Forget(package);
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>
    /// The moments a canto is sung at, by catalogue name, its main one first: the tags inside it
    /// (<see cref="Canto.Moments"/>, 19 Dec 2026), and for a canto of before the tags the moment folder it lies under
    /// and its «Anche per». The ONE reader of that question; empty for a piece without tags outside every moment folder.
    /// </summary>
    public static IReadOnlyList<string> MomentsOf(PlayerSettings settings, string path)
    {
        string? folderMoment = Root(settings) is { } root && IsInside(path, root) ? Place(root, path).Moment : null;
        return MomentsOf(TagsOf(path), folderMoment);
    }

    /// <summary>The same for a canto being edited: what <paramref name="canto"/> says now, not what its file had when it was opened.</summary>
    public static IReadOnlyList<string> MomentsOf(PlayerSettings settings, string path, Canto canto) =>
        MomentsOf(new CantoPackage.Tags(canto.Moments, canto.AlsoFor, canto.Season), Root(settings) is { } root && IsInside(path, root) ? Place(root, path).Moment : null);

    internal static IReadOnlyList<string> MomentsOf(CantoPackage.Tags tags, string? folderMoment)
    {
        var said = tags.Moments.Count > 0 ? tags.Moments : folderMoment != null ? tags.AlsoFor.Prepend(folderMoment) : tags.AlsoFor;
        return said.Where(m => !string.IsNullOrWhiteSpace(m)).Select(CatalogueName).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The main moment of a canto (the first of <see cref="MomentsOf(PlayerSettings, string)"/>); null when it has none.</summary>
    public static string? MomentOf(PlayerSettings settings, string path) => MomentsOf(settings, path).FirstOrDefault();

    /// <summary>
    /// The season or group a canto of the archive is listed under: its tag (<see cref="Canto.Season"/>), else the
    /// subfolder of its moment it lies in; "" when neither says one.
    /// </summary>
    public static string SeasonOf(PlayerSettings settings, string path) =>
        TagsOf(path).Season ?? (Root(settings) is { } root && IsInside(path, root) ? Place(root, path).Group : null) ?? "";

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Where a file lies under the archive: the moment its first folder stands for (null in the archive itself) and the
    /// folders below it; Group null when one of them is not shown (the bin, «.git»).
    /// </summary>
    internal static (string? Moment, string? Group) Place(string root, string path)
    {
        string relative = Path.GetRelativePath(root, Path.GetDirectoryName(Path.GetFullPath(path)) ?? root);
        if (relative == ".") return (null, "");
        var parts = relative.Split(['\\', '/']);
        return (CatalogueName(parts[0]), parts.All(IsShownFolder) ? string.Join("\\", parts[1..]) : null);
    }

    /// <summary>The catalogue name of a moment or of one of its folder names (Mariani -> Canto mariano); the name itself otherwise.</summary>
    public static string CatalogueName(string momentOrFolder) =>
        MassMoments.All.FirstOrDefault(m => MassMoments.FolderNames(m.Name).Any(n => string.Equals(n, momentOrFolder, StringComparison.CurrentCultureIgnoreCase)))?.Name
        ?? momentOrFolder;

    /// <summary>
    /// The archive a chosen folder stands for: the folder itself, or, when it is a moment or lies inside one
    /// (Canti\Ingresso, Canti\Ingresso\Avvento), the folder holding that moment. The ONE rule for it, used when the archive
    /// is chosen in Impostazioni and when a saved archive is opened (18 Dec 2026: Canti\Ingresso\Avvento was saved as the
    /// archive and got the 43 moment folders made inside it).
    /// </summary>
    public static string ArchiveFor(string folder)
    {
        string archive = folder.TrimEnd('\\', '/');
        string home = Ripieno.Core.Io.UserFolders.Of(Environment.SpecialFolder.UserProfile).TrimEnd('\\', '/');
        for (string? at = archive; at != null && Path.GetFileName(at) is { Length: > 0 } name; at = Path.GetDirectoryName(at))
        {
            // Never above «Canti» nor above the user's own folder: a user called Gloria, a parish folder called Natale are no
            // moments (30 Dec 2026: the archive under that user's own folder became the folder of all the users)
            if (string.Equals(name, "Canti", StringComparison.OrdinalIgnoreCase) || string.Equals(at, home, StringComparison.OrdinalIgnoreCase)) break;
            if (IsMomentName(name) && Path.GetDirectoryName(at) is { } parent)
                archive = parent;
        }
        return archive;
    }

    /// <summary>True when a folder of this name is a moment of the catalogue (Ingresso, Mariani...), so it is no archive root.</summary>
    public static bool IsMomentName(string folderName) =>
        MassMoments.All.Any(m => MassMoments.FolderNames(m.Name).Any(n => string.Equals(n, folderName, StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>
    /// The canto or music at <paramref name="path"/> and the files beside it that go with it («name.*»), the ONE owner of
    /// that question for «Sposta…» and the bin. Another canto whose name only starts the same way («name.breve») and what
    /// goes with it are not its files (7 Dec 2026: they were moved or binned with it).
    /// </summary>
    public static List<string> FilesOf(string path)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!, name = Path.GetFileNameWithoutExtension(path);
        // «name.ext» is its own; «name.something.ext» only when it is one of the files Ripieno keeps beside a canto (the scan
        // pages, the doubts, the title): «Salmo.22.pdf» is another piece, not a file of «Salmo» (19 Dec 2026)
        var beside = Engine.Score.Omr.OmrSidecar.Sidecars(path, path).Select(s => Path.GetFileName(s.From)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(dir, name + ".*")
            .Where(f => Path.GetFileName(f) is { } file && (!file.AsSpan(name.Length + 1).Contains('.') || beside.Contains(file)))
            .ToList();
    }

    /// <summary>
    /// Moves a confirmed canto to another folder (6 Nov 2026, user: saved under the wrong moment, "dammi la possibilità di
    /// cambiare l'assegnazione"): the package and every file beside it with the same name (the scan page, the doubts, the
    /// source read). Returns the new package path; throws IOException when a canto of that name is already there.
    /// </summary>
    public static string Move(string package, string targetFolder)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(package))!;
        string name = Path.GetFileNameWithoutExtension(package);
        var files = FilesOf(package);
        foreach (var f in files)
            if (File.Exists(Path.Combine(targetFolder, Path.GetFileName(f))))
                throw new IOException(L.F("In «{0}» c'è già «{1}».", Path.GetFileName(targetFolder), Path.GetFileName(f)));
        Directory.CreateDirectory(targetFolder);
        foreach (var f in files) File.Move(f, Path.Combine(targetFolder, Path.GetFileName(f)));
        string moved = Path.Combine(targetFolder, Path.GetFileName(package));
        Retag(moved, FolderMoment(dir), FolderMoment(targetFolder));
        return moved;
    }

    /// <summary>The moment a folder of an archive stands for (the moment folder it is or lies under); null for the archive itself.</summary>
    private static string? FolderMoment(string folder)
    {
        string full = Path.GetFullPath(folder).TrimEnd('\\', '/'), archive = Path.GetFullPath(ArchiveFor(full));
        return full.Length > archive.Length ? Place(archive, Path.Combine(full, "x")).Moment : null;
    }

    /// <summary>
    /// A canto with its moments as tags moved from one moment folder to another: the tag follows the move (the tag is the
    /// truth, so without this «Sposta…» would leave it under the old moment). A canto of before the tags needs nothing:
    /// its folder says it.
    /// </summary>
    private static void Retag(string package, string? was, string? now)
    {
        if (now == null || (was != null && Same(was, now)) || !CantoPackage.IsPackage(package)) return;
        Canto? canto;
        try { canto = CantoPackage.ReadCanto(package); }
        catch (InvalidDataException) { return; }   // not read: it has no tags that count either (TagsOf)
        if (canto is not { Moments.Count: > 0 }) return;
        var moments = canto.Moments.Select(CatalogueName).ToList();
        int at = was == null ? -1 : moments.FindIndex(m => Same(m, was));
        if (at >= 0) moments[at] = now; else moments.Insert(0, now);
        canto.SetMoments(moments);
        CantoPackage.SaveCanto(package, canto);
    }

    /// <summary>The name shown: the file name, with the dashes of the archive names (Al-tuo-Santo-altar) as spaces.</summary>
    public static string TitleOf(string path) => Path.GetFileNameWithoutExtension(path).Replace('-', ' ').Replace('_', ' ').Trim();

    /// <summary>True when <paramref name="path"/> is a package inside <paramref name="folder"/> (or one of its subfolders).</summary>
    public static bool IsInside(string path, string folder)
    {
        string f = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }
}
