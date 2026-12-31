using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// A piece on the cantos' side: confirmed (a .cantoRipieno) or still «Da sistemare» (a loose file), and the group it is
/// listed under (a canto's season, an organ piece's composer).
/// </summary>
public sealed record CantiPiece(string Title, string Path, string Group, bool Confirmed)
{
    /// <summary>The kind of a loose file as shown under its title (PDF, MID, MXL…); empty for a confirmed canto.</summary>
    public string Kind => Confirmed ? "" : System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();

    /// <summary>The second line of a confirmed piece's tile (form, collection, catalogue number); empty when it has none.</summary>
    public string Detail { get; init; } = "";

    /// <summary>A confirmed canto sent back among those «Da sistemare» (<see cref="PieceCard.ToFix"/>): listed there, still opened in the editor.</summary>
    public bool ToFix { get; init; }
}

/// <summary>A moment on the left of the «Canti» page and how many confirmed cantos are tagged with it; <see cref="CantiFolders.NoMoment"/> = those with none.</summary>
public sealed record CantiMoment(string Name, int Count);

/// <summary>
/// What the «Canti» side shows for a moment (19 Dec 2026: no folders, the moments are tags inside the cantos): the
/// confirmed cantos tagged with it, each under its group, and the loose files still to set up.
/// </summary>
public sealed record CantiListing(IReadOnlyList<CantiPiece> Confirmed, IReadOnlyList<CantiPiece> Loose)
{
    /// <summary>Nothing at all for this moment (the page then explains how to import).</summary>
    public bool Empty => Confirmed.Count == 0 && Loose.Count == 0;
}

/// <summary>
/// The «Canti» page without its drawing (6 Nov 2026, user decision; by filters since 19 Dec 2026, user: «unica cartella
/// canti con il tag all'interno del canto del momento … poi lo vedi nei filtri»): the moments in the order of the Mass
/// with their counts, filtered by celebration, the cantos of a moment read from their tags (CantoLibrary.All, the one
/// reader), the organ pieces shown or not, «Cerca» on every field, removing a piece to the bin, «Sistema l'archivio»,
/// and the texts of the page. What asks a question returns the question and takes the answer.
/// </summary>
public static class CantiFolders
{
    /// <summary>The filter's entry for every moment (catalogue name, shown through L.T).</summary>
    public const string AllMoments = "Tutti i momenti";

    /// <summary>The «moment» of the cantos that say none (and of the loose files in the archive's one folder).</summary>
    public const string NoMoment = "";

    /// <summary>
    /// The «moment» of everything not confirmed, whatever its moments (30 Dec 2026, user: «una sezione non approvati ovunque
    /// siano impostati come momento»): a list of its own above the moments, never written in a canto. «?» is in no name.
    /// </summary>
    public const string ToFixEverywhere = "?";

    /// <summary>The folder where removed pieces go, inside the archive: «_» keeps it out of the moments.</summary>
    public const string BinName = "_Cestino";

    /// <summary>
    /// A moment button's width in a column of several, and what the cantos' side needs at least beside them (a tile with its
    /// star, «Momenti…» and the bin: 526 since the favourites' star, 11 Dec 2026; 600 since «Momenti…», wider than
    /// «Sposta…», 19 Dec 2026; 740 since «Da sistemare»/«Confermato», 21 Dec 2026).
    /// </summary>
    public const double MomentCellWidth = 226, CantiMinWidth = 740;

    /// <summary>The celebrations of the filter, by catalogue name: «Tutti i momenti» first.</summary>
    public static IReadOnlyList<string> Filters => [AllMoments, .. Celebrations.All.Select(c => c.Name)];

    /// <summary>
    /// The organ pieces («Solo musica») are listed with the cantos (kept while Ripieno is open, as «Solo preferiti»): with
    /// hundreds of them in an archive the organist can leave only the cantos on the page.
    /// </summary>
    public static bool ShowOrganPieces { get; set; } = true;

    public static string OrganPiecesText => L.T("Brani d'organo");
    public static string OrganPiecesTip => L.T("Mostra o nasconde i brani d'organo (solo musica) tra i canti");

    /// <summary>
    /// The archive to show: a moment saved as the archive, or a folder inside one (Canti\Ingresso\Avvento), gives the
    /// archive holding it (<see cref="CantoLibrary.ArchiveFor"/>, saved in the settings). Null = no archive set or
    /// reachable. No folder is made any more: the moments are tags (19 Dec 2026).
    /// </summary>
    public static string? PrepareRoot(PlayerSettings settings)
    {
        var root = CantoLibrary.Root(settings);
        if (root == null) return null;
        if (CantoLibrary.ArchiveFor(root) is var archive && !archive.Equals(root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) && Directory.Exists(archive))
        {
            GeneralSettings.SetSongsFolder(settings, archive);
            root = archive;
        }
        return root;
    }

    /// <summary>
    /// The folders at the top of an archive, those named like a moment first in the order of the Mass, the others after
    /// by name: for who walks the archive as files (the file picker). The Canti page has no folders: <see cref="Moments"/>.
    /// </summary>
    public static List<string> MomentFolders(string root)
    {
        List<string> folders;
        try { folders = Directory.EnumerateDirectories(root).Where(d => CantoLibrary.IsShownFolder(Path.GetFileName(d))).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { folders = []; }
        return folders.OrderBy(d => MassMoments.Find(MomentName(Path.GetFileName(d)))?.Order ?? 999)
            .ThenBy(d => Path.GetFileName(d), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// The cantos listed: all of them, or without the organ pieces (<paramref name="organPieces"/>; null = the page's
    /// switch <see cref="ShowOrganPieces"/>; the file picker asks for them always).
    /// </summary>
    public static IReadOnlyList<CantoTagged> Shown(IReadOnlyList<CantoTagged> all, bool? organPieces = null) =>
        organPieces ?? ShowOrganPieces ? all : all.Where(c => !c.MusicOnly).ToList();

    /// <summary>
    /// The moments on the left: the catalogue's in the order of the Mass (or <paramref name="celebration"/>'s, in the
    /// order of its rite), then the names the archive uses that the catalogue does not know, each with how many of the
    /// cantos shown are tagged with it; last «Senza momento», only when a canto says none or a loose file waits in the
    /// archive's one folder.
    /// </summary>
    public static List<CantiMoment> Moments(IReadOnlyList<CantoTagged> all, string root, string? celebration, bool? organPieces = null)
    {
        var counts = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        int none = 0;
        foreach (var canto in Shown(all, organPieces))
        {
            if (canto.Moments.Count == 0) none++;
            foreach (string moment in canto.Moments) counts[moment] = counts.GetValueOrDefault(moment) + 1;
        }
        if (celebration != null && Celebrations.Find(celebration) is { } found)
            return found.Moments.Distinct().Select(m => new CantiMoment(m, counts.GetValueOrDefault(m))).ToList();
        var names = MassMoments.All.OrderBy(m => m.Order).Select(m => m.Name)
            .Concat(counts.Keys.Where(k => MassMoments.Find(k) == null).Order(StringComparer.CurrentCultureIgnoreCase))
            .Distinct(StringComparer.CurrentCultureIgnoreCase);
        var moments = names.Select(m => new CantiMoment(m, counts.GetValueOrDefault(m))).ToList();
        if (none > 0 || LooseFiles(root, PackagesIn(all, root), deep: false).Count > 0) moments.Add(new CantiMoment(NoMoment, none));
        return moments;
    }

    /// <summary>A moment as named on the page («Senza momento» for <see cref="NoMoment"/>), in the chosen language.</summary>
    public static string MomentTitle(string moment) => moment == ToFixEverywhere ? ToFixText : moment.Length == 0 ? L.T("Senza momento") : L.T(moment);

    /// <summary>A moment's button: its name in the chosen language and how many confirmed cantos it holds.</summary>
    public static string MomentLabel(CantiMoment moment) =>
        moment.Count > 0 ? $"{MomentTitle(moment.Name)} ({moment.Count})" : MomentTitle(moment.Name);

    /// <summary>
    /// Columns of moments: up to 15 moments per column, so even the whole catalogue (43) stays at hand without scrolling; but
    /// never so many that the cantos' side loses its buttons (17 Nov 2026: 1280x720 and the upright 1080x1920 cut them).
    /// <paramref name="width"/> = the page's width (NaN or 0 = not known yet); <paramref name="cantiWidth"/> = what the cantos'
    /// side needs at least on that page (its tiles with «Momenti…» and the bin beside them).
    /// </summary>
    public static int MomentColumns(int moments, double width, double cantiWidth = CantiMinWidth)
    {
        int fit = double.IsNaN(width) || width <= 0 ? int.MaxValue : Math.Max(1, (int)((width - cantiWidth - 66) / MomentCellWidth));
        return Math.Max(1, Math.Min((moments + 14) / 15, fit));
    }

    /// <summary>Rows of the moments' grid for <paramref name="columns"/> columns (at least 10, so few moments keep their size).</summary>
    public static int MomentRows(int moments, int columns) => Math.Max(10, (moments + columns - 1) / columns);

    /// <summary>The cell of the grid (filled row by row) for moment <paramref name="k"/>: the moments are read down each column.</summary>
    public static int MomentCell(int k, int rows, int columns) => k % rows * columns + k / rows;

    /// <summary>The catalogue's moment for an archive folder (Mariani = Canto mariano), else the folder's own name.</summary>
    public static string MomentName(string folderName) => CantoLibrary.CatalogueName(folderName);

    // ------------------------------------------------------------------ the cantos of a moment

    /// <summary>
    /// What is shown for <paramref name="moment"/>: the confirmed cantos tagged with it by group then title (a canto
    /// under its season, an organ piece under its composer), and the files still to set up - those in the archive's one
    /// folder under <see cref="NoMoment"/>, and, in an archive not tidied yet, those lying in the moment's old folder.
    /// </summary>
    public static CantiListing ListFor(IReadOnlyList<CantoTagged> all, string root, string moment, bool? organPieces = null)
    {
        var tagged = Pieces(Shown(all, organPieces)
            .Where(c => moment.Length == 0 ? c.Moments.Count == 0 : c.Moments.Any(m => string.Equals(m, moment, StringComparison.CurrentCultureIgnoreCase))),
            c => c.Group);
        string? folder = moment.Length == 0 ? root : SongFolders.MomentFolder(root, moment);
        var files = folder == null ? []
            : LooseFiles(folder, PackagesIn(all, folder), deep: moment.Length > 0)
                .Select(f => new CantiPiece(CantoLibrary.TitleOf(f), f, Group(folder, f), false));
        // The cantos sent back «Da sistemare» come first among what is still to set up, before the files never imported
        return new CantiListing(tagged.Where(c => !c.ToFix).ToList(), [.. tagged.Where(c => c.ToFix), .. files]);
    }

    /// <summary>
    /// <see cref="ToFixEverywhere"/>: the cantos sent back «Da sistemare» under their moments' names, and the files never
    /// prepared (<paramref name="loose"/>, <see cref="AllLooseFiles"/>) under the folder they lie in; those with no moment last.
    /// </summary>
    public static List<CantiPiece> ToFix(IReadOnlyList<CantoTagged> all, string root, IReadOnlyList<string> loose)
    {
        string none = MomentTitle(NoMoment);
        string Or(string group) => group.Length == 0 ? none : group;
        return Pieces(Shown(all).Where(c => c.Card.ToFix), c => Or(MomentNames(c)))
            .Concat(loose.Select(f => new CantiPiece(CantoLibrary.TitleOf(f), f, Or(Group(root, f)), false)))
            .OrderBy(p => p.Group == none).ThenBy(p => p.Group, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(p => p.ToFix).ToList();
    }

    /// <summary>
    /// Every file of the archive still to be prepared, at any depth: it walks the whole archive, so off the screen's thread.
    /// Reads only (nothing goes inside the cantos here, the lists of a moment do that).
    /// </summary>
    public static List<string> AllLooseFiles(IReadOnlyList<CantoTagged> all, string root) => LooseFiles(root, PackagesIn(all, root), absorb: false);

    private static string MomentNames(CantoTagged canto) => string.Join(", ", canto.Moments.Select(L.T));

    /// <summary>
    /// «Cerca»: the cantos shown of the whole archive that match on any field (<see cref="CantoTagged.SearchText"/>:
    /// title, composer, form, collection, catalogue number, labels, moments, season), each under its moments' names.
    /// The rule of the match is <see cref="PieceSearch"/>'s.
    /// </summary>
    public static List<CantiPiece> Found(IReadOnlyList<CantoTagged> all, string[] words) =>
        Pieces(Shown(all).Where(c => PieceSearch.Matches(c.SearchText, words)), MomentNames);

    private static List<CantiPiece> Pieces(IEnumerable<CantoTagged> cantos, Func<CantoTagged, string> group) =>
        cantos.Select(c => new CantiPiece(c.Title, c.Path, group(c), true) { Detail = Detail(c.Card), ToFix = c.Card.ToFix })
            .OrderBy(c => c.Group, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    // Form, collection and catalogue number, when the title does not already say them
    private static string Detail(PieceCard card) =>
        string.Join(" · ", new[] { card.Form, card.Collection }.Where(w => w.Length > 0));

    private static List<string> PackagesIn(IReadOnlyList<CantoTagged> all, string folder) =>
        all.Select(c => c.Path).Where(p => CantoLibrary.IsInside(p, folder)).ToList();

    /// <summary>The subfolder (relative to <paramref name="folder"/>) a file is in, "" when it is in the folder itself.</summary>
    public static string Group(string folder, string file)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? folder;
        string root = Path.GetFullPath(folder).TrimEnd('\\', '/');
        return dir.Length > root.Length ? dir[(root.Length + 1)..] : "";
    }

    /// <summary>
    /// The music in a folder not yet confirmed: one file per name (the .mxl before the .mid, the PDF and the scans last,
    /// since reading them again takes time), leaving out what a package of the same name already holds.
    /// <paramref name="packages"/> = the confirmed cantos lying there; <paramref name="deep"/> false = the folder itself only.
    /// </summary>
    public static List<string> LooseFiles(string folder, IReadOnlyList<string> packages, bool deep = true, bool absorb = true)
    {
        string[] rank = [".mxl", ".musicxml", ".mid", ".midi", ".gabc", ".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp"];
        if (!deep) packages = packages.Where(p => Group(folder, p).Length == 0).ToList();
        var packaged = packages.Select(p => Path.Combine(Path.GetDirectoryName(p) ?? "", Path.GetFileNameWithoutExtension(p))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var option = deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var listed = Directory.EnumerateFiles(folder, "*", option).ToList();
            // What is still loose beside a confirmed canto goes inside it, so the folder holds only the cantos. Asked of the
            // ONE listing of the folder, never file by file (21 Dec 2026: 419 cantos on the server froze the screen)
            var there = listed.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool absorbed = false;
            foreach (string package in absorb ? packages : [])
            {
                try { absorbed |= Engine.Score.Omr.OmrSidecar.Absorb(package, there.Contains); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
            if (absorbed) listed = Directory.EnumerateFiles(folder, "*", option).ToList();
            return listed
                .Where(f => Array.IndexOf(rank, Path.GetExtension(f).ToLowerInvariant()) >= 0)
                // Nothing of the bin or of Ripieno's own work folders
                .Where(f => Group(folder, f).Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).All(CantoLibrary.IsShownFolder))
                // The scan pages kept beside a canto are not music to import: the first «nome.scansione.png» and, of a score read
                // from several pages, «nome.scansione-2.png»… (3 Dec 2026: those were listed and the user deleted them)
                .Where(f => !Engine.Score.Omr.OmrSidecar.IsScanPage(f))
                .GroupBy(f => Path.Combine(Path.GetDirectoryName(f) ?? "", Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase)
                .Where(g => !packaged.Contains(g.Key))
                .Select(g => g.OrderBy(f => Array.IndexOf(rank, Path.GetExtension(f).ToLowerInvariant())).First())
                .OrderBy(f => Group(folder, f), StringComparer.CurrentCultureIgnoreCase).ThenBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A group as shown: each name the program knows (Tutto l'anno, Natale...) in the current language.</summary>
    public static string FolderShown(string relative) =>
        string.Join(" › ", relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(L.T));

    // ------------------------------------------------------------------ archive, bin, where a canto goes

    /// <summary>The question before a piece goes to the bin: title, text, «Elimina», «Annulla».</summary>
    public static (string Title, string Text, string Yes, string No) RemoveQuestion(string path) =>
        (L.T("Eliminare il brano?"),
         L.F("«{0}» va nel cestino dei canti (la cartella «{1}» nell'archivio): da lì lo puoi riprendere.", CantoLibrary.TitleOf(path), BinName),
         L.T("Elimina"), L.T("Annulla"));

    /// <summary>
    /// Removes a piece (14 Nov 2026): it and the files beside it with the same name (its PDF, its reading) go to «_Cestino» in
    /// the songs archive, never deleted, so a piece removed by mistake can be taken back from there. Returns the error to tell, or null.
    /// </summary>
    public static string? Remove(PlayerSettings settings, string path)
    {
        if (CantoLibrary.Root(settings) is not { } root) return null;
        string bin = Path.Combine(root, BinName);
        try
        {
            Directory.CreateDirectory(bin);
            // One number for the canto and the files that go with it: «Gloria (2).cantoRipieno» keeps «Gloria (2).pdf» beside it
            var files = CantoLibrary.FilesOf(path);
            string name = Path.GetFileNameWithoutExtension(path);
            string In(string file, int n) => Path.Combine(bin, name + (n > 1 ? $" ({n})" : "") + Path.GetFileName(file)[name.Length..]);
            int number = 1;
            while (files.Any(f => File.Exists(In(f, number)))) number++;
            foreach (string file in files) File.Move(file, In(file, number));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("brano non eliminato " + path, ex);
            return ex.Message;
        }
    }

    /// <summary>
    /// Where a new canto is saved: the archive's one folder; a file already lying inside the archive (one of «Da
    /// sistemare» in an old moment folder) is confirmed beside itself, so it leaves that list.
    /// </summary>
    public static string TargetFor(string? file, string root) =>
        file != null && CantoLibrary.IsInside(file, root) ? Path.GetDirectoryName(Path.GetFullPath(file))! : root;

    /// <summary>The repertoire row a canto of this moment is edited as (3 verses until the canto says otherwise).</summary>
    public static RepertoireItem ItemFor(string? moment, string path) =>
        new() { Moment = moment ?? "", Path = path, Verses = 3 };

    // ------------------------------------------------------------------ «Sistema l'archivio»

    /// <summary>True while confirmed cantos still lie in folders of the archive: the page then offers «Sistema l'archivio…» (ArchiveTidy, the owner).</summary>
    public static bool NeedsTidy(IReadOnlyList<CantoTagged> all) => all.Any(c => c.FolderMoment != null);

    public static string TidyText => L.T("Sistema l'archivio…");
    public static string BuildingIndexText => L.T("Sto ricostruendo l'indice dei canti: la prima volta su questo computer Ripieno legge tutto l'archivio, poi la pagina si apre subito. I canti compaiono qui appena ha finito.");
    public static string TidyTip => L.T("Porta i canti delle cartelle nella cartella principale: il momento resta scritto dentro ogni canto");

    /// <summary>The question before the cantos move, from the dry run: what goes, what stays and why.</summary>
    public static (string Title, string Text, string Yes, string No) TidyQuestion(TidyPlan plan)
    {
        string Names(IReadOnlyList<string> paths) => string.Join(", ", paths.Take(12).Select(p => Path.GetRelativePath(plan.Root, p))) + (paths.Count > 12 ? "…" : "");
        string text = L.F("{0} canti e brani passano dalle cartelle alla cartella principale «{1}»; il momento e il tempo restano scritti dentro ognuno, e in Liturgia li trovi come prima.", plan.Moves.Count, Path.GetFileName(plan.Root));
        if (plan.Clashes.Count > 0) text += "\n\n" + L.F("Nomi doppi, restano dove sono finché non ne rinomini o togli uno: {0}", Names(plan.Clashes));
        if (plan.Unread.Count > 0) text += "\n\n" + L.F("Non si leggono, restano dove sono: {0}", Names(plan.Unread));
        if (plan.Loose.Count > 0) text += "\n\n" + L.F("I {0} file «Da sistemare» restano nelle loro cartelle.", plan.Loose.Count);
        return (L.T("Sistemare l'archivio?"), text, L.T("Sposta i canti"), L.T("Annulla"));
    }

    /// <summary>What to tell after the move.</summary>
    public static (string Title, string Text) TidyDone(TidyOutcome outcome) =>
        (L.T("Archivio sistemato"),
         L.F("Canti e brani spostati: {0}.", outcome.Moved) + (outcome.Failed.Count > 0 ? "\n\n" + L.F("Non riusciti: {0}", string.Join("\n", outcome.Failed)) : ""));

    // ------------------------------------------------------------------ texts

    public static string NoArchive => L.T("Nessuna cartella dei canti: si sceglie in Impostazioni › Cartelle.");
    public static string ChooseArchiveText => L.T("La cartella dei canti si sceglie in Impostazioni › Cartelle: dentro ci sono i canti importati e confermati, ognuno con i suoi momenti (Ingresso, Santo, Comunione…).");
    /// <summary>The title of the archive's picker in Impostazioni › Cartelle.</summary>
    public static string ArchiveDialogTitle => L.T("L'archivio dei canti");
    public static string FilterTip => L.T("Mostra solo i momenti di una celebrazione, nell'ordine della liturgia");
    public static string BackTip => L.T("Torna alla Liturgia per scegliere i canti confermati");
    public static string ImportTip => L.T("Un PDF (anche scansionato), un'immagine, un MIDI o un MusicXML: Ripieno lo legge, poi segni strofe e ritornello e salvi come canto confermato di questo momento");
    public static string Hint => L.T("Tocca un canto confermato per cambiarlo, «Momenti…» per dire quando si canta. «Da sistemare» sono i brani non ancora preparati: toccane uno, segna introduzione, strofe, ritornello e coda e premi «Salva». Solo i canti confermati si scelgono in Liturgia.");

    public static string FavouritesHeading(int count) => L.F("Preferiti ({0})", count);
    public static string NoConfirmed => L.T("Nessun canto confermato qui.");
    public static string ToFixEverywhereTip => L.T("Tutto quello che non è ancora confermato, di qualunque momento: i canti rimandati e i file mai preparati");
    public static string RemoveTip => L.T("Elimina il brano (va nel cestino dei canti, da dove si può riprendere)");
    public static string MomentsText => L.T("Momenti…");
    public static string MomentsTip => L.T("I momenti in cui si canta (es. Comunione e Canto mariano): in Liturgia lo trovi in ognuno");

    /// <summary>The button that sends a confirmed canto back «Da sistemare» (CantoLibrary.SetToFix), and the one that confirms it again.</summary>
    public static string ToFixText => L.T("Da sistemare");
    public static string ToFixTip => L.T("C'è qualcosa da rivedere: il canto torna tra quelli da sistemare, tiene tutto quello che hai già impostato e in Liturgia non si sceglie finché non lo confermi");
    public static string ConfirmText => L.T("Confermato");
    public static string ConfirmTip => L.T("Il canto è a posto: torna tra i confermati");

    /// <summary>The second line of the tile of a canto sent back «Da sistemare».</summary>
    public static string ToFixNote => L.T("da rivedere");

    /// <summary>What to tell when a piece is imported without an archive.</summary>
    public static (string Title, string Text) NoArchiveToImport =>
        (L.T("Manca la cartella dei canti"), L.T("Ripieno non trova la cartella dei canti: sceglila in Impostazioni › Cartelle, poi importa il brano."));

    /// <summary>
    /// A moment without cantos (6 Nov 2026, user: "non è chiaro come si importa un pdf o immagine"): the steps written
    /// large; the import button goes after the first one.
    /// </summary>
    public static (string Heading, string[] Steps, string Button, string Note) HowToImport(string moment) =>
        (L.F("Ancora nessun canto per «{0}».", MomentTitle(moment)),
        [
            L.T("Premi il pulsante qui sotto e scegli il file: un PDF (anche una scansione), una foto o un'immagine della partitura, un MIDI o un MusicXML."),
            L.T("Se è una foto o una scansione, trascina un riquadro attorno al canto (o tocca «Metà sinistra», «Metà destra», «Tutta la pagina») e attendi la lettura."),
            L.T("Si apre l'editor del canto: controlla note e parole («Parole…»), segna introduzione, strofe, ritornello e coda."),
            L.F("Premi «Salva»: il canto è confermato per «{0}» e da allora si sceglie in Liturgia.", MomentTitle(moment)),
        ],
        L.T("Importa un PDF o un'immagine…"),
        L.T("Puoi anche mettere i file nella cartella dei canti: compaiono in «Senza momento», sotto «Da sistemare», e basta toccarli."));
}
