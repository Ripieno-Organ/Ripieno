using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Liturgia», the virtual organist (the WPF OrganistPage, 1 Nov 2026): the repertoire of the Mass on the left, the music
/// stand on the right. Every moment is one row of touch size (tick, moment, canto, stanzas and length, «Scegli canto…»);
/// touching a row puts the canto on the stand: the score, the stanza sung, what is set for it (stanzas to sing as chips,
/// reduction, how many times), progress, speed, and the big buttons that drive the organist. What the page knows and
/// decides is <see cref="OrganistStand"/>, the same source as the WPF page; this file only lays it out. On a screen
/// standing up the stand goes under the repertoire.
/// </summary>
internal sealed class LiturgyPage
{
    private const double Touch = 44;   // every button of the page (as the WPF page)
    private const double TapSlack = 10;   // how far a finger may slip and still be a tap on a row, not a scroll

    private readonly OrganSession _session;
    private readonly OrganistStand _model;
    private readonly Grid _body = new();
    private readonly ComboBox _repertoires = Repertoires();
    private readonly StackPanel _rows = new();
    private readonly WrapPanel _itemBar = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ContentControl _score = new();   // the shared scrolling score, a fresh view per hymn
    private readonly TextBlock _standMoment = Line(14, Look.Muted), _standTitle = Line(24, Look.Ink, Look.Display), _standVerse = Line(26, Look.Brass, Look.Display),
        _standState = Line(14, Look.Muted);
    // The line of the stanza sung (WPF _stanza): kept empty as in the WPF page, it holds its place under the state
    private readonly TextBlock _stanza = new() { FontSize = 15, FontFamily = Look.Body, Foreground = Look.Ink, TextAlignment = TextAlignment.Center, LineHeight = 20, MinHeight = 20, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ProgressBar _progress = new() { Height = 8, MinHeight = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 0, 0, 14), Foreground = Look.Brass, Background = Look.PanelHi, CornerRadius = new CornerRadius(0) };
    private readonly TextBlock _speedText = new() { Width = 64, FontSize = 18, FontFamily = Look.Body, Foreground = Look.Ink, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _intone, _start, _more, _last, _continue, _close, _stop, _regs, _alarm;
    private readonly Dictionary<RepertoireItem, TextBlock> _lengths = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private Control _repertoireColumn = null!, _standColumn = null!;
    private Border? _onStandRow;
    private bool _filling, _tall;
    // Under the repertoire while it is held by the canto playing (review #2): its place is always kept, nothing moves
    private readonly TextBlock _heldHint = new() { Text = OrganistStand.HeldHint, FontSize = 13, FontFamily = Look.Body, Foreground = Look.Muted, Height = 18, Opacity = 0, Margin = new Thickness(0, 2, 0, 0) };

    /// <summary>The page with its buttons at the bottom («Prove», back to the console).</summary>
    public Control View { get; }

    /// <summary>Opens «Canti» on a moment; null while «Canti» is not on Avalonia (the picker then does not offer it).</summary>
    public Action<string>? OpenCanti { get; set; }

    /// <param name="sample">A repertoire shown without reading or writing files (the shots); null = the saved ones.</param>
    public LiturgyPage(OrganSession session, Button[] buttons, Repertoire? sample = null)
    {
        _session = session;
        _model = new OrganistStand(session, sample);
        _intone = Big(OrganistStand.IntoneButton, primary: true, () => _ = Go(_model.Intone));
        _start = Big(OrganistStand.StartButton, false, () => _ = Go(_model.StartWithoutIntro));
        _more = Big(OrganistStand.MoreButton, false, _session.HymnOneMoreVerse);
        _last = Big(OrganistStand.LastButton, false, _session.HymnLastVerse);
        _continue = Big(OrganistStand.ContinueButton, false, () => _ = Go(_session.ContinueHymn));
        _close = Big(OrganistStand.CloseButton, false, _session.CloseHymnWithCadence);
        _stop = Big(OrganistStand.StopButton, false, () => { _model.StopNow(); ShowStand(); ReloadIfDone(); });
        _regs = Big(OrganistStand.RegistersButton, false, () => _ = Memorize());
        // The alarm: red, alone in the top right corner of the stand, shown only while the organist plays
        _alarm = Look.Classic(OrganistStand.AlarmButton.Text, clicked: () => _ = Alarm());
        _alarm.MinHeight = Touch;
        _alarm.FontWeight = FontWeight.SemiBold;
        _alarm.Foreground = Brushes.White;
        _alarm.Background = Look.Danger;
        _alarm.Resources["ButtonBackgroundPointerOver"] = _alarm.Resources["ButtonBackgroundPressed"] = Look.Danger;
        _alarm.Resources["ButtonForegroundPointerOver"] = _alarm.Resources["ButtonForegroundPressed"] = Brushes.White;
        _alarm.HorizontalAlignment = HorizontalAlignment.Right;
        _alarm.VerticalAlignment = VerticalAlignment.Top;
        ToolTip.SetTip(_alarm, OrganistStand.AlarmButton.Tip);
        _stop.BorderBrush = Look.Danger;
        _stop.BorderThickness = new Thickness(2);
        _stop.Resources["ButtonBorderBrushPointerOver"] = _stop.Resources["ButtonBorderBrushPressed"] = _stop.Resources["ButtonBorderBrushDisabled"] = Look.Danger;
        if (_stop.Content is TextBlock stopText) stopText.Foreground = Look.Danger;
        _body.Children.Add(_repertoireColumn = RepertoireColumn());
        _body.Children.Add(_standColumn = StandColumn());
        Arrange(tall: false);
        // A narrow screen (a touch screen standing up) puts the stand under the repertoire (WPF: under 1150 wide)
        _body.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.BoundsProperty && _body.Bounds.Width > 0 && _body.Bounds.Width < NarrowWidth != _tall) Arrange(!_tall);
        };
        View = buttons.Length == 0 ? _body : Look.Page(null, _body, buttons);
        _timer.Tick += (_, _) => ShowStand();
        // Listening only while shown: a page left alone costs nothing and keeps no handler on the session
        View.AttachedToVisualTree += (_, _) => { _session.HymnChanged += OnHymnChanged; _timer.Start(); ShowStand(); ReloadIfDone(); };
        View.DetachedFromVisualTree += (_, _) => { _session.HymnChanged -= OnHymnChanged; _timer.Stop(); };
        FillRepertoires(_model.Last);
    }

    private Window? Owner => TopLevel.GetTopLevel(View) as Window;

    private const double NarrowWidth = 1150;

    /// <summary>The WPF combo box of the repertoires: light, 44 high.</summary>
    private static ComboBox Repertoires()
    {
        var combo = Look.ClassicCombo(double.NaN, 44);
        combo.MinWidth = 150;
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        return combo;
    }

    private static Button Toggle(object content, bool on, Action? clicked) => BarToggle.Make(content, on, clicked);

    private void Arrange(bool tall)
    {
        _tall = tall;
        _body.ColumnDefinitions = new ColumnDefinitions(tall ? "*" : "10*,9*");
        _body.RowDefinitions = new RowDefinitions(tall ? "9*,10*" : "*");
        Grid.SetColumn(_standColumn, tall ? 0 : 1);
        Grid.SetRow(_standColumn, tall ? 1 : 0);
        if (_standColumn is Border border) border.BorderThickness = tall ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
    }

    private static TextBlock Line(double size, IBrush brush, FontFamily? family = null) => new()
    {
        FontSize = size, Foreground = brush, FontFamily = family ?? Look.Body, TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    // ------------------------------------------------------------------ repertoire column

    private Control RepertoireColumn()
    {
        // The label, the repertoire (takes what is left), «Momenti…» and «Repertorio…» (new, rename, delete): one row
        var moments = Look.Classic(L.T("Momenti…"), clicked: () => _ = EditMoments());
        ToolTip.SetTip(moments, L.T("Aggiungi, sposta o togli i momenti di questo repertorio (Salmo, Tuo è il regno, Sequenza, un secondo canto di comunione…)"));
        var manage = Look.Classic(L.T("Repertorio…"), clicked: () => _ = ManageRepertoire());
        ToolTip.SetTip(manage, L.T("Un repertorio nuovo, rinominare o togliere questo"));
        moments.Margin = manage.Margin = new Thickness(8, 0, 0, 0);
        moments.MinHeight = manage.MinHeight = Touch;
        ToolTip.SetTip(_repertoires, L.T("Il repertorio: i canti di una domenica o di un tipo di celebrazione"));
        _repertoires.SelectionChanged += (_, _) => { if (!_filling && _repertoires.SelectedItem is string name) OpenRepertoire(name); };
        var label = new TextBlock { Text = L.T("Repertorio"), FontSize = 20, FontFamily = Look.Display, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 4) };
        Grid.SetRow(_heldHint, 1);
        Grid.SetColumn(_heldHint, 1);
        Grid.SetColumnSpan(_heldHint, 3);
        head.Children.Add(_heldHint);
        head.Children.Add(label);
        Grid.SetColumn(_repertoires, 1);
        head.Children.Add(_repertoires);
        Grid.SetColumn(moments, 2);
        head.Children.Add(moments);
        Grid.SetColumn(manage, 3);
        head.Children.Add(manage);
        // A celebration longer than the screen scrolls under the finger instead of squeezing its rows (17 Nov 2026, user)
        var list = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, AllowAutoHide = false };
        ToolTip.SetTip(list, OrganistStand.ListTip);
        var column = new DockPanel { Margin = new Thickness(20, 16, 14, 12) };
        DockPanel.SetDock(head, Dock.Top);
        column.Children.Add(head);
        column.Children.Add(list);
        return column;
    }

    /// <summary>«Repertorio…»: a new one, rename or delete this one.</summary>
    private async Task ManageRepertoire()
    {
        // New, rename and delete all open the repertoire again and so empty the stand: not while the canto plays (review #2)
        if (_model.Holding)
        {
            await TouchChoice.Tell(Owner, OrganistStand.HeldTitle, OrganistStand.HeldMessage);
            return;
        }
        switch (await TouchChoice.Ask(Owner, L.T("Repertorio"), _model.ManageMessage, OrganistStand.ManageAnswers))
        {
            case 0:
                if (await CelebrationBox.Ask(Owner) is not { } celebration) return;
                string? typed = await TouchText.Ask(Owner, OrganistStand.NewTitle, OrganistStand.NewMessage(celebration), OrganistStand.Suggested(celebration));
                if (OrganistStand.TakenMessage(typed) is { } taken) { await TouchChoice.Tell(Owner, OrganistStand.NewTitle, taken); return; }
                if (_model.Create(typed, celebration) is { } made) FillRepertoires(made);
                break;
            case 1:
                string? other = await TouchText.Ask(Owner, OrganistStand.RenameTitle, OrganistStand.RenameMessage, _model.Repertoire.Name);
                if (OrganistStand.TakenMessage(other, except: _model.Repertoire.Name) is { } used) { await TouchChoice.Tell(Owner, OrganistStand.RenameTitle, used); return; }
                if (_model.Rename(other) is { } renamed) FillRepertoires(renamed);
                break;
            case 2:
                if (await TouchChoice.Ask(Owner, OrganistStand.DeleteTitle, _model.DeleteMessage, OrganistStand.DeleteAnswers) != OrganistStand.DeleteYes || _model.Holding) return;
                _model.Delete();
                FillRepertoires(null);
                break;
        }
    }

    private async Task EditMoments()
    {
        // The moment of the canto playing keeps its ✕ refused while it plays (review #2)
        if (Owner is not { } owner || !await MomentsBox.Edit(owner, _model.Repertoire, () => _model.Holding ? _model.OnStand : null)) return;
        if (_model.MomentsChanged()) _onStandRow = null;
        BuildRows();
        ShowStand();
    }

    /// <summary>The repertoire just opened could not be read: said once the page is up.</summary>
    private void TellUnread()
    {
        if (_model.UnreadMessage is { } message) Dispatcher.UIThread.Post(() => _ = TouchChoice.Tell(Owner, L.T("Repertorio"), message), DispatcherPriority.Background);
    }

    private void FillRepertoires(string? select)
    {
        _filling = true;
        var (names, chosen) = _model.Fill(select);
        TellUnread();
        _repertoires.ItemsSource = names;
        _repertoires.SelectedItem = chosen;
        _filling = false;
        Opened();
    }

    private void OpenRepertoire(string name)
    {
        // The combo is off while the canto plays; a choice that slips through goes back and is told why (review #2)
        if (_model.Holding)
        {
            _filling = true;
            _repertoires.SelectedItem = _model.Repertoire.Name;
            _filling = false;
            _ = TouchChoice.Tell(Owner, OrganistStand.HeldTitle, OrganistStand.HeldMessage);
            return;
        }
        _model.Open(name);
        Opened();
    }

    private void Opened()
    {
        _onStandRow = null;
        _itemBar.Children.Clear();
        BuildRows();
        ShowStand();
    }

    private void BuildRows()
    {
        _rows.Children.Clear();
        _lengths.Clear();
        foreach (var item in _model.Repertoire.Items) _rows.Children.Add(Row(item));
        if (_model.OnStand is { } onStand) FillItemBar(onStand);
    }

    /// <summary>One moment, one row of touch size (as the WPF page): the moment (with its tick), the canto, stanzas and length, «Scegli canto…».</summary>
    private Border Row(RepertoireItem item)
    {
        var look = _model.Row(item);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*,Auto,Auto"), MinHeight = Touch };
        var moment = new DockPanel { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (look.Has)
        {
            // 11 Nov 2026, user: a piece sung or played is ticked and cannot be started again unless the tick is taken off
            var tick = Toggle(look.Tick, look.Done, () => { _model.ToggleDone(item); BuildRows(); ShowStand(); });
            tick.Width = Touch;
            tick.MinHeight = Touch;
            tick.Padding = new Thickness(0);
            tick.FontSize = 16;
            tick.Margin = new Thickness(0, 0, 8, 0);
            ToolTip.SetTip(tick, look.TickTip);
            DockPanel.SetDock(tick, Dock.Left);
            moment.Children.Add(tick);
        }
        var momentName = new TextBlock
        {
            Text = look.Moment, FontSize = 17, FontFamily = Look.Body, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
        };
        ToolTip.SetTip(momentName, look.Moment);
        moment.Children.Add(momentName);
        grid.Children.Add(moment);
        var title = new TextBlock
        {
            Text = look.Title, FontSize = 16, FontFamily = Look.Body, Foreground = look.Has ? Look.Ink : Look.Muted, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 8, 0),
        };
        if (look.TitleTip.Length > 0) ToolTip.SetTip(title, look.TitleTip);
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        if (look.Has)
        {
            var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var info = new TextBlock { Text = look.Info, FontSize = 14, FontFamily = Look.Body, Foreground = look.InfoWarns ? Look.Danger : Look.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            ToolTip.SetTip(info, look.InfoTip);
            side.Children.Add(info);
            // 10 Nov 2026, user: how long each canto lasts, the real time (stanzas chosen, speed saved)
            var length = new TextBlock { FontSize = 15, FontFamily = Look.Body, Foreground = Look.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            ToolTip.SetTip(length, OrganistStand.LengthTip);
            side.Children.Add(length);
            Grid.SetColumn(side, 2);
            grid.Children.Add(side);
            _lengths[item] = length;
            ShowLength(item);
        }
        var choose = Look.Classic(look.Choose, clicked: () => _ = ChooseFile(item));
        choose.MinWidth = 120;
        choose.MinHeight = Touch;
        choose.Margin = new Thickness(0, 4, 6, 4);
        ToolTip.SetTip(choose, OrganistStand.ChooseTip);
        Grid.SetColumn(choose, 3);
        grid.Children.Add(choose);
        var row = new Border
        {
            Child = grid, CornerRadius = new CornerRadius(8), Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 6), Tag = item, Cursor = look.Has ? new Cursor(StandardCursorType.Hand) : null,
        };
        // the buttons of the row take their own touches (handled), the rest of the row puts the canto on the stand
        // Only a real tap: finger down and up on the row without moving. A finger that ended a scroll over a row replaced
        // the canto prepared on the stand (19 Dec 2026, review #9)
        if (look.Has)
        {
            Point? down = null;
            row.PointerPressed += (_, e) => down = e.GetPosition(null);
            row.PointerReleased += (_, e) =>
            {
                var from = down;
                down = null;
                if (e.Handled || from is not { } start) return;
                var end = e.GetPosition(null);
                if (Math.Abs(end.X - start.X) <= TapSlack && Math.Abs(end.Y - start.Y) <= TapSlack) _ = PutOnStand(item, row);
            };
        }
        if (look.Done) grid.Opacity = 0.55;   // played: still readable, clearly behind the others
        if (ReferenceEquals(item, _model.OnStand)) { _onStandRow = row; Highlight(row, true); _score.Content ??= new Ripieno.Player.Controls.ScoreView(_session); }
        return row;
    }

    private async void ShowLength(RepertoireItem item)
    {
        if (!_lengths.TryGetValue(item, out var text)) return;
        string length = await OrganistStand.LengthOf(item);
        text.Text = length;
    }

    private static void Highlight(Border row, bool on)
    {
        row.BorderBrush = on ? Look.Brass : Look.Line;
        row.BorderThickness = new Thickness(on ? 2 : 1);
        row.Background = on ? Look.PanelHi : Look.Panel;
    }

    /// <summary>«Scegli canto…»: only the confirmed cantos of the moment (6 Nov 2026, user decision).</summary>
    private async Task ChooseFile(RepertoireItem item)
    {
        // The canto under way keeps its file: the stand would show the new title over the old music, and the tick at the
        // end would go to a canto never played (19 Dec 2026)
        if (_model.Holding && ReferenceEquals(item, _model.OnStand))
        {
            await TouchChoice.Tell(Owner, OrganistStand.HeldTitle, OrganistStand.HeldCantoMessage);
            return;
        }
        if (!_model.HasArchive)
        {
            var answers = OpenCanti != null ? OrganistStand.NoArchiveAnswers : [L.T("Va bene")];
            if (await TouchChoice.Ask(Owner, OrganistStand.NoArchiveTitle, OrganistStand.NoArchiveMessage, answers) == 0) OpenCanti?.Invoke(item.Moment);
            return;
        }
        // The archive read off the screen's thread, «Leggo l'archivio dei canti…» when it lasts (21 Dec 2026)
        IReadOnlyList<CantoEntry> cantos = [];
        await TouchChoice.WhileBusy(Owner, WaitTexts.ReadingArchive, _ => cantos = _model.CantosFor(item));
        var choice = await CantoPickerBox.Ask(Owner, item.Moment, cantos, item.Path, _model.Repertoire.Name, OpenCanti != null, _session.Settings);
        if (choice.OpenCanti) { OpenCanti?.Invoke(item.Moment); return; }
        if (choice.Path is not { } chosen) return;
        bool onStand = _model.Chose(item, chosen);
        BuildRows();
        // The canto on the stand is the one just changed: load the new file, or Play would still play the old one
        if (onStand && RowOf(item) is { } row) await PutOnStand(item, row);
    }

    /// <summary>Puts a canto of the repertoire on the stand as a touch on its row does (the shots).</summary>
    internal void Stand(RepertoireItem item)
    {
        if (RowOf(item) is { } row) Place(item, row, _model.Read(item));
    }

    private Border? RowOf(RepertoireItem item) => _rows.Children.OfType<Border>().FirstOrDefault(b => ReferenceEquals(b.Tag, item));

    // ------------------------------------------------------------------ the stand

    private Control StandColumn()
    {
        _standVerse.Margin = new Thickness(0, 6, 0, 2);
        _standState.Margin = new Thickness(0, 0, 0, 8);
        var text = new StackPanel { Children = { _standMoment, _standTitle, _standVerse, _standState, _itemBar, _stanza, _progress, SpeedBar() } };
        // Two rows of four buttons: starting on top, course corrections below
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        // «Ferma ora» last and red, away from «Chiudi con cadenza» (19 Dec 2026, review #3)
        Button[] order = [_intone, _start, _more, _last, _continue, _close, _regs, _stop];
        for (int i = 0; i < order.Length; i++)
        {
            Grid.SetRow(order[i], i / 4);
            Grid.SetColumn(order[i], i % 4);
            order[i].Margin = new Thickness(i % 4 == 0 ? 0 : 3, 0, i % 4 == 3 ? 0 : 3, 6);
            buttons.Children.Add(order[i]);
        }
        var grid = new Grid { RowDefinitions = new RowDefinitions("42*,Auto,Auto"), Margin = new Thickness(18, 12, 20, 12) };
        _score.Margin = new Thickness(0, 0, 0, 8);
        grid.Children.Add(_score);
        grid.Children.Add(_alarm);   // over the score's corner: no room taken from it
        Grid.SetRow(text, 1);
        grid.Children.Add(text);
        Grid.SetRow(buttons, 2);
        grid.Children.Add(buttons);
        return new Border { Child = grid, Background = Look.GroundDeep, BorderBrush = Look.Line, BorderThickness = new Thickness(1, 0, 0, 0) };
    }

    private static Button Big((string Text, string Tip) look, bool primary, Action clicked)
    {
        var button = Look.Classic(new TextBlock { Text = look.Text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }, primary, clicked: clicked);
        button.FontSize = 15;
        button.MinHeight = 50;
        button.Padding = new Thickness(6, 2);
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(button, look.Tip);
        return button;
    }

    private static void SetText(Button button, string text)
    {
        if (button.Content is TextBlock block) block.Text = text;
    }

    /// <summary>"Velocità - 100% +": the tempo of this canto, kept with it, changes at once while it plays.</summary>
    private Control SpeedBar()
    {
        Button Step(string text, string tip, Action change)
        {
            var b = Look.Classic(text, clicked: () => ChangeSpeed(change));
            b.Width = Touch;
            b.MinHeight = Touch;
            b.Padding = new Thickness(0);
            ToolTip.SetTip(b, tip);
            return b;
        }
        _speedText.PointerReleased += (_, _) => ChangeSpeed(_model.ResetSpeed);
        _speedText.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(_speedText, OrganistStand.SpeedTip);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock { Text = OrganistStand.SpeedLabel, FontSize = 14, FontFamily = Look.Body, Foreground = Look.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) },
                Step("−", OrganistStand.SlowerTip, () => _model.ChangeSpeed(-0.05)), _speedText, Step("+", OrganistStand.FasterTip, () => _model.ChangeSpeed(0.05)),
            },
        };
    }

    private void ChangeSpeed(Action change)
    {
        if (_model.OnStand is not { } item) return;
        change();
        ShowLength(item);
        ShowStand();
    }

    /// <summary>The alarm: asked first («No» lit), and only if the organist is still playing when the answer comes.</summary>
    private async Task Alarm()
    {
        if (!_model.CanAlarm) return;
        if (await TouchChoice.Ask(Owner, OrganistStand.AlarmTitle, OrganistStand.AlarmMessage, OrganistStand.AlarmAnswers) != 1 || !_model.CanAlarm) return;
        _model.StopNow();
        ShowStand();
        ReloadIfDone();
    }

    private async Task Memorize()
    {
        if (_model.OnStand == null) return;
        if (!_model.Memorize()) await TouchChoice.Tell(Owner, OrganistStand.NoStopsTitle, OrganistStand.NoStopsMessage);
        else if (_model.MemorizeProblem is { } problem) await TouchChoice.Tell(Owner, OrganistStand.RegistersButton.Text, problem);
        ShowStand();
    }

    /// <summary>
    /// What is set for the canto on the stand (as the WPF page): the stanzas sung (a confirmed canto chooses among those
    /// written in «Canti» in the stanza form; an old file has the «Strofe» switch and a count), the reduction for organ,
    /// how many times it is played in the celebration.
    /// </summary>
    private void FillItemBar(RepertoireItem item)
    {
        _itemBar.Children.Clear();
        var bar = _model.Bar(item);
        if (!bar.Has) return;
        if (bar.Stanzas is { } texts)
        {
            var pick = Small(OrganistStand.StanzasButton(item, texts), () => _ = ChooseStanzas(item, texts));
            pick.IsEnabled = texts.Count >= 2;
            ToolTip.SetTip(pick, OrganistStand.StanzasTip(texts));
            ToolTip.SetShowOnDisabled(pick, true);
            _itemBar.Children.Add(pick);
        }
        else if (!bar.MusicOnly)
        {
            var strophic = Toggle(OrganistStand.StrophicText, item.HasVerses, () => { _model.SetStrophic(item, !item.HasVerses); Reload(item); });
            SmallSize(strophic);
            ToolTip.SetTip(strophic, OrganistStand.StrophicTip);
            _itemBar.Children.Add(strophic);
            if (item.HasVerses)
            {
                var minus = Small("−", () => { _model.StepVerses(item, -1); Reload(item); });
                var plus = Small("+", () => { _model.StepVerses(item, 1); Reload(item); });
                minus.Width = plus.Width = Touch;
                minus.Padding = plus.Padding = new Thickness(0);
                minus.Margin = new Thickness(0, 0, 0, 6);
                ToolTip.SetTip(minus, L.T("Una strofa in meno"));
                ToolTip.SetTip(plus, L.T("Una strofa in più"));
                _itemBar.Children.Add(minus);
                _itemBar.Children.Add(new TextBlock { Text = item.Verses.ToString(System.Globalization.CultureInfo.InvariantCulture), Width = 34, FontSize = 18, FontFamily = Look.Body, Foreground = Look.Ink, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) });
                _itemBar.Children.Add(plus);
            }
        }
        if (!bar.MusicOnly)
        {
            var reduce = Toggle(OrganistStand.ReduceText, bar.Reduce, () => { _model.SetReduce(item, !bar.Reduce); Reload(item); });
            SmallSize(reduce);
            ToolTip.SetTip(reduce, OrganistStand.ReduceTip);
            _itemBar.Children.Add(reduce);
        }
        var repeats = Small(bar.Repeats, () => { _model.NextRepeats(item); BuildRows(); ShowStand(); });
        repeats.MinWidth = 90;
        ToolTip.SetTip(repeats, OrganistStand.RepeatsTip);
        _itemBar.Children.Add(repeats);
    }

    /// <summary>The form with the stanzas of the canto: lit = sung, at least one stays lit (WPF ChooseStanzas).</summary>
    private async Task ChooseStanzas(RepertoireItem item, IReadOnlyList<string> texts)
    {
        var skipped = await StanzaChooser.Ask(Owner, item.Title, texts, item.SkipStanzas);
        if (skipped == null) return;
        _model.SetSkipped(item, skipped, texts.Count);
        if (ReferenceEquals(item, _model.OnStand)) Reload(item); else BuildRows();
    }

    private static Button Small(string text, Action? clicked) => SmallSize(Look.Classic(text, clicked: clicked));

    /// <summary>A button of the stand's option bar (WPF): touch high, 12 at the sides, 8 apart.</summary>
    private static Button SmallSize(Button b)
    {
        b.MinHeight = Touch;
        b.Padding = new Thickness(12, 0);
        b.Margin = new Thickness(0, 0, 8, 6);
        return b;
    }

    /// <summary>The rows again (the stanzas count) and the canto put back on the stand with what changed.</summary>
    private void Reload(RepertoireItem item)
    {
        BuildRows();
        // 28 Nov 2026, user: «tutte le modifiche che faccio mentre c'è la Liturgia non devono troncare il canto, il coro sta
        // cantando». While the canto on the stand is under way only the count of stanzas changes live; the rest (which
        // stanzas, reduction) is kept and the canto is laid out again once it has ended
        if (ReferenceEquals(item, _model.OnStand) && _session.HymnUnderway)
        {
            _session.HymnSetVerses(OrganistStand.VersesFor(item));
            _reloadWhenDone = item;
            FillItemBar(item);
            ShowStand();
            return;
        }
        if (RowOf(item) is { } row) _ = PutOnStand(item, row);
    }

    private RepertoireItem? _reloadWhenDone;

    /// <summary>The changes kept while the canto played are put on the stand as soon as it has ended.</summary>
    private void ReloadIfDone()
    {
        if (_reloadWhenDone is not { } item || _session.HymnUnderway || _model.Answering) return;
        _reloadWhenDone = null;
        if (ReferenceEquals(item, _model.OnStand) && RowOf(item) is { } row) _ = PutOnStand(item, row);
    }

    /// <summary>Puts the canto on the stand and lights its row; false when its file could not be read (said in a box).</summary>
    private async Task<bool> PutOnStand(RepertoireItem item, Border row)
    {
        if (string.IsNullOrEmpty(item.Path) || _reading) return false;
        // 28 Nov 2026, user: «quando premo play non ci devono essere blocchi a meno che premo Ferma ora»: while a canto is
        // under way nothing takes it off the stand; a change to it is put on the stand once it has ended
        // A canto «a risposta» waiting for the next reading holds the stand the same way, until «Ferma ora» (19 Dec 2026)
        // but another canto touched while it waits ends it there, counted as played: after the psalm the organist thinks
        // of the next canto, and «Di nuovo» under a hurried finger played the psalm again (19 Dec 2026, user: «ok»)
        if (_model.Answering && !ReferenceEquals(item, _model.OnStand))
        {
            _model.StopNow();
            ShowStand();   // counts it: the rows are drawn again
            if (RowOf(item) is not { } fresh) return false;
            row = fresh;
        }
        if (_session.HymnUnderway || _model.Answering)
        {
            if (ReferenceEquals(item, _model.OnStand)) _reloadWhenDone = item;
            return false;
        }
        // The file is read off the screen's thread, with the bar when it takes a while (19 Dec 2026, review #14: a slow or
        // silent server froze the page until the network gave up)
        OrganistStand.StandRead? read = null;
        _reading = true;
        try { await TouchChoice.WhileBusy(Owner, WaitTexts.ReadingCanto, _ => read = _model.Read(item), () => item.Title); }
        finally { _reading = false; }
        // meanwhile the rows may have been drawn again
        if (read == null || _session.HymnUnderway || _model.Answering || RowOf(item) is not { } now) return false;
        return Place(item, now, read);
    }

    private bool _reading;   // a canto is being read for the stand: one at a time

    private bool Place(RepertoireItem item, Border row, OrganistStand.StandRead read)
    {
        if (_model.PutOnStand(item, read) is { } error)
        {
            _ = TouchChoice.Tell(Owner, OrganistStand.NotReadTitle, error);
            return false;
        }
        if (_onStandRow != null) Highlight(_onStandRow, false);
        _onStandRow = row;
        Highlight(row, true);
        FillItemBar(item);   // the reduction switch shows what was decided when the file was read, also by itself
        // The score follows session.Song, which is now the hymn: a fresh view per hymn (as the WPF page)
        _score.Content = new Ripieno.Player.Controls.ScoreView(_session);
        ShowStand();
        if (_model.PieceNotice(item) is { } notice) _ = TouchChoice.Tell(Owner, notice.Title, notice.Text);
        return true;
    }

    /// <summary>Something on the stand, else the first canto of the repertoire still to play; false when there is none.</summary>
    private async Task<bool> EnsureOnStand()
    {
        if (_model.StandReady) return true;
        if (_model.FirstToPlay() is not { } first || RowOf(first) is not { } row) return false;
        return await PutOnStand(first, row) && _session.Hymn != null;
    }

    /// <summary>A big button that starts the organist: the stand filled first when it is empty.</summary>
    private async Task Go(Action start)
    {
        if (await EnsureOnStand()) start();
    }

    private void OnHymnChanged() => Dispatcher.UIThread.Post(() => { ShowStand(); ReloadIfDone(); });

    private void ShowStand()
    {
        var look = _model.Look();
        // The stand lost its piece (stopped elsewhere, or taken by the organ page's bar): the row must not stay lit
        if (look.Dropped)
        {
            if (_onStandRow != null) Highlight(_onStandRow, false);
            _onStandRow = null;
            _itemBar.Children.Clear();
        }
        if (look.RowsChanged) BuildRows();
        _standMoment.Text = look.Moment;
        _standTitle.Text = look.Title;
        _standVerse.Text = look.Verse;
        _standState.Text = look.State;
        _progress.Value = look.Progress;
        if (look.Empty) _stanza.Text = "";
        else
        {
            _speedText.Text = look.Speed;
            SetText(_regs, look.Registers);
        }
        SetText(_intone, look.Intone);
        SetText(_start, look.Start);
        _start.Opacity = look.StartShown ? 1 : 0;
        _start.IsHitTestVisible = look.StartShown;
        _intone.IsEnabled = look.IntoneOn;
        _start.IsEnabled = look.StartOn;
        _more.IsEnabled = look.MoreOn;
        _last.IsEnabled = look.LastOn;
        _continue.IsEnabled = look.ContinueOn;
        _close.IsEnabled = look.CloseOn;
        _stop.IsEnabled = look.StopOn;
        bool alarm = _model.CanAlarm;
        _alarm.Opacity = alarm ? 1 : 0;
        _alarm.IsHitTestVisible = _alarm.Focusable = alarm;
        bool held = _model.Holding;
        _repertoires.IsEnabled = !held;
        _heldHint.Opacity = held ? 1 : 0;
    }
}
