using Avalonia.Controls;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The pages of the demonstration videos from «02 - Importare un organo» on (22 Dec 2026), drawn on a library of their own so that
/// no organ and no folder of the user is seen: RIPIENO_SCATTI_VIDEO=&lt;folder&gt; holds «Scaricati» (what is imported) and
/// «Organi Ripieno», «Downloads» and «Ripieno organs» in English. Only these pages are drawn, with none of the checks of
/// <see cref="Run"/>. RIPIENO_SCATTI_SOLO=importa, carica or generali: which video. For the import, while the organs' folder is empty: the pages up to the import; with the package in it: the pages after.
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
        string keyboards = L.Pick("Tastiere MIDI", "MIDI keyboards"), pedalboard = L.Pick("Pedaliera MIDI", "MIDI pedalboard");
        string Folder(string italian, string english) => Directory.CreateDirectory(Path.Combine(root, L.Pick(italian, english))).FullName;
        MidiInput.Pictured = [keyboards, pedalboard];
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
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(3, true)] = [new(pedalboard, 1), new(keyboards, 1), new(keyboards, 2)];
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
