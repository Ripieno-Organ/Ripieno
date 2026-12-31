using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// «Scrivi» opened from the Canti to write a piece from nothing (user, 30 Nov 2026: «mi serve anche per scrivere da zero,
/// tipo sei su canti, al posto di importare fa nuovo»): it starts with «Nuova partitura», saves in the moment's folder
/// without asking where, and «Fatto ›» hands the music back to the Canti, which set it up as a canto like an import.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private readonly string? _saveFolder;
    private readonly Func<string, Task>? _finished;

    /// <summary>
    /// Every save of a canto's music (Ctrl+S, «Salva», «Fatto ›») hands it to the canto at once (3 Dec 2026, user: «ho fatto
    /// salva» in the editor and the canto still had the old notes: «Salva» wrote only the working copy).
    /// </summary>
    /// <remarks>Its answer: null = the canto has it, else why not.</remarks>
    private readonly Func<string, Task<string?>>? _saved;

    /// <summary>Opened on a canto's music from the canto editor: «Fatto ›» goes back to that canto.</summary>
    private readonly bool ForCanto;

    /// <summary>The note input bar with «Fatto ›» at its right end when the Canti wait for the music.</summary>
    private Control WithDone(Control toolbar)
    {
        if (_finished == null) return toolbar;
        var done = Look.Classic(ForCanto ? L.T("Fatto › torna al canto") : L.T("Fatto › imposta il canto"), primary: true, clicked: () => _ = Done());
        done.Margin = new Thickness(8, 4);
        ToolTip.SetTip(done, ForCanto
            ? L.T("Salva da solo: la musica corretta torna nel canto e il canto è salvato; parti, ordine, registri e strofe restano come sono")
            : L.T("Salva la partitura in questo momento dei Canti e passa a impostare il canto (strofe, parti, registrazione)"));
        DockPanel.SetDock(done, Dock.Right);
        var dock = new DockPanel { Background = Look.Panel };
        dock.Children.Add(done);
        dock.Children.Add(toolbar);
        return dock;
    }

    /// <summary>A score shown as it is (the page shots).</summary>
    internal void Load(Ripieno.ScoreWriter.Model.Score score) => _ed.Load(score, null);

    /// <summary>Starts on «Nuova partitura» (the title, the staves, key and time asked at once), as MuseScore's new score wizard.</summary>
    public void StartNew() => Dispatcher.UIThread.Post(() => _ = New(), DispatcherPriority.Loaded);

    /// <summary>
    /// The Partitura's «Apri/Modifica partiture MusicXML» (2 Dec 2026, user: «lì ci chiede nuovo o apri»): asks whether to
    /// write a new score or open a MusicXML file; «Annulla» leaves the page on what it shows.
    /// </summary>
    public void AskStart() => Dispatcher.UIThread.Post(async () =>
    {
        if (await OfferLeft()) return;
        // «Apri recenti…» when there are any (5 Dec 2026, user: «mettiamoci anche i recenti», then «un bottone apri recenti al posto di elencarli»)
        bool recent = Recent().Count > 0;
        var answers = new List<string> { L.T("Nuova partitura…"), L.T("Apri partitura…") };
        if (recent) answers.Add(L.T("Apri recenti…"));
        answers.Add(L.T("Annulla"));
        int answer = await TouchChoice.Ask(Owner, L.T("Editor partiture"),
            recent ? L.T("Vuoi scrivere una partitura nuova, aprirne una o riprendere una delle ultime?")
                   : L.T("Vuoi scrivere una partitura nuova o aprirne una (MusicXML) per correggerla?"),
            answers.ToArray());
        if (answer == 0) await New();
        else if (answer == 1) await Open();
        else if (answer == 2 && recent) await OpenRecent();
    }, DispatcherPriority.Loaded);

    /// <summary>The last scores and cantos opened or saved here that are still on disk (at most 8).</summary>
    private List<string> Recent() => _session.Settings.RecentScores.Where(File.Exists).Take(8).ToList();

    /// <summary>«Apri recenti…»: the last scores and cantos, one button each, newest first.</summary>
    private async Task OpenRecent()
    {
        if (await OnlyTheCanto()) return;
        var recent = Recent();
        if (recent.Count == 0)
        {
            await TouchChoice.Tell(Owner, L.T("Apri recenti"), L.T("Nessuna partitura aperta o salvata di recente."));
            return;
        }
        int answer = await TouchChoice.Ask(Owner, L.T("Apri recenti"), L.T("Le ultime partiture e gli ultimi canti aperti o salvati qui."),
            [.. recent.Select(RecentLabel), L.T("Annulla")]);
        if (answer >= 0 && answer < recent.Count && await ConfirmDiscard()) await OpenChosen(recent[answer]);
    }

    /// <summary>A recent file as a button: its name, and the moment of the Canti (or the folder) it is in.</summary>
    private static string RecentLabel(string path)
    {
        string folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        bool canto = Ripieno.Player.Engine.Liturgy.CantoPackage.IsPackage(path);
        return $"{(canto ? "♪" : "📄")}  {Path.GetFileNameWithoutExtension(path)}  ·  {L.T(folder)}";
    }

    /// <summary>A canto's music opened from the canto editor («Modifica nell'Editor partiture»): «Fatto ›» gives it back to the canto.</summary>
    public void StartOn(string file)
    {
        _canto = Path.GetFileNameWithoutExtension(file);
        Dispatcher.UIThread.Post(async () =>
        {
            await OpenFile(file);
            if (_opened) await OfferLeftOfCanto();
        }, DispatcherPriority.Loaded);
    }

    private async Task Done()
    {
        StopPlaying();
        if (!await Save() || _ed.FilePath == null || _finished == null) return;
        await _finished(_ed.FilePath);
    }

    /// <summary>A file named after the title in <paramref name="folder"/>, never one already there («nome (2)»).</summary>
    private string NewFileIn(string folder)
    {
        Directory.CreateDirectory(folder);
        return ScoreImport.FreeName(folder, SafeName(_ed.Score.Title), ".musicxml");
    }

    // ------------------------------------------------------------------ «Metti nei Canti…»

    /// <summary>
    /// Set by the window for the console's writer: the piece just put into the Canti is set up as a canto there at once
    /// (moment name, music file). Null = no such offer (opened from the Canti, which do it at «Fatto ›»).
    /// </summary>
    public Func<string, string, Task>? PrepareInCanti { get; set; }

    /// <summary>
    /// Set by the window for the console's writer: a confirmed canto chosen in «Apri…» opens through the Canti, as their
    /// «Modifica nell'Editor partiture» (each save goes back into the canto). Null = said where to open it.
    /// </summary>
    public Action<string>? OpenCanto { get; set; }

    /// <summary>
    /// A score written here goes where the Canti and the Liturgia find it (5 Dec 2026, user: «faccio nuovo da editor
    /// partiture, poi vado a importarlo dal canto e non so dove l'ho salvato»): Ripieno's picker opens on the archive,
    /// the cantos' one folder (TouchFilePicker = the one owner of choosing where, no grid of its own here); the name
    /// proposed is the title. Saved there it shows under «Senza momento», in «Da sistemare» (in an old moment folder:
    /// in that moment's), and the moments are said when it is set up as a canto; a file in Ripieno's old «Partiture»
    /// folder or already loose in the archive is then removed (moved, in effect).
    /// False = not saved.
    /// </summary>
    private async Task<bool> PutInCanti()
    {
        string? root = CantiFolders.PrepareRoot(_session.Settings);
        if (await AskSavePath(L.T("Salva partitura"), root ?? ScoresFolder, root,
                root != null ? L.T("Questa è la cartella dei Canti: controlla il nome e premi «Salva qui». Poi lo prepari come canto, dici in quali momenti si canta e la Liturgia lo trova.") : null) is not { } path)
            return false;
        string? old = _ed.FilePath;
        if (!await WriteTo(() => path)) return false;
        // Only a score that went into the archive has moved: «Salva con nome…» on a stick or on the PC is a copy, the original stays
        // (30 Dec 2026: it was deleted)
        if (old != null && root != null && CantoLibrary.IsInside(path, root) && !string.Equals(Path.GetFullPath(old), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) && File.Exists(old)
            && (CantoLibrary.IsInside(old, ScoresFolder) || CantoLibrary.IsInside(old, root)))
        {
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("vecchia partitura non tolta", ex); }
        }
        // The moment it shows under = the old moment folder it went into, «Senza momento» in the archive's one folder
        if (root == null || !CantoLibrary.IsInside(path, root)) return true;
        string[] parts = Path.GetRelativePath(root, path).Split(['\\', '/']);
        string name = parts.Length < 2 ? CantiFolders.NoMoment : CantiFolders.MomentName(parts[0]);
        string where = L.F("Salvato in Canti › {0} come «{1}»: lo trovi in «Da sistemare».", CantiFolders.MomentTitle(name), Path.GetFileName(path));
        if (PrepareInCanti == null) { await TouchChoice.Tell(Owner, L.T("Nei Canti"), where); return true; }
        if (await TouchChoice.Confirm(Owner, L.T("Nei Canti"),
                where + " " + L.T("Vuoi prepararlo ora come canto (strofe, ritornello, registrazione) per sceglierlo in Liturgia?"),
                L.T("Prepara ora il canto"), L.T("Continua a scrivere")))
            await PrepareInCanti(name, path);
        return true;
    }

    /// <summary>Where a file of this score is written (MusicXML, or the kind given), with Ripieno's picker; null = left.</summary>
    private Task<string?> AskSavePath(string title, string start, string? root = null, string? hint = null, string extension = ".musicxml", string suffix = "")
    {
        Directory.CreateDirectory(start);
        return TouchFilePicker.Open(Owner, new PickRequest(title, PickMode.Save, [extension])
            { Root = root ?? CantoLibrary.Root(_session.Settings), Start = start, Name = SafeName(_ed.Score.Title) + suffix + extension, RootHint = hint });
    }
}
