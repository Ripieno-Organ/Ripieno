using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// Writing «a tempo»: the organist plays and the value of each note comes from how long it is held (<see cref="TimedEntry"/>),
/// within the group of values chosen (1: croma … semibreve, 2: biscroma, semicroma), shown while held by the progress bar
/// (<see cref="TimedProgressView"/>); the metronome beats the speed of writing (− / +, the score's tempo at the start). Rests and the group switch come from keys the
/// organist teaches once: a piston of the organ (any MIDI message: program change, controller, a note of another
/// keyboard), or the computer keys 0 (rest, held for its value) and 9 (group); 1-4 choose the voice.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private enum Learning { None, Rest, Group }

    /// <summary>A taught key: its device, kind, channel and number (a note, a controller, a program).</summary>
    private sealed record Trigger(string Device, MidiKind Kind, int Channel, int Data1)
    {
        public bool Matches(MidiMessage m) =>
            m.Channel == Channel && m.Data1 == Data1 && string.Equals(m.Device, Device, StringComparison.Ordinal)
            && (m.Kind == Kind || (Kind == MidiKind.NoteOn && m.Kind == MidiKind.NoteOff));
    }

    private sealed class TimedKeys
    {
        public Trigger? Rest { get; set; }
        public Trigger? Group { get; set; }
    }

    private static string TimedKeysFile => Path.Combine(PlayerSettings.Folder, "scrivi-tasti.json");

    private readonly TimedEntry _timed = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _timedTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TimedProgressView _progress = new(MusicGlyphs) { IsVisible = false };
    private bool _progressWasHolding;
    private TimedKeys _keys = LoadKeys();
    private Learning _learning;
    private bool _timedOn, _metronomeWasRunning;
    private Button? _groupButton;
    private Control? _timedRow;
    private Button? _metronomeButton;
    private readonly TextBlock _speedText = new();
    private int _writeBpm = 80;
    private bool _metronomeOn = true;

    private void SetUpTimed()
    {
        _timed.Written += v => _ed.EnterTimed(v);
        _timed.Dotted += v => _ed.DotLastTimed(v);
        _timedTimer.Tick += (_, _) =>
        {
            if (PartsMode) _partsEntry!.Tick(_clock.Elapsed.TotalMilliseconds);
            UpdateProgress(force: false);
        };
        SetUpParts();
    }

    private Control[] TimedTools()
    {
        _groupButton = Tool("", L.T("Gruppo di valori (tasto 9 o il tasto imparato): 1 = croma, semiminima, minima, semibreve · 2 = biscroma, semicroma"), ToggleGroup, wide: true);
        _groupButton.FontSize = 13;
        return [MethodButton(), _groupButton];
    }

    private void UpdateTimedTools()
    {
        UpdateMethodButton();
        if (_groupButton == null) return;
        _groupButton.IsVisible = _timedOn;
        _groupButton.Content = _timed.ShortValues ? L.T("Gruppo 2 ♬") : L.T("Gruppo 1 ♩");
        if (_timedRow != null) _timedRow.IsVisible = _timedOn;
        if (_metronomeButton != null)
        {
            _metronomeButton.Content = _metronomeOn ? L.T("♩ Metronomo") : L.T("♩ Spento");
            Lit(_metronomeButton, _metronomeOn);
        }
        _speedText.Text = _writeBpm == _ed.Score.Tempo ? L.F("♩ = {0}", _writeBpm) : L.F("♩ = {0}\n(brano {1})", _writeBpm, _ed.Score.Tempo);
        UpdateProgress(force: true);
    }

    /// <summary>The progress bar redrawn while a key is held (and once when it is let go, or on a change).</summary>
    private void UpdateProgress(bool force)
    {
        if (!_timedOn) return;
        bool parts = PartsMode;
        bool holding = parts ? _partsEntry!.Holding : _timed.Holding;
        if (!holding && !_progressWasHolding && !force) return;
        _progressWasHolding = holding;
        double ms = _clock.Elapsed.TotalMilliseconds;
        _progress.Show(_timed.Stages, holding, parts ? _partsEntry!.HeldMs(ms) : _timed.HeldMs(ms), !parts && _timed.HoldingRest, BarEndMs());
    }

    /// <summary>How long a note started at the cursor can be held before it reaches the end of the bar (ms).</summary>
    private double BarEndMs()
    {
        var c = _ed.Cursor;
        if (c.Measure >= _ed.Score.Measures.Count) return -1;
        int room = _ed.Score.LengthOf(c.Measure) - c.Tick;
        if (room <= 0) room = _ed.Score.LengthOf(Math.Min(c.Measure + 1, _ed.Score.Measures.Count - 1));
        return room / (double)Dur.Divisions * 60000.0 / Math.Max(20, _timed.Bpm);
    }

    private void ToggleTimed()
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        FlushParts();
        _timedOn = !_timedOn;
        _progressWasHolding = false;
        var metronome = _session.Engine?.Metronome;
        if (_timedOn)
        {
            if (_commandsOn) ToggleCommands();
            if (!_ed.InputMode) _ed.ToggleInputMode();
            _writeBpm = _ed.Score.Tempo;
            _timedTimer.Start();
            ApplyParts();
            if (metronome != null) _metronomeWasRunning = metronome.Running;
            ApplyWritingSpeed();
        }
        else
        {
            _timed.Flush(now);
            _timedTimer.Stop();
            if (metronome != null) metronome.Running = _metronomeWasRunning;
        }
        UpdateChrome();
    }

    /// <summary>
    /// The speed of writing (1 Dec 2026, user: a metronome button and − / + for the speed): the stages of the bar and the
    /// metronome go at <see cref="_writeBpm"/>, which may be slower than the piece; the piece keeps its own tempo (the values
    /// written are the same at any speed). The one place both are set. In 6/8, 9/8, 12/8 the metronome beats the dotted
    /// quarter, as the bar is felt.
    /// </summary>
    private void ApplyWritingSpeed()
    {
        _timed.Bpm = _writeBpm;
        if (_session.Engine?.Metronome is not { } metronome) return;
        var time = _ed.Score.TimeAt(_ed.SelectionMeasure);
        bool compound = time.BeatType == 8 && time.Beats % 3 == 0;
        metronome.Bpm = compound ? _writeBpm / 1.5 : _writeBpm;
        metronome.BeatsPerBar = compound ? time.Beats / 3 : time.Beats;
        metronome.Running = _timedOn && _metronomeOn;
    }

    private void ChangeWritingSpeed(int step)
    {
        _writeBpm = Math.Clamp(_writeBpm + step, 30, 200);
        ApplyWritingSpeed();
        UpdateChrome();
    }

    private void ToggleWritingMetronome()
    {
        _metronomeOn = !_metronomeOn;
        ApplyWritingSpeed();
        UpdateChrome();
    }

    private void ToggleGroup()
    {
        _timed.ShortValues = !_timed.ShortValues;
        UpdateChrome();
    }

    /// <summary>A key being taught, or a taught key (rest, group) pressed (MIDI thread). True = taken here, not sounded.</summary>
    private bool TaughtKey(MidiMessage m, double ms)
    {
        bool press = m.Kind switch
        {
            MidiKind.NoteOn => m.Data2 > 0,
            MidiKind.Controller => m.Data2 > 0,
            MidiKind.ProgramChange => true,
            _ => false,
        };
        if (_learning != Learning.None)
        {
            if (!press) return m.Kind != MidiKind.Controller;
            var slot = _learning;
            Dispatcher.UIThread.Post(() => Learned(slot, new Trigger(m.Device, m.Kind, m.Channel, m.Data1)));
            return true;
        }
        if (_keys.Rest?.Matches(m) == true)
        {
            // A key or a controller tells when it is let go: the rest is as long as it is held; a program change does not
            bool releases = m.Kind != MidiKind.ProgramChange;
            Dispatcher.UIThread.Post(() =>
            {
                if (!_timedOn || RestsFromSilence()) return;
                if (press) _timed.RestDown(-1, ms, releases); else _timed.RestUp(ms);
                UpdateProgress(force: true);
            });
            return true;
        }
        if (_keys.Group?.Matches(m) == true) { if (press) Dispatcher.UIThread.Post(ToggleGroup); return true; }
        return false;
    }

    /// <summary>The computer keys of writing «a tempo»: 0 = rest (held for its value), 9 = group. True = taken.</summary>
    private bool TimedComputerKey(Key key)
    {
        if (!_timedOn) return false;
        double ms = _clock.Elapsed.TotalMilliseconds;
        switch (key)
        {
            case Key.D0 or Key.NumPad0: if (!RestsFromSilence()) { _timed.RestDown(-1, ms); UpdateProgress(force: true); } return true;
            case Key.D9 or Key.NumPad9: ToggleGroup(); return true;
            default: return false;
        }
    }

    /// <summary>Parts written together: their rests come from their silence, the rest key is not needed (said once).</summary>
    private bool RestsFromSilence()
    {
        if (!PartsMode) return false;
        _status.Text = L.T("Con più parti accese le pause vengono da sole: una parte che tace mentre un'altra suona ha la sua pausa");
        return true;
    }

    /// <summary>Under the note input bar writing «a tempo»: «Pausa» held like the rest key, «Punto» for the value just written, the progress bar.</summary>
    private Control TimedRow()
    {
        var rest = new Border
        {
            Width = 92, Margin = new Thickness(8, 6, 2, 6), CornerRadius = new CornerRadius(6), Background = Look.PanelHi,
            BorderBrush = Look.Line, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = L.T("Pausa\n(tieni premuto)"), TextAlignment = TextAlignment.Center, FontSize = 12, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center },
        };
        ToolTip.SetTip(rest, L.T("Tienilo premuto come il tasto 0: la barra sale e lasciandolo scrivi la pausa del valore raggiunto"));
        rest.PointerPressed += (_, e) =>
        {
            if (!_timedOn || RestsFromSilence()) return;
            e.Pointer.Capture(rest);
            _timed.RestDown(-1, _clock.Elapsed.TotalMilliseconds);
            UpdateProgress(force: true);
            e.Handled = true;
        };
        void Up()
        {
            if (!_timedOn || !_timed.HoldingRest) return;
            _timed.RestUp(_clock.Elapsed.TotalMilliseconds);
            UpdateProgress(force: true);
        }
        rest.PointerReleased += (_, _) => Up();
        rest.PointerCaptureLost += (_, _) => Up();
        var dot = new Button
        {
            Content = L.T("Punto"), Width = 70, Margin = new Thickness(2, 6), FontSize = 13, Focusable = false, Background = Look.PanelHi, Foreground = Look.Ink,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch,
        };
        ToolTip.SetTip(dot, L.T("Mette il punto alla nota (o pausa) appena scritta, come ripremere subito lo stesso tasto"));
        dot.Click += (_, _) => { if (PartsMode) _partsEntry!.DotNow(); else _timed.DotNow(); };
        var row = new DockPanel { LastChildFill = true, IsVisible = false };
        DockPanel.SetDock(rest, Dock.Left);
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(rest);
        row.Children.Add(dot);
        // The metronome and the speed of writing, on the right
        _metronomeButton = Tool("", L.T("Metronomo acceso / spento mentre scrivi a tempo (suona sull'organo caricato)"), ToggleWritingMetronome, wide: true);
        _metronomeButton.FontSize = 13;
        var slower = Tool("−", L.T("Scrivi più lento: la barra e il metronomo rallentano, il brano resta al suo tempo"), () => ChangeWritingSpeed(-5));
        var faster = Tool("+", L.T("Scrivi più veloce"), () => ChangeWritingSpeed(5));
        _speedText.Foreground = Look.Ink;
        _speedText.FontSize = 13;
        _speedText.FontFamily = Look.Body;
        _speedText.VerticalAlignment = VerticalAlignment.Center;
        _speedText.TextAlignment = TextAlignment.Center;
        _speedText.MinWidth = 64;
        var speed = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 6, 8, 6), Children = { _metronomeButton, slower, _speedText, faster } };
        DockPanel.SetDock(speed, Dock.Right);
        row.Children.Add(speed);
        _progress.IsVisible = true;
        row.Children.Add(_progress);
        _timedRow = row;
        return row;
    }

    /// <summary>A computer key let go: the rest key 0 ends its rest.</summary>
    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        // a key let go in the words box or a text field is theirs: with Shift held it started a chord and the redraw
        // wiped the letter typed (user, 4 Dec 2026: «quando premo shift fa un'altra cosa», typing «Il»)
        if (e.Source is TextBox or ComboBox || e.Source is Control c && !IsInside(c)) return;
        ShowRestsWhileHeld(e.KeyModifiers);
        if (!_timedOn || e.Key is not (Key.D0 or Key.NumPad0)) return;
        _timed.RestUp(_clock.Elapsed.TotalMilliseconds);
        UpdateProgress(force: true);
        e.Handled = true;
    }

    private void Learn(Learning slot)
    {
        _learning = slot;
        _status.Text = slot == Learning.Rest
            ? L.T("Premi ora il tasto che scriverà le pause (meglio un pistone o un tasto memoria: non suona)… Esc per annullare")
            : L.T("Premi ora il tasto che cambierà il gruppo di valori… Esc per annullare");
    }

    private void Learned(Learning slot, Trigger trigger)
    {
        _learning = Learning.None;
        if (slot == Learning.Rest) _keys.Rest = trigger; else _keys.Group = trigger;
        SaveKeys();
        _status.Text = L.F("Imparato: {0}", Describe(trigger));
    }

    private static string Describe(Trigger t) => t.Kind switch
    {
        MidiKind.ProgramChange => L.F("pistone (cambio programma {0}, canale {1})", t.Data1, t.Channel),
        MidiKind.Controller => L.F("controllo {0}, canale {1}", t.Data1, t.Channel),
        _ => L.F("tasto {0}, canale {1}", t.Data1.ToString(CultureInfo.InvariantCulture), t.Channel),
    };

    private static TimedKeys LoadKeys()
    {
        try { return File.Exists(TimedKeysFile) ? JsonSerializer.Deserialize<TimedKeys>(File.ReadAllText(TimedKeysFile)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    private void SaveKeys()
    {
        try { File.WriteAllText(TimedKeysFile, JsonSerializer.Serialize(_keys)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ = TouchChoice.Tell(Owner, L.T("Tasti non salvati"), ex.Message); }
    }
}
