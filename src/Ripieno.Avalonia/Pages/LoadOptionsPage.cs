using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Impostazioni di caricamento» of one organ, rebuilt on the WPF page (19 Nov 2026, user: «si doveva aprire uguale»):
/// MainWindow.xaml «LoadOptionsPage» (bar on top with «‹ Annulla» and the title, bar at the foot with «Salva senza
/// caricare» and the main button) around Views/LoadOptionsPanel.cs (the quality squares, the RAM bar, «Cosa carica»
/// on the left, the lit tiles on the right) - the same pieces, sizes and colours. What is chosen and every word come
/// from <see cref="LoadChoices"/>, shared with the WPF page.
/// </summary>
internal sealed class LoadOptionsPage
{
    private readonly LoadChoices _choices;
    private readonly List<(Border Square, StackPanel Words, TextBlock Name, TextBlock Size)> _squares = [];
    private readonly List<(LedTile View, Func<bool> On, Func<string?> Extra)> _tiles = [];
    private readonly TextBlock _detail = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Look.Ink, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock _estimate = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock _cache = Look.Muted13(LoadChoices.CacheWait);
    private readonly Controls.RamBar _ram = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly OrganVariants? _variants;
    private readonly Action<OrganLoad, CacheKind>? _make;
    private readonly Action<OrganLoad>? _soundChosen;
    private readonly UniformGrid _sound = new() { Columns = 2 };
    private readonly TextBlock _soundAbout = new() { FontSize = 13, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap };

    public Control View { get; }
    public OrganLoad Result => _choices.Result;
    public bool Valid => _choices.Valid;

    /// <param name="load">The main button, with the choices made; it is not called while they are not valid.</param>
    /// <param name="thenLoad">The first load of the organ (the main button says «Carica con…»); from the home page «Carica ora con…».</param>
    /// <param name="variants">The organ's caches (WAV originale, Fourier fedele, Fourier ridotto): null = a plain .organ, no quality to choose.</param>
    /// <param name="make">«Crea…» on a Fourier variant not there yet: the choices so far and the variant (the window asks and makes it).</param>
    /// <param name="sound">Another variant chosen, with the choices so far: the window opens the page again measured on that variant (its memory is another).</param>
    public LoadOptionsPage(string organPath, string organName, MicrophonePlan plan, OrganLoad saved, long freeBytes, Action<OrganLoad> load, Action<OrganLoad> keep, Action cancel,
        bool thenLoad = true, OrganVariants? variants = null, Action<OrganLoad, CacheKind>? make = null, Action<OrganLoad>? sound = null)
    {
        _choices = new LoadChoices(plan, saved, freeBytes);
        _variants = variants;
        _make = make;
        _soundChosen = sound;

        // The squares of the ladder (WPF QualityBar): one star column each, 5 apart
        var ladder = new Grid();
        for (int i = 0; i < _choices.Steps.Count; i++)
        {
            ladder.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var name = new TextBlock { Text = L.T(_choices.Steps[i].Name), FontSize = 17, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            var size = new TextBlock { FontSize = 13, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, size } };
            var square = new Border
            {
                Child = words, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5), MinHeight = 92,
                Margin = new Thickness(i == 0 ? 0 : 5, 0, i == _choices.Steps.Count - 1 ? 0 : 5, 0), Padding = new Thickness(8, 10), Cursor = new Cursor(StandardCursorType.Hand),
            };
            var step = _choices.Steps[i];
            square.PointerReleased += (_, _) => { _choices.Apply(step); Show(); };
            Grid.SetColumn(square, i);
            ladder.Children.Add(square);
            _squares.Add((square, words, name, size));
        }
        var suggest = Look.Classic(LoadChoices.SuggestTitle, clicked: () => { _choices.ApplyRecommended(); Show(); });
        suggest.Padding = new Thickness(14, 4);
        suggest.HorizontalAlignment = HorizontalAlignment.Left;
        suggest.Margin = new Thickness(0, 12, 0, 0);
        ToolTip.SetTip(suggest, LoadChoices.SuggestWhy);
        var hint = Look.Muted13(LoadChoices.QualityHint(plan));
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 0, 0, 12);
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 26), Children = { Heading(LoadChoices.QualityTitle), hint, ladder, _ram, suggest } };

        // The options: every microphone (the main one always real), stereo, 24 bit, samples on demand, two to a row
        var tiles = new UniformGrid { Columns = 2 };
        for (int i = 0; i < plan.Labels.Count; i++)
        {
            string label = plan.Labels[i];
            var tile = new LedTile(LoadChoices.MicrophoneTitle(plan, i), LoadChoices.MicrophoneOn, LoadChoices.MicrophoneOff, on => _choices.SetReal(label, on), Show);
            if (LoadChoices.IsMain(i)) tile.Lock(LoadChoices.MainMicrophoneWhy);
            Add(tiles, tile, () => _choices.IsReal(label), () => _choices.MicrophoneSize(label));
        }
        if (_choices.Inventable.Count > 0)
            Add(tiles, new LedTile(LoadChoices.FarTitle, _choices.FarOn, LoadChoices.FarOff, on => _choices.Far = on, Show), () => _choices.Far);
        Add(tiles, new LedTile(LoadChoices.StereoTitle, LoadChoices.StereoOn, LoadChoices.StereoOff, on => _choices.Stereo = on, Show), () => _choices.Stereo);
        var deep = new LedTile(LoadChoices.DeepTitle, LoadChoices.DeepOn, LoadChoices.DeepOff, on => _choices.Deep = on, Show);
        if (!_choices.CanDeep) deep.Block(LoadChoices.DeepBlockedWhy, LoadChoices.DeepBlockedLong);
        Add(tiles, deep, () => _choices.Deep);
        var onDemand = new LedTile(LoadChoices.OnDemandTitle, LoadChoices.OnDemandOn, LoadChoices.OnDemandOff, on => _choices.OnDemand = on, Show);
        if (!DemandSamples.Possible) onDemand.Block(LoadChoices.OnDemandBlockedWhy, LoadChoices.OnDemandBlockedLong);
        Add(tiles, onDemand, () => _choices.OnDemand);

        var optionsHint = Look.Muted13(LoadChoices.OptionsHint);
        optionsHint.TextWrapping = TextWrapping.Wrap;
        optionsHint.Margin = new Thickness(0, 0, 0, 10);
        _cache.Margin = new Thickness(0, 6, 0, 0);
        _cache.VerticalAlignment = VerticalAlignment.Center;
        var left = new StackPanel();
        if (variants != null)
        {
            // «Qualità del suono» first: which cache of the organ the load opens (23 Nov 2026)
            _sound.Margin = new Thickness(0, 0, 0, 6);
            _soundAbout.Margin = new Thickness(0, 0, 0, 22);
            left.Children.Add(Heading(OrganImportFlow.SoundTitle));
            left.Children.Add(_sound);
            left.Children.Add(_soundAbout);
        }
        left.Children.Add(Heading(LoadChoices.LoadsTitle));
        left.Children.Add(_detail);
        left.Children.Add(_estimate);
        var right = new StackPanel { Children = { Heading(LoadChoices.OptionsTitle), optionsHint, tiles, _cache } };

        // The bar across the page, then two columns 48 apart (WPF LoadOptionsPanel)
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,48,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        Grid.SetColumnSpan(top, 3);
        panel.Children.Add(top);
        Grid.SetRow(left, 1);
        panel.Children.Add(left);
        Grid.SetRow(right, 1);
        Grid.SetColumn(right, 2);
        panel.Children.Add(right);

        var main = Look.Classic(thenLoad ? L.T("Carica con queste impostazioni") : L.T("Carica ora con queste impostazioni"), primary: true, clicked: () => { if (Valid) load(Result); });
        main.MinHeight = 44;
        main.Padding = new Thickness(24, 0);
        var save = Look.Classic(L.T("Salva senza caricare"), clicked: () => { if (Valid) keep(Result); });
        save.MinHeight = 44;
        save.Padding = new Thickness(20, 0);
        save.Margin = new Thickness(0, 0, 12, 0);
        ToolTip.SetTip(save, L.T("Tiene le scelte per il prossimo caricamento di questo organo"));
        var note = Look.Muted13(L.T("Queste scelte valgono solo quando l'organo viene caricato e restano per questo organo."));
        note.VerticalAlignment = VerticalAlignment.Center;
        note.TextWrapping = TextWrapping.Wrap;
        note.MaxWidth = 640;
        View = Shell(L.F("Impostazioni di caricamento · {0}", organName), cancel, new ScrollViewer
        {
            Background = Look.Ground, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AllowAutoHide = false,
            Content = new Border { Margin = new Thickness(48, 24), MaxWidth = 1400, HorizontalAlignment = HorizontalAlignment.Left, Child = panel },
        }, Foot(note, save, main));
        Show();
        _ = ShowCacheAsync(organPath);
    }

    /// <summary>
    /// The page around the choices (WPF «LoadOptionsPage»): the bar on top with «‹ Annulla» and the title, the bar at the
    /// foot, what is between. Not scaled: the WPF window draws it at its real size.
    /// </summary>
    private static Control Shell(string title, Action cancel, Control body, Control? foot)
    {
        var back = Look.Classic("‹ " + L.T("Annulla"), clicked: cancel);
        var heading = new TextBlock { Text = title, FontFamily = Look.Display, FontSize = 22, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
        var bar = new Border
        {
            Height = 56, Background = Look.Brush("#110F0C"), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(24, 0),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { back, heading } },
        };
        var page = new DockPanel { Background = Look.Ground };
        page.Classes.Add(PageHost.Unscaled);
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        if (foot != null)
        {
            DockPanel.SetDock(foot, Dock.Bottom);
            page.Children.Add(foot);
        }
        page.Children.Add(body);
        return page;
    }

    /// <summary>The bar at the foot: the note on the left, the buttons on the right.</summary>
    private static Control Foot(Control note, params Button[] buttons)
    {
        var row = new DockPanel { LastChildFill = false };
        for (int i = buttons.Length - 1; i >= 0; i--)
        {
            DockPanel.SetDock(buttons[i], Dock.Right);
            row.Children.Add(buttons[i]);
        }
        DockPanel.SetDock(note, Dock.Left);
        row.Children.Add(note);
        return new Border { Padding = new Thickness(48, 14), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Background = Look.Brush("#110F0C"), Child = row };
    }

    private void Add(UniformGrid tiles, LedTile tile, Func<bool> on, Func<string?>? extra = null)
    {
        tiles.Children.Add(tile);
        _tiles.Add((tile, on, extra ?? (() => null)));
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, Margin = new Thickness(0, 0, 0, 10) };

    private async Task ShowCacheAsync(string organPath)
    {
        try
        {
            var (text, package) = await Task.Run(() => LoadChoices.CacheNote(organPath));
            _cache.Text = text;
            ToolTip.SetTip(_cache, package);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("spazio della cache non letto", ex);
            _cache.Text = "";
        }
    }

    private static SolidColorBrush Rgb(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    /// <summary>The page shows what the choices are and say now (WPF LoadOptionsPanel.Changed + QualityBar.Show).</summary>
    private void Show()
    {
        ShowSound();
        foreach (var (view, on, extra) in _tiles) view.Show(on(), extra());
        var sizes = _choices.Sizes();
        var (level, byHand, detail) = _choices.Rung();
        for (int i = 0; i < _squares.Count; i++)
        {
            bool lit = i <= level, top = i == level;
            var (bytes, note, fits) = i < sizes.Count ? sizes[i] : ("", "", true);
            if (top && byHand) note = L.T("vicina alla tua scelta");
            // The chosen square that does not fit: black writing, a warning triangle on the note, a red ring around it
            bool warn = top && !fits;
            if (warn && note.Length > 0) note = "⚠ " + note;
            var (square, words, name, size) = _squares[i];
            size.Text = bytes + (note.Length > 0 ? "\n" + note : "");
            // Lit squares glow brass, brighter towards the one chosen; the others stay dark
            double t = level <= 0 ? 1 : 0.55 + 0.45 * i / level;
            square.Background = lit
                ? new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Mix(Color.FromRgb(0x6A, 0x4A, 0x1C), Color.FromRgb(0xC9, 0x98, 0x48), t), 0),
                        new GradientStop(Mix(Color.FromRgb(0x4A, 0x32, 0x12), Color.FromRgb(0x9A, 0x6E, 0x2C), t), 1),
                    },
                }
                : Rgb(0x1C, 0x18, 0x14);
            square.BorderBrush = warn ? Rgb(0xE5, 0x2B, 0x22) : top ? Rgb(0xF2, 0xD8, 0x9C) : lit ? Rgb(0xC9, 0xA4, 0x5C) : Rgb(0x3A, 0x32, 0x2A);
            square.BorderThickness = new Thickness(warn ? 3.5 : top && byHand ? 2.5 : 1.5);
            square.Effect = warn ? Glow(Color.FromRgb(0xFF, 0x30, 0x24), 18, 0.95) : top && !byHand ? Glow(Color.FromRgb(0xE2, 0xC2, 0x7F), 22, 0.8) : null;
            // Only the chosen square has its writing lit; the others look switched off (dark and slightly blurred)
            name.Foreground = top ? Rgb(0xFF, 0xF6, 0xE4) : lit ? Rgb(0x3E, 0x2B, 0x10) : Rgb(0x5A, 0x50, 0x42);
            size.Foreground = warn ? Rgb(0x14, 0x0C, 0x04) : top ? Rgb(0xF4, 0xE6, 0xC8) : lit ? Rgb(0x3E, 0x2B, 0x10) : Rgb(0x4A, 0x42, 0x36);
            // WPF's Gaussian radius 1.6 looks as Avalonia's 0.8 (it measures the kernel otherwise)
            words.Effect = top ? null : new BlurEffect { Radius = 0.8 };
        }
        _detail.Text = detail;
        var (text, tone, others, organ, limit) = _choices.Estimate();
        _ram.Set(_choices.TotalBytes, others, organ, limit);
        _estimate.Text = text;
        _estimate.Foreground = tone == LoadChoices.Tone.Danger ? Look.Danger : Look.Brass;
    }

    /// <summary>
    /// Saved choices that do not fit while playing: the advised rung lit at once, then the notice (LoadChoices.ApplyAdvice
    /// says what and why). Nothing is kept until a button of the page.
    /// </summary>
    public Task AdviseAsync(Window? owner)
    {
        string message = _choices.ApplyAdvice();
        Show();
        // Nothing to say when the choices fit after all (the RAM free was measured again for the page)
        return message.Length == 0 ? Task.CompletedTask : TouchChoice.Tell(owner, LoadChoices.TooMuchTitle, message);
    }

    /// <summary>
    /// «Qualità del suono»: one button per variant, the one the load opens in brass; a variant not made yet offers «Crea…»
    /// (only from the cache of samples: without it the button is off and its tooltip says why).
    /// </summary>
    private void ShowSound()
    {
        if (_variants is not { } variants) return;
        var (_, current, _) = variants.Resolve(_choices.Sound);
        // Said on the page, not only in tooltips (a touch screen shows none): what the chosen one is
        bool composition = OrganComposition.Is(variants.Base), oldFourier = OrganImportFlow.FourierIsOld(variants);
        _soundAbout.Text = composition ? OrganImportFlow.SoundAboutComposition(variants, oldFourier) : OrganImportFlow.SoundAbout(current ?? CacheKind.Samples);
        _sound.Children.Clear();
        for (int i = 0; i < OrganVariants.Offered.Length; i++)
        {
            var kind = OrganVariants.Offered[i];
            bool there = variants.Has(kind), chosen = there && kind == current, again = oldFourier && kind != CacheKind.Samples;
            var name = new TextBlock { Text = OrganImportFlow.SoundLabel(kind, composition), FontSize = 15, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            var state = new TextBlock { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), Opacity = 0.8 };
            state.Text = again ? OrganImportFlow.SoundAgain : chosen ? L.T("si carica questa") : there ? L.T("pronta") : OrganImportFlow.SoundMake;
            var button = Look.Classic(new StackPanel { Children = { name, state } }, primary: chosen, clicked: () =>
            {
                if (variants.Has(kind) && !again)
                {
                    if (kind == current) return;
                    _choices.Sound = kind;
                    if (_soundChosen != null) _soundChosen(_choices.Result with { Chosen = true }); else Show();
                }
                else if (variants.CanMake(kind)) _make?.Invoke(_choices.Result, kind);
            });
            button.MinHeight = 56;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(i == 0 ? 0 : 5, 0, i == OrganVariants.Offered.Length - 1 ? 0 : 5, 0);
            if (!there && !variants.CanMake(kind))
            {
                button.IsEnabled = false;
                ToolTip.SetShowOnDisabled(button, true);
            }
            ToolTip.SetTip(button, !there && !variants.CanMake(kind) ? OrganImportFlow.SoundMissingSamplesWhy
                : there || composition ? OrganImportFlow.KindTip(kind) : OrganImportFlow.KindTip(kind) + "\n" + OrganImportFlow.SoundMakeQuestion);
            _sound.Children.Add(button);
        }
    }

    /// <summary>WPF DropShadowEffect with no depth: a glow around.</summary>
    internal static DropShadowEffect Glow(Color colour, double blur, double opacity) =>
        new() { Color = colour, BlurRadius = blur, OffsetX = 0, OffsetY = 0, Opacity = opacity };

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>
    /// The page shown while the organ's files are measured (WPF ShowLoadOptionsAsync): the same bars, and in the middle a
    /// card with «Analisi dell'organo», the name, the bar and the percent.
    /// </summary>
    public static (Control View, Action<double> Report) Measuring(string organName, Action cancel)
    {
        var bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 10, MinHeight = 10, Foreground = Look.Brass, Background = Look.PanelHi, BorderThickness = new Thickness(0), Margin = new Thickness(0, 14, 0, 8) };
        var percent = new TextBlock { Text = "0%", FontSize = 22, FontFamily = Look.Mono, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center };
        var phase = Look.Muted13(L.T("Lettura della descrizione dell'organo…"));
        phase.HorizontalAlignment = HorizontalAlignment.Center;
        phase.Margin = new Thickness(0, 4, 0, 0);
        var name = Look.Muted13(organName);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 4, 0, 0);
        var title = new TextBlock { Text = L.T("Analisi dell'organo"), FontSize = 24, FontFamily = Look.Display, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center };
        var card = new Border
        {
            Width = 520, Padding = new Thickness(32, 26), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = Look.Panel, BorderBrush = Look.Brass, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Child = new StackPanel { Children = { title, name, bar, percent, phase } },
        };
        var main = Look.Classic(L.T("Carica con queste impostazioni"), primary: true);
        main.MinHeight = 44;
        main.Padding = new Thickness(24, 0);
        main.IsEnabled = false;
        var save = Look.Classic(L.T("Salva senza caricare"));
        save.MinHeight = 44;
        save.Padding = new Thickness(20, 0);
        save.Margin = new Thickness(0, 0, 12, 0);
        save.IsEnabled = false;
        var note = Look.Muted13(L.T("Queste scelte valgono solo quando l'organo viene caricato e restano per questo organo."));
        note.VerticalAlignment = VerticalAlignment.Center;
        var view = Shell(L.F("Impostazioni di caricamento · {0}", organName), cancel, new Border { Background = Look.Ground, Child = card }, Foot(note, save, main));
        return (view, fraction =>
        {
            int p = (int)Math.Clamp(Math.Round(fraction * 100), 0, 100);
            bar.Value = p;
            percent.Text = $"{p}%";
            phase.Text = p < 50 ? L.T("Elenco dei file dei campioni…") : L.T("Lettura di alcuni campioni per stimare la memoria…");
        });
    }

    /// <summary>
    /// One option as a lit tile (WPF LedTile): a round lamp with its glow, the name and what it means now; a touch lights
    /// or dims it.
    /// </summary>
    private sealed class LedTile : Border
    {
        private readonly Ellipse _lamp = new() { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 12, 0), StrokeThickness = 1 };
        private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _detail = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Rgb(0xA8, 0x9C, 0x8A), Margin = new Thickness(0, 2, 0, 0) };
        private readonly string _whenOn, _whenOff;
        private string? _fixedWhy, _blockedWhy;
        private bool _on, _fixed;

        public LedTile(string title, string whenOn, string whenOff, Action<bool> set, Action changed)
        {
            _whenOn = whenOn;
            _whenOff = whenOff;
            _title.Text = title;
            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(1.5);
            Padding = new Thickness(14, 12);
            Margin = new Thickness(0, 0, 10, 10);
            MinHeight = 74;
            Cursor = new Cursor(StandardCursorType.Hand);
            var row = new DockPanel();
            DockPanel.SetDock(_lamp, Dock.Left);
            row.Children.Add(_lamp);
            row.Children.Add(new StackPanel { Children = { _title, _detail } });
            Child = row;
            PointerReleased += (_, _) =>
            {
                if (_fixed) return;
                set(!_on);
                changed();
            };
        }

        /// <summary>The choice cannot be made on this PC: off and greyed, a touch does nothing, why under its name.</summary>
        public void Block(string why, string tooltip)
        {
            _fixed = true;
            _blockedWhy = why;
            Opacity = 0.5;
            Cursor = Cursor.Default;
            ToolTip.SetTip(this, tooltip);
        }

        /// <summary>Always on and not a choice (the main microphone): lit, a touch does nothing, why in place of the meaning.</summary>
        public void Lock(string why)
        {
            _fixed = true;
            _fixedWhy = why;
            Cursor = Cursor.Default;
            ToolTip.SetTip(this, why);
        }

        public void Show(bool on, string? extra)
        {
            if (_fixedWhy != null) on = true;
            if (_blockedWhy != null) { on = false; extra = _blockedWhy; }
            _on = on;
            _lamp.Fill = new RadialGradientBrush
            {
                GradientOrigin = new RelativePoint(0.35, 0.3, RelativeUnit.Relative),
                GradientStops = on
                    ? [new GradientStop(Color.FromRgb(0xFF, 0xF4, 0xD0), 0), new GradientStop(Color.FromRgb(0xC9, 0x8A, 0x2C), 1)]
                    : [new GradientStop(Color.FromRgb(0x4A, 0x40, 0x34), 0), new GradientStop(Color.FromRgb(0x1C, 0x18, 0x14), 1)],
            };
            _lamp.Stroke = on ? Rgb(0x8A, 0x5E, 0x1C) : Rgb(0x0C, 0x0A, 0x08);
            _lamp.Effect = on ? Glow(Color.FromRgb(0xE2, 0xC2, 0x7F), 16, 0.9) : null;
            Background = on ? Rgb(0x2E, 0x26, 0x1C) : Rgb(0x1C, 0x18, 0x14);
            BorderBrush = on ? Rgb(0xC9, 0xA4, 0x5C) : Rgb(0x3A, 0x32, 0x2A);
            _title.Foreground = on ? Rgb(0xED, 0xE6, 0xDA) : Rgb(0xA8, 0x9C, 0x8A);
            _detail.Text = (_fixedWhy ?? (on ? _whenOn : _whenOff)) + (extra == null ? "" : " · " + extra);
        }
    }
}
