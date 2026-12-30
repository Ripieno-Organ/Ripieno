using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;
using Path = System.IO.Path;

namespace Ripieno.Avalonia;

/// <summary>
/// The home page, rebuilt on the WPF program's own (19 Nov 2026, user: «si doveva aprire uguale», «si comincia partendo
/// dalla home»): the bar on top, «Scegli un organo» with search and order, the cards, the folders at the foot, and the
/// column of the chosen organ on the right - the same pieces, sizes and words as Ripieno.Player/MainWindow.xaml
/// «1. Library». The organs come from the same settings, order and pictures as the WPF program.
/// </summary>
public sealed partial class MainWindow : Window
{
    private sealed record Card(string Path, string Name, DateTime? LastUsed);

    /// <summary>The name an organ's card shows (a composition's own name, not its file's); the file name when it has no card.</summary>
    private string CardName(string path) =>
        _all.FirstOrDefault(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase))?.Name ?? System.IO.Path.GetFileNameWithoutExtension(path);

    private PlayerSettings _settings;
    private readonly PageHost _host = new();
    private readonly Control _home;
    private readonly Button _load, _loadOptions, _editComposition, _remove, _backToOrgan;
    private readonly LibraryPrefs _prefs = LibraryPrefs.Load();
    private readonly WrapPanel _cards = new();
    private readonly TextBox _search = Look.ClassicTextBox(280, 38);
    private readonly ComboBox _sort = Look.ClassicCombo(190, 38);
    private readonly TextBlock _folders = Look.Muted13("");
    private readonly TextBlock _empty = Look.Muted13(L.T("Nessun organo trovato. Usa «Carica nuovo organo…» oppure «Aggiungi cartella…» per indicare dove tieni gli organi convertiti."));
    // The column of the chosen organ (WPF DetailName, DetailGrid)
    private readonly TextBlock _detailName = new() { Text = L.T("Nessun organo scelto"), FontFamily = Look.Display, FontSize = 28, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detailManuals = Value(), _detailStops = Value(), _detailRanks = Value(), _detailMemory = Value(Look.Mono), _detailPath = Value(Look.Mono, 12);
    private readonly CheckBox _startup = new() { Content = new TextBlock { Text = L.T("Apri questo organo all'avvio, con le sue impostazioni salvate"), TextWrapping = TextWrapping.Wrap }, IsEnabled = false, Foreground = Look.Ink, FontSize = 13, Margin = new Thickness(0, 4, 0, 14) };
    private bool _showingDetails;
    private List<Card> _all = [];
    private string? _selected;

    private bool _exitConfirmed, _askingExit;

    /// <summary>Closed without «Sei sicuro di voler uscire?»: the windows of the page shots, which nobody is looking at.</summary>
    internal void CloseUnasked()
    {
        _exitConfirmed = true;
        Close();
    }

    public MainWindow(PlayerSettings settings)
    {
        _settings = settings;
        // the wood of the oak themes made ahead, in the background, where this PC has not got it yet
        Ripieno.Player.Controls.WoodSurface.PrepareOaks();
        // The computer keys as an organ keyboard, taken on the way down so no control in the page keeps them (21 Nov 2026)
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (ComputerKeyboard.Learner?.Invoke(e.Key) == true) { e.Handled = true; return; }
            // On every page (27 Dec 2026: the console wrote «F11 schermo intero» and no key was listening)
            if (e.Key == global::Avalonia.Input.Key.F11) { ToggleFullScreen(); e.Handled = true; return; }
            string? why = _session?.Organ == null ? "nessun organo" : _host.Child == _home ? "pagina iniziale" : ScoreWriterShown ? "pagina Scrivi" : e.Source is TextBox ? "campo di testo" : e.KeyModifiers != global::Avalonia.Input.KeyModifiers.None ? "tasto modificatore" : null;
            // Only why, never which key: what is typed in a search box must not end in the log, nor in the report that is sent around (29 Dec 2026)
            if (why != null) { LogComputerKey($"scartato ({why})"); return; }
            bool taken = ComputerKeys(_session!).KeyDown(e.Key);
            if (taken) { e.Handled = true; LogComputerKey($"preso {e.Key}: {_computerKeys!.Info}"); } else LogComputerKey($"non preso {e.Key} (tastiera del computer {(_session!.Settings.ComputerKeyboardOn ? "accesa" : "spenta")})");
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (_computerKeys?.KeyUp(e.Key) == true) e.Handled = true; }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Title = AppInfo.Title;
        Icon = Look.AppIcon;
        Width = 1440;
        Height = 900;
        MinWidth = 1100;
        MinHeight = 600;
        WindowState = settings.FullScreen ? WindowState.FullScreen : WindowState.Maximized;
        Background = Look.Ground;
        Foreground = Look.Ink;
        FontFamily = Look.Body;
        // 20 Nov 2026, user: closed with the X and nothing was asked, «deve sempre chiedere se sei sicuro» (the WPF question)
        Closing += async (_, e) =>
        {
            if (_exitConfirmed || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            e.Cancel = true;
            if (_filming) return;   // a film goes on to its end: no question on the user's screen, nothing that can stop it half way (24 Dec 2026)
            if (_askingExit) return;
            _askingExit = true;
            try
            {
                if (await Pages.TouchChoice.Ask(this, L.T("Sei sicuro di voler uscire da Ripieno?"), _session?.Organ != null ? L.T("L'organo smette di suonare.") : "", L.T("Sì"), L.T("Annulla")) != 0) return;
                if (!await MayLeaveWork()) return;
                _exitConfirmed = true;
                Close();
            }
            catch (Exception ex)
            {
                // (30 Dec 2026: a score that could not be saved closed the program with it) the window stays, the work with it
                AudioLoadLog.AppendError("uscita", ex);
                await Pages.TouchChoice.Tell(this, L.T("Non riesco a salvare"), ex.Message);
            }
            finally { _askingExit = false; }
        };
        _load =Look.Classic(Look.IconText("\uF606", L.T("Carica organo"), 8), primary: true, clicked: () => { if (_selected is { } path) _ = LoadOrganAsync(path); });
        _load.IsEnabled = false;
        _load.HorizontalAlignment = HorizontalAlignment.Stretch;
        _loadOptions = Look.Classic(Look.IconText("\uF588", L.T("Impostazioni di caricamento…"), 8), clicked: () => { if (_selected is { } path) _ = ShowLoadOptionsAsync(path); });
        _loadOptions.IsEnabled = false;
        _loadOptions.HorizontalAlignment = HorizontalAlignment.Stretch;
        _loadOptions.Margin = new Thickness(0, 0, 0, 10);
        ToolTip.SetTip(_loadOptions, L.T("Microfoni, 16/24 bit, mono, compressione e cache di questo organo: valgono al caricamento"));
        // 30 Nov 2026, user: a composition is opened again in its page to review it and add or take away stops
        _editComposition = Look.Classic(Look.IconText("\uF3DE", L.T("Modifica composizione…"), 8), clicked: () => { if (_selected is { } path) _ = ShowCompositionAsync(path); });
        _editComposition.HorizontalAlignment = HorizontalAlignment.Stretch;
        _editComposition.Margin = new Thickness(0, 0, 0, 10);
        _editComposition.IsVisible = false;
        ToolTip.SetTip(_editComposition, L.T("Riapre la composizione nella sua pagina: rivedi tutto, aggiungi o togli registri e salvala di nuovo"));
        // Far from «Carica organo» and «Impostazioni»: a slip of the finger must not reach it (MainWindow.Import.cs asks first)
        _remove = Look.Classic(new TextBlock { Text = "", FontFamily = Look.Icons, FontSize = 18 }, clicked: () => _ = RemoveSelectedAsync());
        _remove.IsEnabled = false;
        _remove.Width = 44;
        _remove.Padding = new Thickness(0);
        _remove.Margin = new Thickness(0, 0, 16, 0);
        ToolTip.SetTip(_remove, L.T("Togli l'organo scelto dall'elenco (i suoi file restano; viene chiesta conferma)"));
        _backToOrgan = Look.Classic(Look.IconText("\uF606", L.T("Torna all'organo")), primary: true, clicked: () => { if (_session?.Organ != null) ShowConsole(_session); });
        _backToOrgan.IsVisible = false;
        _backToOrgan.Margin = new Thickness(8, 0, 0, 0);
        ToolTip.SetTip(_backToOrgan, L.T("Riprendi a suonare l'organo caricato"));
        _startup.IsCheckedChanged += (_, _) => StartupChanged();
        OrganPictureFiles.ShowLastUse = p => (_settings.OrganViews.TryGetValue(p, out var v) ? v.HomeShowsLastUse : null) ?? _settings.HomeShowsLastUse;

        var page = new Grid { RowDefinitions = new RowDefinitions("56,*"), Background = Look.Ground };
        page.Classes.Add(PageHost.Unscaled);
        page.Children.Add(TopBar());
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,380") };
        Grid.SetRow(body, 1);
        body.Children.Add(Library());
        var column = DetailColumn();
        Grid.SetColumn(column, 1);
        body.Children.Add(column);
        page.Children.Add(body);
        _home = page;
        _host.Child = page;
        Content = new Panel { Children = { _host, _offscreen } };
        Closed += (_, _) => _session?.Dispose();
        Refresh();
    }

    private static TextBlock Value(FontFamily? font = null, double size = 13) =>
        new() { FontSize = size, FontFamily = font ?? Look.Body, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };

    /// <summary>The bar on top: «Chiudi Ripieno» (a door), the name and version; on the right the new organ (Hauptwerk ones too), settings, back to the organ.</summary>
    private Control TopBar()
    {
        var door = new Canvas
        {
            Width = 18, Height = 18,
            Children =
            {
                new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M2,1 L11,1 L11,17 L2,17 Z"), Stroke = Look.Ink, StrokeThickness = 1.5, StrokeJoin = PenLineJoin.Round },
                new Ellipse { Width = 1.8, Height = 1.8, Fill = Look.Ink, [Canvas.LeftProperty] = 8.0, [Canvas.TopProperty] = 8.2 },
                new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M9,9 L17,9 M14,6 L17,9 L14,12"), Stroke = Look.Brush("#D86F6F"), StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round },
            },
        };
        var close = Look.Classic(door, clicked: Close);
        close.Width = 44;
        close.Padding = new Thickness(0);
        close.Margin = new Thickness(0, 0, 18, 0);
        ToolTip.SetTip(close, L.T("Chiudi Ripieno (chiede conferma)"));
        var name = new TextBlock { Text = AppInfo.Name, FontFamily = Look.Display, FontSize = 22, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(name, AppInfo.FullName);
        var version = new TextBlock { Text = AppInfo.VersionHidden ? "" : AppInfo.Version, Foreground = Look.Muted, FontSize = 13, Margin = new Thickness(10, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(version, L.T("Versione di Ripieno"));
        var import = Look.Classic(Look.IconText("\uF151", OrganImportFlow.ButtonText), clicked: () => _ = ImportOrganAsync());
        ToolTip.SetTip(import, OrganImportFlow.ButtonTip);
        // 28 Nov 2026, user: before «Carica nuovo organo…», an organ made of stops of the organs already here
        var compose = Look.Classic(Look.IconText("\uF4D3", L.T("Crea composizione…")), clicked: () => _ = ShowCompositionAsync());
        compose.Margin = new Thickness(0, 0, 8, 0);
        ToolTip.SetTip(compose, L.T("Un organo nuovo fatto di registri presi dagli organi che hai già: nessuna cache nuova, suona dalle loro"));
        var settings = Look.Classic(Look.IconText("\uF6AA", L.T("Impostazioni")), clicked: () => _ = ShowSettingsAsync());
        settings.Margin = new Thickness(8, 0, 0, 0);
        ToolTip.SetTip(settings, L.T("Impostazioni generali: audio, MIDI, cartelle, registrazione"));
        var full = FullScreenButton();
        full.Margin = new Thickness(8, 0, 0, 0);
        var bar = new DockPanel { Margin = new Thickness(24, 0), LastChildFill = false };
        foreach (var (item, dock) in new (Control, Dock)[] { (close, Dock.Left), (name, Dock.Left), (version, Dock.Left), (_backToOrgan, Dock.Right), (full, Dock.Right), (settings, Dock.Right), (import, Dock.Right), (compose, Dock.Right) })
        {
            DockPanel.SetDock(item, dock);
            bar.Children.Add(item);
        }
        return new Border { Background = Look.Brush("#110F0C"), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    /// <summary>«Scegli un organo»: title, search, order; the cards; the bin and the folders at the foot.</summary>
    private Control Library()
    {
        _search.TextChanged += (_, _) => ShowCards();
        foreach (LibrarySort sort in Enum.GetValues<LibrarySort>())
            _sort.Items.Add(new ComboBoxItem { Content = sort switch { LibrarySort.Current => L.T("Come prima"), LibrarySort.Recent => L.T("Più recenti"), _ => L.T("Manuale (trascina)") } });
        _sort.SelectedIndex = (int)_prefs.Sort;
        ToolTip.SetTip(_sort, L.T("Come mettere in ordine gli organi; con «Manuale» li trascini dove vuoi"));
        _sort.SelectionChanged += (_, _) =>
        {
            // «Manuale» starts from the order on screen, so nothing jumps when the user takes over
            if (_sort.SelectedIndex < 0 || !_prefs.ChooseSort((LibrarySort)_sort.SelectedIndex, _all.Select(c => c.Path))) return;
            _prefs.Save();
            Refresh();
        };
        static Control Labelled(string label, Control box, Thickness margin)
        {
            var text = Look.Muted13(label);
            text.Margin = new Thickness(0, 0, 0, 6);
            return new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = margin, Children = { text, box } };
        }
        var title = new TextBlock { Text = L.T("Scegli un organo"), FontFamily = Look.Display, FontSize = 40, Foreground = Look.Ink };
        var subtitle = Look.Muted13(L.T("Organi trovati nelle cartelle della libreria"));
        subtitle.Margin = new Thickness(0, 6, 0, 0);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var order = Labelled(L.T("Ordina"), _sort, new Thickness(16, 0, 0, 0));
        var find = Labelled(L.T("Cerca"), _search, new Thickness(0));
        DockPanel.SetDock(order, Dock.Right);
        DockPanel.SetDock(find, Dock.Right);
        head.Children.Add(order);
        head.Children.Add(find);
        head.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 16, 0), Children = { Look.Fitted(title), subtitle } });

        var addFolder = Look.Classic(Look.IconText("\uF41D", L.T("Aggiungi cartella…")), clicked: () => _ = AddFolderAsync());
        addFolder.Margin = new Thickness(12, 0, 0, 0);
        var refresh = Look.Classic(Look.IconText("\uF13E", L.T("Aggiorna")), clicked: Refresh);
        refresh.Margin = new Thickness(8, 0, 0, 0);
        _folders.VerticalAlignment = VerticalAlignment.Center;
        _folders.TextTrimming = TextTrimming.CharacterEllipsis;
        _folders.MaxWidth = 700;
        _folders.HorizontalAlignment = HorizontalAlignment.Left;
        // As WPF, but the two buttons kept whole at the right: the folders' line gives way (WPF cut «Aggiungi cartella…»)
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(_remove, Dock.Left);
        DockPanel.SetDock(refresh, Dock.Right);
        DockPanel.SetDock(addFolder, Dock.Right);
        foot.Children.Add(_remove);
        foot.Children.Add(refresh);
        foot.Children.Add(addFolder);
        foot.Children.Add(_folders);

        _empty.FontSize = 15;
        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.MaxWidth = 560;
        _empty.HorizontalAlignment = HorizontalAlignment.Left;
        _empty.VerticalAlignment = VerticalAlignment.Top;
        var list = new Grid { Children = { new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, AllowAutoHide = false }, _empty } };

        var page = new DockPanel { Margin = new Thickness(40, 32, 40, 24) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        page.Children.Add(head);
        page.Children.Add(foot);
        page.Children.Add(list);
        return page;
    }

    /// <summary>The column of the chosen organ: its name, keyboards, stops, ranks, memory and file; at the foot «Carica organo».</summary>
    private Control DetailColumn()
    {
        var grid = new Grid { Margin = new Thickness(0, 18, 0, 0), ColumnDefinitions = new ColumnDefinitions("130,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto") };
        var rows = new (string Label, TextBlock Value)[]
        {
            (L.T("Tastiere"), _detailManuals), (L.T("Registri"), _detailStops), (L.T("Ranghi"), _detailRanks), (L.T("Memoria stimata"), _detailMemory), (L.T("File"), _detailPath),
        };
        for (int r = 0; r < rows.Length; r++)
        {
            var label = Look.Muted13(rows[r].Label);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 0, 0, r < rows.Length - 1 ? 10 : 0);
            Grid.SetRow(label, r);
            grid.Children.Add(label);
            // The values that may take more lines (Value() wraps) keep the same distance from the row below
            if (rows[r].Value == _detailManuals || rows[r].Value == _detailMemory) rows[r].Value.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(rows[r].Value, r);
            Grid.SetColumn(rows[r].Value, 1);
            grid.Children.Add(rows[r].Value);
        }
        var column = new DockPanel();
        DockPanel.SetDock(_load, Dock.Bottom);
        DockPanel.SetDock(_editComposition, Dock.Bottom);
        DockPanel.SetDock(_loadOptions, Dock.Bottom);
        DockPanel.SetDock(_startup, Dock.Bottom);
        column.Children.Add(_load);
        column.Children.Add(_editComposition);
        column.Children.Add(_loadOptions);
        column.Children.Add(_startup);
        column.Children.Add(new StackPanel { Children = { _detailName, grid } });
        return new Border { Background = Look.Brush("#1B1713"), BorderBrush = Look.Line, BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(28, 32), Child = column };
    }

    /// <summary>The organs on disk and the recent ones, in the order of the home page (the WPF program's rule).</summary>
    private void Refresh()
    {
        var found = new Dictionary<string, Card>(StringComparer.OrdinalIgnoreCase);
        var folders = _settings.LibraryFolders.Append(_settings.CacheRoot).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        var recent = _settings.RecentOrgans.Where(r => File.Exists(r.Path)).ToList();
        // One card per organ (23 Nov 2026, user: «nella home ci sia solo 1 organo»): its caches of samples, Fourier fedele
        // and Fourier ridotto are variants of it, chosen in its loading settings; the last use of any of them is the card's
        var lastOf = recent.GroupBy(r => OrganVariants.BaseOf(r.Path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(r => r.LastUsed)!, StringComparer.OrdinalIgnoreCase);
        // The compositions of this PC (28 Nov 2026) are cards like the organs
        foreach (string card in OrganVariants.Cards(recent.Select(r => r.Path).Concat(folders.SelectMany(OrganFiles))
                     .Concat(Ripieno.Player.Engine.Loading.Composition.OrganComposition.All(OrganSession.WorkFolder))))
        {
            var used = lastOf.GetValueOrDefault(OrganVariants.BaseOf(card));
            // (a composition's is in its file: its Fourier, made before it was renamed, still says the old one inside)
            string name = Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(card) ? CompositionName(card) : used != null && !string.IsNullOrWhiteSpace(used.Name) ? used.Name : Path.GetFileNameWithoutExtension(card);
            found.TryAdd(card, new Card(card, OrganVariants.NameOf(name), used?.LastUsed));
        }
        // Demo organs shipped with Ripieno whose cache is not made yet: a card that prepares them
        foreach (var (file, name) in DemoOrgans.Pending(found.Keys.ToList()))
            found[file] = new Card(file, DemoOrgans.PendingName(name), null);
        _all =LibraryPrefs.Order(found.Values.Where(c => _prefs.Shows(c.Path)), c => c.Path, c => c.Name, c => c.LastUsed,
            c => File.GetLastWriteTime(c.Path), _prefs.Sort, _prefs.ManualOrder);
        _folders.Text = _settings.LibraryFolders.Count == 0 ? L.T("Nessuna cartella della libreria") : L.F("Cartelle: {0}", string.Join(" · ", _settings.LibraryFolders));
        ShowCards();
    }

    private static bool IsPackage(string path) => path.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> OrganFiles(string folder)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
            // The folders «Aperti» and «Importazioni» are working folders, not organs
            static bool Working(string f) => f.Contains(Path.DirectorySeparatorChar + "Aperti" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || f.Contains(Path.DirectorySeparatorChar + "Importazioni" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            return Directory.EnumerateFiles(folder, "*.organ", options)
                .Concat(Directory.EnumerateFiles(folder, "*" + WholeOrganPack.Extension, options)).Where(f => !Working(f)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartella degli organi non letta " + folder, ex);
            return [];
        }
    }

    private void ShowCards()
    {
        string wanted = _search.Text?.Trim() ?? "";
        _cards.Children.Clear();
        foreach (var card in _all.Where(c => wanted.Length == 0 || c.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase)
                                             || c.Path.Contains(wanted, StringComparison.OrdinalIgnoreCase)))
            _cards.Children.Add(CardView(card));
        _empty.IsVisible = _all.Count == 0;
        DrawMissingCardPictures();
    }

    /// <summary>A card as the WPF one: 300 x 226, the picture 130 high, the name, the folder, the last use in brass.</summary>
    private Control CardView(Card card)
    {
        var picture = new Border { Height = CardPictureHeight, Background = Look.GroundDeep, ClipToBounds = true };
        if (Picture(card.Path) is { } bitmap) picture.Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
        var name = new TextBlock { Text = card.Name, Foreground = Look.Ink, FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        // A version («… – Original») is what tells it from its neighbour: a long name is cut in the middle, not there
        if (card.Name.Contains(Ripieno.Player.Engine.Loading.Import.OrganImporter.VersionMark)) name.TextTrimming = new TextLeadingPrefixTrimming("…", 14);
        ToolTip.SetTip(name, card.Name);
        var folder = Look.Muted13(Path.GetDirectoryName(card.Path) ?? "");
        folder.Margin = new Thickness(0, 3, 0, 0);
        folder.TextTrimming = TextTrimming.CharacterEllipsis;
        var used = new TextBlock { Text = OrganDetails.LastUsedText(card.LastUsed), Foreground = Look.Brass, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        var words = new StackPanel { Margin = new Thickness(14, 10, 14, 12), Children = { name, folder, used } };
        var inside = new DockPanel();
        DockPanel.SetDock(words, Dock.Bottom);
        inside.Children.Add(words);
        inside.Children.Add(picture);
        bool chosen = card.Path == _selected;
        var view = new Border
        {
            Tag = card, Width = CardPictureWidth, Height = 226, Margin = new Thickness(0, 0, 16, 16), Background = Look.Panel, CornerRadius = new CornerRadius(6), ClipToBounds = true,
            BorderThickness = new Thickness(chosen ? 2 : 1), BorderBrush = chosen ? Look.Brass : Look.Line, Cursor = new Cursor(StandardCursorType.Hand), Child = inside,
        };
        view.PointerEntered += (_, _) => view.Background = Look.PanelHi;
        view.PointerExited += (_, _) => view.Background = Look.Panel;
        view.PointerPressed += (_, _) => Select(card);
        view.DoubleTapped += (_, _) => _ = LoadOrganAsync(card.Path);
        // Order by hand: with «Manuale», press and hold a card, then drag it onto the place it takes (MainWindow.Order.cs)
        CanMove(view, card);
        return view;
    }

    /// <summary>The picture of the card as the WPF program keeps it: the wanted one, else the other; null when the organ has none yet.</summary>
    private static Bitmap? Picture(string organPath)
    {
        foreach (string file in OrganPictureFiles.ForCard(organPath))
            try
            {
                if (!File.Exists(file)) continue;
                using var stream = File.OpenRead(file);
                return Bitmap.DecodeToWidth(stream, 600);
            }
            // NullReferenceException: what Avalonia's Skia throws for a file that is not a picture (empty, cut short while
            // it was written): found 25 Dec 2026, the home page did not open at all
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NullReferenceException)
            {
                AudioLoadLog.AppendError("immagine della card non letta: " + file, ex);
            }
        return null;
    }

    /// <summary>A card touched: its frame turns brass and the column on the right reads the organ (WPF ShowDetails).</summary>
    private async void Select(Card card)
    {
        _selected = card.Path;
        foreach (var view in _cards.Children.OfType<Border>())
        {
            bool chosen = view.Tag is Card c && c.Path == _selected;
            view.BorderBrush = chosen ? Look.Brass : Look.Line;
            view.BorderThickness = new Thickness(chosen ? 2 : 1);
        }
        _detailName.Text = card.Name;
        _detailPath.Text = card.Path;
        _detailManuals.Text = _detailStops.Text = _detailRanks.Text = _detailMemory.Text = "…";
        _load.IsEnabled = _loadOptions.IsEnabled = _remove.IsEnabled = _startup.IsEnabled = true;
        _editComposition.IsVisible = Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(card.Path);
        _showingDetails = true;
        _startup.IsChecked = string.Equals(_settings.StartupOrgan, card.Path, StringComparison.OrdinalIgnoreCase);
        _showingDetails = false;
        try
        {
            var load = _settings.LoadFor(card.Path);
            var info = await Task.Run(() => OrganDetails.Read(card.Path, load));
            if (_selected != card.Path) return;
            if (!string.IsNullOrWhiteSpace(info.ChurchName)) _detailName.Text = info.ChurchName;
            _detailManuals.Text = info.Keyboards;
            _detailStops.Text = info.Stops.ToString();
            _detailRanks.Text = info.Ranks.ToString();
            _detailMemory.Text = info.Notice == null ? info.Memory : info.Memory + "\n\n⚠ " + info.Notice;
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("scheda dell'organo non letta", ex);
            if (_selected == card.Path) _detailManuals.Text = L.F("Impossibile leggere il file: {0}", ex.Message);
        }
    }

    /// <summary>The organ chosen as by touching its card (the pictures of the videos).</summary>
    internal void Choose(string path)
    {
        if (_all.FirstOrDefault(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase)) is { } card) Select(card);
    }

    /// <summary>No organ chosen (after the bin): the column goes back to its empty state.</summary>
    private void ShowNoSelection()
    {
        _selected = null;
        _load.IsEnabled = _loadOptions.IsEnabled = _remove.IsEnabled = _startup.IsEnabled = false;
        _editComposition.IsVisible = false;
        _detailName.Text = L.T("Nessun organo scelto");
        _detailManuals.Text = _detailStops.Text = _detailRanks.Text = _detailMemory.Text = _detailPath.Text = "";
    }

    /// <summary>«Apri all'avvio» on the chosen organ makes it the one loaded at start; unticked, the start goes back to the library.</summary>
    private void StartupChanged()
    {
        if (_showingDetails || _selected == null) return;
        if (_startup.IsChecked == true) _settings.StartupOrgan = _selected;
        else if (string.Equals(_settings.StartupOrgan, _selected, StringComparison.OrdinalIgnoreCase)) _settings.StartupOrgan = null;
        _settings.Save();
    }

    /// <summary>«Aggiungi cartella…»: a folder where organs are kept joins the library.</summary>
    private async Task AddFolderAsync()
    {
        string? folder = await PickFolderAsync(L.T("Dove cerco gli organi già pronti?"), null);
        if (folder == null) return;
        Ripieno.Player.Views.GeneralSettings.AddOrganFolder(_settings, folder);
        Refresh();
    }
}