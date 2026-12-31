using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The page of the organ being played, rebuilt on the WPF one (19 Nov 2026, user: «finisci tutte le pagine»;
/// MainWindow.xaml «3. Playing»): the bar on top (home, the «Console» and «Partitura» tabs; Canti, Liturgia, Prove,
/// volume, transposer, Registra, metronome, Ferma note, full screen, organ settings), the console, the registration
/// bar and the status bar at the foot. Canti, Liturgia and Prove open in a frame over the blurred console, the organ
/// settings too (with Salva / Annulla), as in the WPF window.
/// </summary>
public sealed partial class MainWindow
{
    private Grid? _play;
    private object? _playOrgan;
    private readonly ContentControl _playContent = new();
    private Border? _topBar, _bottomBar;
    private RadioButton? _consoleTab, _scoreTab;
    private Ripieno.Player.Controls.ScoreView? _score;
    private Control? _console;
    private bool _hasOwn;
    private Slider? _volume;
    private Action<double>? _volumeFollows;
    private TextBlock? _volumeText, _transposeText;
    private ToggleButton? _metronomeButton;
    private Popup? _metronomePopup;
    private readonly TextBlock _statusOrgan = new() { Foreground = Look.Ink, FontSize = 12, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly AudioLoadLog _loadLog = new();
    private readonly TextBlock _statusVoices =StatusFigure(), _statusLoad = StatusFigure(), _statusRam = StatusFigure(), _statusMidi = StatusFigure(), _statusAudio = StatusFigure(last: true);
    private readonly TextBlock _statusHelp = new() { Text = L.T("F11 schermo intero · Tab mostra/nasconde la barra · Esc ferma le note"), Foreground = Look.Muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private DispatcherTimer? _statusTimer;
    private int _midiCount;
    // The frame over the console (Canti, Liturgia, Prove) and the organ settings' frame
    private Grid? _overlay, _settingsOverlay;
    private readonly TextBlock _overlayTitle = new() { FontFamily = Look.Display, FontSize = 24, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _overlayHost = new(), _settingsHost = new();
    private readonly TextBlock _settingsTitle = new() { FontFamily = Look.Display, FontSize = 24, Foreground = Look.Ink };
    private Action? _settingsCancel;

    private static TextBlock StatusFigure(bool last = false) =>
        new() { FontFamily = Look.Mono, Foreground = Look.Muted, FontSize = 12, Margin = new Thickness(0, 0, last ? 0 : 24, 0), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The page of the organ, made once per organ loaded.</summary>
    private Grid PlayPage(OrganSession session)
    {
        if (_play != null && ReferenceEquals(_playOrgan, session.Organ)) return _play;
        _playOrgan = session.Organ;
        // 20 Nov 2026: the second organ loaded failed («ContentControl … already has a visual parent Grid»): the one
        // console holder (and the other pieces made once per window) still sat in the previous organ's page
        foreach (Control reused in new Control[] { _playContent, _statusOrgan, _statusVoices, _statusLoad, _statusRam, _statusMidi, _statusAudio,
                     _statusHelp, _overlayTitle, _overlayHost, _settingsTitle, _settingsHost })
            switch (reused.Parent)
            {
                case Panel panel: panel.Children.Remove(reused); break;
                case Decorator decorator: decorator.Child = null; break;
                case ContentControl holder: holder.Content = null; break;
            }
        _score = new Ripieno.Player.Controls.ScoreView(session);
        _scorePage = ScorePage(session, _score);
        _memoryBar = new Controls.MemoryBar(session);
        _songBar = new Controls.SongBar(session) { MayPlay = () => MayOpen(session, Door.BarMusic) };
        foreach (var part in _frozen.Keys.ToList()) Freeze(part, false);   // a page left under a frame (another organ loaded): parts shown again
        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Background = Look.GroundDeep };
        page.Classes.Add(PageHost.Unscaled);
        _topBar = TopBarOf(session);
        page.Children.Add(_topBar);
        Grid.SetRow(_playContent, 1);
        page.Children.Add(_playContent);
        // The registration aids, the whole bar shrinking on a narrow screen instead of hiding its right end
        var bottom = BottomRow(_songBar, _memoryBar, new Controls.OneKeyboardButton(session));
        _songBar.IsVisible = true;
        _bottomBar = new Border { Background = Look.Ground, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(10, 6), Child = new StackPanel { Spacing = 6, Children = { new Controls.CouplerBar(session), bottom } } };
        Grid.SetRow(_bottomBar, 2);
        page.Children.Add(_bottomBar);
        var status = StatusBar();
        Grid.SetRow(status, 3);
        page.Children.Add(status);
        _overlay = OrganistOverlay(session);
        _settingsOverlay = SettingsOverlay();
        page.Children.Add(_overlay);
        page.Children.Add(_settingsOverlay);
        _statusOrgan.Text = NameOf(session);
        ToolTip.SetTip(_statusOrgan, session.Loaded!.OrganPath);
        Title = $"{NameOf(session)} · {AppInfo.Name} {AppInfo.Version}";
        session.MidiActivity += _ => Interlocked.Increment(ref _midiCount);
        _statusTimer?.Stop();
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusTimer.Tick += (_, _) => { UpdateStatus(session); ShowCantiPlaying(session); ShowTranspose(session); if (_score != null) ShowScoreOrChoices(session, _score); };
        _statusTimer.Start();
        page.SizeChanged += (_, _) =>
        {
            FitTopBar();
            // The still blurred pictures were made at the old size: made again once the live parts are laid out anew
            if (_frozen.Count == 0) return;
            Blur(false);
            Dispatcher.UIThread.Post(() => { if (_overlay?.IsVisible == true || _settingsOverlay?.IsVisible == true) Blur(true); }, DispatcherPriority.Background);
        };
        return _play = page;
    }

    /// <summary>A tab of the top bar (App.xaml «TabButton»): framed, brass and lit when chosen.</summary>
    private static RadioButton Tab(object content)
    {
        var tab = new RadioButton
        {
            Content = content, GroupName = "Panels", Height = 38, MinHeight = 38, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(14, 0), FontSize = 14,
            Foreground = Look.Ink, Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
            BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        // A plain framed button instead of Fluent's round dot
        tab.Template = new global::Avalonia.Controls.Templates.FuncControlTemplate<RadioButton>((button, _) => new Border
        {
            [!Border.BackgroundProperty] = button[!TemplatedControl.BackgroundProperty],
            [!Border.BorderBrushProperty] = button[!TemplatedControl.BorderBrushProperty],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 0),
            Child = new global::Avalonia.Controls.Presenters.ContentPresenter { [!global::Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty], VerticalAlignment = VerticalAlignment.Center },
        });
        tab.IsCheckedChanged += (_, _) =>
        {
            tab.Background = tab.IsChecked == true ? Look.PanelHi : Brushes.Transparent;
            tab.BorderBrush = tab.IsChecked == true ? Look.Brass : Look.Line;
        };
        return tab;
    }

    /// <summary>«Suona MIDI…» and the memories on ONE row (6 Dec 2026, user: two rows instead of three, the status line as it is), shrinking on a narrow screen.</summary>
    /// <paramref name="helps"/>: «Una tastiera», after the memories (25 Dec 2026).
    internal static Control BottomRow(Controls.SongBar song, Controls.MemoryBar memories, Control? helps = null)
    {
        static Border Line(double left) => new() { Width = 1, Height = 26, Margin = new Thickness(left, 0, 10, 0), Background = Look.Line, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { song, Line(4), memories } };
        if (helps != null)
        {
            row.Children.Add(Line(8));
            row.Children.Add(helps);
        }
        return new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = row };
    }

    private StackPanel? _topRight;
    private Grid? _topGrid;
    private Control? _topHome, _tabs;

    /// <summary>The bar on top of the organ's page (WPF TopBar).</summary>
    private Border TopBarOf(OrganSession session)
    {
        var home = Look.Classic(Look.IconText("\uF481", L.T("Pagina iniziale")), clicked: async () => { if (await MayOpen(session, Door.Home)) ShowHome(); });
        home.Margin = new Thickness(0, 0, 12, 0);
        ToolTip.SetTip(home, L.T("Torna all'elenco degli organi: l'organo resta caricato e si riprende da lì"));
        _consoleTab = Tab(Look.IconText("", L.T("Console")));
        _scoreTab = Tab(Look.IconText("\uF379", L.T("Partitura")));
        // each tab puts the other out itself: the radio group only works on screen, and an organ opens on its console
        // (ShowConsole) before the page is shown - Partitura stayed lit beside Console (18 Dec 2026)
        _consoleTab.IsCheckedChanged += (_, _) => { if (_consoleTab.IsChecked == true) { _scoreTab.IsChecked = false; ShowPlayed(session, score: false); } };
        _scoreTab.IsCheckedChanged += (_, _) => { if (_scoreTab.IsChecked == true) { _consoleTab.IsChecked = false; ShowPlayed(session, score: true); if (ScoreInEditor != null) ReopenScoreWork(session); } };
        // A score in the editor (changed or saved, not closed): the Partitura tab takes back into it, also when it is the tab already chosen
        _scoreTab.AddHandler(global::Avalonia.Input.InputElement.PointerPressedEvent, (_, e) =>
        {
            if (ScoreInEditor == null || !e.GetCurrentPoint(_scoreTab).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            _scoreTab.IsChecked = true;
            ReopenScoreWork(session);
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _consoleTab.AddHandler(global::Avalonia.Input.InputElement.PointerPressedEvent, (_, e) =>
        {
            if (_consoleTab.IsChecked != true || !e.GetCurrentPoint(_consoleTab).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            OpenConsoleCards(session);
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var tabs = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _consoleTab, _scoreTab } },
        };

        Button Bar(Control content, string tip, Action clicked, double left = 6)
        {
            var button = Look.Classic(content, clicked: clicked);
            button.Margin = new Thickness(left == 0 ? 0 : 0, 0, 6, 0);
            ToolTip.SetTip(button, tip);
            return button;
        }
        var canti = Bar(Look.IconText("\uE855", L.T("Canti")), L.T("Importa e sistema i canti (PDF, scansioni, MIDI): strofe, ritornello, coda; salvati come confermati si scelgono in Liturgia"), () => OpenCanti(session));
        _cantiButton = canti;
        _liturgyButton = _rehearsalButton = null;   // set below with the Liturgia and Prove buttons
        _unlit.Clear();
        var liturgyIcon = new TextBlock { Text = "♫", FontFamily = Ripieno.Player.Controls.RipienoFonts.Family(Ripieno.Player.Controls.RipienoFonts.Symbols), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 6, 0) };
        var liturgy = Bar(new StackPanel { Orientation = Orientation.Horizontal, Children = { liturgyIcon, new TextBlock { Text = L.T("Liturgia"), VerticalAlignment = VerticalAlignment.Center } } },
            L.T("Il repertorio della Messa: la scaletta della domenica e il leggio, strofa per strofa (F8)"), () => ShowLiturgy(session));
        _liturgyButton = liturgy;
        var rehearsal = Bar(Look.IconText("\uF5A9", L.T("Prove")), L.T("Prove del coro: fai suonare soprano, contralto, tenore e basso, da soli o con l'organo, più piano e dalla battuta che vuoi"), () => ShowRehearsal(session));
        _rehearsalButton = rehearsal;

        // Volume: − slider + and the dB
        Button Small(string text, string? tip, Action clicked)
        {
            var b = Look.Classic(text, clicked: clicked);
            b.Padding = new Thickness(8, 0);
            b.MinWidth = 0;
            if (tip != null) ToolTip.SetTip(b, tip);
            return b;
        }
        _volume = Controls.BarSlider.Compact(new Slider
        {
            Width = 110, Minimum = PlayerSettings.VolumeMinDb, Maximum = PlayerSettings.VolumeMaxDb, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0),
            Value = session.VolumeDb,
        });
        Controls.VolumeMidi.Connect(_volume, session, OrganSession.GeneralVolume);
        ToolTip.SetTip(_volume, Ripieno.Player.Views.CouplerBarText.VolumeMidi);
        _volumeText = new TextBlock { Width = 48, FontFamily = Look.Mono, Foreground = Look.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        _volume.ValueChanged += (_, e) => { session.SetMasterVolume(e.NewValue); SayVolume(); };
        SayVolume();
        // The organ settings move the same volume: the bar follows (one handler for the window, the bar of the organ shown)
        if (_volumeFollows != null) session.VolumeChanged -= _volumeFollows;
        _volumeFollows = db => { if (_volume is { } bar && bar.Value != db) bar.Value = db; };
        session.VolumeChanged += _volumeFollows;
        void SayVolume() => _volumeText!.Text = $"{_volume!.Value:+0;-0;0} dB";
        var volumeIcon = new TextBlock { Text = "", FontFamily = Look.Icons, Foreground = Look.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var volumeLabel = Look.Muted13(L.T("Volume"));
        volumeLabel.VerticalAlignment = VerticalAlignment.Center;
        volumeLabel.Margin = new Thickness(0, 0, 8, 0);
        var volume = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0),
            Children =
            {
                volumeIcon, volumeLabel,
                Small("−", L.T("Abbassa il volume di 1 dB"), () => _volume.Value = Math.Max(_volume.Minimum, Math.Round(_volume.Value) - 1)),
                _volume,
                Small("+", L.T("Alza il volume di 1 dB"), () => _volume.Value = Math.Min(_volume.Maximum, Math.Round(_volume.Value) + 1)),
                _volumeText, new Controls.ShoeMark(session, OrganSession.GeneralVolume, 12, offered: false) { VerticalAlignment = VerticalAlignment.Center },
            },
        };
        // Transposer: semitones added to the MIDI notes; a double tap on the value goes back to 0
        _transposeText = new TextBlock { Width = 30, TextAlignment = TextAlignment.Center, FontFamily = Look.Mono, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
        _transposeText.DoubleTapped += (_, _) => Transpose(session, 0);
        var transposeLabel = Look.Muted13(L.T("Trasp."));
        transposeLabel.VerticalAlignment = VerticalAlignment.Center;
        transposeLabel.Margin = new Thickness(0, 0, 6, 0);
        var transpose = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0),
            Children = { transposeLabel, Small("−", L.T("Un semitono più basso"), () => Transpose(session, session.Settings.TransposeSemitones - 1)), _transposeText, Small("+", L.T("Un semitono più alto"), () => Transpose(session, session.Settings.TransposeSemitones + 1)) },
        };
        ToolTip.SetTip(transpose, L.T("Trasposizione delle note MIDI in semitoni (doppio clic sul valore: 0)"));
        ShowTranspose(session);

        var record = ClassicRecordButton(session);
        record.Margin = new Thickness(6, 0, 0, 0);
        _metronomeButton = MetronomeToggle(session);
        var panic = Look.Classic(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = "", FontFamily = Look.Icons, Foreground = Look.Brush("#E0A030"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) },
                new TextBlock { Text = L.T("Ferma note"), VerticalAlignment = VerticalAlignment.Center },
            },
        }, clicked: session.Panic);
        panic.Margin = new Thickness(6, 0, 0, 0);
        ToolTip.SetTip(panic, L.T("Rilascia tutti i tasti e silenzia (Esc)"));
        var full = FullScreenButton();
        full.Margin = new Thickness(6, 0, 0, 0);
        var settings = Look.Classic(Look.IconText("\uF6AA", L.T("Impostazioni organo")), clicked: () => ShowOrganSettings(session, _hasOwn));
        settings.Margin = new Thickness(6, 0, 0, 0);
        ToolTip.SetTip(settings, L.T("Impostazioni di questo organo: suono, aspetto, tastiere MIDI, schermi e ripristino (F7)"));

        _topRight = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            Children = { canti, liturgy, rehearsal, volume, transpose, record, _metronomeButton, _metronomePopup!, panic, full, settings },
        };
        var right = new LayoutTransformControl { Child = _topRight };
        _topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        _topGrid.Children.Add(home);
        Grid.SetColumn(tabs, 1);
        _topGrid.Children.Add(tabs);
        Grid.SetColumn(right, 2);
        _topGrid.Children.Add(right);
        (_topHome, _tabs) = (home, tabs);
        return new Border { Background = Look.Ground, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 8), Child = _topGrid };
    }

    /// <summary>
    /// No button of the bar is hidden at any width (WPF FitBars, 14 Nov 2026): the right group gets smaller first, down
    /// to 3/4; only when even that is not enough it drops to a second line.
    /// </summary>
    private void FitTopBar()
    {
        if (_topGrid == null || _topRight == null || _topHome == null || _tabs == null || _topRight.Parent is not LayoutTransformControl right) return;
        double width = _topGrid.Bounds.Width;
        if (width <= 0) return;
        _topRight.Measure(Size.Infinity);
        _topHome.Measure(Size.Infinity);
        var tabRow = (Control)((ScrollViewer)_tabs).Content!;
        tabRow.Measure(Size.Infinity);
        double needed = _topRight.DesiredSize.Width;
        double left = _topHome.DesiredSize.Width + tabRow.DesiredSize.Width + 20;
        double room = width - left;
        double scale = needed <= room ? 1 : room / needed;
        bool second = scale < 0.75;
        if (second) scale = Math.Min(1, width / needed);
        right.LayoutTransform = scale >= 0.999 ? null : new ScaleTransform(scale, scale);
        Grid.SetRow(right, second ? 1 : 0);
        Grid.SetColumn(right, second ? 0 : 2);
        Grid.SetColumnSpan(right, second ? 3 : 1);
        right.HorizontalAlignment = second ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        right.Margin = second ? new Thickness(0, 8, 0, 0) : new Thickness(0);
    }

    private void Transpose(OrganSession session, int semitones)
    {
        if (!session.SetTranspose(semitones))
            _ = Pages.TouchChoice.Tell(this, L.T("C'è un canto in corso"), L.T("Il traspositore non tocca i canti, ma cambiarlo ora staccherebbe le note tenute: si cambia quando il canto è finito."));
        ShowTranspose(session);
    }

    /// <summary>
    /// "+2", "-3" or "0"; while the organ sounds transposed the value is a bold amber tag that cannot be missed
    /// (5 Dec 2026: brass text alone went unseen, the user thought the computer keys played sharps).
    /// </summary>
    private void ShowTranspose(OrganSession session)
    {
        if (_transposeText == null) return;
        int t = session.Settings.TransposeSemitones;
        _transposeText.Text = t.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        // not lit while a canto of the Liturgia or the Canti is under way: the transposer does not move it (19 Dec 2026, user)
        bool lit = t != 0 && !session.TransposeHeld;
        _transposeText.Foreground = lit ? TransposedInk : Look.Ink;
        _transposeText.Background = lit ? TransposedGround : Brushes.Transparent;
        _transposeText.FontWeight = lit ? FontWeight.Bold : FontWeight.Normal;
    }

    private static readonly IBrush TransposedGround = Look.Brush("#E0A030"), TransposedInk = Look.Brush("#1A1208");

    /// <summary>«Registra» of the top bar: the red dot and the word, as the WPF one (ShowRecordState keeps them).</summary>
    private Button ClassicRecordButton(OrganSession session)
    {
        _recordDot = new Ellipse { Width = 14, Height = 14, Fill = Look.Brush("#E03C3C"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        _recordText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var button = Look.Classic(new StackPanel { Orientation = Orientation.Horizontal, Children = { _recordDot, _recordText } }, clicked: () => _ = ToggleRecordingAsync(session));
        ToolTip.SetTip(button, L.T("Registra quello che esce dall'organo, nella cartella scelta in Impostazioni › Cartelle"));
        ShowRecordState();
        return button;
    }

    /// <summary>«Metronomo»: a toggle (App.xaml «BarToggle») whose panel opens under it.</summary>
    private ToggleButton MetronomeToggle(OrganSession session)
    {
        var icon = new Canvas
        {
            Width = 14, Height = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0),
            Children =
            {
                new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M4,1 L10,1 L13.5,15 L0.5,15 Z"), Stroke = Look.Ink, StrokeThickness = 1.4, StrokeJoin = PenLineJoin.Round },
                new Line { StartPoint = new Point(7, 12.5), EndPoint = new Point(11.5, 3), Stroke = Look.Brush("#E0A030"), StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round },
                new Ellipse { Width = 3.2, Height = 3.2, Fill = Look.Brush("#E0A030"), [Canvas.LeftProperty] = 8.9, [Canvas.TopProperty] = 5.5 },
            },
        };
        var toggle = new ToggleButton
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = L.T("Metronomo"), VerticalAlignment = VerticalAlignment.Center } } },
            Margin = new Thickness(6, 0, 0, 0), MinHeight = 38, Padding = new Thickness(14, 0), FontSize = 14, Foreground = Look.Ink, Background = Brushes.Transparent,
            BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        foreach (string state in new[] { "PointerOver", "Pressed" })
        {
            toggle.Resources["ToggleButtonBackground" + state] = Brushes.Transparent;
            toggle.Resources["ToggleButtonBorderBrush" + state] = Look.BrassHi;
            toggle.Resources["ToggleButtonForeground" + state] = Look.Ink;
        }
        foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            toggle.Resources["ToggleButtonBackground" + state] = Look.Brass;
            toggle.Resources["ToggleButtonBorderBrush" + state] = Look.BrassHi;
            toggle.Resources["ToggleButtonForeground" + state] = Look.OnBrass;
        }
        ToolTip.SetTip(toggle, L.T("Metronomo digitale: tempo, misura, suono"));
        var popup = new Popup
        {
            PlacementTarget = toggle, Placement = PlacementMode.Bottom, IsLightDismissEnabled = true,
            ShouldUseOverlayLayer = _filming,   // a film shows its own window only
            Child = new Border { Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) },
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            // The metronome's panel is made the first time it opens (it needs the audio engine)
            if (toggle.IsChecked == true && ((Border)popup.Child!).Child == null)
                ((Border)popup.Child!).Child = _metronome = new Controls.MetronomeView(session) { IsVisible = true };
            popup.IsOpen = toggle.IsChecked == true;
        };
        popup.Closed += (_, _) => toggle.IsChecked = false;
        _metronomePopup = popup;
        return toggle;
    }

    /// <summary>The status bar at the foot (WPF StatusBar): organ, voices, load, samples, MIDI, card; the hint on the right when there is room.</summary>
    private Border StatusBar()
    {
        var dock = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_statusHelp, Dock.Right);
        dock.Children.Add(_statusHelp);
        foreach (var t in new[] { _statusOrgan, _statusVoices, _statusLoad, _statusRam, _statusMidi, _statusAudio })
        {
            (t.Parent as Panel)?.Children.Remove(t);
            DockPanel.SetDock(t, Dock.Left);
            dock.Children.Add(t);
        }
        return new Border { Height = 30, Background = Look.Ground, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 0), Child = dock };
    }

    private void UpdateStatus(OrganSession session)
    {
        ShowRecordState();
        var engine = session.Engine;
        _statusVoices.Text = engine == null ? L.T("Voci —") : L.F("Voci {0}/{1}", engine.ActiveVoices, engine.MaxVoices);
        _statusLoad.Text = engine == null ? "" : _loadLog.StatusText(engine, session.Audio) + (_loadLog.HeldNow is { } held ? " · " + AudioLoadLog.HeldText(held) : "");
        ToolTip.SetTip(_statusLoad, engine == null ? null : (_loadLog.HeldNow != null ? AudioLoadLog.HeldTip + Environment.NewLine : "") + AudioLoadLog.StatusTip(engine, session.Audio));
        _statusLoad.Foreground = engine != null && AudioLoadLog.Heard(engine.QualityLevel) ? Look.Danger : Look.Muted;
        // Late blocks, quality changes, clicks the engine heard: into audio-log (lost with WPF on 25 Nov 2026, found 11 Dec)
        _loadLog.Poll(engine, session.Audio, session.Settings, session.Loaded);
        ShowSampleMemory(session.Loaded);
        int midi = Interlocked.Exchange(ref _midiCount, 0);
        _statusMidi.Text = session.Midi.OpenDevices.Count == 0 ? L.T("MIDI: nessun ingresso") : midi > 0 ? "MIDI ●" : "MIDI ○";
        _statusAudio.Text = session.AudioError != null ? L.F("Audio: {0}", session.AudioError) : string.Create(L.Culture, $"{session.Audio.Description} · {session.Audio.LatencyMs:0.0} ms")
            + (session.AudioNotice != null ? " · " + session.AudioNotice : "");
        if (_play != null)
        {
            double others = 0;
            foreach (var t in new[] { _statusOrgan, _statusVoices, _statusLoad, _statusRam, _statusMidi, _statusAudio })
            {
                t.Measure(Size.Infinity);
                others += t.DesiredSize.Width + t.Margin.Right;
            }
            _statusHelp.IsVisible = others + 440 + 40 <= _play.Bounds.Width;
        }
    }

    /// <summary>
    /// The samples' memory in the status line. «Su richiesta» (12 Dec 2026, user: «fai vedere quanta RAM cresce mentre
    /// suono»): the starts read at load plus the whole samples decoded while playing, which grows as new pipes sound and
    /// shrinks when the RAM is short and some are given back.
    /// </summary>
    private void ShowSampleMemory(Ripieno.Player.Engine.Loading.LoadedOrgan? loaded)
    {
        const double Gb = 1073741824.0;
        if (loaded == null) { _statusRam.Text = ""; ToolTip.SetTip(_statusRam, null); return; }
        if (loaded.Demand is not { } demand)
        {
            _statusRam.Text = L.F("Campioni {0:0.00} GB", loaded.SampleBytes / Gb);
            ToolTip.SetTip(_statusRam, null);
            return;
        }
        long played = demand.ResidentBytes;
        _statusRam.Text = L.F("Campioni {0:0.00} GB (inizi {1:0.00} + suonati {2:0.00})", (loaded.SampleBytes + played) / Gb, loaded.SampleBytes / Gb, played / Gb);
        ToolTip.SetTip(_statusRam, L.T("Su richiesta: gli inizi di ogni canna restano sempre in memoria; il resto dei campioni viene letto dal disco la prima volta che una canna suona e resta in memoria («suonati»), finché la RAM non serve ad altro."));
    }

    /// <summary>The console or the score in the middle of the page.</summary>
    private void ShowPlayed(OrganSession session, bool score)
    {
        _playContent.Content = score ? _scorePage : _console;
        var view = session.Settings.ViewFor(session.Loaded!.OrganPath);
        view.Tab = score ? "Partitura" : "Console";
        session.Settings.Save();
    }

    /// <summary>
    /// The frame over the blurred console where Canti, Liturgia and Prove open (WPF OrganistOverlay): a title, «‹ Torna
    /// all'organo» on the right, the page under them.
    /// </summary>
    private Grid OrganistOverlay(OrganSession session)
    {
        var back = Look.Classic("‹ " + L.T("Torna all'organo"), clicked: () => ShowConsole(session));
        back.MinHeight = 38;
        ToolTip.SetTip(back, L.T("Chiude il leggio; il canto in corso continua (Esc)"));
        var head = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_overlayTitle, Dock.Left);
        DockPanel.SetDock(back, Dock.Right);
        head.Children.Add(_overlayTitle);
        head.Children.Add(back);
        var top = new Border { Padding = new Thickness(24, 14), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = head };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(_overlayHost);
        var grid = new Grid { IsVisible = false };
        grid.Children.Add(new Border { Margin = new Thickness(40, 28), Background = Look.Ground, BorderBrush = Look.Brass, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = dock });
        Grid.SetRowSpan(grid, 4);
        return grid;
    }

    /// <summary>The organ settings' frame (WPF OrganSettingsOverlay): dimmed console, title, the tabs, «Annulla» and «Salva» at the foot.</summary>
    private Grid SettingsOverlay()
    {
        var save = Look.Classic(L.T("Salva"), primary: true, clicked: () =>
        {
            _settingsCancel = null;
            CloseOverlays();
            // the console rebuilt in the look just saved (19 Nov 2026, user: «Console a tema» + Salva did nothing)
            if (_session is { } session) { session.Settings.Save(); BackToConsole(session); }
        });
        save.MinWidth = 110;
        save.MinHeight = 38;
        ToolTip.SetTip(save, L.T("Tiene tutto quello che hai cambiato e lo richiama al prossimo avvio di questo organo"));
        var cancel = Look.Classic(L.T("Annulla"), clicked: () => { _settingsCancel?.Invoke(); _settingsCancel = null; CloseOverlays(); });
        cancel.MinWidth = 110;
        cancel.MinHeight = 38;
        cancel.Margin = new Thickness(0, 0, 10, 0);
        ToolTip.SetTip(cancel, L.T("Torna a come era quando hai aperto la pagina (Esc)"));
        var note = Look.Muted13(L.T("Le modifiche si sentono subito. Salva le tiene per questo organo; Annulla rimette tutto com'era."));
        note.VerticalAlignment = VerticalAlignment.Center;
        note.TextWrapping = TextWrapping.Wrap;
        note.MaxWidth = 700;
        var foot = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        foot.Children.Add(save);
        foot.Children.Add(cancel);
        foot.Children.Add(note);
        var top = new Border { Padding = new Thickness(24, 14), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = _settingsTitle };
        var bottom = new Border { Padding = new Thickness(24, 12), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = foot };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(bottom);
        dock.Children.Add(_settingsHost);
        var grid = new Grid { IsVisible = false };
        grid.Children.Add(new Rectangle { Fill = Look.Brush("#99000000") });
        grid.Children.Add(new Border { Margin = new Thickness(40, 28), Background = Look.Ground, BorderBrush = Look.Brass, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = dock });
        Grid.SetRowSpan(grid, 4);
        return grid;
    }

    /// <summary>A page in the frame over the console: the console, the bars blurred under it (WPF ShowOverlay).</summary>
    private void ShowOverlay(OrganSession session, string title, Control page)
    {
        StopScoreMusicUnless(page);
        var play = PlayPage(session);
        _host.Child = play;
        CloseOverlays();
        _overlayTitle.Text = title;
        _overlayHost.Content = page;
        Blur(true);
        _overlay!.IsVisible = true;
        _escBack = (play, () => ShowConsole(session));
    }

    /// <summary>«Impostazioni organo» in its frame; <paramref name="cancel"/> puts back what was changed.</summary>
    private void ShowSettingsOverlay(OrganSession session, Control page, Action? cancel)
    {
        var play = PlayPage(session);
        _host.Child = play;
        CloseOverlays();
        _settingsTitle.Text = L.F("Impostazioni organo · {0}", session.Organ?.Name ?? "");
        _settingsHost.Content = page;
        _settingsCancel = cancel;
        Blur(true);
        _settingsOverlay!.IsVisible = true;
        _escBack = (play, () => { _settingsCancel?.Invoke(); _settingsCancel = null; BackToConsole(session); });
    }

    private void CloseOverlays()
    {
        if (_overlay != null) _overlay.IsVisible = false;
        if (_settingsOverlay != null) _settingsOverlay.IsVisible = false;
        _overlayHost.Content = null;
        _settingsHost.Content = null;
        Blur(false);
    }

    private void Blur(bool on)
    {
        // A still blurred picture stands in for each part (FrozenBlur): the live parts under it are hidden, so a canto
        // playing in «Canti» no longer makes the whole screen blurred again at every key; live blur only as a fallback
        foreach (var part in new Control?[] { _playContent, _topBar, _bottomBar })
            if (part != null) Freeze(part, on);
        // a native window (the live 3D organ) is drawn above every Avalonia control and cannot be blurred: hidden while a
        // frame stands over the console (28 Nov 2026, user: «Impostazioni organo» showed the 3D organ on top)
        if (_playContent == null) return;
        if (on)
        {
            _hiddenNative.Clear();
            foreach (var host in global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(_playContent).OfType<NativeControlHost>())
                if (host.IsVisible) { host.IsVisible = false; _hiddenNative.Add(host); }
        }
        else
        {
            foreach (var host in _hiddenNative) host.IsVisible = true;
            _hiddenNative.Clear();
        }
    }

    private readonly List<NativeControlHost> _hiddenNative = [];
    private readonly Dictionary<Control, Image> _frozen = [];

    private const double BlurRadius = 8;

    /// <summary>Puts the blurred still picture of <paramref name="part"/> over it (in its grid cell) and hides the live part; <paramref name="on"/> false gives the part back.</summary>
    private void Freeze(Control part, bool on)
    {
        if (!on)
        {
            part.Effect = null;
            part.IsVisible = true;
            if (_frozen.Remove(part, out var still) && still.Parent is Panel holder) holder.Children.Remove(still);
            return;
        }
        if (_frozen.ContainsKey(part) || part.Effect != null) return;   // already under a frame
        if (part.Parent is not Panel panel || FrozenBlur.Of(part, BlurRadius) is not { } picture)
        {
            part.Effect = new BlurEffect { Radius = BlurRadius };
            return;
        }
        var image = new Image { Source = picture, Stretch = Stretch.Fill, Width = part.Bounds.Width, Height = part.Bounds.Height, IsHitTestVisible = false };
        Grid.SetRow(image, Grid.GetRow(part));
        Grid.SetColumn(image, Grid.GetColumn(part));
        panel.Children.Insert(panel.Children.IndexOf(part) + 1, image);
        _frozen[part] = image;
        part.IsVisible = false;
    }

    /// <summary>«Schermo intero», the same on the console's bar and on the home page (27 Dec 2026, user).</summary>
    private Button FullScreenButton()
    {
        var full = Look.Classic(Look.IconText("\uE685", L.T("Schermo intero")), clicked: ToggleFullScreen);
        ToolTip.SetTip(full, L.T("Schermo intero (F11)"));
        return full;
    }

    /// <summary>Full screen gives the whole screen to Ripieno, from any page (F11, <see cref="FullScreenButton"/>); the choice is kept for the next start.</summary>
    private void ToggleFullScreen()
    {
        // Decided before the window is asked: on Linux it changes a moment later, and read back at once it is still the old state
        bool full = WindowState != WindowState.FullScreen;
        WindowState = full ? WindowState.FullScreen : WindowState.Maximized;
        _settings.FullScreen = full;
        _settings.Save();
    }
}

public partial class MainWindow
{
    private long _consoleCardsClosedAt;

    /// <summary>
    /// A press on the «Console» tab already chosen opens the cards of the organ's screens, each with its picture, to put one
    /// as the main console (WPF ConsoleTab_PreviewMouseLeftButtonDown; 21 Nov 2026, user: pressing Console showed nothing).
    /// </summary>
    private void OpenConsoleCards(OrganSession session)
    {
        var own = ScreenChoices.OwnConsoles(session);
        if (own.Count == 0 || Environment.TickCount64 - _consoleCardsClosedAt < 300) return;
        var view = session.Settings.ViewFor(session.Loaded?.OrganPath);
        string current = ScreenChoices.MainScreenKey(view, own);
        const double w = 240, h = 135;
        _ = Pages.TouchBox.Show<string?>(this, done =>
        {
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 4 * (w + 26) };
            foreach (var option in ScreenChoices.MainOptions(own, CompositionConsole.OffersThemed(session)))
            {
                bool on = option.Key == current;
                var card = new Button
                {
                    Padding = new Thickness(8), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(6),
                    Background = on ? Look.PanelHi : Look.Panel, BorderBrush = on ? Look.Brass : Look.Line, BorderThickness = new Thickness(on ? 3 : 1),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new Border { Background = Brushes.Black, Width = w, Height = h, Child = Pages.ScreenViews.Thumb(session, option.Key, w, h) },
                            new TextBlock { Text = option.Title, FontSize = 14, Foreground = Look.Ink, MaxWidth = w, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center },
                        },
                    },
                };
                string key = option.Key;
                card.Click += (_, _) => done(key);
                wrap.Children.Add(card);
            }
            var close = Look.Classic(L.T("Annulla"), clicked: () => done(null));
            close.HorizontalAlignment = HorizontalAlignment.Right;
            return new Border
            {
                Background = Look.Ground, BorderBrush = Look.Brass, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 14),
                Child = new StackPanel { Children = { new TextBlock { Text = L.T("Quale console mettere come principale"), FontSize = 18, Foreground = Look.Ink, Margin = new Thickness(0, 0, 0, 10) }, wrap, close } },
            };
        }, null).ContinueWith(t =>
        {
            _consoleCardsClosedAt = Environment.TickCount64;
            if (t.Result is not { } chosen) return;
            Dispatcher.UIThread.Post(() =>
            {
                ScreenChoices.ChooseMain(view, own, chosen);
                session.Settings.Save();
                ShowConsole(session);
                FollowLook(session);
            });
        });
    }
}
