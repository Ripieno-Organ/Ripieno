using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// Every page drawn at the sizes of real screens into PNG files (<c>--scatti cartella</c>): how a page is checked
/// before it is delivered (17 Nov 2026, user: the pages must look the same at every resolution, the buttons always
/// on the screen and never small). The pages are drawn apart from the screen, in a window placed outside it.
/// </summary>
internal static partial class Shots
{
    /// <summary>A small laptop, the common laptop, a full HD screen, and a screen turned upright.</summary>
    private static readonly (int Width, int Height)[] Sizes = [(1280, 720), (1366, 768), (1920, 1080), (1080, 1920)];

    public static async Task Run(string folder, PlayerSettings settings, string? organ = null)
    {
        Directory.CreateDirectory(folder);
        // RIPIENO_SCATTI_LINGUA=it|en|hu... and RIPIENO_SCATTI_MISURA=1920x2400: the pictures of the demonstration videos, in
        // the language of the video and at one size (22 Dec 2026); the user's settings are not touched
        if (Environment.GetEnvironmentVariable("RIPIENO_SCATTI_LINGUA") is { Length: > 0 } language)
        {
            PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
            L.Use(language);
            AppInfo.VersionHidden = true;
            // numbers and dates as the language writes them, whatever Windows is set to
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = L.Culture;
        }
        var sizes = Environment.GetEnvironmentVariable("RIPIENO_SCATTI_MISURA") is { Length: > 0 } size && size.Split('x') is [var w, var h]
            ? [(int.Parse(w), int.Parse(h))] : Sizes;
        if (Environment.GetEnvironmentVariable("RIPIENO_SCATTI_VIDEO") is { Length: > 0 } library)
        {
            await VideoPages(folder, library, sizes[0].Item1, sizes[0].Item2);   // Shots.Video.cs
            return;
        }
        // A session with no organ is enough to draw the metronome: one for every size, closed at the end
        using var bare = new OrganSession(touchUserFiles: false);
        // Each page as its window shows it: the content of the window, taken out of it
        var pages = new (string Name, Func<Control> Make)[]
        {
            ("iniziale", () => ContentOf(new MainWindow(settings))),
            ("primo avvio - lingua", () => ContentOf(new FirstStartWindow())),
            ("primo avvio - open source", () => { var first = new FirstStartWindow(); first.ShowNotice(); return ContentOf(first); }),
            ("primo avvio - crediti", () => new PageHost(CreditsPage.Create(CreditsText.Title, L.Pick("Apri Ripieno", "Open Ripieno"), primary: true, () => { }))),
            ("crediti", () => ContentOf(new CreditsWindow())),
            ("caricamento", () =>
            {
                var loading = new LoadingPage("Pibrac, Sainte-Marie-Madeleine", () => { });
                loading.Show(new Ripieno.Player.Engine.Loading.LoadProgress(1240, 6424, 3L << 30, "Montre 8", 37, 100));
                return new PageHost(loading.View);
            }),
            // The boxes for the finger, over a page as they are shown
            ("riquadro - domanda", () => Over(TouchChoice.AskContent("Cancellare l'organo?",
                "La cache dell'organo viene tolta dal disco. I file originali restano dove sono.",
                ["Cancella dal disco", "Togli solo dalla libreria", L.T("Annulla")], _ => { }))),
            ("riquadro - attesa", () =>
            {
                var (box, update) = TouchChoice.WaitContent("Lettura della partitura", L.T("Lascia finire in sottofondo"), () => { }, () => "Pagina 2 di 3");
                update(0.37);
                return Over(box);
            }),
            ("riquadro - testo", () => Over(TouchText.Content(L.T("Nuovo repertorio"), L.F("Il nome (per esempio «{0} 24 dicembre»)", L.T("Natale")), "Natale 2026", _ => { }))),
            ("scelta file - archivio", () => Over(TouchFilePicker.Create(L.T("Scegli un brano da suonare (MIDI o MusicXML)"), SampleArchive(), Path.Combine(SampleArchive().Root!, "Comunione"), _ => { }, () => { }, favourites: SampleFavourites()))),
            // The metronome at the right of a page, as the organ pages show it
            ("metronomo", () =>
            {
                var dock = new DockPanel();
                var metronome = new Controls.MetronomeView(bare);
                DockPanel.SetDock(metronome, Dock.Right);
                dock.Children.Add(metronome);
                dock.Children.Add(Look.Page("Pibrac", new Border(), Look.Button(L.T("Metronomo")), Look.Button(L.T("Chiudi l'organo"), primary: true)));
                return new PageHost(dock);
            }),
            ("scelta file - cartelle del PC", () => Over(TouchFilePicker.Create(L.T("Scegli un brano da suonare (MIDI o MusicXML)"), SampleArchive(), null, _ => { }, () => { }))),
            // The general settings, every tab, and the box of «Premi un tasto…» (drawn without taking the MIDI)
            ("impostazioni - audio", () => new PageHost(new SettingsPage(bare, () => { }).View)),
            ("impostazioni - midi", () => new PageHost(new SettingsPage(bare, () => { }, start: SettingsTab.Midi).View)),
            ("primo avvio - configurazione guidata", () => new PageHost(new SettingsPage(bare, () => { }, guided: () => { }).View)),
            ("impostazioni - cartelle", () => new PageHost(new SettingsPage(bare, () => { }, start: SettingsTab.Folders).View)),
            ("impostazioni - registrazione e altro", () => new PageHost(new SettingsPage(bare, () => { }, start: SettingsTab.More).View)),
            ("riquadro - premi un tasto", () => Over(MidiKeyLearnBox.Content(new MidiKeyLearning(bare, L.F("Tastiera {0}", 2)), _ => { }, listen: false))),
            // «Carica nuovo organo»: the page while the cache is made, the folder question, the bin, «Registra»
            ("importazione", () => new PageHost(ImportPreview().View)),
            ("riquadro - non serve scompattare", () => Over(TouchChoice.AskContent(OrganImportFlow.NoUnpackingTitle, OrganImportFlow.NoUnpackingText,
                [L.T("Va bene")], _ => { }, tick: TouchChoice.NeverAgain()))),
            ("riquadro - versione nuova", () =>
            {
                var newer = new NewerRipieno("9.9.9", "", new UpdateFile("", "", 139_316_500, ""));
                return Over(TouchChoice.AskContent(ProgramUpdate.Title(newer), ProgramUpdate.Question(newer), [ProgramUpdate.Update, ProgramUpdate.News, ProgramUpdate.Later], _ => { },
                    tick: TouchChoice.Tick(ProgramUpdate.SkipTick(newer))));
            }),
            ("riquadro - più organi da importare", () => Over(ImportListBox.Content(
                [[@"D:\Scaricati\Pibrac.zip"], [@"D:\Scaricati\Nordheim_Part1.rar", @"D:\Scaricati\Nordheim_Part2.rar"], [@"D:\Scaricati\Demo italiana.ripienoComposizione"]], _ => { }))),
            ("riquadro - dove metto la cache", () =>
            {
                string[] folders = [@"C:\Users\organista\Documents\Ripieno\Organi", @"E:\Organi Ripieno"];
                return Over(TouchChoice.AskContent(PackageFolderChoice.QuestionTitle, PackageFolderChoice.Question("Noordbroek", null, 8_700_000_000),
                    PackageFolderChoice.Answers(folders, null, 8_700_000_000), _ => { }));
            }),
            ("riquadro - cestino", () => Over(TouchChoice.AskContent(OrganRemoval.ListQuestion("Pibrac").Title, OrganRemoval.ListQuestion("Pibrac").Text,
                OrganRemoval.ListQuestion("Pibrac").Answers, _ => { }))),
            // The console's bar as MainWindow.ShowConsole makes it, «Registra» among the buttons: all on the screen at 1280x720?
            ("barra della console", () => new PageHost(Look.Page(null, MainWindow.WithPageButtons(new Border(), [Look.Button(L.T("Canti")), Look.Button(L.T("Liturgia")), Look.Button(L.T("Prove"))]), [.. new[] { L.T("Impostazioni organo"), L.T("Brano"), L.T("Metronomo"),
                L.T("Registri"), L.T("Tastiere") }.Select(t => Look.Button(t)), Look.Button(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
                Children = { new global::Avalonia.Controls.Shapes.Ellipse { Width = 14, Height = 14, Fill = Look.Danger }, new TextBlock { Text = RecordingSession.ButtonText } } }),
                Look.Button(L.T("Silenzio")), Look.Button(L.T("Chiudi l'organo"), primary: true)]))),
            ("riquadro - registra", () => Over(TouchChoice.AskContent(RecordingSession.QuestionTitle, RecordingSession.Plan(new RecordingOptions()),
                RecordingSession.Answers, _ => { }))),
        };
        pages = [.. pages, .. CantiPages(settings)];   // Canti: the score views and pages (ShotsCanti.cs)
        pages = [.. pages, .. LiturgyShots.Pages(bare)];
        pages = [.. pages, .. ConsolePages()];   // Shots.Console.cs
        pages = [.. pages, .. CompositionPages(bare)];
        // The keyboards in perspective of the silent organ: what a key costs to redraw (no samples needed)
        var silent = LiturgyShots.SilentSession();
        var firstKitKeys = Ripieno.Player.Themes.KeyboardTheme.Kits[0];
        await KeyboardGarbage(silent, silent.Organ!.Manuals[^1], "tastiere di prova in prospettiva",
            Ripieno.Player.Themes.PedalboardTheme.Kits.First(p => p.Kit == firstKitKeys.PerspectiveLook), firstKitKeys);
        // RIPIENO_SCATTI_SOLO=<part of a name>: only those pages (a page checked again without drawing all the others)
        string? only = Environment.GetEnvironmentVariable("RIPIENO_SCATTI_SOLO");
        // --organo <file>: the organ is really loaded (sound card and MIDI opened, nothing played) and its page drawn too
        OrganSession? session = null;
        if (organ != null)
        {
            session = await Task.Run(() => { var made = new OrganSession(touchUserFiles: false); made.StartAudio(); return made; });
            string file = await Task.Run(() => OrganSession.OrganFileOf(organ));
            await session.LoadAsync(file, new Progress<Ripieno.Player.Engine.Loading.LoadProgress>(), default);
            Console.WriteLine($"caricato: {session.Organ!.Name}, {session.Loaded!.SampleBytes / 1048576} MB, audio: {session.AudioError ?? session.AudioNotice ?? "ok"}");
            session.Do(o => o.Manuals[^1].Stops[0].Set(true));
            // Its loading choices, from its files really measured
            var plan = await Task.Run(() => Ripieno.Player.Engine.Loading.MicrophoneSelection.Measure(file, Ripieno.Player.Engine.Loading.OrganLoader.ReadOdf(file)));
            long free = session.FreeForNextOrgan();
            pages = [.. pages,
                ("impostazioni di caricamento - analisi", () => { var (view, report) = LoadOptionsPage.Measuring(session.Organ!.Name, () => { }); report(0.62); return new PageHost(view); }),
                ("impostazioni di caricamento", () => new PageHost(new LoadOptionsPage(file, session.Organ!.Name, plan, settings.LoadFor(organ).Copy(), free, _ => { }, _ => { }, () => { },
                    variants: OrganImportFlow.SoundsOf(organ)).View))];
            pages = [.. pages, ("organo con barre e metronomo", () =>
            {
                var dock = new DockPanel();
                var bar = new Controls.MemoryBar(session);
                DockPanel.SetDock(bar, Dock.Bottom);
                dock.Children.Add(bar);
                var song = new Controls.SongBar(session);
                DockPanel.SetDock(song, Dock.Bottom);
                dock.Children.Add(song);
                var metronome = new Controls.MetronomeView(session);
                DockPanel.SetDock(metronome, Dock.Right);
                dock.Children.Add(metronome);
                dock.Children.Add(OrganPage.Create(session.Organ!, session.Organ!.Name, null, session.Do, _ => { }, () => { }, () => { }, () => { }));
                return new PageHost(dock);
            })];
            pages = [.. pages, ("organo", () => new PageHost(OrganPage.Create(session.Organ!, session.Organ!.Name, null, session.Do, _ => { }, () => { }, () => { }, () => { }))),
                ("tastiere", () => new PageHost(Look.Page(session.Organ!.Name, new Controls.KeyboardsView(session, Ripieno.Player.Themes.KeyboardTheme.NamedFlat(null)))))];
            // Every pedalboard drawn from above, under the keyboards, at one size: the frames differ (dark, framed, radiating...)
            foreach (var pedals in Ripieno.Player.Themes.PedalboardTheme.Flat)
                pages = [.. pages, ("pedaliera - " + pedals.Name, () => new PageHost(Look.Page(pedals.Name, new Controls.KeyboardsView(session, Ripieno.Player.Themes.KeyboardTheme.NamedFlat(null), pedals))))];
            // Every keyboard theme drawn from above: some have thumb pistons in slips, the others put the generals among the toe studs
            foreach (var keyboards in Ripieno.Player.Themes.KeyboardTheme.Flat)
                pages = [.. pages, ("tastiere - " + keyboards.Name, () => new PageHost(Look.Page(keyboards.Name, new Controls.KeyboardsView(session, keyboards))))];
            // The theme gallery of the themed console, each of its tabs (pictures of the organ in every choice)
            foreach (var part in Ripieno.Player.Views.ConsoleLookChoices.Parts)
            {
                // the look as saved (original or themed), and the kit in perspective (a copy: the shots never change the organ's look)
                bool hasOwn = Ripieno.Player.Controls.GoPanelView.PanelCount(session) > 0;
                pages = [.. pages, ("aspetto - " + Ripieno.Player.Views.ConsoleLookChoices.Title(part), () => new PageHost(new ThemeGalleryPage(session, () => { }, hasOwn, part).View)),
                    ("aspetto kit - " + Ripieno.Player.Views.ConsoleLookChoices.Title(part, kit: true), () => new PageHost(new ThemeGalleryPage(session, () => { }, hasOwn, part,
                        new Ripieno.Player.Services.OrganView { Themed = true, ConsolePerspective = true }).View))];
            }
            // The organ settings as the console opens them: the «Aspetto» tab, and «Intonazione»
            {
                bool hasOwn = Ripieno.Player.Controls.GoPanelView.PanelCount(session) > 0;
                pages = [.. pages, ("impostazioni organo - aspetto", () => new PageHost(new OrganSettingsPage(session, () => { }, hasOwn, _ => { }).View)),
                    ("impostazioni organo - intonazione", () => new PageHost(new OrganSettingsPage(session, () => { }, hasOwn, _ => { }, OrganSettingsTab.Voicing).View)),
                    ("impostazioni organo - ripristino", () => new PageHost(new OrganSettingsPage(session, () => { }, hasOwn, _ => { }, OrganSettingsTab.Reset).View)),
                    ("impostazioni organo - tastiere", () => new PageHost(new OrganSettingsPage(session, () => { }, hasOwn, _ => { }, OrganSettingsTab.Keyboards).View)),
                    ("impostazioni organo - schermi", () => new PageHost(new OrganSettingsPage(session, () => { }, hasOwn, _ => { }, OrganSettingsTab.Screens).View)),
                    ("impostazioni organo - suono", () => new PageHost(new OrganSettingsPage(session, () => { }, hasOwn, _ => { }, OrganSettingsTab.Sound).View))];
            }
                        // The box that connects a piece to MIDI (right click), for a stop: with the «acceso/spento» choice
            var firstStop = Ripieno.Player.Controls.ThemedConsole.Drawable(session.Organ!).First();
            pages = [.. pages, ("riquadro MIDI", () => Over(MidiLearnBox.Content(MidiLearning.ForStop(session, firstStop)!, _ => { }, listen: false)))];
            // The organ's own console (its GrandOrgue panel), every panel of it, drawn by the same files as the WPF program
            int panels = Ripieno.Player.Controls.GoPanelView.PanelCount(session);
            for (int p = 0; p < panels; p++)
            {
                int panel = p;
                pages = [.. pages, ("console originale " + panel, () => new PageHost(new Ripieno.Player.Controls.GoPanelView(session, panel)))];
            }
            if (string.IsNullOrEmpty(only)) await PanelGarbage(session);
            // Every themed console of the WPF program, drawn by the same shared file (ThemedConsole.Drawing.cs)
            foreach (var theme in Ripieno.Player.Themes.ConsoleTheme.BuiltIn)
                pages = [.. pages, ("console - " + theme.Name, () => new PageHost(new Ripieno.Player.Controls.ThemedConsole(session, theme, theme.Orientation) { ShowKeyboards = true }))];
            // The kits of keyboards and pedalboard in perspective, read from the pictures made with the 3D (ThemeShots --console-prospettiva)
            var kitTheme = Ripieno.Player.Themes.ConsoleTheme.BuiltIn[0];
            foreach (var kit in Ripieno.Player.Themes.KeyboardTheme.Kits)
            {
                var kitPedals = Ripieno.Player.Themes.PedalboardTheme.Kits.First(p => p.Kit == kit.PerspectiveLook);
                pages = [.. pages, ("console prospettiva - " + kit.Name, () => new PageHost(new Ripieno.Player.Controls.ThemedConsole(session, kitTheme, kitTheme.Orientation)
                    { ShowKeyboards = true, KeyLook = kit, Pedals = kitPedals }))];
            }
            // Keys held: the zones of each pressed key cut from the pictures with the keys down (a natural, its neighbour, a sharp between)
            var firstKit = Ripieno.Player.Themes.KeyboardTheme.Kits[0];
            pages = [.. pages, ("console prospettiva - tasti premuti", () =>
            {
                var top = session.Organ!.Manuals[^1];
                session.Do(_ => { foreach (int n in new[] { 60, 61, 62, 67, 69 }) top.SetMidiNoteState(n, 100); });
                return new PageHost(new Ripieno.Player.Controls.ThemedConsole(session, kitTheme, kitTheme.Orientation)
                    { ShowKeyboards = true, KeyLook = firstKit, Pedals = Ripieno.Player.Themes.PedalboardTheme.Kits.First(p => p.Kit == firstKit.PerspectiveLook) });
            })];
            if (string.IsNullOrEmpty(only))
            {
                await ConsoleGarbage(session);
                await KeyboardGarbage(session, session.Organ!.Manuals[^1], "tastiere");
            }
            if (string.IsNullOrEmpty(only) && session.Organ!.Odf.HasPedals)
                foreach (var pedals in Ripieno.Player.Themes.PedalboardTheme.Flat)
                    await KeyboardGarbage(session, session.Organ.Manuals[0], "pedaliera " + pedals.Name, pedals);
        }
        pages = [.. pages, .. ImportPages(), .. ScoreWriterPages(bare), .. ReadPages()];   // Shots.Import.cs, Shots.ScoreWriter.cs
        if (string.IsNullOrEmpty(only) || only.Contains("leggere", StringComparison.OrdinalIgnoreCase)) await BookChecks(folder);
        foreach (var (name, make) in pages)
            foreach (var (width, height) in sizes)
            {
                if (!string.IsNullOrEmpty(only) && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                string file = Path.Combine(folder, $"{name} {width}x{height}.png");
                await Shot(make(), width, height, file);
                Console.WriteLine(file);
            }
        await FilmWorks(folder);
        if (session != null) await EscWorks(settings, session, folder);
        session?.Unload();
        session?.Dispose();
        await BoxesWork();
        await ImportWorks();   // Shots.Import.cs
        { await ImportManyWorks(); await ImportRealWorks(folder); await WideListWorks(); }   // Shots.ImportMany.cs
        await ScoreWriterWorks(bare);   // Shots.ScoreWriterWorks.cs
    }

    private static LoadingPage ImportPreview()
    {
        var page = LoadingPage.ForImport("Noordbroek, Hinsz-orgel", () => { });
        page.Show(new Ripieno.Player.Engine.Loading.Import.ImportProgress("Leggo i campioni: Prestant 8", 0.42, "6.240 di 14.867 file · volume 2 di 4"));
        return page;
    }

    /// <summary>
    /// «Video e audio» on Avalonia: one frame of a page drawn by the film's grabber (saved, to look at), then a second of
    /// film really written by FFmpeg from a window's page, with a second of silence for its sound.
    /// </summary>
    private static async Task FilmWorks(string folder)
    {
        var frame = new Border { Width = 1366, Height = 768, Background = Look.Ground, Child = new PageHost(ImportPreview().View) };
        var window = new Window
        {
            Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,
            Content = new Canvas { Children = { frame } },
        };
        window.Show();
        await Task.Delay(400);
        using (var picture = new RenderTargetBitmap(new PixelSize(RecordingSession.VideoWidth, RecordingSession.VideoHeight)))
        {
            Controls.WindowFrameGrabber.Draw(frame, picture, new global::Avalonia.Media.VisualBrush());
            string file = Path.Combine(folder, "fotogramma del video.png");
            picture.Save(file);
            Console.WriteLine(file);
        }
        if (Ffmpeg.Find() is { } ffmpeg)
        {
            string film = Path.Combine(folder, "prova video.mp4"), wav = Path.Combine(folder, "prova video.wav");
            using (var silence = new NAudio.Wave.WaveFileWriter(wav, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
                silence.WriteSamples(new float[48000 * 2], 0, 48000 * 2);
            var video = new VideoRecorder(film, RecordingSession.VideoWidth, RecordingSession.VideoHeight, RecordingSession.VideoFps, ffmpeg);
            var grabber = new Controls.WindowFrameGrabber(() => frame, video);
            await Task.Delay(1000);
            grabber.Dispose();
            bool made = await Task.Run(() => video.Finish(wav, 1.0));
            video.Dispose();
            File.Delete(wav);
            Console.WriteLine($"video: {film}, {(made ? new FileInfo(film).Length / 1024 + " KB, ok" : "ERRORE " + video.Failure?.Message)}");
        }
        else Console.WriteLine("video: FFmpeg non c'è, film non provato");
        window.Close();
    }

    /// <summary>Esc on the «Impostazioni organo» page of a real window goes back to the console, as its «‹ Torna alla console» button.</summary>
    private static async Task EscWorks(PlayerSettings settings, OrganSession session, string folder)
    {
        var window = new MainWindow(settings)
        {
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,
        };
        window.Show();
        window.ShowOrganSettings(session, hasOwn: Ripieno.Player.Controls.GoPanelView.PanelCount(session) > 0);
        await Task.Delay(200);
        var aspect = window.Shown;
        window.RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Escape });
        await Task.Delay(200);
        bool back = window.Shown != null && window.Shown != aspect;
        // a second Esc on the console does nothing (the console is not left by Esc)
        var console = window.Shown;
        window.RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Escape });
        bool stays = window.Shown == console;
        Console.WriteLine($"Esc sulle Impostazioni organo: {(back ? "torna alla console" : "RESTA")}, sulla console: {(stays ? "resta" : "CAMBIA")}: {(back && stays ? "ok" : "SBAGLIATO")}");
        // The couplers' bar in the real page: it takes its row when turned on and gives it back (the organ's choice is not written)
        var row = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Controls.CouplerBar>().First();
        bool hidden = !row.IsVisible;
        session.Do(o => { o.AddedCouplersInUse = true; o.CouplerChoices.First(c => c.Shift > 0).Set(true); foreach (var c in o.CouplerChoices.Where(c => c.Shift == 0).Where((_, i) => i % 3 == 0)) c.Set(true); });
        int scale = int.TryParse(Environment.GetEnvironmentVariable("RIPIENO_SCATTI_SCALA"), out int twice) && twice > 1 ? twice : 1;
        await Task.Delay(4000);   // the woods of the console too
        bool shown = row.IsVisible && row.Bounds.Height > 30;
        void Take(string name)
        {
            using var picture = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width * scale, (int)window.Bounds.Height * scale), new Vector(96 * scale, 96 * scale));
            picture.Render((Control)window.Content!);
            picture.Save(Path.Combine(folder, name));
        }
        Take("console con le unioni.png");
        session.Do(o => { o.GeneralCancel(); o.AddedCouplersInUse = false; });
        await Task.Delay(300);
        Console.WriteLine($"barra delle unioni nella pagina: {(hidden && shown && !row.IsVisible ? "ok" : "SBAGLIATO")}");
        // The audio started again with the organ open (another card, «Applica e riavvia l'audio»): the voicing must follow
        if (session.Engine != null && session.Divisions() is [var first, ..])
        {
            string voicing = session.VoicingNow();
            int pipe = Array.IndexOf(session.VoicingRanks!.DivisionOfRank.ToArray(), first.Division) is var rank and >= 0 ? session.VoicingRanks.Ranks[rank].FirstGlobalPipe : 0;
            session.SetDivisionVolume(first.Division, -12, save: false);
            float before = session.Engine.VoicingGainOf(pipe);
            var old = session.Engine;
            await Task.Run(session.StartAudio);
            float after = session.Engine?.VoicingGainOf(pipe) ?? 0;
            Console.WriteLine($"audio riavviato a organo aperto, i volumi restano: {(!ReferenceEquals(old, session.Engine) && before < 0.9f && before == after ? "ok" : "SBAGLIATO")} ({before:0.###} -> {after:0.###})");
            session.RestoreVoicing(voicing);
        }
        else Console.WriteLine("audio riavviato a organo aperto: NON PROVATO, la scheda non è aperta");
        window.Close();
    }

    /// <summary>
    /// The boxes really shown over a window: a touch on the second answer gives 1, Esc gives -1, Enter gives the text,
    /// and the window's page is the only thing left after each. What the pictures cannot tell.
    /// </summary>
    private static async Task BoxesWork()
    {
        var window = new Window
        {
            Width = 1280, Height = 720, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new PageHost(new Border { Background = Look.Ground }),
        };
        window.Show();
        await Task.Delay(200);
        static IEnumerable<global::Avalonia.Visual> All(global::Avalonia.Visual v) => global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v);
        var asked = TouchChoice.Ask(window, "Prova", "Seconda risposta", "Uno", "Due", "Tre");
        await Task.Delay(200);
        All(window).OfType<Button>().First(b => Equals(b.Content, "Due")).RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        int touched = await asked;
        var left = TouchChoice.Ask(window, "Prova", "Esc", "Uno", "Due");
        await Task.Delay(200);
        var focused = window.FocusManager?.GetFocusedElement() as global::Avalonia.Interactivity.Interactive;
        (focused ?? window).RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Escape });
        int escaped = await left;
        var typed = TouchText.Ask(window, "Prova", "Invio", "Natale");
        await Task.Delay(200);
        var box = All(window).OfType<TextBox>().First();
        box.RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Enter });
        string? text = await typed;
        int layers = window.Content is Panel p ? p.Children.Count : 1;
        bool ok = touched == 1 && escaped == -1 && text == "Natale" && layers == 1 && focused is Button;
        Console.WriteLine($"riquadri sopra una finestra: tocco {touched}, Esc {escaped} (fuoco su {focused?.GetType().Name ?? "niente"}), Invio «{text}», strati rimasti {layers}: {(ok ? "ok" : "SBAGLIATO")}");
        window.Close();
    }

    /// <summary>
    /// How much memory one redraw of the keyboards takes while keys move (rule of the project: a redraw must not
    /// allocate, the collector's pauses are clicks in the sound; the WPF tests fail above 100 KB a frame). Keys are
    /// pressed and released as a player would, the view is drawn after each, and the bytes allocated are counted.
    /// </summary>
    private static async Task KeyboardGarbage(OrganSession session, Ripieno.Player.Engine.Model.ManualControl manual, string what,
        Ripieno.Player.Themes.PedalboardTheme? pedals = null, Ripieno.Player.Themes.KeyboardTheme? keys = null)
    {
        var view = new Controls.KeyboardsView(session, keys ?? Ripieno.Player.Themes.KeyboardTheme.NamedFlat(null), pedals) { Width = 1280, Height = 720 };
        var window = new Window
        {
            Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new Canvas { Children = { view } },
        };
        window.Show();
        await Task.Delay(300);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 720));
        const int warm = 80, counted = 200;
        long before = 0, drawing = 0;
        for (int frame = 0; frame < warm + counted; frame++)
        {
            // Every key of the keyboard goes down and up in turn: each one's looks are drawn once during the warm-up
            int note = manual.FirstAccessibleMidiNote + frame / 2 % Math.Min(warm / 2, manual.AccessibleKeyCount);
            session.Do(_ => manual.SetMidiNoteState(note, frame % 2 == 0 ? 100 : 0));
            if (frame == warm) before = GC.GetAllocatedBytesForCurrentThread();
            long start = GC.GetAllocatedBytesForCurrentThread();
            // Only the layer a moving key redraws: its own keyboard (Avalonia records every layer apart and redoes only those invalidated)
            bitmap.Render(view.LayerOf(manual));
            if (frame >= warm) drawing += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        long all = GC.GetAllocatedBytesForCurrentThread() - before;
        // What rendering into a picture costs by itself, with nothing drawn: the measure is ours minus this. In the program
        // the screen is drawn by the compositor, not into a picture, so this part is not paid there
        var empty = new Border { Width = 1280, Height = 720 };
        ((Canvas)window.Content!).Children.Add(empty);
        await Task.Delay(100);
        long idle = 0;
        for (int frame = 0; frame < warm + counted; frame++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            bitmap.Render(empty);
            if (frame >= warm) idle += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{what}, memoria per ridisegno: {(drawing - idle) / 1024.0 / counted:0.0} KB dei tasti, più {idle / 1024.0 / counted:0.0} KB del disegno in un'immagine (con la pressione del tasto {(all - idle) / 1024.0 / counted:0.0} KB), limite 100 KB"));
        window.Close();
    }

    /// <summary>A box on its darkened layer, over the home page, as <see cref="TouchBox"/> shows it.</summary>
    internal static Control Over(Control box) => new Grid { Children = { ContentOf(new MainWindow(PlayerSettings.Load())), TouchBox.Layer(box) } };

    /// <summary>A small song archive made in the temporary folder, the same at every run: what the picker shots show.</summary>
    private static PieceFolders SampleArchive()
    {
        string root = Path.Combine(Path.GetTempPath(), "RipienoScatti", "Canti");
        foreach (var (moment, pieces) in new (string, string[])[]
        {
            ("Ingresso", ["Attende Domine", "Lauda Sion", "Laudate Dominum"]),
            ("Comunione", ["Dell'aurora tu sorgi", "Magnificat", "Pange lingua", "Ubi caritas", "Iesu dulcis memoria"]),
            ("Uscita", ["BWV 565 Toccata e fuga"]),
            ("Canto mariano", ["Mira il tuo popolo", "Ti salutiamo Vergine"]),
        })
        {
            Directory.CreateDirectory(Path.Combine(root, moment));
            foreach (string piece in pieces)
            {
                string file = Path.Combine(root, moment, piece + Ripieno.Player.Engine.Liturgy.CantoPackage.Extension);
                if (!File.Exists(file)) File.WriteAllText(file, "");
            }
        }
        Directory.CreateDirectory(Path.Combine(root, "Comunione", "Prima comunione"));
        return new PieceFolders(root, [".cantoRipieno", ".mid", ".midi", ".mxl", ".musicxml"]);
    }

    /// <summary>Settings of the shots only, with one starred canto of the sample archive (never saved).</summary>
    private static PlayerSettings SampleFavourites()
    {
        var settings = new PlayerSettings();
        FavouriteCanti.Set(settings, "Pange lingua" + Ripieno.Player.Engine.Liturgy.CantoPackage.Extension, true);
        return settings;
    }

    /// <summary>
    /// What one redraw of a themed console costs while keys move (the same rule as <see cref="KeyboardGarbage"/>): only its
    /// keys' layer is drawn again, every theme measured.
    /// </summary>
    private static async Task ConsoleGarbage(OrganSession session)
    {
        var manual = session.Organ!.Manuals[^1];
        foreach (var theme in Ripieno.Player.Themes.ConsoleTheme.BuiltIn)
        {
            var console = new Ripieno.Player.Controls.ThemedConsole(session, theme, theme.Orientation) { ShowKeyboards = true, Width = 1920, Height = 1000 };
            var window = new Window
            {
                Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
                Content = new Canvas { Children = { console } },
            };
            window.Show();
            await Task.Delay(300);
            using var bitmap = new RenderTargetBitmap(new PixelSize(1920, 1000));
            const int warm = 80, counted = 200;
            long drawing = 0;
            for (int frame = 0; frame < warm + counted; frame++)
            {
                int note = manual.FirstAccessibleMidiNote + frame / 2 % Math.Min(warm / 2, manual.AccessibleKeyCount);
                session.Do(_ => manual.SetMidiNoteState(note, frame % 2 == 0 ? 100 : 0));
                long start = GC.GetAllocatedBytesForCurrentThread();
                bitmap.Render(console.KeysLayer);
                if (frame >= warm) drawing += GC.GetAllocatedBytesForCurrentThread() - start;
            }
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"console {theme.Name}, memoria per ridisegno dei tasti: {drawing / 1024.0 / counted:0.0} KB (più il disegno in un'immagine), limite 100 KB"));
            window.Close();
        }
    }

    /// <summary>What one redraw of the organ's own console costs while keys move (the panel is drawn whole at every change).</summary>
    private static async Task PanelGarbage(OrganSession session)
    {
        var panel = new Ripieno.Player.Controls.GoPanelView(session) { Width = 1920, Height = 1000 };
        if (panel.Scene == null) return;
        var window = new Window
        {
            Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new Canvas { Children = { panel } },
        };
        window.Show();
        await Task.Delay(300);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1920, 1000));
        var manual = session.Organ!.Manuals[^1];
        const int warm = 40, counted = 100;
        long drawing = 0;
        for (int frame = 0; frame < warm + counted; frame++)
        {
            int note = manual.FirstAccessibleMidiNote + frame / 2 % Math.Min(warm / 2, manual.AccessibleKeyCount);
            session.Do(_ => manual.SetMidiNoteState(note, frame % 2 == 0 ? 100 : 0));
            long start = GC.GetAllocatedBytesForCurrentThread();
            foreach (var layer in panel.KeyboardLayers) bitmap.Render(layer);
            if (frame >= warm) drawing += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"console originale, memoria per ridisegno delle tastiere: {drawing / 1024.0 / counted:0.0} KB (più il disegno in un'immagine), limite 100 KB"));
        window.Close();
    }

    private static PixelPoint? _away;

    /// <summary>
    /// Where the windows of the shots stand (18 Nov 2026, user: «falle almeno nell'altro schermo, nel terzo, così non mi
    /// dai fastidio»): the bottom right corner of the last screen that is not the main one; the main one only when alone.
    /// The windows are see-through as well.
    /// </summary>
    private static PixelPoint Away
    {
        get
        {
            if (_away is { } known) return known;
            var probe = new Window();
            var screens = probe.Screens.All;
            var screen = screens.LastOrDefault(s => !s.IsPrimary) ?? screens.FirstOrDefault();
            _away = screen == null ? new PixelPoint(-30000, -30000) : new PixelPoint(screen.Bounds.Right - 340, screen.Bounds.Bottom - 220);
            return _away.Value;
        }
    }

    private static Control ContentOf(Window window)
    {
        var content = (Control)window.Content!;
        window.Content = null;
        return content;
    }

    /// <param name="then">Done on the page once the first picture is taken (a button pressed); the page is then drawn again into <paramref name="fileAfter"/>.</param>
    /// <summary>The page shown in the window nobody sees while <paramref name="work"/> runs on it (checks of live views).</summary>
    internal static async Task WithPage(Control page, int width, int height, Func<Task> work)
    {
        var frame = new Border { Width = width, Height = height, Background = Look.Ground, Child = page };
        var window = new Window
        {
            Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,
            Content = new Canvas { Children = { frame } },
        };
        window.Show();
        await Task.Delay(600);
        try { await work(); }
        finally { window.Close(); }
    }

    internal static async Task Shot(Control page, int width, int height, string file, Action? then = null, string? fileAfter = null, int settle = 0)
    {
        var frame = new Border { Width = width, Height = height, Background = Look.Ground, Child = page };
        var window = new Window
        {
            Width = 320, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new Canvas { Children = { frame } },
        };
        window.Show();
        await Task.Delay(400);   // the layout, the scale of the page, the pictures
        // What a page builds after showing (the gallery's pictures, one at a time in the background) is there too
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Delay(200 + settle);   // settle: what is read or drawn in the background (a list of files, a card's picture)
        // RIPIENO_SCATTI_SCALA=2: the same page with twice the dots, so that a video can zoom on it and stay sharp
        int scale = int.TryParse(Environment.GetEnvironmentVariable("RIPIENO_SCATTI_SCALA"), out int s) && s > 1 ? s : 1;
        using (var bitmap = new RenderTargetBitmap(new PixelSize(width * scale, height * scale), new Vector(96 * scale, 96 * scale)))
        {
            bitmap.Render(frame);
            bitmap.Save(file);
        }
        if (then != null && fileAfter != null)
        {
            then();
            await Task.Delay(600);
            using var after = new RenderTargetBitmap(new PixelSize(width, height));
            after.Render(frame);
            after.Save(fileAfter);
        }
        window.Close();
    }
}
