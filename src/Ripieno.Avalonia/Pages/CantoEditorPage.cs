using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Score.Omr;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The canto editor on Avalonia (WPF Views/CantoEditor*.cs, 4 Nov 2026 on), laid out as the WPF editor (20 Nov 2026, user:
/// «si doveva aprire uguale»): the title and the buttons on top, the score of the whole canto with its sections painted on
/// it, the listening bar, the bars to choose, then the rows «Le battute scelte sono», «Ordine» and «Suono»; with «Note» on,
/// the note tools take the place of those three rows. When the whole does not fit the screen it is scaled down together
/// (as the WPF Canti page does), never cut nor scrolled. What every button decides and says is <see cref="CantoEditing"/>,
/// the same as the WPF editor; this page is only how it looks on Avalonia.
/// </summary>
internal sealed partial class CantoEditorPage
{
    private readonly OrganSession _session;
    private readonly CantoEditing _ed;
    private readonly Action _closed;
    private readonly Border _root = new() { Focusable = true };
    private readonly LayoutTransformControl _fit = new() { Margin = new Thickness(24, 14, 24, 14) };
    private readonly Grid _grid = new() { RowDefinitions = new RowDefinitions("Auto,54*,Auto,Auto,Auto,Auto,Auto,Auto") };
    private readonly CantoScore _score;
    private readonly CantoOverview _overview;
    private readonly BarStrip _strip = new() { MinHeight = 120, Margin = new Thickness(0, 8, 0, 8) };
    private readonly ContentControl _scoreHost = new();
    private readonly TextBlock _title = new() { FontSize = 22, FontFamily = Look.Display, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _hint = new() { FontSize = 13, Foreground = Look.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _selection = new() { FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly TextBlock _speedText = new() { FontSize = 15, MinWidth = 120, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly Button _listen;
    private readonly Button _save;
    private readonly Button _tiles;
    private readonly Button _regs;
    private readonly Button _editNotes;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private Button[] _moves = [];
    private bool _notesOn;
    private bool _shift;
    private bool _planning;

    /// <summary>The view chosen last (6 Nov 2026 trial: colours on the score, or the tiles of before), as in the WPF editor.</summary>
    private static bool s_tiles;

    /// <summary>The page, to put in the window's <see cref="PageHost"/> (or in the Canti page's frame).</summary>
    public Control View => _root;

    /// <summary>The shared editor (for the shots and the tests).</summary>
    internal CantoEditing Editing => _ed;

    /// <summary>The ways the editor shows besides the plain one (the comparison walk and the shots picture each).</summary>
    internal IReadOnlyList<string> TabNames => _ed.MusicEditable ? ["Note", "Parole"] : [];

    /// <param name="saveFolder">Where «Salva» puts a canto made from a loose file (the moment's folder); null = beside the music.</param>
    /// <param name="closed">Called once the editor may close (after «Chiudi» and its question).</param>
    public CantoEditorPage(OrganSession session, RepertoireItem item, string? saveFolder, Action closed)
    {
        _session = session;
        _closed = closed;
        _ed = new CantoEditing(session, item, new Boxes(() => Owner)) { SaveFolder = saveFolder };
        _score = new CantoScore(session) { PlayingNow = _ed.PlayingNow, TickAt = _ed.TickAt, EditWords = true };
        _overview = new CantoOverview(_score) { Margin = new Thickness(0, 4, 0, 8) };
        _strip.Doubtful = _ed.DoubtfulBars;
        _score.Doubtful = _ed.DoubtfulBars;
        // The score row never gets shorter than the staves need to stay readable (14 Nov 2026); the whole is scaled instead
        _score.NeededHeightChanged += QueueFit;   // Fit() decides how much of it the score keeps

        _listen = Look.Classic(_ed.ListenText, clicked: Listen);
        _listen.MinHeight = 44;
        _listen.MinWidth = 230;
        ToolTip.SetTip(_listen, L.T("Suona da qui fino alla fine del file, senza strofe"));
        _tiles = Toggle(L.T("Riquadri"), L.T("Torna alla vista di prima: la partitura che scorre e sotto tutte le battute a riquadri"), () => { s_tiles = !s_tiles; ApplyView(); });
        _tiles.MinHeight = 44;
        _save = Look.Classic(_ed.SaveLabel, primary: true, clicked: () => _ = _ed.Save());
        _regs = Look.Classic(_ed.RegistrationLabel, clicked: () => _ = _ed.MemorizeRegistration());
        _editNotes = Toggle(L.T("Modifica note"), L.T("Modifica le note: tocca una nota sulla partitura, poi spostala con le frecce o suona sulla tastiera il tasto giusto, o toglila (pausa)"), () => SetNotes(!_notesOn));

        TextElement.SetFontFamily(_root, Look.Body);
        TextElement.SetForeground(_root, Look.Ink);
        _scoreHost.Margin = new Thickness(0, 10, 0, 6);
        Add(Head(), 0);
        Add(ScoreAndPage(), 1);
        Add(ListenBar(), 2);
        Add(_strip, 3);
        Add(_overview, 3);
        Add(_markBar = MarkBar(), 4);
        Add(_orderBar = OrderBar(), 5);
        Add(_soundBar = SoundBar(), 6);
        Add(NoteBar(), 7);
        _fit.Child = _grid;
        _root.Child = _fit;
        _root.Background = Look.Ground;

        _strip.Show(_ed.Song, _ed.Bars, _ed.Canto);
        _score.Show(_ed.Song, _ed.Bars, _ed.Canto);
        _strip.BarTapped += bar => TapBar(bar);
        _score.BarTapped += bar => TapBar(bar);
        _score.NoteTapped += (seconds, midi) => _ed.NoteTapped(seconds, midi);
        _score.PlaceTapped += tap => _ed.Placed(tap);
        _score.LyricTapped += (seconds, verse) => { SetNotes(true); _ed.LyricTapped(seconds, verse); };
        _ed.Updated += OnUpdated;
        _ed.Reveal += bar => _score.Reveal(bar);
        _timer.Tick += (_, _) => FollowPlayback();
        _root.KeyDown += OnKey;
        _root.KeyUp += (_, e) => { if (e.Key is Key.LeftShift or Key.RightShift) _shift = false; };
        _root.PropertyChanged += (_, e) => { if (e.Property == Visual.BoundsProperty) QueueFit(); };
        _root.AttachedToVisualTree += (_, _) =>
        {
            _timer.Start();
            _session.MidiActivity += OnKeyboardNote;
            _root.Focus();
        };
        _root.DetachedFromVisualTree += (_, _) =>
        {
            _timer.Stop();
            _session.MidiActivity -= OnKeyboardNote;
        };

        _strip.Select(1, 1);
        _score.Select(1, 1);
        ApplyView();
        Preview(1);
        ShowAll();
    }

    private Window? Owner => TopLevel.GetTopLevel(_root) as Window;

    /// <summary>The boxes of Ripieno on Avalonia: layers over the window, awaited.</summary>
    private sealed class Boxes(Func<Window?> owner) : ICantoBoxes
    {
        public Task<int> Ask(string title, string text, params string[] answers) => TouchChoice.Ask(owner(), title, text, answers);
        public Task<string?> AskText(string title, string text, string initial) => TouchText.Ask(owner(), title, text, initial);
        public Task<List<int>?> AskStanzas(string title, IReadOnlyList<string> stanzas, IReadOnlyCollection<int> skipped) => StanzaChooser.Ask(owner(), title, stanzas, skipped);
    }

    private void Add(Control element, int row)
    {
        Grid.SetRow(element, row);
        _grid.Children.Add(element);
    }

    // ------------------------------------------------------------------ fitting the screen

    private bool _fitQueued;

    private void QueueFit()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        Dispatcher.UIThread.Post(() => { _fitQueued = false; Fit(); }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The editor scaled down together (score, buttons, text) when it needs more height than there is, laid out wider in
    /// proportion so the button rows wrap less (WPF CantiPage.Edit, 15 Nov 2026: no scrolling, the page fits the screen).
    /// </summary>
    private void Fit()
    {
        double w = _root.Bounds.Width - (_fit.Margin.Left + _fit.Margin.Right), h = _root.Bounds.Height - (_fit.Margin.Top + _fit.Margin.Bottom);
        if (w <= 0 || h <= 0) return;
        // 21 Nov 2026, user (the buttons under the score were too small): the score gives way first. The page is scaled
        // down only to MinScale (the buttons stay readable); below that the score row gets what is left and its staves
        // are drawn smaller, instead of the whole page shrinking to fit the staves' readable height.
        const double MinScale = 0.8;
        double scale = 1, readable = _score.NeededHeight;
        _grid.RowDefinitions[1].MinHeight = readable;
        for (int i = 0; i < 5; i++)
        {
            _grid.Width = w / scale;
            _grid.Height = double.NaN;
            _grid.Measure(new Size(w / scale, double.PositiveInfinity));
            double total = _grid.DesiredSize.Height;
            if (total <= h / scale + 0.5) break;
            scale = Math.Max(MinScale, scale * (h / scale) / total);
            if (scale <= MinScale) break;
        }
        // The score keeps its readable height if the rest leaves room for it, else only what is left (at least 120)
        _grid.RowDefinitions[1].MinHeight = 120;
        _grid.Width = w / scale;
        _grid.Height = double.NaN;
        _grid.Measure(new Size(w / scale, double.PositiveInfinity));
        double rest = h / scale - (_grid.DesiredSize.Height - 120);
        _grid.RowDefinitions[1].MinHeight = Math.Clamp(rest, 120, Math.Max(120, readable));
        _grid.Width = w / scale;
        _grid.Height = h / scale;
        _fit.LayoutTransform = scale < 0.999 ? new ScaleTransform(scale, scale) : null;
    }

    // ------------------------------------------------------------------ pieces

    private static TextBlock Label(string text, bool muted = false) => new()
    {
        Text = text, FontSize = 15, Foreground = muted ? Look.Muted : Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
    };

    /// <summary>A WPF «BarToggle» of the editor: 40 high, brass when on.</summary>
    private static Button Toggle(string text, string tip, Action clicked)
    {
        var button = BarToggle.Make(text, false, clicked);
        button.MinHeight = 40;
        button.Padding = new Thickness(12, 0);
        button.Margin = new Thickness(0, 0, 6, 0);
        ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>A plain button of the editor, <paramref name="height"/> high.</summary>
    private static Button Plain(object content, double height, Action clicked, string? tip = null)
    {
        var button = Look.Classic(content, clicked: clicked);
        button.MinHeight = height;
        if (tip != null) ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>A − or + of a stepper (WPF: 44 wide, 40 high, 18 type).</summary>
    private static Button Small(string text, Action clicked, string? tip = null, double width = 44, double height = 40, double size = 18)
    {
        var button = Plain(text, height, clicked, tip);
        button.Width = width;
        button.Padding = new Thickness(0);
        button.FontSize = size;
        return button;
    }

    /// <summary>A value of a stepper: touched, it goes back to its usual one.</summary>
    private static TextBlock Value(string tip, double minWidth = 96)
    {
        var value = new TextBlock { FontSize = 15, MinWidth = minWidth, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(value, tip);
        return value;
    }

    /// <summary>"label − value +" 18 from what is before it (WPF Stepper).</summary>
    private static Control Stepper(string label, TextBlock value, string labelTip, Action minus, Action plus, Action reset, string minusTip, string plusTip)
    {
        value.PointerReleased += (_, _) => reset();
        var name = Label(label, muted: true);
        name.Margin = new Thickness(0, 0, 8, 0);
        ToolTip.SetTip(name, labelTip);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0),
            Children = { name, Small("−", minus, minusTip), value, Small("+", plus, plusTip) },
        };
    }

    // ------------------------------------------------------------------ head

    /// <summary>The title is never squeezed below this: under it, it moves above the buttons.</summary>
    private const double TitleRoom = 320;

    /// <summary>
    /// The title and the buttons (WPF Header + FittingHead): one row when the title keeps 320 beside them, else the title
    /// above and the buttons on a row of their own, wrapping rather than going off the screen.
    /// </summary>
    private Control Head()
    {
        var close = Plain(L.T("Chiudi"), 44, () => _ = Close(), L.T("Torna al repertorio"));
        close.MinWidth = 0;
        _save.MinHeight = 44;
        _save.MinWidth = 0;
        ToolTip.SetTip(_save, L.T("Salva il canto accanto al file musicale: da ora la Liturgia lo suona così"));
        var trial = Plain(L.T("Prova il canto"), 44, Trial, L.T("Suona il canto come lo sentirà la Messa: introduzione, strofe, ritornelli e coda (si ferma con «Ferma»)"));
        trial.MinWidth = 0;
        _regs.MinHeight = 44;
        _regs.MinWidth = 0;
        // Left to right as the WPF head shows them
        var buttons = new List<Control>();
        if (_ed.ScanPath != null)
        {
            Button? page = null;
            page = Toggle(L.T("Pagina"), L.T("Mostra o nascondi la pagina scansionata accanto alla partitura, per confrontarle battuta per battuta"), () => TogglePage(page!));
            page.MinHeight = 44;
            BarToggle.Set(page, true);
            buttons.Add(page);
        }
        var more = Plain(L.T("Altro…"), 44, () => _ = More(), L.T("Nome del canto, altri momenti in cui si canta, parti del coro, Editor partiture, accompagnamento di una melodia sola"));
        more.MinWidth = 0;
        buttons.Add(more);
        if (_ed.MusicEditable)
        {
            var stanzas = Plain(L.T("Scelta strofe"), 44, () => _ = _ed.ChooseStanzas(), L.T("Scegli le strofe da cantare di solito: si salvano nel canto e la Liturgia parte da queste (lì le puoi riaccendere)"));
            stanzas.MinWidth = 0;
            var words = Plain(L.T("Modifica parole"), 44, EditWords, L.T("Correggi le parole sulla partitura: la sillaba scelta è segnata sulla nota, sotto scrivi quella di ogni strofa (Invio = la sillaba dopo). Puoi anche toccare una sillaba sulla partitura."));
            words.MinWidth = 0;
            _editNotes.MinHeight = 44;
            buttons.Add(stanzas);
            buttons.Add(words);
            buttons.Add(_editNotes);
        }
        buttons.Add(_regs);
        buttons.Add(trial);
        buttons.Add(_save);
        buttons.Add(close);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons)
        {
            b.Margin = new Thickness(6, 0, 0, 0);
            if (b is Button button) button.Padding = new Thickness(14, 0);   // as wide as the words, so «Modifica note» fits (29 Nov 2026)
            row.Children.Add(b);
        }
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _hint } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        grid.Children.Add(title);
        grid.Children.Add(row);
        double arranged = -1;
        void Arrange(double width)
        {
            if (width <= 0 || Math.Abs(width - arranged) < 0.5) return;
            arranged = width;
            row.MaxWidth = double.PositiveInfinity;
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bool together = row.DesiredSize.Width + TitleRoom <= width;
            Grid.SetRow(row, together ? 0 : 1);
            Grid.SetColumn(row, together ? 1 : 0);
            Grid.SetColumnSpan(row, together ? 1 : 2);
            Grid.SetColumnSpan(title, together ? 1 : 2);
            row.Margin = new Thickness(0, together ? 0 : 6, 0, 0);
            row.MaxWidth = together ? double.PositiveInfinity : width;
        }
        grid.PropertyChanged += (_, e) => { if (e.Property == Visual.BoundsProperty) Arrange(grid.Bounds.Width); };
        return grid;
    }

    /// <summary>The score alone, or the score with the scanned page beside it when the music was read from one (5 Nov 2026).</summary>
    private Control ScoreAndPage()
    {
        if (_ed.ScanPath == null) return _scoreHost;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        grid.Children.Add(_scoreHost);
        var inside = new Grid { Children = { _scanPage } };
        if (_ed.ScanPages.Count > 1)
        {
            // 3 Dec 2026, user: «o mi dai la possibilità di girarle o devono lavorare bene»: both. ◀ ▶ turn the page by hand,
            // and the page follows the score as it scrolls or plays (FollowScore)
            Button Turn(string text, string tip, int by)
            {
                var b = Look.Button(text, clicked: () => ShowScanPageIndex(_scanShown + by));
                b.MinWidth = 0;
                ToolTip.SetTip(b, tip);
                return b;
            }
            _scanPageText.Foreground = Brushes.White;
            _scanPageText.VerticalAlignment = VerticalAlignment.Center;
            _scanPageText.Margin = new Thickness(8, 0);
            inside.Children.Add(new Border
            {
                Background = Look.Ground, CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 4,
                    Children = { Turn("◀", L.T("Pagina prima"), -1), _scanPageText, Turn("▶", L.T("Pagina dopo"), +1) },
                },
            });
            _score.ViewChanged += FollowScore;
        }
        var frame = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(6), Margin = new Thickness(10, 10, 0, 6), Padding = new Thickness(4), ClipToBounds = true, Child = inside };
        Grid.SetColumn(frame, 1);
        grid.Children.Add(frame);
        _scanFrame = frame;
        _scanColumns = grid;
        ShowScanPage(1);
        return grid;
    }

    private readonly Controls.ZoomPicture _scanPage = new();   // zooms inside its frame (WPF ZoomPicture, 10 Nov 2026)
    private readonly TextBlock _scanPageText = new() { FontSize = 15 };
    private Border? _scanFrame;
    private Grid? _scanColumns;
    private int _scanShown = -1;
    private int _scanFollowed = -1;   // the page the score's view was last on: a page turned by hand stays until the view leaves it

    /// <summary>The score scrolled or playing: the page of the music in sight (a third in, where the playing point is).</summary>
    private void FollowScore()
    {
        var (from, to) = _score.VisibleBars;
        int page = OmrSidecar.PageOfBar(_ed.PageStarts, (int)Math.Floor(from + (to - from) / 3)) - 1;
        if (page == _scanFollowed) return;
        _scanFollowed = page;
        ShowScanPageIndex(page);
    }

    /// <summary>The scanned page the bar is printed on (several pages follow the bar touched, 11 Nov 2026).</summary>
    private void ShowScanPage(int bar)
    {
        // PageOfBar counts pages from 1, ScanPages from 0 (3 Dec 2026: bar 1 showed the second page)
        int page = _ed.ScanPages.Count > 1 ? OmrSidecar.PageOfBar(_ed.PageStarts, bar) - 1 : 0;
        _scanFollowed = page;
        ShowScanPageIndex(page);
    }

    /// <summary>Page <paramref name="page"/> (from 0) of the scan beside the score.</summary>
    private void ShowScanPageIndex(int page)
    {
        if (_ed.ScanPages.Count == 0 && _ed.ScanPath == null) return;
        page = Math.Clamp(page, 0, Math.Max(0, _ed.ScanPages.Count - 1));
        string? file = _ed.ScanPages.Count > page ? _ed.ScanPages[page] : _ed.ScanPath;
        if (page == _scanShown || file == null || !File.Exists(file)) return;
        try
        {
            using var stream = File.OpenRead(file);
            _scanPage.Source = Ripieno.Player.Services.SkiaPictures.Open(stream);   // TIFF too; the page before is let go
            _scanShown = page;
            _scanPageText.Text = L.F("Pagina {0} di {1}", page + 1, _ed.ScanPages.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            AudioLoadLog.AppendError("pagina della scansione", ex);
        }
    }

    /// <summary>«Pagina»: the scanned page beside the score, or the score alone on the whole width.</summary>
    private void TogglePage(Button button)
    {
        if (_scanFrame == null || _scanColumns == null) return;
        bool on = !_scanFrame.IsVisible;
        _scanFrame.IsVisible = on;
        _scanColumns.ColumnDefinitions[1].Width = on ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        BarToggle.Set(button, on);
    }

    /// <summary>«▶ Ascolta dalla battuta 1 · ■ Ferma · Battuta 1 di 31» on the left, ◀ ▶ «Riquadri» and the speed on the right (WPF ListenBar).</summary>
    private Control ListenBar()
    {
        var stop = Plain(L.T("■  Ferma"), 44, () => { _session.StopHymnNow(); BackToEditorScore(true); });
        stop.Margin = new Thickness(6, 0, 0, 0);
        var back = Small("◀", () => Move(-1), L.T("Sposta la partitura indietro di una battuta (anche freccia sinistra, o trascina la partitura col dito)"), 56, 44, 18);
        var forward = Small("▶", () => Move(1), L.T("Sposta la partitura avanti di una battuta (anche freccia destra, o trascina la partitura col dito)"), 56, 44, 18);
        forward.Margin = new Thickness(6, 0, 12, 0);
        _moves = [back, forward];
        ToolTip.SetTip(_speedText, L.T("Tocca per tornare alla velocità scritta nel file (100%)"));
        _speedText.PointerReleased += (_, _) => _ed.SetSpeed(1);
        var speed = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Label(L.T("Velocità"), muted: true),
                Small("−", () => _ed.SetSpeed(_ed.Speed - 0.05), L.T("Più lento (5%)"), 48, 44, 20), _speedText,
                Small("+", () => _ed.SetSpeed(_ed.Speed + 0.05), L.T("Più veloce (5%)"), 48, 44, 20),
            },
        };
        _tiles.Margin = new Thickness(0);
        var move = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 0), Children = { back, forward, _tiles } };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { _listen, stop, _selection } };
        var bar = new DockPanel();
        DockPanel.SetDock(speed, Dock.Right);
        DockPanel.SetDock(move, Dock.Right);
        bar.Children.Add(speed);
        bar.Children.Add(move);
        bar.Children.Add(left);
        return bar;
    }

    // ------------------------------------------------------------------ the view

    /// <summary>
    /// The view (6 Nov 2026, trial): the whole hymn as a score with the sections painted on it and a thin overview below,
    /// or, with «Riquadri», the view of before (the score that scrolls with the music and the tiles of every bar).
    /// </summary>
    private void ApplyView()
    {
        bool tiles = s_tiles;
        BarToggle.Set(_tiles, tiles);
        _editNotes.IsEnabled = !tiles;   // the tiles view has no notes to touch
        if (tiles && _notesOn) SetNotes(false);
        _strip.IsVisible = tiles;
        _overview.IsVisible = !tiles;
        foreach (var b in _moves) b.IsVisible = !tiles;
        _grid.RowDefinitions[3].Height = tiles ? new GridLength(24, GridUnitType.Star) : GridLength.Auto;
        if (tiles) _scoreHost.Content = _session.Song != null ? new ScoreView(_session) : null;
        else
        {
            _scoreHost.Content = _score;
            _score.Reveal(_ed.From);
        }
        QueueFit();
    }

    /// <summary>
    /// After «Prova il canto» (6 Nov 2026, the user: once stopped I could not move the score any more): the score with
    /// the sections comes back in place of the one that scrolled with the music.
    /// </summary>
    private void BackToEditorScore(bool reload)
    {
        if (s_tiles || ReferenceEquals(_scoreHost.Content, _score)) return;
        if (reload && _session.Hymn is not { Playing: true }) _ed.Preview(Math.Max(1, _ed.From));
        _scoreHost.Content = _score;
    }

    private void Move(int bars)
    {
        BackToEditorScore(false);
        _score.ScrollBars(bars);
    }

    /// <summary>Left and right arrows move the score a bar at a time; up, down and Canc act on the note picked; Esc = «Chiudi».</summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftShift or Key.RightShift) { _shift = true; return; }
        if (e.Source is TextBox) return;
        if (e.Key == Key.Escape) { e.Handled = true; _ = Close(); return; }
        if (s_tiles) return;
        if (_notesOn && NotesKey(e)) { e.Handled = true; return; }
        if (e.Key == Key.Left) { Move(-1); e.Handled = true; }
        else if (e.Key == Key.Right) { Move(1); e.Handled = true; }
    }

    /// <summary>
    /// The modes the shots and the comparison walk show: «Note» = the note tools on, «Parole» = the syllables on the score;
    /// anything else = the plain editor.
    /// </summary>
    internal void ShowTab(string name)
    {
        if (name == "Parole") EditWords();
        else SetNotes(name == "Note");
    }

    /// <summary>
    /// The stanzas' words fixed ON the score (10 Nov 2026, user): «Parole» turns «Note» on (the syllable boxes live in its
    /// row) on the first syllable; the syllable being fixed is the picked note on the staves.
    /// </summary>
    private void EditWords()
    {
        _session.StopHymnNow();
        BackToEditorScore(true);
        if (s_tiles) { s_tiles = false; ApplyView(); }   // syllables live on the staves, not on the tiles
        SetNotes(true);
        _ed.EditWords();
    }

    // ------------------------------------------------------------------ what the editor changed

    private void OnUpdated(CantoChange change)
    {
        if (change.HasFlag(CantoChange.Music))
        {
            _strip.Show(_ed.Song, _ed.Bars, _ed.Canto);
            _score.Show(_ed.Song, _ed.Bars, _ed.Canto);
            _scoreHost.Content = s_tiles ? new ScoreView(_session) : _score;
        }
        if (change.HasFlag(CantoChange.Selection))
        {
            _strip.Select(_ed.From, _ed.To);
            _score.Select(_ed.From, _ed.To);
        }
        if (change.HasFlag(CantoChange.Doubts))
        {
            _strip.Doubtful = _ed.DoubtfulBars;
            _score.Doubtful = _ed.DoubtfulBars;
            _strip.InvalidateVisual();
            _score.InvalidateVisual();
        }
        if (change.HasFlag(CantoChange.Canto))
        {
            _strip.Refresh();
            _score.Refresh();
        }
        if (change.HasFlag(CantoChange.Pick)) ShowPicked();
        if (change.HasFlag(CantoChange.Words)) ShowWords();
        ShowAll();
    }

    /// <summary>Every label from the shared editor (cheap: texts only).</summary>
    private void ShowAll()
    {
        _title.Text = _ed.Title;
        ToolTip.SetTip(_title, _ed.Title);
        _hint.Text = _ed.Hint;
        ToolTip.SetTip(_hint, _ed.Hint);
        _save.Content = _ed.SaveLabel;
        _regs.Content = _ed.RegistrationLabel;
        ToolTip.SetTip(_regs, _ed.RegistrationTip);
        _selection.Text = _ed.SelectionText;
        _listen.Content = _ed.ListenText;
        ShowSpeed();
        ShowParts();
        ShowOrder();
        ShowSound();
        ShowNotesState();
    }

    /// <summary>The speed, and how long the canto lasts at it (10 Nov 2026, user) once laid out when the screen is idle.</summary>
    private void ShowSpeed()
    {
        _speedText.Text = _ed.SpeedText;
        if (!_ed.NeedsLayout || _planning) return;
        _planning = true;
        Dispatcher.UIThread.Post(() =>
        {
            _planning = false;
            if (TopLevel.GetTopLevel(_root) == null) return;   // the page was left meanwhile
            _ed.LayOut();
            if (!_ed.NeedsLayout) _speedText.Text = _ed.SpeedText;
        }, DispatcherPriority.Background);
    }

    // ------------------------------------------------------------------ bars, listening

    private void TapBar(int bar)
    {
        bool playing = _session.Hymn is { Playing: true };
        _ed.TapBar(bar, _shift);
        ShowScanPage(bar);   // the page the bar is printed on
        if (!playing) _scoreHost.Content = s_tiles ? new ScoreView(_session) : _score;
    }

    private void Preview(int bar)
    {
        if (_ed.Preview(bar)) _scoreHost.Content = s_tiles ? new ScoreView(_session) : _score;
    }

    private void Listen()
    {
        if (_ed.Listen()) _scoreHost.Content = s_tiles ? new ScoreView(_session) : _score;
    }

    private void Trial()
    {
        // The whole canto with its repeats: the score that scrolls with the music shows where it has got to
        if (_ed.Trial()) _scoreHost.Content = new ScoreView(_session);
    }

    private void FollowPlayback()
    {
        // The whole canto was tried and has stopped or ended: the score that can be moved comes back
        if (_ed.TrialOver) BackToEditorScore(true);
        _strip.SetPlaying(_ed.PlayingBar());
    }

    /// <summary>«Chiudi»: false = the user stays on the canto (what was changed asked for by <see cref="CantoEditing.Close"/>).</summary>
    internal async Task<bool> Close()
    {
        if (!await _ed.Close()) return false;
        _timer.Stop();
        _closed();
        return true;
    }

    /// <summary>
    /// «Altro…»: what is done once in a while - the name, the moments, the choir's parts, the accompaniment of a bare
    /// melody (17 Nov 2026, user: the buttons must always be seen, so these are asked here as big buttons).
    /// </summary>
    private async Task More()
    {
        // Each button with its own line of the explanation, so the text names only the buttons shown (5 Dec 2026: the
        // explanation spoke of «Modifica nell'Editor partiture», which a MIDI canto does not have)
        var actions = new List<(string Label, string Says, Func<Task> Run)>
        {
            (L.T("Nome del canto"), L.T("Nome del canto: come si chiama."), _ed.Rename),
            (L.T("Momenti"), L.T("Momenti: quando si canta (Ingresso, Comunione, Canto mariano…)."), ChooseMoments),
            (L.T("Scheda del brano"), L.T("Scheda del brano: compositore, forma, raccolta, catalogo ed etichette, per trovarlo con «Cerca»."), _ed.EditCard),
            (L.T("Parti del coro"), L.T("Parti del coro: quale rigo canta soprano, contralto, tenore e basso (per «Prove»)."), ChooseChoirParts),
        };
        if (_ed.CanOpenInScrivi)
            actions.Add((L.T("Modifica nell'Editor partiture"), L.T("Modifica nell'Editor partiture: apre la musica del canto nell'Editor partiture di Ripieno; con «Fatto ›» torna qui corretta."), _ed.SendToScrivi));
        if (_ed.CanAccompany())
            actions.Add((L.T("Accompagnamento…"), L.T("Accompagnamento: scrive gli accordi dell'organo sotto una melodia che ne è senza."), _ed.ChooseAccompaniment));
        int answer = await TouchChoice.Ask(Owner, L.T("Altro"), string.Join(" ", actions.Select(a => a.Says)),
            actions.Select(a => a.Label).Append(L.T("Annulla")).ToArray());
        if (answer >= 0 && answer < actions.Count) await actions[answer].Run();
    }

    private async Task ChooseMoments()
    {
        if (await CantoMomentsBox.Ask(Owner, _ed.Name, _ed.Moments, _ed.Canto.Season) is { } chosen) _ed.SetMoments(chosen.Moments, chosen.Season);
    }

    /// <summary>«Coro…»: which line of the score each voice of the choir sings, for «Prove» (saved with «Salva»).</summary>
    private async Task ChooseChoirParts()
    {
        if (_ed.ChoirChoice(out string? problem) is not { } choice) { await TouchChoice.Tell(Owner, CantoEditing.ChoirTitle, problem ?? ""); return; }
        if (await ChoirPartsBox.Ask(Owner, choice) is { } parts) _ed.SetChoirParts(parts);
    }
}
