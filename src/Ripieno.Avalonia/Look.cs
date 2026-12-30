using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using Ripieno.Player.Controls;

namespace Ripieno.Avalonia;

/// <summary>
/// The colours, the type and the standard pieces of Ripieno (the keys of the WPF App.xaml), one place for every
/// Avalonia page: a page never sizes or colours a button by itself, so they are the same everywhere.
/// </summary>
internal static class Look
{
    public static readonly IBrush Ground = Brush("#16130F"), GroundDeep = Brush("#0C0A08"), Panel = Brush("#211C17"), PanelHi = Brush("#2B241D"),
        Line = Brush("#3A322A"), Ink = Brush("#EDE6DA"), Muted = Brush("#A89C8A"), Brass = Brush("#C9A45C"), BrassHi = Brush("#E2C27F"), Danger = Brush("#E5584A");

    /// <summary>The RAM bar: the organ's share, the same share when it does not fit, the empty track.</summary>
    public static readonly IBrush RamOrgan = Brush("#C99848"), RamOver = Brush("#E86A60"), Track = Brush("#1C1814");

    public static readonly FontFamily Display = RipienoFonts.Family(RipienoFonts.Titles);

    /// <summary>The smallest side of anything a finger must hit, in units of <see cref="PageHost"/>.</summary>
    public const double Touch = 48;

    public static IBrush Brush(string colour) => new SolidColorBrush(Color.Parse(colour)).ToImmutable();

    /// <summary>
    /// The button of Ripieno: never smaller than a finger, the same shape on every page; <paramref name="primary"/> = the
    /// brass one, for what the page is there to do. <paramref name="big"/> = the buttons of a page with one choice to make.
    /// </summary>
    public static Button Button(object content, bool primary = false, bool big = false, Action? clicked = null)
    {
        var button = new Button
        {
            Content = content, FontSize = big ? 22 : 17, MinHeight = big ? 64 : Touch, MinWidth = big ? 200 : 120,
            Padding = big ? new Thickness(36, 12) : new Thickness(22, 8), CornerRadius = new CornerRadius(8),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            FontWeight = primary ? FontWeight.SemiBold : FontWeight.Normal,
        };
        Paint(button, primary ? Brass : PanelHi, primary ? BrassHi : Line, primary ? Ground : Ink);
        if (clicked != null) button.Click += (_, _) => clicked();
        return button;
    }

    /// <summary>A button that stays on or off (a stop drawn, a choice taken): on = brass, as the primary one.</summary>
    public static void Lit(Button button, bool on, bool danger = false)
    {
        if (on && danger) Paint(button, Danger, Danger, Ink);
        else Paint(button, on ? Brass : PanelHi, on ? BrassHi : Line, on ? Ground : Ink);
        button.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
    }

    /// <summary>The colours of a button at rest and under the pointer (the Fluent theme reads them from these keys).</summary>
    private static void Paint(Button button, IBrush rest, IBrush over, IBrush text)
    {
        button.Background = rest;
        button.Foreground = text;
        button.Resources["ButtonBackgroundPointerOver"] = over;
        button.Resources["ButtonBackgroundPressed"] = over;
        button.Resources["ButtonForegroundPointerOver"] = text;
        button.Resources["ButtonForegroundPressed"] = text;
        button.Resources["ButtonBorderBrushPointerOver"] = over;
        button.Resources["ButtonBorderBrushPressed"] = over;
    }

    /// <summary>
    /// A whole page: an optional title on top, what it shows in the middle (it may scroll), and its buttons in a bar
    /// at the bottom that never scrolls and is never covered: the buttons are always on the screen, on the right.
    /// </summary>
    public static Control Page(string? title, Control body, params Button[] buttons)
    {
        var page = new DockPanel { Margin = new Thickness(40, 24, 40, 20) };
        if (title != null)
        {
            var heading = new TextBlock { Text = title, FontSize = 34, FontFamily = Display, Foreground = Ink, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(heading, Dock.Top);
            page.Children.Add(heading);
        }
        if (buttons.Length > 0)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var button in buttons) bar.Children.Add(button);
            DockPanel.SetDock(bar, Dock.Bottom);
            page.Children.Add(bar);
        }
        page.Children.Add(body);
        return page;
    }

    // ---------------------------------------------------------------- the WPF program's own pieces (App.xaml), 19 Nov 2026
    // User: «si doveva aprire uguale». The pages rebuilt on the WPF layout use these, with the same sizes as App.xaml.

    /// <summary>The WPF program's body and figures type (App.xaml «Body», «Mono»).</summary>
    public static readonly FontFamily Body = RipienoFonts.Family(RipienoFonts.Ui), Mono = RipienoFonts.Family(RipienoFonts.Figures),
        Icons = RipienoFonts.Family(RipienoFonts.Icons);

    /// <summary>The dark ink on brass and on the light combo box (#16130F).</summary>
    public static readonly IBrush OnBrass = Brush("#16130F");

    /// <summary>
    /// The WPF program's button (App.xaml implicit Button style): no fill, a thin line, 38 high, 14 type, the fill
    /// under the pointer; <paramref name="primary"/> = the «Primary» style (brass, 48 high, semi-bold, no line).
    /// </summary>
    public static Button Classic(object content, bool primary = false, Action? clicked = null)
    {
        var button = new Button
        {
            Content = content, FontSize = 14, FontFamily = Body, MinHeight = primary ? 48 : 38, Padding = new Thickness(14, 0),
            CornerRadius = new CornerRadius(primary ? 8 : 6), BorderThickness = new Thickness(primary ? 0 : 1),
            BorderBrush = Line, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, FontWeight = primary ? FontWeight.SemiBold : FontWeight.Normal,
            Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
        };
        IBrush rest = primary ? Brass : Brushes.Transparent, over = primary ? BrassHi : PanelHi, text = primary ? OnBrass : Ink;
        Paint(button, rest, over, text);
        button.Resources["ButtonBorderBrushPointerOver"] = Line;
        button.Resources["ButtonBorderBrushPressed"] = Line;
        // Disabled = the same button, faded (WPF: Opacity 0.45), not the Fluent grey
        button.Resources["ButtonBackgroundDisabled"] = rest;
        button.Resources["ButtonForegroundDisabled"] = text;
        button.Resources["ButtonBorderBrushDisabled"] = Line;
        button.PropertyChanged += (_, e) => { if (e.Property == global::Avalonia.Input.InputElement.IsEnabledProperty) button.Opacity = button.IsEnabled ? 1 : 0.45; };
        if (clicked != null) button.Click += (_, _) => clicked();
        return button;
    }

    /// <summary>
    /// A live view (console, keyboards) as a picture, drawn at 1280x720 and shrunk. Only to look at: the press belongs to
    /// what holds it (the card that chooses) and must never pull a stop or play a key (22 Nov 2026).
    /// </summary>
    public static Control Miniature(Control view) => new Viewbox
    {
        Stretch = Stretch.Uniform, IsHitTestVisible = false,
        Child = new Border { Width = 1280, Height = 720, Child = view },
    };

    /// <summary>An icon of Fluent System Icons (inside Ripieno) and a text, as the WPF buttons show them (glyph 6 px from the words).</summary>
    public static Control IconText(string glyph, string text, double gap = 6) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Children =
        {
            new TextBlock { Text = glyph, FontFamily = Icons, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, gap, 0) },
            new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    /// <summary>App.xaml «MutedText»: 13, the muted colour.</summary>
    public static TextBlock Muted13(string text) => new() { Text = text, Foreground = Muted, FontSize = 13, FontFamily = Body };

    /// <summary>
    /// A title of one line that gets smaller where it has no room, instead of being cut (29 Dec 2026:
    /// «Choisissez un orgue» at 1280x720). Where there is room nothing changes.
    /// </summary>
    public static Control Fitted(TextBlock title) => new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = title };

    /// <summary>The WPF search box: the panel's fill, a thin line, square, 14 type.</summary>
    public static TextBox ClassicTextBox(double width, double height)
    {
        var box = new TextBox
        {
            Width = width, Height = height, MinHeight = height, Padding = new Thickness(10, 0), FontSize = 14, FontFamily = Body,
            VerticalContentAlignment = VerticalAlignment.Center, Background = Panel, Foreground = Ink, BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(0), CaretBrush = Ink,
        };
        foreach (string state in new[] { "PointerOver", "Focused" })
        {
            box.Resources["TextControlBackground" + state] = Panel;
            box.Resources["TextControlForeground" + state] = Ink;
            box.Resources["TextControlBorderBrush" + state] = Line;
        }
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        return box;
    }

    /// <summary>The WPF combo box: the light Windows one, dark text (App.xaml ComboBox style).</summary>
    public static ComboBox ClassicCombo(double width, double height)
    {
        IBrush light = Brush("#E9E9E9"), edge = Brush("#ACACAC"), white = Brush("#FFFFFF");
        var combo = new ComboBox
        {
            Width = width, Height = height, MinHeight = height, FontSize = 14, FontFamily = Body, Background = light, Foreground = OnBrass,
            BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(0), VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 0),
        };
        foreach (string state in new[] { "PointerOver", "Pressed" })
        {
            combo.Resources["ComboBoxBackground" + state] = Brush("#E5F1FB");
            combo.Resources["ComboBoxBorderBrush" + state] = Brush("#0078D7");
            combo.Resources["ComboBoxForeground" + state] = OnBrass;
        }
        combo.Resources["ComboBoxDropDownBackground"] = white;
        combo.Resources["ComboBoxDropDownGlyphForeground"] = OnBrass;
        combo.Resources["ComboBoxItemForeground"] = OnBrass;
        combo.Resources["ComboBoxItemForegroundPointerOver"] = OnBrass;
        combo.Resources["ComboBoxItemForegroundSelected"] = OnBrass;
        combo.Resources["ComboBoxItemBackgroundPointerOver"] = Brush("#E5F1FB");
        combo.Resources["ComboBoxItemBackgroundSelected"] = Brush("#CCE8FF");
        return combo;
    }

    /// <summary>The WPF slider: a light track and a light thumb, not Fluent's blue.</summary>
    public static Slider ClassicSlider(Slider slider)
    {
        IBrush track = Brush("#E7E7E7"), thumb = Brush("#E9E9E9"), over = Brush("#F5F5F5");
        foreach (string state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            slider.Resources["SliderTrackFill" + state] = track;
            slider.Resources["SliderTrackValueFill" + state] = track;
            slider.Resources["SliderThumbBackground" + state] = state == "PointerOver" ? over : thumb;
        }
        return slider;
    }

    /// <summary>The «Ripieno» knob as the icon of every window (the WPF Ripieno.ico).</summary>
    public static WindowIcon? AppIcon => _appIcon ??= LoadIcon();
    private static WindowIcon? _appIcon;

    private static WindowIcon? LoadIcon()
    {
        try { return new WindowIcon(global::Avalonia.Platform.AssetLoader.Open(new Uri("avares://Ripieno/Ripieno.ico"))); }
        catch (Exception ex) when (ex is IOException or FileNotFoundException or ArgumentException) { return null; }
    }

    /// <summary>App.xaml «StopToggle» as a button: the panel's fill and a thin line; <see cref="ChipLit"/> = cream with a brass edge.</summary>
    public static Button Chip(string text, Action? clicked = null)
    {
        var button = new Button
        {
            Content = text, FontSize = 13, FontFamily = Body, Height = 44, MinHeight = 0, Padding = new Thickness(14, 0), Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
        };
        ChipLit(button, false);
        button.Resources["ButtonBackgroundDisabled"] = Panel;
        button.Resources["ButtonForegroundDisabled"] = Ink;
        button.Resources["ButtonBorderBrushDisabled"] = Line;
        button.PropertyChanged += (_, e) => { if (e.Property == global::Avalonia.Input.InputElement.IsEnabledProperty) button.Opacity = button.IsEnabled ? 1 : 0.6; };
        if (clicked != null) button.Click += (_, _) => clicked();
        return button;
    }

    public static void ChipLit(Button button, bool on)
    {
        IBrush back = on ? Brush("#F2E6CF") : Panel, edge = on ? Brass : Line, text = on ? OnBrass : Ink;
        button.Background = back;
        button.BorderBrush = edge;
        button.Foreground = text;
        button.Resources["ButtonBackgroundPointerOver"] = back;
        button.Resources["ButtonBackgroundPressed"] = back;
        button.Resources["ButtonForegroundPointerOver"] = text;
        button.Resources["ButtonForegroundPressed"] = text;
        button.Resources["ButtonBorderBrushPointerOver"] = BrassHi;
        button.Resources["ButtonBorderBrushPressed"] = BrassHi;
    }

    /// <summary>A page inside the frame over the console (WPF OrganistOverlay): no bar of its own, 16 from the frame.</summary>
    public static Control Framed(Control body) => new Border { Padding = new Thickness(16, 12), Child = body };

    public static TextBlock Text(string text, double size, IBrush? colour = null) => new()
    {
        Text = text, FontSize = size, Foreground = colour ?? Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 5),
    };
}

/// <summary>
/// The tabs of the WPF settings pages (App.xaml «OrganTabs» / «OrganTabItem»): plain words over a line, the open one
/// on a lighter fill with a brass line; under the pointer a dark fill.
/// </summary>
internal sealed class UnderlineTabs : StackPanel
{
    private readonly List<Border> _tabs = [];
    private int _chosen = -1;

    /// <summary>A tab touched: its index.</summary>
    public event Action<int>? Chosen;

    public UnderlineTabs() => Orientation = Orientation.Horizontal;

    public void Add(string text)
    {
        int index = _tabs.Count;
        var tab = new Border
        {
            Padding = new Thickness(18, 10), Margin = new Thickness(0, 0, 4, 0), BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = Look.Line,
            Background = Brushes.Transparent, Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
            Child = new TextBlock { Text = text, FontSize = 14, FontFamily = Look.Body, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        tab.PointerEntered += (_, _) => { if (index != _chosen) tab.Background = Look.Panel; };
        tab.PointerExited += (_, _) => { if (index != _chosen) tab.Background = Brushes.Transparent; };
        tab.PointerReleased += (_, _) => { Select(index); Chosen?.Invoke(index); };
        _tabs.Add(tab);
        Children.Add(tab);
    }

    /// <summary>Shows tab <paramref name="index"/> as the open one (does not raise <see cref="Chosen"/>).</summary>
    public void Select(int index)
    {
        _chosen = index;
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Background = i == index ? Look.PanelHi : Brushes.Transparent;
            _tabs[i].BorderBrush = i == index ? Look.Brass : Look.Line;
        }
    }
}