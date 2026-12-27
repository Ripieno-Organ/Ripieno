using Avalonia.Controls;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The pages of the demonstration videos from «02 - Importare un organo» on (22 Dec 2026), drawn on a library of their own so that
/// no organ and no folder of the user is seen: RIPIENO_SCATTI_VIDEO=&lt;folder&gt; holds «Scaricati» (what is imported) and
/// «Organi Ripieno», «Downloads» and «Ripieno organs» in English. Only these pages are drawn, with none of the checks of
/// <see cref="Run"/>. RIPIENO_SCATTI_SOLO=importa, carica, generali, organo, composizione or canti (Shots.Video.Canti.cs): which video. For the import, while the organs' folder is empty: the pages up to the import; with the package in it: the pages after.
/// </summary>
internal static partial class Shots
{
    private static async Task VideoPages(string folder, string root, int width, int height)
    {
        string organs = Path.Combine(root, L.Pick("Organi Ripieno", "Ripieno organs")), downloads = Path.Combine(root, L.Pick("Scaricati", "Downloads"));
        string second = Path.Combine(root, L.Pick("Altri organi", "More organs"));
        var settings = new PlayerSettings { PackagesFolder = organs, LibraryFolders = [organs] };
        // (one set can hold more organs: Bureå has the original and the extended one)
        var packages = Directory.EnumerateFiles(organs, "*" + Ripieno.Player.Engine.Loading.WholeOrganPack.Extension).Order(StringComparer.OrdinalIgnoreCase).ToList();
        Control Home(bool chosen = false)
        {
            var window = new MainWindow(settings);
            if (chosen) window.Choose(packages[0]);
            return ContentOf(window);
        }
        Control Box(Control box) => new Grid { Children = { Home(), TouchBox.Layer(box) } };
        string video = Environment.GetEnvironmentVariable("RIPIENO_SCATTI_SOLO") is { Length: > 0 } only ? only : "importa";
        async Task Draw(string name, Control page, int settle = 0)
        {
            if (!Wanted(name)) return;
            string file = Path.Combine(folder, $"{video} - {name} {width}x{height}.png");
            await Shot(page, width, height, file, settle: settle);
            Console.WriteLine(file);
        }

        if (video == "carica")
        {
            await Draw("libreria", Home(chosen: true), 12000);   // the cards' pictures are drawn in the background
            await LoadingPages(packages[0], settings, Draw);
        }
        else if (video == "generali")
        {
            await Draw("libreria", Home(), 8000);
            await GeneralSettingsPages(root, settings, Draw);
        }
        else if (video == "organo")
        {
            // Bureå holds two organs: the extended one has more stops to show
            string organ = packages.FirstOrDefault(p => p.Contains("Extended", StringComparison.OrdinalIgnoreCase)) ?? packages[0];
            await OrganSettingsPages(organ, settings, Draw);
        }
        else if (video == "composizione")
        {
            await CompositionVideoPages(root, organs, packages, settings, chosen =>
            {
                var window = new MainWindow(settings);
                if (chosen != null) window.Choose(chosen);
                return ContentOf(window);
            }, Draw);
        }
        else if (video == "canti") await CantiVideoPages(root, downloads, settings, width, height, Draw);
        else if (packages.Count == 0)
        {
            await Draw("libreria vuota", Home());
            var request = new PickRequest(OrganImportFlow.PickTitle, PickMode.OpenMany, OrganImportFlow.Patterns) { Start = downloads };
            await Draw("scelta file", Box(TouchFilePicker.Create(request, new PieceFolders(null, request.Kinds), downloads, _ => { }, null, width * 0.9, height * 0.9)), 1500);
            string file = Directory.EnumerateFiles(downloads).First(), organ = Path.GetFileNameWithoutExtension(file);
            long needed = new FileInfo(file).Length;
            await Draw("dove metto la cache", Box(TouchChoice.AskContent(PackageFolderChoice.QuestionTitle, PackageFolderChoice.Question(organ, null, needed),
                PackageFolderChoice.Answers([organs, second], null, needed), _ => { })));
            var page = LoadingPage.ForImport(organ, () => { });
            page.Already = TimeSpan.FromSeconds(20);   // the real import took 58 s
            page.Show(new ImportProgress(L.F("Importo da «{0}»…", Path.GetFileName(file)), 0.42, L.F("{0} di {1} file · {2:0} di {3:0} MB", 1100, 2595, 224.0, 533.0)));
            await Draw("avanzamento", new PageHost(page.View));
        }
        else
        {
            // As MainWindow.ImportAsync shows it: over the import's page, at its end
            var page = LoadingPage.ForImport(Path.GetFileNameWithoutExtension(Directory.EnumerateFiles(downloads).First()), () => { });
            page.Already = TimeSpan.FromSeconds(58);
            page.Show(new ImportProgress(L.T("Fatto"), 1, ""));
            var names = packages.Select(p => Path.GetFileNameWithoutExtension(p)!).ToList();
            await Draw("fatto", new Grid { Children = { new PageHost(page.View), TouchBox.Layer(
                TouchChoice.AskContent(OrganImportFlow.DoneTitle, OrganImporter.DoneMessage(names), [L.T("Va bene")], _ => { })) } });
            await Draw("organo nella libreria", Home(chosen: true), 12000);   // the cards' pictures are drawn in the background
        }
    }

    /// <summary>
    /// The general settings, tab by tab, with an example console of two keyboards and a pedalboard: the inputs, the card and
    /// the folders are made up, a note is «played» so the page shows what it does with it.
    /// </summary>
    private static async Task GeneralSettingsPages(string root, PlayerSettings settings, Func<string, Control, int, Task> draw)
    {
        var (keyboards, pedalboard) = PicturedInputs();
        string Folder(string italian, string english) => Directory.CreateDirectory(Path.Combine(root, L.Pick(italian, english))).FullName;
        settings.LibraryFolders.Add(Folder("Altri organi", "More organs"));
        settings.SongsFolder = Folder("Canti", "Songs");
        settings.Recording.Folder = Folder("Registrazioni", "Recordings");
        using var session = new OrganSession(touchUserFiles: false, settings);
        session.Audio.Picture(settings, L.Pick("Altoparlanti (USB Audio)", "Speakers (USB Audio)"));
        Control Tab(SettingsTab tab, Action? guided = null) =>
            new PageHost(new SettingsPage(session, () => { }, start: tab, makeAllCaches: guided == null ? () => { } : null, guided: guided).View);

        await draw("audio", Tab(SettingsTab.Audio), 0);
        await draw("guida", Tab(SettingsTab.Audio, () => { }), 0);

        // The console before it is connected, the box that listens to a real key, then every keyboard connected
        await draw("midi da collegare", Tab(SettingsTab.Midi), 0);
        var note = new MidiMessage(MidiKind.NoteOn, 1, 60, 96, keyboards, Played: true);
        var learning = new MidiKeyLearning(session, GeneralSettings.GlobalRowName(1, pedal: true));
        var box = MidiKeyLearnBox.Content(learning, _ => { });
        session.Midi.PictureMessage(note);
        await draw("premi un tasto", new Grid { Children = { Tab(SettingsTab.Midi), TouchBox.Layer(box) } }, 0);
        learning.Stop();
        ConnectPicturedInputs(settings);
        var midi = Tab(SettingsTab.Midi);
        // (the page hears the MIDI once it is on screen)
        midi.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            foreach (int key in new[] { 64, 67, 60 }) session.Midi.PictureMessage(note with { Data1 = key });
        }, DispatcherPriority.Background);
        await draw("midi", midi, 500);

        await draw("cartelle", Tab(SettingsTab.Folders), 0);
        await draw("registrazione e altro", Tab(SettingsTab.More), 0);
        MidiInput.Pictured = null;
    }

    /// <summary>RIPIENO_SCATTI_PAGINE=schermi|registri 06: only these pages are drawn again (not set: all of them).</summary>
    private static bool Wanted(string name) =>
        Environment.GetEnvironmentVariable("RIPIENO_SCATTI_PAGINE") is not { Length: > 0 } pages || pages.Split('|').Contains(name);

    /// <summary>The made up MIDI inputs of the pictures, in place of those of the PC.</summary>
    private static (string Keyboards, string Pedalboard) PicturedInputs()
    {
        string keyboards = L.Pick("Tastiere MIDI", "MIDI keyboards"), pedalboard = L.Pick("Pedaliera MIDI", "MIDI pedalboard");
        MidiInput.Pictured = [keyboards, pedalboard];
        return (keyboards, pedalboard);
    }

    /// <summary>Two keyboards and a pedalboard connected to the made up inputs.</summary>
    private static void ConnectPicturedInputs(PlayerSettings settings)
    {
        var (keyboards, pedalboard) = PicturedInputs();
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(3, true)] = [new(pedalboard, 1), new(keyboards, 1), new(keyboards, 2)];
    }

    /// <summary>
    /// The settings of one organ, tab by tab, in the real window with the organ loaded: the sound, a stop and a note voiced,
    /// the look in each of its modes (user, 23 Dec 2026: one theme for each kind, the 3D organ too, and every style of the
    /// stops), its keyboards, two made up screens, the reset.
    /// </summary>
    private static async Task OrganSettingsPages(string package, PlayerSettings settings, Func<string, Control, int, Task> draw)
    {
        ConnectPicturedInputs(settings);
        Monitors.Pictured = [new(@"\\.\DISPLAY1", new ScreenRect(0, 0, 1920, 1080), true), new(@"\\.\DISPLAY2", new ScreenRect(1920, 0, 1920, 1080), false)];
        string organ = OrganSession.OrganFileOf(package);
        var plan = await Task.Run(() => MicrophoneSelection.Measure(organ, OrganLoader.ReadOdf(organ)));
        var choices = new LoadChoices(plan, settings.LoadFor(package).Copy(), SampleCompression.DefaultReserve + (8L << 30));
        choices.ApplyRecommended();
        settings.KeepLoad(package, choices.Result with { Chosen = true });
        using var session = new OrganSession(touchUserFiles: false, settings);
        await session.LoadAsync(organ, new Halfway(), default);
        var view = settings.ViewFor(session.Loaded!.OrganPath);
        bool hasOwn = Ripieno.Player.Controls.GoPanelView.PanelCount(session) > 0;
        var themes = Ripieno.Player.Themes.ConsoleTheme.All();

        // Every background ready, or the pages would show the box that waits for them
        await GroundsReady.For(null, ConsoleLook.Grounds(themes).Concat(themes));

        // The page as the program shows it, in its frame over the console; what is touched on it, touched once it is on screen
        async Task Page(string name, Action<MainWindow> open, Action<Control>? touch = null, int settle = 3000)
        {
            if (!Wanted(name)) return;
            await GroundsReady.For(null, [ConsolePage.GroundOf(session)]);
            var window = new MainWindow(settings)
            {
                Width = 1920, Height = 1080, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,
            };
            window.Show();
            open(window);
            await Task.Delay(500);
            var page = ContentOf(window);
            if (touch != null) page.AttachedToVisualTree += (_, _) => DispatcherTimer.RunOnce(() => touch(page), TimeSpan.FromMilliseconds(600));
            await draw(name, page, settle);
            window.CloseUnasked();
        }
        Task Tab(string name, OrganSettingsTab tab, Action<Control>? touch = null, int settle = 3000) =>
            Page(name, w => w.ShowOrganSettings(session, hasOwn, tab), touch, settle);
        static IEnumerable<T> All<T>(Control page) where T : Control =>
            global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(page).OfType<T>().Where(c => c.IsEffectivelyVisible);
        static void Press(Control page, string text) =>
            All<Button>(page).Last(b => (b.Content as string ?? (b.Content as TextBlock)?.Text) == text)
                .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        await Page("console", w => w.ShowConsole(session));
        await Tab("suono", OrganSettingsTab.Sound);
        void PickStop(Control page)
        {
            var list = All<ListBox>(page).First();
            list.SelectedItem = list.Items.OfType<ListBoxItem>().First(i => i.Content is string s && s.EndsWith("Principal 8'") && !s.StartsWith("Pedal"));
        }
        await Tab("intonazione", OrganSettingsTab.Voicing, PickStop);
        await Tab("intonazione nota", OrganSettingsTab.Voicing, p =>
        {
            PickStop(p);
            DispatcherTimer.RunOnce(() => All<Button>(p).Where(b => b.Width == 64).ElementAt(24).RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)), TimeSpan.FromMilliseconds(300));
        });

        // The look: what the «Console» button shows, one example for each kind, in the gallery and full screen
        async Task Kind(string name, ConsoleMode mode, LookPart part = LookPart.Keys)
        {
            ConsoleLookChoices.KeepMode(mode, view, hasOwn);
            if (!Wanted("aspetto " + name) && !Wanted("console " + name)) return;
            if (mode == ConsoleMode.Solid3D)
            {
                // its small pictures made ahead, or the page would show the box that waits for them
                var pictures = new StackPanel { Children = { Ripieno.Player.Controls.Organ3D.Console3DPage.Previews(session, view).Organ } };
                foreach (var look in ConsoleLookChoices.Of(LookPart.Keys, themes, solid: true))
                    pictures.Children.Add(Ripieno.Player.Controls.Organ3D.Console3DPage.Card(session, look.Name, view.Pedals3DName, wholeOrgan: true));
                await WithPage(pictures, 960, 540, async () => { await Task.Delay(1000); await Ripieno.Player.Controls.Organ3D.PictureConsoleView.AllMade(); });
            }
            await Tab("aspetto " + name, OrganSettingsTab.Look, part == LookPart.Keys ? p => Press(p, ConsoleLookChoices.Title(part, mode == ConsoleMode.Perspective, mode == ConsoleMode.Solid3D, mode == ConsoleMode.Special)) : null, 9000);
            await draw("console " + name, new PageHost(ConsolePage.Create(session).View), 4000);
        }
        await Kind("originale", ConsoleMode.Original, LookPart.Stops);
        view.ConsoleKeyboards = true;
        await Kind("a tema", ConsoleMode.Themed, LookPart.Stops);
        await Tab("aspetto registri sotto", OrganSettingsTab.Look, p => { foreach (var s in All<ScrollViewer>(p)) s.ScrollToEnd(); }, 4000);
        await Kind("speciale", ConsoleMode.Special);
        await Kind("in prospettiva", ConsoleMode.Perspective);
        await Kind("3D", ConsoleMode.Solid3D);

        // Every style of the stops on the whole console, its name under it
        ConsoleLookChoices.KeepMode(ConsoleMode.Themed, view, hasOwn);
        int number = 0;
        foreach (var choice in ConsoleLookChoices.Of(LookPart.Stops, themes))
        {
            // (the plain list is not a style of the stops)
            if (themes.First(t => t.Name == choice.Name).Style == Ripieno.Player.Themes.PieceStyle.List) continue;
            ConsoleLookChoices.Keep(LookPart.Stops, choice.Name, settings, view, themes);
            await GroundsReady.For(null, [ConsolePage.GroundOf(session)]);
            var caption = new Border
            {
                Background = Look.Ground, Padding = new global::Avalonia.Thickness(0, 14),
                Child = new TextBlock { Text = L.T(choice.Name), FontSize = 34, FontFamily = Look.Display, Foreground = Look.Brass, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center },
            };
            DockPanel.SetDock(caption, Dock.Bottom);
            await draw($"registri {++number:00}", new PageHost(new DockPanel { Children = { caption, ConsolePage.Create(session).View } }), 1000);
        }

        ConsoleLookChoices.KeepMode(ConsoleMode.Original, view, hasOwn);
        await Tab("tastiere", OrganSettingsTab.Keyboards);
        view.Screens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"\\.\DISPLAY2"] = "keys" };
        await Tab("schermi", OrganSettingsTab.Screens);
        await Tab("ripristino", OrganSettingsTab.Reset);
        MidiInput.Pictured = null;
        Monitors.Pictured = null;
    }

    /// <summary>
    /// A composition of three organs made step by step, then in the library and as a console. It is the one RipienoCheck made
    /// from tools/video/composizione-piano.json and played the video's music on (video.ps1 puts it in the library's root),
    /// already measured: here its stops are given back a few at a time, and its caches are those of the pictures' library.
    /// </summary>
    private static async Task CompositionVideoPages(string root, string organs, List<string> packages, PlayerSettings settings,
        Func<string?, Control> home, Func<string, Control, int, Task> draw)
    {
        string made = Directory.EnumerateFiles(root, "*" + OrganComposition.Extension).Single();
        OrganComposition Composition(params int[] divisions)
        {
            var c = OrganComposition.Read(made);
            c.Name = L.Pick(c.Name, "Three Swedish organs");
            foreach (var s in c.Sources)
            {
                s.Cache = Path.Combine(organs, Path.GetFileName(s.Cache));
                s.OrganName = Path.GetFileNameWithoutExtension(s.Cache);   // as the library calls it
            }
            foreach (var d in c.Divisions) d.Name = L.T(d.Name);
            foreach (var k in c.Couplers) k.Name = k.Name.Replace("Unione", L.T("Unione")).Replace("Ped", L.T("Ped"));
            if (divisions.Length > 0)
            {
                c.Stops.RemoveAll(s => !divisions.Contains(s.Division));
                c.Sources.RemoveAll(s => c.Stops.All(x => x.Source != s.Id));
            }
            return c;
        }
        // The composition of the run before is not in the library yet
        string file = Path.Combine(OrganComposition.FolderIn(OrganSession.WorkFolder), Composition().Name + OrganComposition.Extension);
        if (File.Exists(file)) File.Delete(file);
        await draw("libreria", home(null), 12000);   // the cards' pictures are drawn in the background

        using var session = new OrganSession(touchUserFiles: false, settings);
        var caches = packages.Select(p => (p, Path.GetFileNameWithoutExtension(p)!)).ToList();
        await draw("vuota", new PageHost(new CompositionPage(session, caches, _ => { }).View), 0);
        Task Stops(string name, OrganComposition c, string source, int target) =>
            draw(name, new PageHost(CompositionPage.ForShots(session, caches, c, null, finish: false, shown: c.Sources.FindIndex(s => s.Id == source), target: target).View), 0);
        await Stops("primo organo", Composition(1), "F01", 1);
        await Stops("secondo organo", Composition(1, 2), "F02", 2);
        await Stops("terzo organo", Composition(1, 2, 3), "F03", 3);
        await Stops("pedaliera", Composition(), "F01", 0);

        var (measuring, report) = CompositionPage.Measuring(() => { });
        report(0.62);
        await draw("misura", new PageHost(measuring), 0);

        var whole = Composition();
        var built = await Task.Run(() => CompositionBuilder.Build(whole, CompositionBuilder.OpenSources(whole, OrganSession.WorkFolder)));
        await draw("rifinitura", new PageHost(CompositionPage.ForShots(session, caches, whole, built, finish: true).View), 0);
        var themes = Ripieno.Player.Themes.ConsoleTheme.All();
        await GroundsReady.For(null, ConsoleLook.Grounds(themes).Concat(themes));
        await draw("aspetto", new PageHost(CompositionPage.ForShots(session, caches, whole, built, finish: true, look: true).View), 9000);

        // Made as the page makes it: in the library with its picture, then loaded, with some stops drawn
        whole.Write(file);
        string organ = await Task.Run(() => OrganSession.OrganFileOf(file));
        settings.OrganViews[organ] = CompositionConsole.AfterStep(null, settings.ViewFor(null));
        await draw("nella libreria", home(file), 14000);
        if (!Wanted("console")) return;
        await session.LoadAsync(organ, new Halfway(), default);
        await GroundsReady.For(null, [ConsolePage.GroundOf(session)]);
        await draw("console", new PageHost(ConsolePage.Create(session).View), 4000);
    }

    /// <summary>The load settings in the states the voice explains, the organ really being loaded, and its console.</summary>
    private static async Task LoadingPages(string package, PlayerSettings settings, Func<string, Control, int, Task> draw)
    {
        string name = Path.GetFileNameWithoutExtension(package), organ = OrganSession.OrganFileOf(package);
        var (measuring, report) = LoadOptionsPage.Measuring(name, () => { });
        report(0.62);
        await draw("analisi", new PageHost(measuring), 0);

        var plan = await Task.Run(() => MicrophoneSelection.Measure(organ, OrganLoader.ReadOdf(organ)));
        var variants = OrganVariants.Of(package);
        // Fixed figures, not what this PC happens to have free: a PC with room, and one where the best quality does not fit
        long roomy = SampleCompression.DefaultReserve + (8L << 30), tight = SampleCompression.DefaultReserve + (1L << 30);
        OrganLoad Chosen(Action<LoadChoices> choose)
        {
            var choices = new LoadChoices(plan, settings.LoadFor(package).Copy(), roomy);
            choose(choices);
            return choices.Result with { Chosen = true };
        }
        Task Page(string state, OrganLoad load, long free) =>
            draw(state, new PageHost(new LoadOptionsPage(package, name, plan, load, free, _ => { }, _ => { }, () => { }, variants: variants).View), 1500);
        var best = Chosen(c => c.Apply(c.Steps[^1]));
        await Page("impostazioni", Chosen(c => c.ApplyRecommended()), roomy);
        await Page("minima", Chosen(c => c.Apply(c.Steps[0])), roomy);
        await Page("non ci sta", best, tight);
        await Page("mono", Chosen(c => { c.ApplyRecommended(); c.Stereo = false; }), roomy);
        await Page("su richiesta", Chosen(c => { c.ApplyRecommended(); c.OnDemand = true; }), roomy);

        // The organ really loaded: the loading page shows a report taken on the way
        using var session = new OrganSession(touchUserFiles: false);
        settings.KeepLoad(package, best);
        session.Settings.KeepLoad(package, best);
        var halfway = new Halfway();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await session.LoadAsync(organ, halfway, default);
        Console.WriteLine($"caricato in {clock.Elapsed.TotalSeconds:0.0} s");
        var loading = new LoadingPage(name, () => { }, settings, package) { Already = halfway.At };
        if (halfway.Report is { } onTheWay) loading.Show(onTheWay);
        await draw("caricamento", new PageHost(loading.View), 1500);
        await GroundsReady.For(null, [ConsolePage.GroundOf(session)]);
        await draw("console", new PageHost(ConsolePage.Create(session).View), 3000);
    }

    /// <summary>Keeps the last report up to 60 % of a load, and when it came.</summary>
    private sealed class Halfway : IProgress<LoadProgress>
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        public LoadProgress? Report { get; private set; }
        public TimeSpan At { get; private set; }

        void IProgress<LoadProgress>.Report(LoadProgress value)
        {
            if (value.Fraction > 0.6) return;
            Report = value;
            At = _clock.Elapsed;
        }
    }
}
