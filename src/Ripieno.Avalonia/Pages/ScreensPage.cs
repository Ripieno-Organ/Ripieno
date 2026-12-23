using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>What the «Schermi» tab asks of the window that owns the organ: the other windows and the main console.</summary>
internal interface IScreensHost
{
    /// <summary>The screens' choices were applied (kept for the organ): the windows on them are opened again.</summary>
    void ApplyScreens(IReadOnlyDictionary<string, string> choice);

    /// <summary>A view in a free window, to place by hand.</summary>
    void OpenFree(string choice);
}

/// <summary>
/// Impostazioni organo › «Schermi» (WPF ScreensPage, ConsoleChooser, ViewThumbnails): the screens of the PC drawn as
/// they are arranged, for each one besides the main window's what it shows full screen, for the main one which console
/// the «Console» button shows (cards with a picture), and the views to open in a free window. What is offered, the
/// texts and how choices are kept: <see cref="ScreenChoices"/>, shared with the WPF page.
/// Two columns, nothing to scroll: the screens on the left, the main console and the free windows on the right.
/// </summary>
internal sealed class ScreensPage
{
    private const double CardWidth = 240, CardHeight = 135;

    private readonly OrganSession _session;
    private readonly IScreensHost? _host;
    private readonly IReadOnlyList<MonitorInfo> _monitors;
    private readonly List<ScreenChoices.ViewOption> _options;
    private readonly List<ScreenChoices.ViewOption> _own;
    private readonly Dictionary<string, string> _choice;
    private readonly Canvas _map = new() { Height = 190, ClipToBounds = true, Margin = new Thickness(0, 8, 0, 18) };
    private readonly StackPanel _rows = new();
    private readonly WrapPanel _cards = new();
    private readonly WrapPanel _free = new();
    private string? _mainDevice;

    public Control View { get; }

    /// <param name="host">The window that opens the other windows; null = the page is only drawn (the shots).</param>
    /// <param name="monitors">The screens to show; null = those of the PC.</param>
    public ScreensPage(OrganSession session, IScreensHost? host, IReadOnlyList<MonitorInfo>? monitors = null)
    {
        _session = session;
        _host = host;
        _monitors = monitors ?? Monitors.All();
        _options = ScreenViews.Options(session);
        _own = ScreenChoices.OwnConsoles(session);
        _choice = new Dictionary<string, string>(ViewOf(session).Screens, StringComparer.OrdinalIgnoreCase);
        // Before the page is on a window, the main window's screen is Windows' main one; corrected once it is shown
        _mainDevice = _monitors.FirstOrDefault(m => m.IsPrimary)?.Device;

        // One column, as the WPF page (19 Nov 2026): the screens, the main window's choice under its screen, the free windows
        var body = new StackPanel { Margin = new Thickness(24, 4, 24, 24), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(Muted(ScreenChoices.Intro));
        body.Children.Add(_map);
        body.Children.Add(_rows);
        _map.SizeChanged += (_, _) => DrawMap();
        body.Children.Add(Heading(ScreenChoices.FreeTitle));
        body.Children.Add(Muted(ScreenChoices.FreeHint));
        _free.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(_free);
        View = new ScrollViewer { AllowAutoHide = false, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = body };
        View.AttachedToVisualTree += (_, _) =>
        {
            // The screen holding the window this page is in
            if (TopLevel.GetTopLevel(View)?.TryGetPlatformHandle()?.Handle is { } handle && Monitors.OfHandle(handle) is { } screen)
                _mainDevice = screen.Device;
            Fill();
        };
        Fill();
    }

    private static OrganView ViewOf(OrganSession session) => session.Settings.ViewFor(session.Loaded?.OrganPath);

    /// <summary>The WPF «Finestre libere» heading: 18, semi-bold, 32 under what is above.</summary>
    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 18, FontWeight = global::Avalonia.Media.FontWeight.SemiBold, Foreground = Look.Ink, Margin = new Thickness(0, 32, 0, 4),
    };

    private static TextBlock Muted(string text)
    {
        var muted = Look.Muted13(text);
        muted.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap;
        muted.Margin = new Thickness(0, 0, 0, 6);
        return muted;
    }

    private void Fill()
    {
        FillRows();
        FillCards();
        FillFree();
        DrawMap();
    }

    /// <summary>One row per screen: the main window's says so, the others choose a view and, for themed views, a theme.</summary>
    private void FillRows()
    {
        _rows.Children.Clear();
        if (_monitors.Count < 2) _rows.Children.Add(Muted(ScreenChoices.OnlyOneScreen));
        foreach (var monitor in _monitors)
        {
            var line = new TextBlock { Text = ScreenChoices.ScreenLine(monitor), Width = 380, FontSize = 15, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
            if (ScreenChoices.IsMain(monitor, _mainDevice))
            {
                // The main window's screen, and under it what that window shows (WPF: the cards under its row)
                var mainRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Children = { line, new TextBlock { Text = ScreenChoices.MainHere, Foreground = Look.Brass, VerticalAlignment = VerticalAlignment.Center } } };
                var stack = new StackPanel { Children = { mainRow } };
                if (_own.Count > 0)
                {
                    stack.Children.Add(Muted(ScreenChoices.MainAsk));
                    (_cards.Parent as Panel)?.Children.Remove(_cards);
                    _cards.Margin = new Thickness(0, 8, 0, 0);
                    stack.Children.Add(_cards);
                }
                _rows.Children.Add(stack);
                continue;
            }
            // WPF MonitorRow: the screen's line, then its two boxes on the same row
            _rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Children = { line, Choosers(monitor) } });
        }
        if (_monitors.Count >= 2)
        {
            var apply = Look.Classic(ScreenChoices.ApplyText, primary: true, clicked: Apply);
            apply.HorizontalAlignment = HorizontalAlignment.Left;
            apply.Margin = new Thickness(0, 14, 0, 0);
            _rows.Children.Add(apply);
        }
    }

    /// <summary>The view of a screen and, when it has themes, its own theme.</summary>
    private Control Choosers(MonitorInfo monitor)
    {
        var (chosen, chosenTheme) = ScreenChoices.Split(_choice.GetValueOrDefault(monitor.Device, ScreenChoices.Nothing));
        var box = Box(360);
        box.Items.Add(new ComboBoxItem { Content = ScreenChoices.NothingText, Tag = ScreenChoices.Nothing });
        foreach (var option in _options) box.Items.Add(new ComboBoxItem { Content = option.Title, Tag = option.Key });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == chosen) ?? box.Items[0];
        var themeBox = Box(300);
        bool filling = false;
        void FillThemes()
        {
            filling = true;
            string key = (string)((ComboBoxItem)box.SelectedItem!).Tag!;
            var themes = _options.FirstOrDefault(o => o.Key == key)?.Themes;
            themeBox.Items.Clear();
            themeBox.IsVisible = themes != null;
            if (themes != null)
            {
                themeBox.Items.Add(new ComboBoxItem { Content = ScreenChoices.ThemeAsMain, Tag = ScreenChoices.Nothing });
                foreach (var t in themes) themeBox.Items.Add(new ComboBoxItem { Content = L.T(t), Tag = t });
                themeBox.SelectedItem = themeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == (chosenTheme ?? ScreenChoices.Nothing)) ?? themeBox.Items[0];
            }
            filling = false;
        }
        void Store()
        {
            if (filling) return;
            string key = (string)((ComboBoxItem)box.SelectedItem!).Tag!;
            string theme = themeBox.SelectedItem is ComboBoxItem { Tag: string t } ? t : ScreenChoices.Nothing;
            _choice[monitor.Device] = ScreenChoices.Join(key, theme);
            DrawMap();
        }
        FillThemes();
        box.SelectionChanged += (_, _) =>
        {
            chosenTheme = null;
            FillThemes();
            Store();
        };
        themeBox.SelectionChanged += (_, _) => Store();
        themeBox.Margin = new Thickness(10, 0, 0, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { box, themeBox } };
    }

    /// <summary>The WPF boxes of a screen's row: 34 high, the light combo of App.xaml.</summary>
    private static ComboBox Box(double width) => Look.ClassicCombo(width, 34);

    private void Apply()
    {
        var applied = ScreenChoices.Applied(_choice);
        if (_host != null) _host.ApplyScreens(applied);
        else
        {
            ViewOf(_session).Screens = applied;
            _session.Settings.Save();
        }
    }

    /// <summary>The organ's own consoles and the themed one, as cards: the one the «Console» button shows has the brass frame.</summary>
    private void FillCards()
    {
        _cards.Children.Clear();
        if (_own.Count == 0) return;
        string current = ScreenChoices.MainScreenKey(ViewOf(_session), _own);
        foreach (var option in ScreenChoices.MainOptions(_own, CompositionConsole.OffersThemed(_session)))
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
                        new Border { Background = Brushes.Black, Width = CardWidth, Height = CardHeight, Child = ScreenViews.Thumb(_session, option.Key, CardWidth, CardHeight) },
                        new TextBlock
                        {
                            Text = option.Title, FontSize = 14, Foreground = Look.Ink, MaxWidth = CardWidth, Margin = new Thickness(0, 6, 0, 0),
                            TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center,
                        },
                    },
                },
            };
            ToolTip.SetTip(card, option.Title);
            string key = option.Key;
            card.Click += (_, _) =>
            {
                ScreenChoices.ChooseMain(ViewOf(_session), _own, key);
                _session.Settings.Save();
                FillCards();
                FillFree();
                DrawMap();
            };
            _cards.Children.Add(card);
        }
    }

    /// <summary>The views of the look in use, each opening a free window.</summary>
    private void FillFree()
    {
        _free.Children.Clear();
        bool themed = ConsoleLook.Themed(ViewOf(_session), hasOwn: _own.Count > 0);
        foreach (var option in ScreenChoices.FreeOptions(_options, themed))
        {
            string key = option.Key;
            var button = Look.Classic("⧉  " + option.Title, clicked: () => _host?.OpenFree(key));
            button.Margin = new Thickness(0, 0, 8, 8);
            _free.Children.Add(button);
        }
    }

    /// <summary>The screens as Windows arranges them, each with what it will show: the main one shows the console of the «Console» button.</summary>
    private void DrawMap()
    {
        _map.Children.Clear();
        foreach (var (m, x, y, width, height) in ScreenChoices.Map(_monitors, Math.Min(_map.Bounds.Width, 900), _map.Height))
        {
            bool main = ScreenChoices.IsMain(m, _mainDevice);
            string key = main ? ScreenChoices.MainScreenKey(ViewOf(_session), _own) : _choice.GetValueOrDefault(m.Device, ScreenChoices.Nothing);
            string label = ScreenChoices.MapLabel(_options, key, main);
            var caption = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = ScreenChoices.MapNumber(m), FontSize = 26, FontFamily = Look.Display, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = label, FontSize = 13, Foreground = Look.Muted, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 0) },
                },
            };
            Control content = caption;
            if (key != ScreenChoices.Nothing)
            {
                // The picture of what the screen shows, with its name as a caption at the bottom
                caption.Background = new SolidColorBrush(Colors.Black, 0.66);
                caption.VerticalAlignment = VerticalAlignment.Bottom;
                caption.Children.RemoveAt(0);
                content = new Grid { Children = { ScreenViews.Thumb(_session, key, width - 4, height - 4), caption } };
            }
            var screen = new Border
            {
                Width = width, Height = height, CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderThickness = new Thickness(2),
                Background = main ? Look.PanelHi : Look.Panel, BorderBrush = main || key != ScreenChoices.Nothing ? Look.Brass : Look.Line, Child = content,
            };
            Canvas.SetLeft(screen, x);
            Canvas.SetTop(screen, y);
            _map.Children.Add(screen);
        }
    }
}
