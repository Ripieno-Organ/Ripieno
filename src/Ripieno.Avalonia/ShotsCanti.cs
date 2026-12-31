using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Controls;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>The pages of «Canti» in the shots (agente canti, 19 Nov 2026): a real canto of the tests, drawn by the shared painters.</summary>
internal static partial class Shots
{
    private static OrganSession? _cantiSession;

    /// <summary>A canto of the repository's tests (Mira il tuo popolo, four staves with words), found above the program's folder.</summary>
    private static string? SampleCanto(string name = "MiraIlTuoPopolo.cantoRipieno")
    {
        // RIPIENO_SCATTI_CANTO=<file>: the canto pages drawn on another canto (a drawing checked on a real piece)
        if (name == "MiraIlTuoPopolo.cantoRipieno" && Environment.GetEnvironmentVariable("RIPIENO_SCATTI_CANTO") is { Length: > 0 } other && File.Exists(other)) return other;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "tests", "Ripieno.Player.Tests", "Data", name);
            if (File.Exists(file)) return file;
        }
        return null;
    }

    /// <summary>
    /// «Apri un canto/musica» of the Partitura (19 Dec 2026): the sample canto read while playing, a third of the way in,
    /// as each sheet shows it - the sliding strip, the still pages, the climbing rows, a page with no place marked, half a page at a time, the book at four moments.
    /// </summary>
    private static IEnumerable<(string Name, Func<Control> Make)> ReadPages()
    {
        if (SampleCanto() is not { } file) yield break;
        foreach (var (name, sheet, marker) in new[] { ("nastro", ScoreSheet.Scroll, true), ("pagine", ScoreSheet.Pages, true), ("righe", ScoreSheet.Rows, true), ("pagine senza segnaposto", ScoreSheet.Pages, false), ("mezza pagina", ScoreSheet.Halves, true), ("libro 1 inizio", ScoreSheet.Book, true), ("libro 2 suona la destra", ScoreSheet.Book, true), ("libro 3 suona la sinistra", ScoreSheet.Book, true), ("libro 4 ultima pagina senza segnaposto", ScoreSheet.Book, false), ("pagina che gira", ScoreSheet.Pages, true) })
            yield return ("leggere - " + name, () =>
            {
                var session = new OrganSession(touchUserFiles: false);
                session.Settings.ReadSheet = sheet;
                session.Settings.ReadMarker = marker;
                session.Settings.ReadAdvance = Ripieno.Player.Engine.Midi.ReadAlongAdvance.Melody;
                var (music, speed) = OrganSession.ReadAlongPiece(file);
                var view = new ScoreView(session);
                view.ReadAlong(music, speed, "Mira il tuo popolo");
                if (name.EndsWith("che gira", StringComparison.Ordinal)) view.FlipTry = 0.45;
                view.ReadFrom(music.DurationSeconds * (sheet == ScoreSheet.Halves ? 0.42 : name[..Math.Min(7, name.Length)] switch
                {
                    "libro 1" => 0.02, "libro 2" => 0.2, "libro 3" => 0.3, "libro 4" => 0.999, _ => 1 / 3.0,
                }));
                return view;
            });
    }

    /// <summary>
    /// The book of two pages tried on the real view (24 Dec 2026): played from the start to the end, turned by hand, swiped,
    /// a bar touched twice on each side; what a redraw allocates against the still pages. Two shots of what only playing shows.
    /// </summary>
    private static async Task BookChecks(string folder)
    {
        if (SampleCanto() is not { } file) return;
        const int width = 1920, height = 1080;
        var session = new OrganSession(touchUserFiles: false);
        session.Settings.ReadSheet = ScoreSheet.Book;
        session.Settings.ReadMarker = false;
        var (music, speed) = OrganSession.ReadAlongPiece(file);
        var view = new ScoreView(session) { Width = width, Height = height };
        var window = new Window
        {
            Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new Canvas { Children = { view } },
        };
        window.Show();
        await Task.Delay(300);
        view.ReadAlong(music, speed, "Mira il tuo popolo");
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        (int Left, int Right) Drawn() { bitmap.Render(view); return (view.BookShown.Left + 1, view.BookShown.Right + 1); }
        void Check(string what, (int, int) wanted)
        {
            var got = Drawn();
            Console.WriteLine($"libro a due pagine - {what}: pagine {got}{(got == wanted ? ": ok" : $", attese {wanted}: ERRORE")}");
        }

        Check("all'inizio", (1, 2));
        view.TurnPage(1); Check("girato avanti", (3, 2));
        view.TurnPage(1); Check("girato ancora avanti", (3, 4));
        view.TurnPage(-1); Check("girato indietro", (3, 2));
        view.PressSheet(new Point(300, 100), twice: true); Check("battuta toccata a sinistra, sulla pagina 3", (3, 4));
        view.PressSheet(new Point(width / 2 + 300, 100), twice: true); Check("battuta toccata a destra, sulla pagina 4", (5, 4));
        view.PressSheet(new Point(900, 500), twice: false);
        view.DragSheet(new Point(700, 500), width);
        Check("mentre il dito striscia non cambia niente", (5, 4));
        view.ReleaseSheet(new Point(700, 500)); Check("strisciato avanti", (5, 6));

        // Played through: the page reached was already there, and the page played never leaves its side
        view.ReadFrom(0);
        Drawn();
        var last = view.BookShown;
        int faults = 0, changes = 0;
        for (double at = 0; at <= music.DurationSeconds; at += 0.25)
        {
            view.ReadFrom(at, played: true);
            Drawn();
            var now = view.BookShown;
            if (now.Played != last.Played)
            {
                changes++;
                if (now.Played != last.Other || now.Other != last.Played) faults++;
                if (changes == 2) bitmap.Save(Path.Combine(folder, "leggere - libro 5 appena passato alla sinistra.png"));
            }
            last = now;
        }
        bitmap.Save(Path.Combine(folder, "leggere - libro 6 finito.png"));
        Console.WriteLine($"libro a due pagine - suonato fino in fondo: {changes} passaggi di pagina, {faults} non pronti: {(faults == 0 && changes > 2 ? "ok" : "ERRORE")}");

        foreach (var sheet in new[] { ScoreSheet.Pages, ScoreSheet.Book })
        {
            view.ReadSheet = sheet;
            long bytes = 0;
            for (int frame = 0; frame < 120; frame++)
            {
                view.ReadFrom(music.DurationSeconds * 0.3 + frame * 0.01, played: true);
                long start = GC.GetAllocatedBytesForCurrentThread();
                bitmap.Render(view);
                if (frame >= 20) bytes += GC.GetAllocatedBytesForCurrentThread() - start;
            }
            Console.WriteLine(FormattableString.Invariant($"{ScoreView.SheetName(sheet)}, memoria per ridisegno: {bytes / 1024.0 / 100:0.0} KB"));
        }
        window.Close();
    }

    /// <summary>A session with no organ and the sample canto loaded on its bar: what the score views read.</summary>
    private static OrganSession? CantiSession()
    {
        if (_cantiSession != null) return _cantiSession;
        if (SampleCanto() is not { } file) return null;
        _cantiSession = new OrganSession(touchUserFiles: false);
        _cantiSession.LoadSong(file);
        return _cantiSession;
    }

    /// <summary>The canto editor's three views on the sample canto: the score with its sections, the strip of the whole canto, the tiles.</summary>
    private static (CantoScore Score, CantoOverview Overview, BarStrip Strip) CantoViews(OrganSession session)
    {
        string file = SampleCanto()!;
        var song = Ripieno.Player.Engine.Midi.MusicXmlSong.LoadAny(file);
        var bars = new Ripieno.Player.Engine.Liturgy.BarMap(song);
        var canto = Ripieno.Player.Engine.Liturgy.Canto.Beside(file) ?? Ripieno.Player.Engine.Liturgy.CantoEdit.Guess(song, Path.GetFileName(file));
        var score = new CantoScore(session) { Doubtful = new HashSet<int> { 3 } };
        score.Show(song, bars, canto);
        score.Select(2, 3);
        var strip = new BarStrip { Doubtful = score.Doubtful };
        strip.Show(song, bars, canto);
        strip.Select(2, 3);
        return (score, new CantoOverview(score) { Margin = new global::Avalonia.Thickness(0, 4, 0, 8) }, strip);
    }

    /// <summary>
    /// A small archive of cantos in the temporary folder for the «Canti» page (the session's settings point at it, never
    /// saved): a moment with a subfolder, confirmed cantos and files to set up; the other moments are made by the page.
    /// </summary>
    private static string CantiArchive()
    {
        string root = Path.Combine(Path.GetTempPath(), "RipienoScatti", "CantiPagina");
        string comunione = Path.Combine(root, "Comunione");
        Directory.CreateDirectory(Path.Combine(comunione, "Prima comunione"));
        foreach (string name in new[] { "Pange lingua.cantoRipieno", "Dell'aurora tu sorgi.cantoRipieno", "Magnificat.cantoRipieno", "Ubi caritas.pdf", "Iesu dulcis memoria.mid",
                     Path.Combine("Prima comunione", "Rorate caeli.cantoRipieno") })
        {
            string file = Path.Combine(comunione, name);
            if (!File.Exists(file)) File.WriteAllText(file, "");
        }
        return root;
    }

    /// <summary>The canto editor on a copy of the sample canto (nothing it does reaches the tests' file), on the tab <paramref name="tab"/>.</summary>
    private static Control EditorShot(OrganSession session, string tab, Action<CantoEditorPage>? then = null)
    {
        string folder = Path.Combine(Path.GetTempPath(), "RipienoScatti", "EditorCanto");
        Directory.CreateDirectory(folder);
        string copy = Path.Combine(folder, "Mira il tuo popolo.cantoRipieno");
        File.Copy(SampleCanto()!, copy, overwrite: true);
        var page = new CantoEditorPage(session, new Ripieno.Player.Engine.Liturgy.RepertoireItem { Moment = "Canto mariano", Path = copy, Verses = 3 }, null, () => { });
        page.ShowTab(tab);
        then?.Invoke(page);
        return new PageHost(page.View);
    }

    /// <summary>
    /// The canto editor on a canto read from a scan (its own folder, so the other editor shots stay without it): the page
    /// beside the score in its zoom frame, whole or zoomed <paramref name="zoomSteps"/> times with «+».
    /// </summary>
    private static Control ScannedEditorShot(OrganSession session, int zoomSteps)
    {
        string folder = Path.Combine(Path.GetTempPath(), "RipienoScatti", "EditorCantoScansione");
        Directory.CreateDirectory(folder);
        string copy = Path.Combine(folder, "Mira il tuo popolo.cantoRipieno");
        File.Copy(SampleCanto()!, copy, overwrite: true);
        File.Copy(SamplePage("Mira il tuo popolo", 5), Ripieno.Player.Engine.Score.Omr.OmrSidecar.ScanFor(copy), overwrite: true);
        var page = new CantoEditorPage(session, new Ripieno.Player.Engine.Liturgy.RepertoireItem { Moment = "Canto mariano", Path = copy, Verses = 3 }, null, () => { });
        page.ShowTab("Parti");
        var zoom = global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(page.View).OfType<Controls.ZoomPicture>().Single();
        for (int i = 0; i < zoomSteps; i++) zoom.ZoomIn();
        return new PageHost(page.View);
    }

    private static (string Name, Func<Control> Make)[] CantiPages(PlayerSettings settings)
    {
        if (CantiSession() is not { } session) return [];
        session.Settings.SongsFolder = CantiArchive();
        return
        [
            ("canti - pagina", () => { var page = new CantiPage(session, () => { }); page.Show("Comunione"); return new PageHost(page.View); }),
            ("canti - pagina, liturgia e tutti i momenti", () => { var page = new CantiPage(session, () => { }) { BackToLiturgy = () => { } }; page.Show("Ingresso"); return new PageHost(page.View); }),
            ("canti - pagina, da sistemare", () => { var page = new CantiPage(session, () => { }); page.Show(Ripieno.Player.Views.CantiFolders.ToFixEverywhere); return new PageHost(page.View); }),
            ("canti - strofe", () => Over(StanzaChooser.Content("Mira il tuo popolo",
                ["Mira il tuo popolo, o bella Signora, che pien di giubilo oggi ti onora.", "Il pietosissimo tuo dolce cuore, egli è rifugio al peccatore.",
                 "In questa misera valle infelice tutti ti invocano soccorritrice.", "A me rivolgiti con dolce viso, Regina amabile del paradiso."], [3], _ => { }))),
            ("canti - partitura che scorre", () => new PageHost(Look.Page(L.T("Partitura"), new ScoreView(session)))),
            ("canti - editor - parti", () => EditorShot(session, "Parti")),
            ("canti - editor - ordine", () => EditorShot(session, "Ordine")),
            ("canti - editor - suono", () => EditorShot(session, "Suono")),
            ("canti - editor - note", () => EditorShot(session, "Note", page =>
            {
                // A note of the melody picked, as after a touch on it
                var music = page.Editing.LoadMusicBytes()!;
                var note = Ripieno.Player.Engine.Score.MusicXmlEdit.Notes(music).First(n => !n.Rest && n.Tick > 0);
                page.Editing.NoteTapped(page.Editing.Song.SecondsAt(note.Tick), note.Midi);
            })),
            ("canti - editor - parole", () => EditorShot(session, "Parole")),
            ("canti - editor - pagina scansionata", () => ScannedEditorShot(session, 0)),
            ("canti - editor - pagina scansionata ingrandita", () => ScannedEditorShot(session, 4)),
            ("canti - editor - altro", () => Over(CantoMomentsBox.Content("Mira il tuo popolo", ["Canto mariano", "Comunione"], null, _ => { }))),
            ("canti - editor - coro", () =>
            {
                CantoEditorPage? page = null;
                EditorShot(session, "Parti", p => page = p);
                return Over(ChoirPartsBox.Content(null, page!.Editing.ChoirChoice(out _)!, _ => { }));
            }),
            ("canti - partitura del canto", () =>
            {
                var (score, overview, strip) = CantoViews(session);
                var dock = new DockPanel();
                DockPanel.SetDock(strip, Dock.Bottom);
                DockPanel.SetDock(overview, Dock.Bottom);
                strip.Height = 160;
                dock.Children.Add(strip);
                dock.Children.Add(overview);
                dock.Children.Add(score);
                return new PageHost(Look.Page("Mira il tuo popolo", dock));
            }),
        ];
    }
}
