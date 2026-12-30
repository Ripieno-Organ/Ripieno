using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Aspetto» of the organ, one page for what the WPF program shows twice (ThemeGallery inside ThemedConsoleView and the
/// Aspetto tab of the organ settings, OrganLookTab): on top what the «Console» button shows (the organ's own console, the
/// themed one, the themed one with a kit in perspective), then background, stops, keyboards and pedalboard chosen apart,
/// each choice pictured with the organ that is loaded and the other choices; a touch on a picture keeps it at once and
/// turns the themed console on. What is offered and how it is kept: <see cref="ConsoleLookChoices"/>, the same as the WPF.
/// The pictures are the views themselves, drawn at 1280x720 and shrunk into the card, made one at a time so the page
/// answers at once.
/// </summary>
internal sealed class ThemeGalleryPage
{
    private const double ShotWidth = 1280, ShotHeight = 720, CardWidth = 224;

    private readonly OrganSession _session;
    private readonly OrganView _view;
    private readonly bool _hasOwn;
    private IReadOnlyList<ConsoleTheme> _themes = ConsoleTheme.All();   // read again after an import (ImportSpecial)
    private readonly WrapPanel _cards = new() { Orientation = Orientation.Horizontal };
    private readonly Dictionary<LookPart, Button> _tabs = [];
    private readonly Dictionary<ConsoleMode, Button> _modes = [];

    /// <summary>The look and the pedalboard of the 3D organ (only with the 3D, shown in that mode).</summary>
    private readonly StackPanel _stopOptions = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
    private readonly Button _vertical, _horizontal, _keyboards, _redInitial, _arrange;

    /// <summary>The look shown is the organ's saved one (not a composition's or a shot's): only then can its stops be arranged.</summary>
    private readonly bool _ownView;
    private readonly TextBlock _themeOnly = Look.Text(L.T("Le scelte qui sotto valgono per la console a tema: sceglierne una passa alla console a tema."), 15, Look.Brass);
    private readonly Control _choices;
    private readonly Border _consolePreview = new() { Background = Brushes.Black };
    private readonly TextBlock _consoleHead;

    private static TextBlock PreviewHead(string text, int row)
    {
        var head = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, Margin = new Thickness(0, row == 0 ? 0 : 10, 0, 6) };
        Grid.SetRow(head, row);
        return head;
    }

    private static Border PreviewFrame(Border inside, int row)
    {
        var frame = new Border { Child = inside, BorderBrush = Look.Line, BorderThickness = new Thickness(1), ClipToBounds = true };
        Grid.SetRow(frame, row);
        return frame;
    }

    private LookPart _part = LookPart.Stops;
    private int _generation;

    private readonly Action _back;
    private Control? _page;

    /// <summary>The page alone, with its own title and «‹ Torna alla console» (use this or <see cref="Body"/>, not both).</summary>
    public Control View => _page ??= Look.Page(L.T("Aspetto"), Body, Look.Button(L.T("‹ Torna alla console"), primary: true, clicked: _back));

    /// <summary>What the page shows without its frame: the «Aspetto» tab of the organ settings.</summary>
    public Control Body { get; }

    /// <param name="back">Back to the console, in the look chosen.</param>
    /// <param name="hasOwn">The organ has a console of its own to go back to.</param>
    /// <param name="start">The tab shown first.</param>
    /// <param name="view">The look to show and change, when not the organ's saved one (the shots).</param>
    public ThemeGalleryPage(OrganSession session, Action back, bool hasOwn, LookPart start = LookPart.Stops, OrganView? view = null)
    {
        _session = session;
        _hasOwn = hasOwn;
        _view = view ?? session.Settings.ViewFor(session.Loaded?.OrganPath);
        _ownView = view == null && session.Loaded?.OrganPath != null;

        // What the «Console» button shows; beside it the picture of the organ on the home page (11 Nov 2026).
        // Laid out as the WPF tab (19 Nov 2026, OrganLookTab): small buttons, the options, the parts and cards on the left,
        // the two previews of what is chosen on the right
        // wrapped: on a 1280 screen the last one was cut, «Orgar» (29 Dec 2026)
        var modes = new WrapPanel { Orientation = Orientation.Horizontal };
        modes.Children.Add(new TextBlock { Text = L.T("Nella console:"), FontSize = 15, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        foreach (var (mode, text) in new[] { (ConsoleMode.Original, L.T("Visuale originale dell'organo")), (ConsoleMode.Themed, L.T("Console a tema")), (ConsoleMode.Special, L.T("Temi speciali")), (ConsoleMode.Perspective, L.T("Console in prospettiva")) })
        {
            var button = Look.Chip(text, () => ChooseMode(mode));
            _modes[mode] = button;
            modes.Children.Add(button);
        }
        if (Ripieno.Player.Controls.Organ3D.Console3DBuild.Included)
        {
            // only in Ripieno built with the 3D: the 3D organ, its look and its pedalboard
            var solid = Look.Chip(L.T("Organo 3D"), () => ChooseMode(ConsoleMode.Solid3D));
            _modes[ConsoleMode.Solid3D] = solid;
            modes.Children.Add(solid);
            // its woods and pedalboards are the cards of «Organo 3D» and «Pedaliera 3D» (ConsoleLookChoices.PartsFor)
        }
        _modes[ConsoleMode.Original].IsEnabled = hasOwn;
        ToolTip.SetTip(_modes[ConsoleMode.Original], hasOwn ? L.T("Torna alla console disegnata per questo organo") : L.T("Questo organo non ha una console propria: solo a tema"));
        ToolTip.SetTip(_modes[ConsoleMode.Special], L.T("Set completi: sfondo, tastiere e pedaliera insieme, come un mobile solo. Si scelgono soltanto i registri e le loro scritte"));
        ToolTip.SetTip(_modes[ConsoleMode.Perspective], L.T("Tastiere e pedaliera disegnate dal modello 3D e viste dalla panca, scelte insieme come un kit: stesso legno per tutte e due"));
        if (view == null && session.Loaded?.OrganPath != null) modes.Children.Add(HomePicture());
        modes.Margin = new Thickness(0, 0, 0, 12);

        // wrapped: with «Scritte dei registri» the parts no longer fit one row of the left column (6 Dec 2026)
        var tabs = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var part in ConsoleLookChoices.Parts)
        {
            var tab = Look.Chip(ConsoleLookChoices.Title(part), () => Show(part));
            _tabs[part] = tab;
            tabs.Children.Add(tab);
        }
        _vertical = Look.Chip(L.T("Registri in verticale"), () => SetOrientation(StopOrientation.Vertical));
        _horizontal = Look.Chip(L.T("Registri in orizzontale"), () => SetOrientation(StopOrientation.Horizontal));
        _keyboards = Look.Chip(L.T("Mostra le tastiere nella console"), () =>
        {
            ConsoleLookChoices.ChooseKeyboards(!_view.ConsoleKeyboards, _session.Settings, _view);
            _view.Themed = true;
            Refresh();
        });
        // the first letter of every stop in red (6 Dec 2026, user: «mi piaceva anche quando mettevi la prima lettera rossa»)
        _redInitial = Look.Chip(L.T("Prima lettera rossa"), () =>
        {
            _view.RedInitial = !ConsoleLook.Of(_view, _themes).Drawn.HasRedInitial;
            _view.Themed = true;
            _session.Settings.Save();
            Refresh();
        });
        ToolTip.SetTip(_redInitial, L.T("La prima lettera del nome di ogni registro in rosso, come sui cartellini scritti a mano"));
        // the stops moved by hand, two of one keyboard at a time, full screen (19 Dec 2026, StopArrangeBox)
        _arrange = Look.Chip(L.T("Disposizione registri"), Arrange);
        ToolTip.SetTip(_arrange, L.T("Sposta i registri a mano sulla console a schermo intero: tocchi due registri della stessa tastiera e si scambiano"));
        _stopOptions.Children.AddRange([_vertical, _horizontal, _keyboards, _redInitial, _arrange]);
        _stopOptions.Spacing = 0;
        _stopOptions.Margin = new Thickness(0, 0, 0, 12);
        _themeOnly.FontSize = 13;
        _themeOnly.Margin = new Thickness(0, 0, 0, 8);

        // Left: the parts and the cards of the one shown
        var choices = new DockPanel();
        DockPanel.SetDock(tabs, Dock.Top);
        choices.Children.Add(tabs);
        choices.Children.Add(new ScrollViewer { Content = _cards, AllowAutoHide = false, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        _choices = choices;

        // Right: the console with everything chosen, one preview (30 Nov 2026, user: «basta l'anteprima della console con le
        // scelte, quella sotto non serve»: the keyboards seen alone are gone)
        var previews = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        _consoleHead = PreviewHead(L.T("Anteprima: la console con le tue scelte"), 0);
        previews.Children.Add(_consoleHead);
        previews.Children.Add(PreviewFrame(_consolePreview, 1));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,24,1.25*") };
        grid.Children.Add(choices);
        Grid.SetColumn(previews, 2);
        grid.Children.Add(previews);

        var body = new DockPanel { Margin = new Thickness(24, 12) };
        foreach (var part in new Control[] { modes, _themeOnly, _stopOptions })
        {
            DockPanel.SetDock(part, Dock.Top);
            body.Children.Add(part);
        }
        body.Children.Add(grid);
        Body = body;
        _back = back;
        Show(start);
    }

    /// <summary>«Nella pagina iniziale mostra l'anteprima della console come l'ho usata l'ultima volta»: a choice of this organ, saved at once.</summary>
    private Control HomePicture()
    {
        var check = new CheckBox
        {
            Content = new TextBlock { Text = L.T("Nella pagina iniziale mostra l'anteprima della console come l'ho usata l'ultima volta"), FontSize = 14 },
            IsChecked = _view.HomeShowsLastUse ?? _session.Settings.HomeShowsLastUse, Foreground = Look.Ink, MinHeight = 0,
            Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(check, L.T("La piccola immagine dell'organo nella pagina iniziale. Spenta (consigliato): la grafica originale dell'organo, come la disegna il suo file. Accesa: l'organo come l'hai lasciato, con il tema, le tastiere e i colori che hai scelto. Se manca l'immagine richiesta si vede l'altra; si crea suonandolo."));
        check.IsCheckedChanged += (_, _) =>
        {
            _view.HomeShowsLastUse = check.IsChecked == true;
            _session.Settings.Save();
        };
        return check;
    }

    private bool _waiting3D;

    /// <summary>
    /// «Sto preparando l'organo 3D» with a bar while the 3D previews are drawn (26 Nov 2026, user: «sta diversi secondi e non
    /// si capisce, fa una piccola form con la barra di progressione»). Closes by itself; the button only stops the waiting.
    /// </summary>
    private async void ShowMaking3D()
    {
        if (_waiting3D || !Ripieno.Player.Controls.Organ3D.PictureConsoleView.Busy || TopLevel.GetTopLevel(_consolePreview) is not Window owner) return;
        _waiting3D = true;
        try
        {
            await TouchChoice.Wait(owner, L.T("Sto preparando l'organo 3D"), () => Ripieno.Player.Controls.Organ3D.PictureConsoleView.Fraction,
                Ripieno.Player.Controls.Organ3D.PictureConsoleView.AllMade(), L.T("Non aspettare"),
                () => L.T("Disegno l'organo e la consolle con le tue scelte: la prima volta ci vuole qualche secondo, poi resta pronto."));
        }
        finally
        {
            _waiting3D = false;
        }
    }

    private void ChooseMode(ConsoleMode mode)
    {
        ConsoleLookChoices.ChooseMode(mode, _session.Settings, _view, _hasOwn);
        Refresh();
    }

    /// <summary>«Disposizione registri»: the console of the look chosen full screen to swap its stops, then drawn again here.</summary>
    private async void Arrange()
    {
        if (TopLevel.GetTopLevel(_consolePreview) is not Window owner || _session.Organ == null) return;
        await StopArrangeBox.Show(owner, _session, _view, ConsoleLook.Of(_view, _themes));
        Refresh();
    }

    private void SetOrientation(StopOrientation orientation)
    {
        ConsoleLookChoices.ChooseOrientation(orientation, _session.Settings, _view);
        _view.Themed = true;
        Refresh();
    }

    /// <summary>The pictures of one part, the tab lit and the options of the stops shown with them.</summary>
    private void Show(LookPart part)
    {
        _part = part;
        Refresh();
    }

    private int _readyTicket;

    /// <summary>
    /// Everything drawn again after a choice, once the backgrounds about to be drawn are ready (<see cref="GroundsReady"/>:
    /// a bar «Sto caricando gli sfondi» the first time): every one under «Sfondo», else the one of the console preview.
    /// Not on a screen yet (the page being built): when it gets there.
    /// </summary>
    private async void Refresh()
    {
        // a part that does nothing in this mode (the drawn keyboards with the 3D organ) is not shown: the first one that does
        var parts = ConsoleLookChoices.PartsFor(ConsoleLookChoices.ModeOf(_view, _hasOwn));
        if (!parts.Contains(_part)) _part = parts[0];
        if (TopLevel.GetTopLevel(_consolePreview) is not Window owner)
        {
            _consolePreview.AttachedToVisualTree -= RefreshWhenShown;
            _consolePreview.AttachedToVisualTree += RefreshWhenShown;
            return;
        }
        int ticket = ++_readyTicket;
        var ground = ConsoleLook.Of(_view, _themes).Drawn;
        var needed = _part == LookPart.Ground ? ConsoleLook.Grounds(_themes).Append(ground) : [ground];
        await GroundsReady.For(owner, needed);
        if (ticket == _readyTicket) Draw();   // another choice since: that one draws
    }

    private void RefreshWhenShown(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _consolePreview.AttachedToVisualTree -= RefreshWhenShown;
        Refresh();
    }

    /// <summary>The pictures show each choice together with the others.</summary>
    private void Draw()
    {
        var mode = ConsoleLookChoices.ModeOf(_view, _hasOwn);
        bool kit = ConsoleKit.IsOn(_view);
        foreach (var (each, button) in _modes) Look.ChipLit(button, each == mode);
        bool solid = mode == ConsoleMode.Solid3D, special = mode == ConsoleMode.Special;
        var parts = ConsoleLookChoices.PartsFor(mode);
        foreach (var (part, tab) in _tabs)
        {
            Look.ChipLit(tab, part == _part);
            tab.Content = ConsoleLookChoices.Title(part, kit, solid, special);
            tab.IsVisible = parts.Contains(part);
        }
        // orientation and «Mostra le tastiere» are the flat console's: the 3D has its jambs upright and its own keyboards
        _stopOptions.IsVisible = !solid;
        // With the original view the theme's choices stay at hand (a touch on one turns the theme on), dimmed and marked
        bool original = mode == ConsoleMode.Original;
        _themeOnly.IsVisible = original;
        _choices.Opacity = _stopOptions.Opacity = original ? 0.5 : 1;

        var look = ConsoleLook.Of(_view, _themes);
        Look.ChipLit(_vertical, look.Orientation == StopOrientation.Vertical);
        Look.ChipLit(_horizontal, look.Orientation == StopOrientation.Horizontal);
        Look.ChipLit(_keyboards, look.ShowKeyboards);
        Look.ChipLit(_redInitial, look.Drawn.HasRedInitial);
        // only on the drawn stops of the themed console (not the list, not the organ's own)
        _arrange.IsVisible = _ownView && !original && look.Theme.Style != PieceStyle.List;
        Look.ChipLit(_arrange, _view.StopOrders != null);
        // The two previews (WPF RefreshShots): the console as the «Console» button will show it, the keyboards with the pedalboard
        _consoleHead.Text = original ? L.T("Anteprima: la console originale dell'organo")
            : solid ? L.T("Anteprima: l'organo 3D (registri e sfondo scelti qui stanno sui fianchi, con «Registri ai lati» nella console)")
            : L.T("Anteprima: la console con le tue scelte");
        Dispatcher.UIThread.Post(() =>
        {
            if (_session.Organ == null || TopLevel.GetTopLevel(_consolePreview) == null) return;
            if (solid)
            {
                // the 3D organ as the «Console» button will show it: pictures drawn by the 3D, made once and then kept
                var (organ3D, _) = Ripieno.Player.Controls.Organ3D.Console3DPage.Previews(_session, _view);
                _consolePreview.Child = organ3D;
                // pictures not made before are drawn in the background: once laid out, a box with a bar says so
                Dispatcher.UIThread.Post(ShowMaking3D, DispatcherPriority.Background);
                return;
            }
            Control console = original && _hasOwn ? ConsolePage.Create(_session).View
                : look.Theme.Style == PieceStyle.List ? ConsolePage.List(_session, _hasOwn).View
                : new Ripieno.Player.Controls.ThemedConsole(_session, look.Drawn, look.Orientation) { ShowKeyboards = look.ShowKeyboards, KeyLook = look.Keys, Pedals = look.Pedals };
            _consolePreview.Child = Look.Miniature(console);
        }, DispatcherPriority.Background);

        int generation = ++_generation;
        string selected = ConsoleLookChoices.Selected(_part, _view, _themes);
        _cards.Children.Clear();
        foreach (var choice in ConsoleLookChoices.Of(_part, _themes, kit, solid, special))
        {
            // The 3D organ's woods and pedalboards: pictures drawn by the 3D, made once and kept (a bar the first time)
            if (solid && _part is LookPart.Keys or LookPart.Pedals)
            {
                var shot = Ripieno.Player.Controls.Organ3D.Console3DPage.Card(_session,
                    _part == LookPart.Keys ? choice.Name : _view.Look3DName ?? _view.KeyboardThemeName,
                    _part == LookPart.Pedals ? choice.Name : _view.Pedals3DName, wholeOrgan: _part == LookPart.Keys);
                _cards.Children.Add(Card(choice, new Border { Width = CardWidth, Height = CardWidth * ShotHeight / ShotWidth, Background = Look.GroundDeep, Child = shot },
                    choice.Name == selected));
                continue;
            }
            // As the WPF cards: one stop, one background, one pedalboard drawn small; keyboards and kits pictured whole
            if (Sample(_part, choice.Name, kit, look) is { } sample)
            {
                _cards.Children.Add(Card(choice, sample, choice.Name == selected));
                continue;
            }
            var picture = new Border { Width = CardWidth, Height = CardWidth * ShotHeight / ShotWidth, Background = Look.GroundDeep };
            _cards.Children.Add(Card(choice, picture, choice.Name == selected));
            var part = _part;
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;   // another tab or choice since: these pictures are not wanted
                // the page left (Esc, «Torna») and maybe the organ closed before this picture's turn: nothing to draw
                if (_session.Organ == null || TopLevel.GetTopLevel(picture) == null) return;
                picture.Child = Look.Miniature(Preview(part, choice.Name, look, kit));
            }, DispatcherPriority.Background);
        }
        // after the special sets: one more from a .ripienoTema file (13 Dec 2026, ThemeImport)
        if (special && _part == LookPart.Keys)
        {
            var import = Look.Button(L.T("Importa tema speciale…"), clicked: ImportSpecial);
            import.Width = CardWidth;
            import.Height = CardWidth * ShotHeight / ShotWidth;
            import.Margin = new Thickness(6);
            ToolTip.SetTip(import, L.T("Aggiunge un tema speciale da un file .ripienoTema (sfondo, tastiere, pedaliera e registri in un file solo)"));
            _cards.Children.Add(import);
        }
    }

    /// <summary>«Importa tema speciale…»: a .ripienoTema chosen, put among the user's themes and shown on this organ.</summary>
    private async void ImportSpecial()
    {
        var owner = TopLevel.GetTopLevel(_cards) as Window;
        if (await TouchFilePicker.Open(owner, new PickRequest(L.T("Importa tema speciale"), PickMode.Open, [ThemeImport.Extension])) is not { } file) return;
        ThemeImport.Imported done;
        try
        {
            done = ThemeImport.Import(file);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            await TouchChoice.Tell(owner, L.T("Tema non importato"), ex.Message);
            return;
        }
        _themes = ConsoleTheme.All();   // the set may bring stops of its own
        ConsoleLookChoices.Choose(LookPart.Keys, done.Name, _session.Settings, _view, _themes);
        Refresh();
        string said = L.F("«{0}» è tra i temi speciali e ora è sulla console di questo organo.", done.Name);
        if (done.StopsOf != null) said += " " + L.F("I suoi registri sono uguali a quelli di «{0}»: usa quelli, senza farne un doppione.", done.StopsOf);
        await TouchChoice.Tell(owner, L.T("Tema importato"), said);
    }

    private Button Card(LookChoice choice, Control picture, bool selected)
    {
        // As the WPF card: the picture, the name in 12 under it, a brass frame of 3 on the one in use
        var content = new StackPanel();
        content.Children.Add(picture);
        content.Children.Add(new TextBlock { Text = L.T(choice.Name), FontSize = 12, Foreground = Look.Ink, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = CardWidth });
        var card = Look.Classic(content, clicked: () =>
        {
            ConsoleLookChoices.Choose(_part, choice.Name, _session.Settings, _view, _themes);
            Refresh();
        });
        ToolTip.SetTip(card, choice.Description.Length > 0 ? L.T(choice.Name) + " — " + choice.Description : L.T(choice.Name));
        card.Padding = new Thickness(8);
        card.Margin = new Thickness(0, 0, 10, 10);
        card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        card.VerticalContentAlignment = VerticalAlignment.Top;
        card.Background = selected ? Look.PanelHi : Look.Panel;
        card.BorderBrush = selected ? Look.Brass : Look.Line;
        card.BorderThickness = new Thickness(selected ? 3 : 1);
        card.Resources["ButtonBorderBrushPointerOver"] = selected ? Look.Brass : Look.Line;
        return card;
    }

    /// <summary>The small drawn sample of a choice (WPF LookSamples), or null when the card shows a whole view.</summary>
    private Control? Sample(LookPart part, string name, bool kit, ConsoleLook look)
    {
        switch (part)
        {
            case LookPart.Stops when _themes.FirstOrDefault(t => t.Name == name) is { } theme:
                return new Ripieno.Player.Controls.StopSample(theme) { Width = 190, Height = 110 };
            case LookPart.Lettering:
                return new Ripieno.Player.Controls.StopSample(Lettered(ConsoleLook.Mixed(look.Theme, look.Ground), part, name)) { Width = 190, Height = 110 };
            case LookPart.Ground:
                var ground = ConsoleLook.Grounds(_themes).FirstOrDefault(t => t.Name == name) ?? (look.Theme.Style == PieceStyle.List ? ConsoleTheme.BuiltIn[0] : look.Theme);
                return new Ripieno.Player.Controls.GroundSample(ground) { Width = 190, Height = 110 };
            case LookPart.Pedals:
                var pedal = _session.Organ is { } organ && organ.Odf.HasPedals ? organ.Manuals[0] : null;
                var pedals = kit ? PedalboardTheme.ForKit(ConsoleKit.NameOf(_view), name) : PedalboardTheme.NamedFlat(name);
                return new Ripieno.Player.Controls.PedalSample(pedal, look.Keys, pedals) { Width = 224, Height = 126 };
            default:
                return null;
        }
    }

    /// <summary>A theme lettered as chosen for the organ, or with the lettering of the card when the card is one of «Scritte».</summary>
    private ConsoleTheme Lettered(ConsoleTheme theme, LookPart part, string name) =>
        theme.WithLettering(part != LookPart.Lettering ? _view.StopLettering : name == ConsoleLookChoices.OwnLettering ? null : name, _view.RedInitial);

    /// <summary>The organ as the console would show it with this choice and the others as they are.</summary>
    private Control Preview(LookPart part, string name, ConsoleLook look, bool kit)
    {
        var keys = look.Keys;
        var pedals = look.Pedals;
        switch (part)
        {
            // A special set: the whole console in it, with the stops chosen
            case LookPart.Keys when SpecialSet.IsOn(_view) && SpecialSet.Named(name) is { } set:
                return new Ripieno.Player.Controls.ThemedConsole(_session, Lettered(ConsoleLook.Mixed(look.Theme, set.Ground), part, name), look.Orientation)
                    { ShowKeyboards = true, KeyLook = set.Keys, Pedals = set.Pedals };
            // A kit is seen in the console, under the stops: the perspective is drawn there (not in the keyboards from above)
            case LookPart.Keys when kit:
                keys = KeyboardTheme.Kit(name);
                pedals = PedalboardTheme.ForKit(name, _view.KitPedalShape);
                break;
            case LookPart.Pedals when kit:
                pedals = PedalboardTheme.ForKit(ConsoleKit.NameOf(_view), name);
                break;
            // The keyboards seen from above, as the WPF gallery shows them
            case LookPart.Keys:
                return new Controls.KeyboardsView(_session, KeyboardTheme.NamedFlat(name), PedalboardTheme.NamedFlat(_view.PedalboardThemeName));
            case LookPart.Pedals:
                return new Controls.KeyboardsView(_session, KeyboardTheme.NamedFlat(_view.KeyboardThemeName), PedalboardTheme.NamedFlat(name));
        }
        var stops = part == LookPart.Stops ? _themes.First(t => t.Name == name) : look.Theme;
        var ground = part == LookPart.Ground ? ConsoleLook.Grounds(_themes).FirstOrDefault(t => t.Name == name) : look.Ground;
        if (stops.Style == PieceStyle.List)
            return ConsolePage.List(_session, _hasOwn).View;
        return new Ripieno.Player.Controls.ThemedConsole(_session, Lettered(ConsoleLook.Mixed(stops, ground), part, name), look.Orientation)
            { ShowKeyboards = look.ShowKeyboards || kit && part is LookPart.Keys or LookPart.Pedals, KeyLook = keys, Pedals = pedals };
    }
}
