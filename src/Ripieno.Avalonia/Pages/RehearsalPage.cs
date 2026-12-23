using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Prove», the choir rehearsal (the WPF RehearsalPage, 17 Nov 2026): a confirmed canto, the parts that sound - soprano,
/// alto, tenor, bass, each on the keyboard the organist picks - with or without the organ, at a slower speed, between two
/// bars, over and over. One row of five equal cards, one row of controls in equal cells, the score in what is left.
/// What the page knows and decides is <see cref="RehearsalModel"/>, the same source as the WPF page; this file only lays
/// it out. Leaving the page for the organ keeps the canto and its music (6 Dec 2026, like the Canti): only «Chiudi il
/// canto» closes it.
/// </summary>
internal sealed class RehearsalPage
{
    private const double Touch = 52;   // the height of every button of the page (as the WPF page)
    private static readonly ChoirVoice[] Voices = RehearsalModel.Voices;

    private readonly OrganSession _session;
    private readonly RehearsalModel _model;
    private readonly TextBlock _title = new() { FontSize = 22, FontFamily = Look.Display, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(14, 0, 0, 0) };
    private readonly TextBlock _hint = new() { FontSize = 14, FontFamily = Look.Body, Foreground = Look.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(14, 0, 0, 0) };
    private readonly Dictionary<ChoirVoice, (Button Card, TextBlock Detail)> _cards = new();
    private readonly Dictionary<ChoirVoice, Button> _keyboards = new();
    private readonly Button _organ, _loop, _attack;
    private Button _play = null!, _section = null!, _words = null!;
    private string _wordsText = "";   // of the canto on the page, read when it is opened
    // A row of touches on − and + of the bars puts the music on the stand once, when the touches stop
    private readonly DispatcherTimer _barsTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly TextBlock _speedText = Value(), _fromText = Value(), _toText = Value();
    private readonly ContentControl _score;   // the shared scrolling score, a fresh view per canto
    private readonly Grid _body = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
    private readonly Control _empty;
    private readonly Button _close;

    /// <summary>The page with its buttons at the bottom.</summary>
    public Control View { get; }

    public RehearsalPage(OrganSession session, Button[] buttons)
    {
        _session = session;
        _model = new RehearsalModel(session);
        _score = new ContentControl { Margin = new Thickness(0, 10, 0, 0) };
        (_organ, _) = Card(RehearsalModel.OrganText, RehearsalModel.OrganDetail, () => { _model.SetOrgan(!_model.Organ); ShowCanto(); });
        ToolTip.SetTip(_organ, RehearsalModel.OrganTip);
        _loop = BarToggle.Make(RehearsalModel.LoopText, _model.Loop, () => { _model.Loop = !_model.Loop; BarToggle.Set(_loop!, _model.Loop); });
        _loop.FontSize = 16;
        ToolTip.SetTip(_loop, RehearsalModel.LoopTip);
        _attack = BarToggle.Make(RehearsalModel.AttackText, _model.Attack, () => { _model.Attack = !_model.Attack; BarToggle.Set(_attack!, _model.Attack); });
        _attack.FontSize = 16;
        ToolTip.SetTip(_attack, RehearsalModel.AttackTip);
        _barsTimer.Tick += (_, _) => { _barsTimer.Stop(); _model.ApplyBars(); ShowPlaying(); };

        _body.Children.Add(PartCards());
        var controls = Controls();
        Grid.SetRow(controls, 1);
        _body.Children.Add(controls);
        Grid.SetRow(_score, 2);
        _body.Children.Add(_score);
        _empty = Empty();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var choose = Look.Classic(RehearsalModel.ChooseText, clicked: () => _ = ChooseCanto());
        choose.MinHeight = Touch;
        choose.MinWidth = 170;
        choose.FontSize = 16;
        ToolTip.SetTip(choose, RehearsalModel.ChooseTip);
        DockPanel.SetDock(choose, Dock.Left);
        head.Children.Add(choose);
        _close = Look.Classic(L.T("Chiudi il canto"), clicked: Close);
        _close.MinHeight = Touch;
        _close.MinWidth = 170;
        _close.FontSize = 16;
        ToolTip.SetTip(_close, L.T("Ferma la musica e chiude il canto: solo allora puoi aprire Canti, Liturgia o Partitura"));
        DockPanel.SetDock(_close, Dock.Right);
        head.Children.Add(_close);
        _section = Look.Classic(RehearsalModel.SectionText, clicked: () => _ = ChooseSection());
        _section.MinHeight = Touch;
        _section.MinWidth = 130;
        _section.FontSize = 16;
        _section.Margin = new Thickness(0, 0, 8, 0);
        ToolTip.SetTip(_section, RehearsalModel.SectionTip);
        DockPanel.SetDock(_section, Dock.Right);
        head.Children.Add(_section);
        _words = Look.Classic(RehearsalModel.WordsText, clicked: () => _ = TouchChoice.Tell(Owner, RehearsalModel.Title(_model.Path), _wordsText));
        _words.MinHeight = Touch;
        _words.MinWidth = 130;
        _words.FontSize = 16;
        _words.Margin = new Thickness(0, 0, 8, 0);
        ToolTip.SetTip(_words, RehearsalModel.WordsTip);
        DockPanel.SetDock(_words, Dock.Right);
        head.Children.Add(_words);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_title);
        text.Children.Add(_hint);
        head.Children.Add(text);

        var page = new DockPanel { Margin = new Thickness(20, 14, 20, 14) };
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(new Panel { Children = { _body, _empty } });
        View = buttons.Length == 0 ? page : Look.Page(null, page, buttons);
        _model.Loaded += ShowScore;
        // The music goes on while the organist is at the organ («Ripeti» too): listening for as long as the page lives
        _session.HymnChanged += OnHymnChanged;
        View.AttachedToVisualTree += (_, _) => _score.Content ??= _model.HasCanto ? new Ripieno.Player.Controls.ScoreView(_session) : null;
        ShowCanto();
    }

    // ------------------------------------------------------------------ layout

    private Control Empty()
    {
        var box = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 760 };
        box.Children.Add(new TextBlock
        {
            Text = RehearsalModel.EmptyText, FontSize = 18, FontFamily = Look.Body, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 18),
        });
        var choose = Look.Classic(RehearsalModel.ChooseText, primary: true, clicked: () => _ = ChooseCanto());
        choose.MinHeight = 64;
        choose.MinWidth = 260;
        choose.FontSize = 18;
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        box.Children.Add(choose);
        return box;
    }

    /// <summary>Five equal cards: the four parts (lit = it sounds, and the keyboard it plays on) and the organ.</summary>
    private Control PartCards()
    {
        var grid = new UniformGrid { Columns = Voices.Length + 1, Rows = 1 };
        foreach (var voice in Voices)
        {
            var card = Card(RehearsalModel.VoiceName(voice), "", () => { _model.SetOn(voice, !_model.IsOn(voice)); ShowCanto(); });
            _cards[voice] = card;
            var keyboard = Look.Classic("", clicked: () => _ = ChooseKeyboard(voice));
            keyboard.FontSize = 14;
            keyboard.MinHeight = Touch - 8;
            keyboard.HorizontalAlignment = HorizontalAlignment.Stretch;
            keyboard.Margin = new Thickness(0, 6, 8, 0);
            ToolTip.SetTip(keyboard, RehearsalModel.KeyboardTip);
            ToolTip.SetShowOnDisabled(keyboard, true);
            _keyboards[voice] = keyboard;
            grid.Children.Add(new StackPanel { Children = { card.Card, keyboard } });
        }
        grid.Children.Add(new StackPanel { Children = { _organ } });
        return grid;
    }

    /// <summary>A card: a name and a line under it, lit when on.</summary>
    private static (Button Card, TextBlock Detail) Card(string name, string detail, Action clicked)
    {
        var detailText = new TextBlock { Text = detail, FontSize = 13, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis };
        var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        content.Children.Add(new TextBlock { Text = name, FontSize = 19, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        content.Children.Add(detailText);
        var card = BarToggle.Make(content, false, clicked);
        card.MinHeight = Touch + 18;
        card.Padding = new Thickness(12, 6);
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        card.HorizontalContentAlignment = HorizontalAlignment.Left;
        card.Margin = new Thickness(0, 0, 8, 0);
        ToolTip.SetShowOnDisabled(card, true);
        return (card, detailText);
    }

    private static TextBlock Value() => new()
    {
        FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Stretch, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>One row of equal cells: speed, first bar, last bar, «Attacco», «Ripeti», «Suona» (pause, resume), «Ferma».</summary>
    private Control Controls()
    {
        var grid = new UniformGrid { Columns = 7, Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        grid.Children.Add(Stepper(RehearsalModel.SpeedLabel, _speedText, () => Speed(-0.05), () => Speed(0.05), () => { _model.ResetSpeed(); ShowValues(); }));
        grid.Children.Add(Stepper(RehearsalModel.FromLabel, _fromText, () => Bars(_model.From - 1, _model.To), () => Bars(_model.From + 1, _model.To), () => Bars(1, _model.To)));
        grid.Children.Add(Stepper(RehearsalModel.ToLabel, _toText, () => Bars(_model.From, _model.To - 1), () => Bars(_model.From, _model.To + 1), () => Bars(_model.From, _model.BarCount)));
        Cell(_attack);
        grid.Children.Add(_attack);
        Cell(_loop);
        grid.Children.Add(_loop);
        var play = _play = Look.Classic(RehearsalModel.PlayText, primary: true, clicked: () => _ = Play());
        var stop = Look.Classic(RehearsalModel.StopText, clicked: () => { _barsTimer.Stop(); _model.Stop(); ShowPlaying(); });
        Cell(play);
        Cell(stop);
        play.FontSize = stop.FontSize = 17;
        stop.Margin = new Thickness(0);
        grid.Children.Add(play);
        grid.Children.Add(stop);
        return grid;
    }

    private static void Cell(Button button)
    {
        button.MinHeight = Touch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 0, 8, 0);
    }

    /// <summary>A value between − and +; a touch on the value puts it back (whole speed, first or last bar).</summary>
    private static Control Stepper(string label, TextBlock value, Action down, Action up, Action reset)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{Touch},*,{Touch}"), Margin = new Thickness(0, 0, 8, 0), MinHeight = Touch };
        Button Side(string text, Action clicked)
        {
            var b = Look.Classic(text, clicked: clicked);
            b.MinHeight = Touch;
            b.Padding = new Thickness(0);
            b.FontSize = 20;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            return b;
        }
        var minus = Side("−", down);
        var plus = Side("+", up);
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand) };
        ToolTip.SetTip(middle, label);
        middle.Children.Add(new TextBlock { Text = label, FontSize = 12, Opacity = 0.75, Foreground = Look.Ink, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        middle.Children.Add(value);
        middle.PointerReleased += (_, _) => reset();
        Grid.SetColumn(middle, 1);
        Grid.SetColumn(plus, 2);
        grid.Children.Add(minus);
        grid.Children.Add(middle);
        grid.Children.Add(plus);
        return grid;
    }

    private Window? Owner => TopLevel.GetTopLevel(View) as Window;

    /// <summary>A canto is open on the page: it holds the organist to Prove until «Chiudi il canto».</summary>
    public bool HasCanto => _model.HasCanto;

    private void Close()
    {
        _barsTimer.Stop();
        _model.Close();
        _score.Content = null;
        ShowCanto();
    }

    /// <summary>The page is thrown away (another organ): its canto is closed and it stops listening.</summary>
    public void Drop()
    {
        _session.HymnChanged -= OnHymnChanged;
        _barsTimer.Stop();
        _model.Close();
    }

    // ------------------------------------------------------------------ the canto

    private async Task ChooseCanto()
    {
        // The archive read off the screen's thread, «Leggo l'archivio dei canti…» when it lasts (21 Dec 2026)
        IReadOnlyList<CantoEntry>? whole = null;
        await TouchChoice.WhileBusy(Owner, WaitTexts.ReadingArchive, _ => whole = _model.Cantos());
        if (whole is not { } cantos)
        {
            await TouchChoice.Tell(Owner, RehearsalModel.NoArchiveTitle, RehearsalModel.NoArchiveMessage);
            return;
        }
        var choice = await CantoPickerBox.Ask(Owner, L.T("Prove"), cantos, _model.Path, null, canOpenCanti: false, _session.Settings);
        if (choice.Path is { } path) await Open(path);
    }

    /// <summary>Puts a confirmed canto on the page: its lines, its parts, all its bars.</summary>
    public async Task Open(string path)
    {
        // Read off the screen's thread, «Sto leggendo il brano…» when it lasts (a canto on the server)
        RehearsalModel.CantoRead? read = null;
        await TouchChoice.WhileBusy(Owner, WaitTexts.ReadingPiece, _ => read = RehearsalModel.Read(path), () => System.IO.Path.GetFileNameWithoutExtension(path));
        if (_model.Open(path, read!) is { } error)
        {
            await TouchChoice.Tell(Owner, L.T("Prove"), error);
            return;
        }
        _wordsText = _model.Words();
        ShowCanto();
    }

    private void ShowCanto()
    {
        bool has = _model.HasCanto;
        _close.IsVisible = has;
        _section.IsVisible = has && _model.HasSections;
        _words.IsVisible = has && _wordsText.Length > 0;
        _body.IsVisible = has;
        _empty.IsVisible = !has;
        _title.Text = RehearsalModel.Title(has ? _model.Path : null);
        _hint.Text = _model.Hint;
        ToolTip.SetTip(_hint, _hint.Text);
        foreach (var voice in Voices)
        {
            var (card, detail) = _cards[voice];
            var part = _model.Part(voice);
            card.IsEnabled = part.Has;
            detail.Text = part.Detail;
            ToolTip.SetTip(card, part.Tip ?? part.Detail);
            BarToggle.Set(card, part.Has && _model.IsOn(voice));
            var keyboard = _keyboards[voice];
            keyboard.IsEnabled = part.Has && part.KeyboardCanChange;
            keyboard.Content = new TextBlock { Text = part.Keyboard, TextTrimming = TextTrimming.CharacterEllipsis };
        }
        BarToggle.Set(_organ, _model.Organ);
        BarToggle.Set(_loop, _model.Loop);
        BarToggle.Set(_attack, _model.Attack);
        ShowValues();
        ShowPlaying();
    }

    private void ShowValues()
    {
        _speedText.Text = _model.SpeedText;
        ToolTip.SetTip(_speedText, _model.SpeedTip);
        _fromText.Text = _model.FromText;
        _toText.Text = _model.ToText;
    }

    /// <summary>«Suona», «Pausa» while it sounds, «Riprendi» after a pause.</summary>
    private void ShowPlaying() => _play.Content = _model.PlayLabel;

    // One view for as long as the canto is on the page: it reads the stand by itself, new music needs no new view
    private void ShowScore()
    {
        if (!_model.HasCanto) _score.Content = null;
        else _score.Content ??= new Ripieno.Player.Controls.ScoreView(_session);
    }

    // ------------------------------------------------------------------ choices

    private async Task ChooseKeyboard(ChoirVoice voice)
    {
        int answer = await TouchChoice.Ask(Owner, RehearsalModel.KeyboardTitle(voice), RehearsalModel.KeyboardMessage, _model.KeyboardAnswers());
        if (_model.ChooseKeyboard(voice, answer)) ShowCanto();
    }

    private void Speed(double step)
    {
        _model.StepSpeed(step);
        ShowValues();
    }

    private void Bars(int from, int to)
    {
        _model.Bars(from, to, apply: false);
        ShowValues();
        _barsTimer.Stop();
        _barsTimer.Start();
    }

    private async Task ChooseSection()
    {
        int answer = await TouchChoice.Ask(Owner, RehearsalModel.SectionTitle, RehearsalModel.SectionMessage, _model.SectionAnswers());
        _barsTimer.Stop();
        if (_model.ChooseSection(answer)) ShowValues();
    }

    // ------------------------------------------------------------------ playing

    private async Task Play()
    {
        _barsTimer.Stop();
        if (_model.Playing) { _model.Pause(); ShowPlaying(); return; }
        switch (_model.Play())
        {
            case RehearsalModel.PlayResult.NoCanto: await ChooseCanto(); break;
            case RehearsalModel.PlayResult.NothingOn: await TouchChoice.Tell(Owner, L.T("Prove"), RehearsalModel.NothingOn); break;
        }
    }

    /// <summary>«Ripeti»: at the end of the bars the same music starts again (on the page's thread).</summary>
    private void OnHymnChanged() => Dispatcher.UIThread.Post(() => { _model.HymnChanged(); ShowPlaying(); });
}
