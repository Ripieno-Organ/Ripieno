using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>Ripieno on Avalonia: the dark look of the WPF program, the same settings and library files.</summary>
public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
        // Check boxes and radio buttons drawn as Windows draws them in the WPF program (13 px box, 13/14 type)
        Controls.ClassicToggles.AddTo(Styles);
        // A list wider than its box starts at the box's left edge (29 Dec 2026, Linux: Fluent centres it, and it opened to one side)
        Styles.Add(new Style(x => x.OfType<ComboBox>().Template().OfType<Popup>())
        {
            Setters = { new Setter(Popup.PlacementProperty, PlacementMode.BottomEdgeAlignedLeft) },
        });
        // The WPF program's standard pieces everywhere (19 Nov 2026, user: the same as the WPF program): light sliders,
        // light check boxes and radio buttons with a dark mark, light combo boxes with dark text, as Windows draws them
        IBrush light = Look.Brush("#E9E9E9"), white = Look.Brush("#FFFFFF"), edge = Look.Brush("#ACACAC"), dark = Look.OnBrass, track = Look.Brush("#E7E7E7");
        foreach (string state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            Resources["SliderTrackFill" + state] = track;
            Resources["SliderTrackValueFill" + state] = track;
            Resources["SliderThumbBackground" + state] = light;
        }
        foreach (string mark in new[] { "Unchecked", "Checked", "Indeterminate" })
            foreach (string state in new[] { "", "PointerOver", "Pressed" })
            {
                Resources["CheckBoxCheckBackgroundFill" + mark + state] = white;
                Resources["CheckBoxCheckBackgroundStroke" + mark + state] = edge;
                Resources["CheckBoxCheckGlyphForeground" + mark + state] = dark;
            }
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            Resources["RadioButtonOuterEllipseFill" + state] = white;
            Resources["RadioButtonOuterEllipseStroke" + state] = edge;
            Resources["RadioButtonOuterEllipseCheckedFill" + state] = white;
            Resources["RadioButtonOuterEllipseCheckedStroke" + state] = edge;
            Resources["RadioButtonCheckGlyphFill" + state] = dark;
            Resources["RadioButtonCheckGlyphStroke" + state] = dark;
            Resources["ComboBoxBackground" + state] = light;
            Resources["ComboBoxForeground" + state] = dark;
            Resources["ComboBoxBorderBrush" + state] = edge;
        }
        // The WPF slider's thumb: a small upright bar, not Fluent's 20 px disc
        Resources["SliderHorizontalThumbWidth"] = 11.0;
        Resources["SliderHorizontalThumbHeight"] = 18.0;
        Resources["SliderThumbCornerRadius"] = new CornerRadius(2);
        Resources["ComboBoxDropDownBackground"] = white;
        Resources["ComboBoxDropDownGlyphForeground"] = dark;
        Resources["ComboBoxItemForeground"] = dark;
        Resources["ComboBoxItemForegroundPointerOver"] = dark;
        Resources["ComboBoxItemForegroundSelected"] = dark;
        Resources["ComboBoxItemBackgroundPointerOver"] = Look.Brush("#E5F1FB");
        Resources["ComboBoxItemBackgroundSelected"] = Look.Brush("#CCE8FF");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AudioLoadLog.HookProcess();
        Controls.DragScroll.HookAll();   // before the first window: every page scrolls by dragging, as on a tablet
        // A composition and its Fourier are one organ: who groups them must know the compositions of this PC
        Ripieno.Player.Engine.Loading.Import.OrganVariants.Compositions = () => Ripieno.Player.Engine.Loading.Composition.OrganComposition.All(OrganSession.WorkFolder);
        var settings = PlayerSettings.Load();
        L.Use(settings.Language);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // --scatti <cartella>: every page drawn at several screen sizes into PNG files, then the program closes
            int shots = Array.IndexOf(desktop.Args ?? [], "--scatti");
            // --temi <cartella> [scelte]: keyboard themes, themed consoles and the 3D drawn into PNG files (ThemeShots.cs)
            // --dettatura <voce.wav> <parole.txt>: a recorded stanza written by the same speech recognition as «Parole della
            // strofa» (the words with their time, then the seconds taken), then the program closes - dictation checked without a microphone
            if (Array.IndexOf(desktop.Args ?? [], "--dettatura") is int dict and >= 0 && dict + 2 < desktop.Args!.Length)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Dispatcher.UIThread.Post(async () => Environment.Exit(await ScoreWriter.Dictation.CheckFile(desktop.Args[dict + 1], desktop.Args[dict + 2])));
            }
            // --collaudo-console <cartella> <organo>: the consoles of an organ checked with no samples (ConsoleCheck.cs)
            else if (Array.IndexOf(desktop.Args ?? [], "--collaudo-console") is int check and >= 0 && check + 2 < desktop.Args!.Length)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
                Dispatcher.UIThread.Post(async () => Environment.Exit(await ConsoleCheck.Run(desktop.Args[check + 1], desktop.Args[check + 2])));
            }
            // --autodiagnosi [rapporto.txt]: «Controlla Ripieno» (SelfCheck) with no window, the audio and the MIDI opened as
            // at a start; the report printed (and written to the file), exit code = the number of lines with a problem
            else if (Array.IndexOf(desktop.Args ?? [], "--autodiagnosi") is int self and >= 0)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
                Dispatcher.UIThread.Post(() =>
                {
                    int code = 99;
                    try
                    {
                        using var session = new OrganSession(touchUserFiles: false, settings);
                        session.StartAudio();
                        var lines = SelfCheck.Run(session);
                        string report = SelfCheck.Report(lines);
                        Console.OutputEncoding = System.Text.Encoding.UTF8;
                        Console.WriteLine(report);
                        if (self + 1 < desktop.Args!.Length) System.IO.File.WriteAllText(desktop.Args[self + 1], report, new System.Text.UTF8Encoding(true));
                        code = lines.Count(l => l.Verdict == CheckVerdict.Fail);
                    }
                    catch (Exception ex) { Console.WriteLine("ERRORE: " + ex); }
                    Environment.Exit(code);
                });
            }
            // --prova-barra: every button of the registration bar pressed on a silent organ (Shots.MemoryBarWorks.cs)
            else if (Array.IndexOf(desktop.Args ?? [], "--prova-barra") >= 0)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
                Dispatcher.UIThread.Post(async () => Environment.Exit(await Shots.MemoryBarWorks()));
            }
            // --filma <film.mp4> <pacchetto> <brano> <registri>: a demonstration film of the real window (MainWindow.Film.cs)
            else if (Array.IndexOf(desktop.Args ?? [], "--filma") is int filmed and >= 0 && filmed + 4 < desktop.Args!.Length)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Dispatcher.UIThread.Post(async () =>
                {
                    int code = 2;
                    try { code = await MainWindow.Film(desktop.Args); }
                    catch (Exception ex) { Console.WriteLine("ERRORE: " + ex); }
                    Environment.Exit(code);
                });
            }
            // --impacchetta-tema <cartella> <file.ripienoTema>: a theme's folder into the one file «Importa tema speciale…» takes (ThemeImport)
            else if (Array.IndexOf(desktop.Args ?? [], "--impacchetta-tema") is int pack and >= 0 && pack + 2 < desktop.Args!.Length)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                int code = 0;
                try { Ripieno.Player.Themes.ThemeImport.Pack(desktop.Args[pack + 1], desktop.Args[pack + 2]); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Console.Error.WriteLine(ex.Message); code = 1; }
                Dispatcher.UIThread.Post(() => Environment.Exit(code));
            }
            else if (Array.IndexOf(desktop.Args ?? [], "--temi") is int themes and >= 0 && themes + 1 < desktop.Args!.Length)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;   // the user's settings are not touched
                Dispatcher.UIThread.Post(async () => Environment.Exit(await ThemeShots.Run(desktop.Args[themes + 1], desktop.Args)));
            }
            else if (shots >= 0 && shots + 1 < desktop.Args!.Length)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                string folder = desktop.Args[shots + 1];
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        int organ = Array.IndexOf(desktop.Args, "--organo");
                        await Shots.Run(folder, settings, organ >= 0 && organ + 1 < desktop.Args.Length ? desktop.Args[organ + 1] : null);
                    }
                    catch (Exception ex) { Console.Error.WriteLine(ex); AudioLoadLog.AppendError("scatti delle pagine", ex); }
                    desktop.Shutdown();
                });
            }
            // --primo-avvio: the first start again (language, notice, credits, guided setup) to try it, settings kept
            else if (settings.Language == null || Array.IndexOf(desktop.Args ?? [], "--primo-avvio") >= 0) FirstStart(desktop, settings);
            else if (WorkFolderChoice.MovePending(OrganSession.WorkFolder)) MoveWorkFolder(desktop);
            else desktop.MainWindow = Main(settings);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static MainWindow Main(PlayerSettings settings)
    {
        LinuxLauncher.Keep(settings);
        var main = new MainWindow(settings);
        main.OpenStartupOrgan();
        async void Tell(object? sender, EventArgs e)
        {
            main.Opened -= Tell;
            if (UpdateInstall.Told() is { } updated) await Pages.TouchChoice.Tell(main, updated.Title, updated.Text);
            if (WorkFolderChoice.Notice is { } notice) await Pages.TouchChoice.Tell(main, WorkFolderChoice.Title, notice);
            await main.LookForNewerAsync();
        }
        main.Opened += Tell;
        return main;
    }

    /// <summary>
    /// The work folder moves to the disk the user chose (<see cref="WorkFolderChoice"/>): before the settings are read, since
    /// they are rewritten, and with a window that says so (gigabytes: until 30 Dec 2026 it was done at the first organ, the
    /// home page already looking in the new folder, still empty).
    /// </summary>
    private static async void MoveWorkFolder(IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        bool moving = true;
        var wait = new Window
        {
            Title = Ripieno.Player.AppInfo.Title, Icon = Look.AppIcon, Width = 620, Height = 190, CanResize = false, Background = Look.Ground,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(32), Spacing = 22, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                Children = { Look.Text(Ripieno.Player.Views.WaitTexts.Line(Ripieno.Player.Views.WaitTexts.MovingWorkFolder), 18, Look.Ink), new ProgressBar { IsIndeterminate = true, Height = 10 } },
            },
        };
        wait.Closing += (_, e) => e.Cancel = moving;   // it goes on to the end: closed half way it would start again
        wait.Show();
        await Task.Run(() => WorkFolderChoice.FinishMove(OrganSession.WorkFolder));
        moving = false;
        var main = Main(PlayerSettings.Load());
        desktop.MainWindow = main;
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();
        wait.Close();
    }

    /// <summary>
    /// The language for this run, asked at the very first start with the notice and the credits after it, then saved (as
    /// the WPF program does). Closing the first window must not end the program: the home page opens after it, with the
    /// guided first setup over it.
    /// </summary>
    private static void FirstStart(IClassicDesktopStyleApplicationLifetime desktop, PlayerSettings settings)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var first = new FirstStartWindow();
        first.Closed += (_, _) =>
        {
            settings.Language = first.Language;
            settings.Save();
            L.Use(settings.Language);
            LinuxLauncher.Keep(settings);
            var main = new MainWindow(settings);
            desktop.MainWindow = main;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            main.FirstSetupWhenOpen();
            main.Show();
        };
        first.Show();
    }
}
