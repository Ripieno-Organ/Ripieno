using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The registration bar of the play page (the WPF program's Views/MemoryBar.cs): Set, banked memories, sequencer,
/// undo/redo, Tutti, GrandOrgue's .cmb, crescendo and master swell, on every organ whether or not its ODF has generals.
/// The groups stand in two rows instead of scrolling sideways, every button of touch size. What it shows and says
/// is <see cref="MemoryBarState"/> and <see cref="MemoryBarText"/>, shared with the WPF bar.
/// Right click on General Cancel, a memory or the sequence arrows connects it to MIDI.
/// </summary>
internal sealed class MemoryBar : UserControl
{
    private const int MemoryButtons = MemoryBarState.MemoryButtons;

    private readonly OrganSession _session;
    private readonly OrganController _organ;
    private readonly Button _set, _lock, _tutti, _undo, _redo;
    private readonly Button[] _memories = new Button[MemoryButtons];
    private readonly Button[] _crescendoBanks = new Button[CrescendoControl.Banks];
    private readonly TextBlock _bankLabelMore = Figure(22);
    private readonly StackPanel _extra = new() { Spacing = 10 };
    private readonly TextBlock _bankLabel = Figure(22), _seqDisplay = Figure(56), _crescendoText = Figure(26), _swellText = Figure(32);
    private readonly Slider _crescendo, _swell;
    private bool _refreshing;
    private int _queued;

    public MemoryBar(OrganSession session)
    {
        _session = session;
        _organ = session.Organ ?? throw new InvalidOperationException("MemoryBar needs a loaded organ");
        // One row with what is used while playing (6 Dec 2026, user: «Set, 1-10, Annulla gen., ↶ Annulla, Tutti e le frecce
        // della sequenza», the rest under «Altro…» explained, so that «Suona MIDI…» and the memories stand on ONE row)
        var row = Row();

        // ---- Set / General cancel
        _set = Add(row, Key("Set", MemoryBarText.SetTip, () => Do(o => o.SetMode = !o.SetMode)));
        Add(row, Learnable(Key(MemoryBarText.Cancel, MemoryBarText.CancelTip, () => Do(o => o.GeneralCancel())), () => ControlMidi.PistonTarget(_organ, -1, 0)));
        row.Children.Add(Separator());

        // ---- The memories of the bank in use (its letter before them; the banks are changed under «Altro…»)
        _bankLabel.FontSize = 15;
        _bankLabel.Foreground = Look.Muted;
        ToolTip.SetTip(_bankLabel, MemoryBarText.BankTip);
        row.Children.Add(_bankLabel);
        for (int i = 0; i < MemoryButtons; i++)
        {
            int n = i + 1;
            // MIDI: the button position n of whatever bank is current when the message arrives
            _memories[i] = Add(row, Learnable(Key(n.ToString(), MemoryBarText.MemoryTip(n), () => Do(o => o.SetterGenerals.Push(n)), 30), () => ControlMidi.SetterGeneralTarget(n)));
        }
        row.Children.Add(Separator());

        // ---- Sequencer: a touch on the number starts typing it (GrandOrgue's N), the keys come through HandleKey
        Add(row, Learnable(Key("‹", MemoryBarText.PreviousStep, () => Do(o => o.Sequencer.Previous()), 28), () => ControlMidi.SetterTarget("Prev")));
        _seqDisplay.Foreground = Look.Brass;
        _seqDisplay.FontSize = 17;
        _seqDisplay.Width = double.NaN;
        var seqBox = new Border
        {
            Width = 50, Height = 34, Margin = new Thickness(0, 0, 4, 0), Background = Look.GroundDeep, BorderBrush = Look.Line, BorderThickness = new Thickness(1),
            Child = _seqDisplay, Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(seqBox, MemoryBarText.StepTip);
        seqBox.PointerPressed += (_, e) => { Do(o => o.Sequencer.ToggleNumberEntry()); e.Handled = true; };
        row.Children.Add(seqBox);
        Add(row, Learnable(Key("›", MemoryBarText.NextStep, () => Do(o => o.Sequencer.Next()), 28), () => ControlMidi.SetterTarget("Next")));
        row.Children.Add(Separator());

        // ---- Undo / Tutti / the rest
        _undo = Add(row, Key(MemoryBarText.Undo, MemoryBarText.UndoTip, () => Do(o => o.Undo())));
        _tutti = Add(row, Key(MemoryBarText.Tutti, MemoryBarText.TuttiTip, () => Do(o => o.Tutti = !o.Tutti)));
        Add(row, Key(MemoryBarText.More, MemoryBarText.MoreTip, () => _ = MoreAsync()));

        // ---- «Altro…»: every other control on a line of its own, with what it does beside it
        _bankLabelMore.FontSize = 15;
        var banks = Row();
        Add(banks, Key("‹", MemoryBarText.PreviousBank, () => Do(o => o.SetterGenerals.PreviousBank()), 34));
        banks.Children.Add(_bankLabelMore);
        Add(banks, Key("›", MemoryBarText.NextBank, () => Do(o => o.SetterGenerals.NextBank()), 34));
        _extra.Children.Add(Line(banks, MemoryBarText.BanksExplained));

        var steps = Row();
        Add(steps, Key(MemoryBarText.Insert, MemoryBarText.InsertTip, () => Do(o => o.Sequencer.Insert())));
        Add(steps, Key(MemoryBarText.Delete, MemoryBarText.DeleteTip, () => Do(o => o.Sequencer.Delete())));
        _extra.Children.Add(Line(steps, MemoryBarText.StepsExplained));

        var redo = Row();
        _redo = Add(redo, Key(MemoryBarText.Redo, MemoryBarText.RedoTip, () => Do(o => o.Redo())));
        _extra.Children.Add(Line(redo, MemoryBarText.RedoTip));

        var locking = Row();
        _lock = Add(locking, Key(MemoryBarText.Lock, MemoryBarText.LockTip, () => Do(o => o.CombinationsLocked = !o.CombinationsLocked)));
        _extra.Children.Add(Line(locking, MemoryBarText.LockTip));

        var crescendo = Row();
        for (int i = 0; i < CrescendoControl.Banks; i++)
        {
            int bank = i;
            _crescendoBanks[i] = Add(crescendo, Key(((char)('A' + i)).ToString(), $"Crescendo {(char)('A' + i)}", () => Do(o => o.Crescendo.SetBank(bank)), 34));
        }
        _crescendo = BarSlider.Compact(new Slider { Minimum = 0, Maximum = CrescendoControl.Steps, Width = 120, SmallChange = 1, LargeChange = 4, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        _crescendo.ValueChanged += (_, e) => { if (!_refreshing) Do(o => o.Crescendo.SetStepByHand((int)Math.Round(e.NewValue))); };
        crescendo.Children.Add(_crescendo);
        _crescendoText.FontSize = 13;
        _crescendoText.TextAlignment = TextAlignment.Right;
        _crescendoText.Foreground = Look.Muted;
        crescendo.Children.Add(_crescendoText);
        _extra.Children.Add(Line(crescendo, MemoryBarText.CrescendoTip));

        // ---- Master swell (only with enclosures)
        _swell = BarSlider.Compact(new Slider { Minimum = 0, Maximum = 127, Width = 120, VerticalAlignment = VerticalAlignment.Center });
        _swell.ValueChanged += (_, e) =>
        {
            if (_refreshing) return;
            int v = (int)Math.Round(e.NewValue);
            Do(o => { for (int i = 0; i < o.EnclosureCount; i++) o.SetEnclosure(i, v); });
        };
        _swellText.FontSize = 13;
        _swellText.TextAlignment = TextAlignment.Right;
        _swellText.Foreground = Look.Muted;
        if (_organ.EnclosureCount > 0)
            _extra.Children.Add(Line(new StackPanel { Orientation = Orientation.Horizontal, Children = { Label(MemoryBarText.Swell), _swell, _swellText } }, MemoryBarText.SwellTip));

        var ready = Row();
        Add(ready, Key(MemoryBarText.Ready, MemoryBarText.ReadyTip, () => _ = ReadyAsync()));
        _extra.Children.Add(Line(ready, MemoryBarText.ReadyTip));

        var grandOrgue = Row();
        Add(grandOrgue, Key(MemoryBarText.Memories, MemoryBarText.MemoriesTip, () => _ = GrandOrgueAsync()));
        _extra.Children.Add(Line(grandOrgue, MemoryBarText.MemoriesTip));

        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Center, Content = row,
        };

        // Engine events come from MIDI threads too; listened to only while the bar is on the screen
        AttachedToVisualTree += (_, _) => Listen(true);
        DetachedFromVisualTree += (_, _) => Listen(false);
        Refresh();
    }
    private void Listen(bool on)
    {
        if (on)
        {
            _organ.SetterChanged += QueueRefresh;
            _organ.Sequencer.Changed += QueueRefresh;
            _organ.SetterGenerals.Changed += QueueRefresh;
            _organ.Crescendo.Changed += QueueRefresh;
            Refresh();
        }
        else
        {
            _organ.SetterChanged -= QueueRefresh;
            _organ.Sequencer.Changed -= QueueRefresh;
            _organ.SetterGenerals.Changed -= QueueRefresh;
            _organ.Crescendo.Changed -= QueueRefresh;
        }
    }

    /// <summary>Re-reads every state of the organ into the buttons.</summary>
    public void Refresh()
    {
        _refreshing = true;
        try
        {
            var state = MemoryBarState.None;
            _session.Do(o => state = MemoryBarState.Read(o));
            Light(_set, state.Set, red: true);
            Light(_lock, state.Locked);
            Light(_tutti, state.Tutti);
            _undo.IsEnabled = state.CanUndo;
            _redo.IsEnabled = state.CanRedo;
            _bankLabel.Text = state.Bank;
            _bankLabelMore.Text = state.Bank;
            _seqDisplay.Text = state.Display;
            for (int i = 0; i < MemoryButtons; i++)
            {
                Light(_memories[i], state.Lit[i]);
                if (!state.Lit[i]) _memories[i].Foreground = state.Empty[i] ? Look.Muted : Look.Ink;
                _memories[i].Opacity = state.Empty[i] && !state.Lit[i] ? 0.7 : 1;
            }
            for (int i = 0; i < _crescendoBanks.Length; i++) Light(_crescendoBanks[i], i == state.CrescendoBank);
            _crescendo.Value = state.CrescendoStep;
            _crescendoText.Text = state.CrescendoStep.ToString();
            _swell.Value = state.Swell;
            _swellText.Text = state.Swell.ToString();
        }
        finally { _refreshing = false; }
    }

    /// <summary>
    /// The sequencer number typed on the computer keyboard while the bar is in number mode (GrandOrgue's N): digits go to
    /// the sequencer, Enter confirms, Esc cancels. The window asks first so that Esc does not silence the organ.
    /// False (nothing taken) outside number mode.
    /// </summary>
    public bool HandleKey(global::Avalonia.Input.Key key)
    {
        if (!_organ.Sequencer.IsEnteringNumber) return false;
        int digit = key is >= global::Avalonia.Input.Key.D0 and <= global::Avalonia.Input.Key.D9 ? key - global::Avalonia.Input.Key.D0
            : key is >= global::Avalonia.Input.Key.NumPad0 and <= global::Avalonia.Input.Key.NumPad9 ? key - global::Avalonia.Input.Key.NumPad0 : -1;
        if (digit >= 0) Do(o => o.Sequencer.Digit(digit));
        else if (key == global::Avalonia.Input.Key.Enter) Do(o => o.Sequencer.ConfirmNumber());
        else if (key == global::Avalonia.Input.Key.Escape) Do(o => o.Sequencer.ToggleNumberEntry());
        else return false;
        return true;
    }

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        Dispatcher.UIThread.Post(() => { Volatile.Write(ref _queued, 0); Refresh(); });
    }

    private void Do(Action<OrganController> action)
    {
        _session.Do(action);
        Refresh();
    }

    // ------------------------------------------------------------------ «Altro…»

    /// <summary>The controls that are not on the bar, each with what it does, in a box over the page (the same controls: they stay lit as on the bar).</summary>
    /// <summary>What «Altro…» shows (the checks press its buttons too).</summary>
    internal Control Extra => _extra;

    private async Task MoreAsync()
    {
        var window = TopLevel.GetTopLevel(this) as Window;
        (_extra.Parent as Panel)?.Children.Remove(_extra);
        await TouchBox.Show<bool>(window, done =>
        {
            var stack = new StackPanel { Spacing = 14 };
            stack.Children.Add(TouchBox.Title(MemoryBarText.MoreTitle));
            stack.Children.Add(_extra);
            stack.Children.Add(TouchBox.Row(L.T("Chiudi"), primary: true, () => done(true)));
            return TouchBox.Frame(stack, 900);
        }, false);
        (_extra.Parent as Panel)?.Children.Remove(_extra);
    }

    /// <summary>A line of «Altro…» (and of «Una tastiera»): the controls on the left, in <paramref name="room"/>, what they do on the right.</summary>
    internal static Control Line(Control controls, string what, double room = 320)
    {
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(room, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star)] };
        controls.VerticalAlignment = VerticalAlignment.Center;
        var text = new TextBlock { Text = what, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        grid.Children.Add(controls);
        grid.Children.Add(text);
        return grid;
    }

    // ------------------------------------------------------------------ «Registrazioni pronte»

    /// <summary>Fills what is empty (OrganController.FillReadyMade, the one owner) and says what it did.</summary>
    private async Task ReadyAsync()
    {
        string said = FillReadyMade();
        await TouchChoice.Tell(TopLevel.GetTopLevel(this) as Window, MemoryBarText.Ready, said);
    }

    /// <summary>The press without its box (the checks read what it says).</summary>
    internal string FillReadyMade()
    {
        var done = new ReadyMade([], false);
        string bank = "", crescendo = "";
        Do(o => { done = o.FillReadyMade(); bank = o.SetterGenerals.BankLetter; crescendo = o.Crescendo.BankLetter; });
        return MemoryBarText.ReadyDone(done, bank, crescendo);
    }

    // ------------------------------------------------------------------ GrandOrgue's .cmb

    private async Task GrandOrgueAsync()
    {
        var window = TopLevel.GetTopLevel(this) as Window;
        int pick = await TouchChoice.Ask(window, MemoryBarText.GrandOrgueTitle, MemoryBarText.GrandOrgueQuestion,
            MemoryBarText.FromGrandOrgue, MemoryBarText.ToGrandOrgue, L.T("Annulla"));
        if (pick == 0) await ImportCmbAsync(window);
        else if (pick == 1) await ExportCmbAsync(window);
    }

    private async Task ImportCmbAsync(Window? window)
    {
        if (window == null) return;
        if (await TouchFilePicker.Open(window, new PickRequest(MemoryBarText.OpenTitle, PickMode.Open, [CombinationFile.Extension])
                { Start = MemoryBarText.GrandOrgueFolder() }) is not { } path) return;
        try
        {
            string? savedFor = CombinationFile.ReadOrganName(path);
            if (MemoryBarText.OtherOrgan(savedFor, _organ.Odf.ChurchName) is { } question
                && !await TouchChoice.Confirm(window, MemoryBarText.GrandOrgueTitle, question, MemoryBarText.Take, L.T("Annulla")))
                return;
            // Loading saves at once (CombinationStored): the memories stay after a restart
            Do(o => CombinationFile.Load(o, path));
            await TouchChoice.Tell(window, MemoryBarText.GrandOrgueTitle, MemoryBarText.Taken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidDataException)
        {
            await TouchChoice.Tell(window, L.T("Memorie"), MemoryBarText.NotRead(ex.Message));
        }
    }

    private async Task ExportCmbAsync(Window? window)
    {
        if (window == null) return;
        string organPath = _session.Loaded?.OrganPath ?? "";
        if (await TouchFilePicker.Open(window, new PickRequest(MemoryBarText.SaveTitle, PickMode.Save, [CombinationFile.Extension])
                { Start = MemoryBarText.GrandOrgueFolder(), Name = MemoryBarText.SaveName(organPath) }) is not { } path) return;
        try
        {
            _session.Do(o => CombinationFile.Save(o, path, organPath.Length > 0 ? organPath : null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await TouchChoice.Tell(window, L.T("Memorie"), MemoryBarText.NotSaved(ex.Message));
        }
    }

    // ------------------------------------------------------------------ building blocks

    /// <summary>Right click on the button connects it to MIDI, like GrandOrgue's buttons.</summary>
    private Button Learnable(Button button, Func<ControlTarget?> target)
    {
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsRightButtonPressed || target() is not { } t) return;
            _ = MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, MidiLearning.ForTarget(_session, t));
            e.Handled = true;
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return button;
    }

    /// <summary>A button of the bar (WPF MemoryBar.Btn): rectangular, 34 high, 13 type, brass edge under the pointer.</summary>
    internal static Button Key(string text, string tip, Action click, double width = double.NaN)
    {
        var button = new Button
        {
            Content = text, Height = 34, MinHeight = 0, FontSize = 13, FontFamily = Look.Body, CornerRadius = new CornerRadius(0),
            Padding = new Thickness(double.IsNaN(width) ? 9 : 0, 0), Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand),
        };
        if (!double.IsNaN(width)) button.Width = width;
        Light(button, false);
        button.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        button.Resources["ButtonForegroundDisabled"] = Look.Ink;
        button.Resources["ButtonBorderBrushDisabled"] = Look.Line;
        button.PropertyChanged += (_, e) => { if (e.Property == IsEnabledProperty) button.Opacity = button.IsEnabled ? 1 : 0.45; };
        button.Click += (_, _) => click();
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static Button Add(Panel parent, Button button)
    {
        parent.Children.Add(button);
        return button;
    }

    /// <summary>A lit button looks like a drawn stop of the plain list (cream, brass edge); Set is red.</summary>
    internal static void Light(Button button, bool on, bool red = false)
    {
        IBrush back = on ? (red ? Look.Danger : Look.Brush("#F2E6CF")) : Brushes.Transparent;
        IBrush edge = on ? (red ? Look.Danger : Look.Brass) : Look.Line;
        IBrush text = on ? (red ? Brushes.White : Look.OnBrass) : Look.Ink;
        button.Background = back;
        button.BorderBrush = edge;
        button.Foreground = text;
        button.Resources["ButtonBackgroundPointerOver"] = back;
        button.Resources["ButtonBackgroundPressed"] = back;
        button.Resources["ButtonForegroundPointerOver"] = text;
        button.Resources["ButtonForegroundPressed"] = text;
        button.Resources["ButtonBorderBrushPointerOver"] = Look.Brass;
        button.Resources["ButtonBorderBrushPressed"] = Look.Brass;
    }

    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    private static Border Separator() => new() { Width = 1, Height = 26, Margin = new Thickness(6, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center, Background = Look.Line };

    private static TextBlock Figure(double width) => new()
    {
        Width = width, FontSize = 15, FontFamily = Look.Mono, Foreground = Look.Ink, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 12, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Muted,
    };}
