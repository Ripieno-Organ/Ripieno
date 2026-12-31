using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>A tab of the general settings.</summary>
internal enum SettingsTab { Audio, Midi, Folders, More }

/// <summary>
/// «Impostazioni» (WPF SettingsView, general mode): the sound card, the MIDI inputs and the keyboards of every organ, the
/// folders, recording and language, in four tabs of two columns, nothing to scroll (29 Oct 2026 rule). What each list
/// offers and what a choice changes is <see cref="GeneralSettings"/>, shared with the WPF page; every change is kept at
/// once, but the sound card's, which waits for «Applica e riavvia l'audio» as in the WPF page.
/// «Crea tutte le cache…» of the «Cartelle» tab is the import's (MainWindow.MakeAllCachesAsync). The MIDI tab draws the
/// user's console over its rows, as the WPF page: a tap on a keyboard = its «Premi un tasto…», and the keys played on a
/// real keyboard light up on the drawn one it is connected to.
/// </summary>
internal sealed class SettingsPage
{
    private readonly OrganSession _session;
    private readonly Action? _libraryChanged;
    private readonly Action? _makeAllCaches;
    private readonly UnderlineTabs _tabs = new();
    private SettingsTab[] _order = [];
    private readonly Border _content = new();
    private readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Action<MidiMessage> _midiHeard;
    private Action? _meterTick;
    private TextBlock? _lastMessage;
    private Action<MidiMessage>? _lightKey;
    private Action<int, int, bool>? _lampPc;   // the computer's keys light the drawn keyboard they play (as a real keyboard does)

    public Control View { get; }

    /// <param name="back">Back to the page the settings were opened from (Esc too).</param>
    /// <param name="libraryChanged">The organ folders changed: the home page reads them again.</param>
    /// <param name="makeAllCaches">«Crea tutte le cache…» of the «Cartelle» tab (WPF Settings › Cartelle).</param>
    /// <param name="guided">
    /// The guided first setup (9 Dec 2026, the user): these same tabs one after the other, Audio, MIDI, Cartelle, with
    /// «Avanti ›» and «Salta la configurazione» in the bar instead of «‹ Indietro»; called when it ends or is skipped.
    /// </param>
    public SettingsPage(OrganSession session, Action back, Action? libraryChanged = null, SettingsTab start = SettingsTab.Audio, Action? makeAllCaches = null, bool organMidi = false,
        Action? guided = null)
    {
        _session = session;
        _makeAllCaches = makeAllCaches;
        _libraryChanged = libraryChanged;
        _organMidi = organMidi;
        // As the WPF page (19 Nov 2026): a bar with «‹ Indietro» on top, the tabs over a line, the tab under them
        var order = new[] { (SettingsTab.Audio, "Audio"), (SettingsTab.Midi, "MIDI"), (SettingsTab.Folders, L.T("Cartelle")), (SettingsTab.More, L.T("Registrazione e altro")) };
        foreach (var (tab, text) in order) _tabs.Add(text);
        _tabs.Chosen += i => Show(order[i].Item1);
        _order = order.Select(o => o.Item1).ToArray();
        var bar = new Border
        {
            Height = 56, Background = Look.Brush("#110F0C"), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(24, 0),
            Child = guided == null
                ? new StackPanel { Orientation = Orientation.Horizontal, Children = { Look.Classic(L.T("‹ Indietro"), clicked: back) } }
                : GuideBar(guided),
        };
        var body = new DockPanel { Background = Look.Ground };
        DockPanel.SetDock(_tabs, Dock.Top);
        _tabs.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(_tabs);
        body.Children.Add(new ScrollViewer { Content = _content, AllowAutoHide = false, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        var page = new DockPanel { Background = Look.Ground };
        page.Classes.Add(PageHost.Unscaled);
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(body);
        // The organ settings' «Tastiere» tab: this very MIDI tab for the organ loaded, without the bar and the other tabs
        if (organMidi && _content.Parent is ScrollViewer inTabs) inTabs.Content = null;
        View = organMidi ? new ScrollViewer { Content = _content, AllowAutoHide = false } : page;
        // The meter and the last MIDI message run only while the page is on screen
        _midiHeard = m => Dispatcher.UIThread.Post(() =>
        {
            if (_lastMessage != null) _lastMessage.Text = GeneralSettings.LastMessage(m);
            _lightKey?.Invoke(m);
        });
        _meterTimer.Tick += (_, _) => _meterTick?.Invoke();
        View.AttachedToVisualTree += (_, _) =>
        {
            _session.MidiActivity += _midiHeard;
            _meterTimer.Start();
        };
        View.DetachedFromVisualTree += (_, _) =>
        {
            _session.MidiActivity -= _midiHeard;
            _meterTimer.Stop();
        };
        Show(organMidi ? SettingsTab.Midi : start);
    }

    private readonly bool _organMidi;   // the MIDI tab of one organ (Impostazioni organo › Tastiere), not of every organ

    private Window? Owner => TopLevel.GetTopLevel(View) as Window;

    /// <summary>The tabs by their titles, in order (--confronto walks every tab).</summary>
    internal IReadOnlyList<string> TabTitles => ["Audio", "MIDI", L.T("Cartelle"), L.T("Registrazione e altro")];

    /// <summary>Opens tab <paramref name="index"/>.</summary>
    internal void SelectTab(int index) => Show(_order[index]);

    // ------------------------------------------------------------------ guided first setup

    /// <summary>The steps of the guided setup, in order, with what to do in each.</summary>
    private static readonly SettingsTab[] GuideSteps = [SettingsTab.Audio, SettingsTab.Midi, SettingsTab.Folders];

    private TextBlock? _guideText;
    private Button? _guidePrevious, _guideNext;

    private Control GuideBar(Action done)
    {
        _guideText = new TextBlock { FontSize = 15, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var skip = Look.Classic(GeneralSettings.GuideSkip, clicked: done);
        _guidePrevious = Look.Classic(L.T("‹ Indietro"), clicked: () => Step(-1));
        _guideNext = Look.Classic(GeneralSettings.GuideNext, primary: true, clicked: () => { if (!Step(+1)) done(); });
        _guidePrevious.Margin = skip.Margin = new Thickness(0, 0, 10, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { skip, _guidePrevious, _guideNext } };
        var dock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        dock.Children.Add(_guideText);
        return dock;
    }

    /// <summary>The step before or after the one on screen; false past the last.</summary>
    private bool Step(int by)
    {
        int at = Array.IndexOf(GuideSteps, _shown) + by;
        if (at >= GuideSteps.Length) return false;
        Show(GuideSteps[Math.Max(0, at)]);
        return true;
    }

    private SettingsTab _shown;

    private void ShowGuide()
    {
        if (_guideText == null) return;
        int at = Array.IndexOf(GuideSteps, _shown);
        _guideText.Text = GeneralSettings.GuideStep(at, GuideSteps.Length, _shown switch
        {
            SettingsTab.Midi => GeneralSettings.GuideMidi,
            SettingsTab.Folders => GeneralSettings.GuideFolders,
            SettingsTab.More => GeneralSettings.GuideMore,
            _ => GeneralSettings.GuideAudio,
        });
        _guidePrevious!.IsVisible = at > 0;
        _guideNext!.Content = at < 0 || at >= GuideSteps.Length - 1 ? GeneralSettings.GuideDone : GeneralSettings.GuideNext;
    }

    private void Show(SettingsTab tab)
    {
        _shown = tab;
        _tabs.Select(Array.IndexOf(_order, tab));
        _meterTick = null;
        _lastMessage = null;
        _lightKey = null;
        if (_lampPc != null) { ComputerKeyboard.Played -= _lampPc; _lampPc = null; }
        _content.Padding = new Thickness(48, 28);
        _content.Child = tab switch
        {
            SettingsTab.Midi => MidiTab(),
            SettingsTab.Folders => FoldersTab(),
            SettingsTab.More => MoreTab(),
            _ => AudioTab(),
        };
        ShowGuide();
    }

    // ------------------------------------------------------------------ pieces

    private static Control Columns(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,56,*") };
        grid.Children.Add(left);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>App.xaml «Title»: Georgia 34; a title further down the column stands 28 under what is above it.</summary>
    private static TextBlock Heading(string text, bool first = true) => new()
    {
        Text = text, FontSize = 34, FontFamily = Look.Display, Foreground = Look.Ink, Margin = new Thickness(0, first ? 0 : 28, 0, 0), TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>App.xaml «MutedText»: 13, wrapped, a little room under it.</summary>
    private static TextBlock Muted(string text, double size = 13) => new()
    {
        Text = text, FontSize = size, FontFamily = Look.Body, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10),
    };

    private static TextBlock Mono(string text) => new()
    {
        Text = text, FontSize = 14, FontFamily = Look.Mono, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6),
    };

    private static ComboBox Box(IEnumerable<string> items, int selected, double width = double.NaN)
    {
        // App.xaml ComboBox: at least 36 high, 14 type
        var box = Look.ClassicCombo(double.NaN, 36);
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (!double.IsNaN(width))
        {
            box.Width = width;
            box.HorizontalAlignment = HorizontalAlignment.Left;
        }
        foreach (var item in items) box.Items.Add(item);
        box.SelectedIndex = Math.Clamp(selected, -1, box.Items.Count - 1);
        // A choice longer than its box is read whole under the pointer
        void Whole() { if (ToolTip.GetTip(box) is null or string { Length: 0 } || Equals(box.Tag, ToolTip.GetTip(box))) ToolTip.SetTip(box, box.Tag = (box.SelectedItem as ComboBoxItem)?.Content ?? box.SelectedItem); }
        Whole();
        box.SelectionChanged += (_, _) => Whole();
        return box;
    }

    /// <summary>A list of <see cref="GeneralSettings.Choice"/> with the one of <paramref name="tag"/> chosen.</summary>
    private static ComboBox Box(IReadOnlyList<GeneralSettings.Choice> choices, string tag, double width = double.NaN)
    {
        int at = GeneralSettings.IndexOf(choices, tag);
        var box = Box(choices.Select(c => c.Text), at >= 0 && choices[at].Off ? 0 : at, width);
        // a choice this PC has not got: grey, cannot be chosen
        for (int i = 0; i < choices.Count; i++)
            if (choices[i].Off) box.Items[i] = new ComboBoxItem { Content = choices[i].Text, IsEnabled = false };
        return box;
    }

    private static string? TagOf(ComboBox box, IReadOnlyList<GeneralSettings.Choice> choices) =>
        box.SelectedIndex >= 0 && box.SelectedIndex < choices.Count ? choices[box.SelectedIndex].Tag : null;

    private static Control Labelled(string label, Control control, string? tip = null)
    {
        var text = Muted(label);
        text.Margin = new Thickness(0, 0, 0, 6);
        if (tip != null) ToolTip.SetTip(control, tip);
        return new StackPanel { Margin = new Thickness(0, 0, 0, 16), Children = { text, control } };
    }

    /// <param name="below">The room under it (WPF: 12 in Audio, 6 in Registrazione, App.xaml's 4 elsewhere).</param>
    private static CheckBox Check(string text, bool on, string? tip = null, double below = 12, double above = 0)
    {
        var check = new CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, Margin = new Thickness(0, above, 0, below),
        };
        if (tip != null) ToolTip.SetTip(check, tip);
        return check;
    }

    private static Button Small(string text, Action clicked)
    {
        var button = Look.Classic(text, clicked: clicked);
        button.Margin = new Thickness(0, 0, 10, 0);
        return button;
    }

    /// <summary>The buttons of the Cartelle tab (WPF: padding 18,10, 8 apart).</summary>
    private static Button Folder(string text, Action clicked, double left = 0)
    {
        var button = Look.Classic(text, clicked: clicked);
        button.Padding = new Thickness(18, 10);
        button.Margin = new Thickness(left, 0, 0, 0);
        return button;
    }

    private static T Spaced<T>(T control, double top) where T : Control
    {
        control.Margin = new Thickness(0, top, 0, 0);
        return control;
    }

    private static TextBlock Sized(TextBlock text, double width)
    {
        text.Width = width;
        text.Margin = default;
        return text;
    }

    /// <summary>«Metro»: 24 after the box before it, 8 before its own.</summary>
    private static TextBlock Label2(string text)
    {
        var label = Label(text);
        label.Margin = new Thickness(24, 0, 8, 0);
        return label;
    }

    /// <summary>A muted label before a box in a row (WPF: 10 before the box, <paramref name="left"/> after what precedes).</summary>
    private static TextBlock Label(string text, double left = 0)
    {
        var label = Muted(text);
        label.TextWrapping = TextWrapping.NoWrap;
        label.Margin = new Thickness(left, 0, 10, 0);
        return label;
    }

    private static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children)
        {
            child.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(child);
        }
        return row;
    }

    // ------------------------------------------------------------------ Audio

    private Control AudioTab()
    {
        var s = _session.Settings;
        var now = GeneralSettings.AudioNow(s);
        var driver = Box(GeneralSettings.Drivers, GeneralSettings.Tag(now.Driver));
        var device = Box([], -1);
        void FillDevices()
        {
            var devices = GeneralSettings.Devices(GeneralSettings.DriverOf(TagOf(driver, GeneralSettings.Drivers)));
            device.Items.Clear();
            foreach (var d in devices) device.Items.Add(d);
            device.SelectedIndex = GeneralSettings.DeviceIndex(devices, s.AudioDevice);
        }
        FillDevices();
        driver.SelectionChanged += (_, _) => FillDevices();
        var rate = Box(GeneralSettings.Rates, GeneralSettings.Tag(now.SampleRate));
        var buffer = Box(GeneralSettings.Buffers, GeneralSettings.Tag(now.BufferFrames));
        var polyphony = Box(GeneralSettings.Polyphonies, GeneralSettings.Tag(now.MaxPolyphony));
        var threads = Box(GeneralSettings.MixThreads, GeneralSettings.Tag(now.MixThreads));
        var quality = Box(GeneralSettings.Qualities, GeneralSettings.Tag(now.Quality));
        // The quality needs no restart: the engine takes it at its next block
        quality.SelectionChanged += (_, _) => GeneralSettings.SetQuality(_session, GeneralSettings.QualityOf(TagOf(quality, GeneralSettings.Qualities)));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,32,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), Margin = new Thickness(0, 18, 0, 0) };
        void Put(Control c, int row, int column)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            grid.Children.Add(c);
        }
        // WASAPI exclusive takes the card for Ripieno alone: said under the driver while it is chosen (9 Dec 2026, the user)
        var driverRow = Labelled(GeneralSettings.DriverLabel, driver);
        var alone = Muted(GeneralSettings.ExclusiveAloneHint);
        alone.Margin = new Thickness(0, 6, 0, 0);
        void ShowAlone() => alone.IsVisible = GeneralSettings.DriverOf(TagOf(driver, GeneralSettings.Drivers)) == AudioDriver.WasapiExclusive && OperatingSystem.IsWindows();
        ShowAlone();
        driver.SelectionChanged += (_, _) => ShowAlone();
        ((StackPanel)driverRow).Children.Add(alone);
        Put(driverRow, 0, 0);
        Put(Labelled(GeneralSettings.DeviceLabel, device), 0, 2);
        Put(Labelled(GeneralSettings.RateLabel, rate), 1, 0);
        Put(Labelled(GeneralSettings.BufferLabel, buffer), 1, 2);
        // Polyphony, mix threads and quality one under the other in the first column (WPF SettingsView)
        var stacked = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        foreach (var (label, box, tip, first) in new (string, ComboBox, string?, bool)[] { (GeneralSettings.PolyphonyLabel, polyphony, null, true), (GeneralSettings.MixThreadsLabel, threads, null, false), (GeneralSettings.QualityLabel, quality, GeneralSettings.QualityTip, false) })
        {
            var text = Muted(label);
            text.Margin = new Thickness(0, first ? 0 : 12, 0, 6);
            if (tip != null) ToolTip.SetTip(box, tip);
            stacked.Children.Add(text);
            stacked.Children.Add(box);
        }
        Put(stacked, 2, 0);
        var surrounds = GeneralSettings.Surrounds(_session);
        var surround = Box(surrounds, GeneralSettings.Tag(now.Surround));
        ToolTip.SetTip(surround, GeneralSettings.SurroundTip);
        var surroundRow = Labelled(GeneralSettings.SurroundLabel, surround);
        surroundRow.VerticalAlignment = VerticalAlignment.Top;
        Put(surroundRow, 2, 2);
        var left = new StackPanel { Children = { Heading("Audio"), grid } };

        var align = Check(GeneralSettings.AlignText, now.ReleaseAlignment);
        var sameLevel = Check(GeneralSettings.SameLevelText, s.SameLevelForAll, GeneralSettings.SameLevelTip);
        sameLevel.IsCheckedChanged += (_, _) => GeneralSettings.SetSameLevel(_session, sameLevel.IsChecked == true);
        var windLanes = Check(GeneralSettings.WindLanesText, s.WindLanes, GeneralSettings.WindLanesTip);
        windLanes.IsCheckedChanged += (_, _) => GeneralSettings.SetWindLanes(_session, windLanes.IsChecked == true);
        var baking = Check(GeneralSettings.BakingText, s.Baking, GeneralSettings.BakingTip);
        baking.IsCheckedChanged += (_, _) => GeneralSettings.SetBaking(_session, baking.IsChecked == true);
        var tail = Box(GeneralSettings.Tails, GeneralSettings.Tag(now.ReleaseTailMs));
        var status = Muted(GeneralSettings.AudioStatus(_session));
        var apply = Look.Classic(GeneralSettings.ApplyAudioText, primary: true, clicked: () =>
        {
            status.Text = GeneralSettings.ApplyAudio(_session, new GeneralSettings.AudioChoice(
                GeneralSettings.DriverOf(TagOf(driver, GeneralSettings.Drivers)), device.SelectedIndex > 0 ? device.SelectedItem as string : null,
                GeneralSettings.IntOf(TagOf(rate, GeneralSettings.Rates), 48000), GeneralSettings.IntOf(TagOf(buffer, GeneralSettings.Buffers), 256),
                GeneralSettings.IntOf(TagOf(polyphony, GeneralSettings.Polyphonies), 4096), GeneralSettings.IntOf(TagOf(threads, GeneralSettings.MixThreads), 0),
                GeneralSettings.QualityOf(TagOf(quality, GeneralSettings.Qualities)), align.IsChecked == true,
                GeneralSettings.IntOf(TagOf(tail, GeneralSettings.Tails), 0), GeneralSettings.SurroundOf(TagOf(surround, surrounds))));
        });
        apply.HorizontalAlignment = HorizontalAlignment.Left;
        apply.MinHeight = 40;
        apply.Padding = new Thickness(20, 0);
        var testStatus = Muted("");
        bool testing = false;
        Button? test = null;
        test = Small(GeneralSettings.TestAudioText, async () =>
        {
            testing = true;
            test!.IsEnabled = false;
            testStatus.Text = GeneralSettings.Testing;
            try
            {
                if (await GeneralSettings.TestAudio(_session) is { } verdict) testStatus.Text = verdict;
            }
            finally { testing = false; }
        });
        ToolTip.SetTip(test, GeneralSettings.TestAudioTip);
        test.HorizontalAlignment = HorizontalAlignment.Left;
        var meter = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, MinHeight = 8, Width = 520, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Look.Brass, Background = Look.PanelHi, Margin = new Thickness(0, 12, 0, 0) };
        var live = new TextBlock { FontSize = 12, FontFamily = Look.Mono, Foreground = Look.Muted, Margin = new Thickness(0, 6, 0, 0) };
        var levels = new GeneralSettings.LevelMeter();
        _meterTick = () =>
        {
            var (fraction, text, canTest) = levels.Read(_session, testing);
            meter.Value = fraction;
            live.Text = text;
            test.IsEnabled = canTest;
        };
        _meterTick();
        var right = new StackPanel
        {
            Children =
            {
                Note(GeneralSettings.PerOrganNote), sameLevel, align, windLanes, baking, TailBox(tail),
                Beside(apply, status, 0), Beside(test, testStatus, 14), meter, live,
            },
        };
        test.MinHeight = 36;
        test.Padding = new Thickness(16, 0);
        return Columns(left, right);
    }

    private static TextBlock Note(string text)
    {
        var note = Muted(text);
        note.MaxWidth = 560;
        note.HorizontalAlignment = HorizontalAlignment.Left;
        note.Margin = new Thickness(0, 64, 0, 14);
        return note;
    }

    private static Control TailBox(ComboBox tail)
    {
        var box = (StackPanel)Labelled(GeneralSettings.TailLabel, tail);
        box.Margin = new Thickness(0, 0, 0, 18);
        box.MaxWidth = 520;
        box.HorizontalAlignment = HorizontalAlignment.Left;
        return box;
    }

    /// <summary>A button with its words beside it (WPF: the status 16 to the right).</summary>
    private static Control Beside(Button button, TextBlock words, double top)
    {
        words.Margin = new Thickness(16, 0, 0, 0);
        words.VerticalAlignment = VerticalAlignment.Center;
        words.MaxWidth = 520;
        words.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0);
        // The words go on a second line where the room is short, instead of running off the page
        Grid.SetColumn(words, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, top, 0, 0), Children = { button, words } };
    }

    // ------------------------------------------------------------------ MIDI

    private Control MidiTab()
    {
        var s = _session.Settings;
        // The inputs to open
        var inputs = new StackPanel();
        var checks = new List<CheckBox>();
        foreach (var name in MidiInput.Devices())
        {
            var check = Check(name, GeneralSettings.MidiTicked(s, name), below: 4, above: 4);
            checks.Add(check);
            inputs.Children.Add(check);
        }
        if (checks.Count == 0)
        {
            var none = Muted(GeneralSettings.NoMidiDevice);
            none.Margin = default;
            inputs.Children.Add(none);
        }
        var midiStatus = Muted(GeneralSettings.MidiStatus(_session));
        var reopen = Small(GeneralSettings.ReopenMidiText, () =>
            midiStatus.Text = GeneralSettings.ApplyMidi(_session, checks.Where(c => c.IsChecked == true).Select(c => ((TextBlock)c.Content!).Text!).ToList(), checks.Count));
        _lastMessage = new TextBlock { Text = GeneralSettings.LastMessage(null), FontSize = 13, FontFamily = Look.Mono, Foreground = Look.Brass, Margin = new Thickness(0, 12, 0, 0) };

        // The computer's keys
        var manuals = GeneralSettings.ComputerKeysManuals(_session);
        var (manualIndex, octaveIndex) = GeneralSettings.ComputerKeysIndexes(s, manuals.Count);
        var keysOn = Check(GeneralSettings.ComputerKeysText, s.ComputerKeyboardOn, below: 4, above: 4);
        var keysManual = Box(manuals, manualIndex, 220);
        var keysOctave = Box(GeneralSettings.Octaves, octaveIndex, 80);
        void SaveKeys() => GeneralSettings.SaveComputerKeys(s, keysOn.IsChecked == true, 0, keysOctave.SelectedIndex);
        keysOn.IsCheckedChanged += (_, _) => SaveKeys();
        keysOctave.SelectionChanged += (_, _) => SaveKeys();
        var computerHint = Muted(GeneralSettings.ComputerKeysHint);

        var left = new StackPanel
        {
            Children =
            {
                Heading("MIDI"), Muted(GeneralSettings.MidiInputsHint), inputs, Beside(reopen, midiStatus, 8), _lastMessage,
                Heading(GeneralSettings.ComputerKeysTitle, first: false), computerHint, keysOn,
                Spaced(Row(Label(L.T("Ottava")), keysOctave), 8),
            },
        };
        // 9 Dec 2026, the user: the rows of the keyboards' connections (input, channel, «Premi un tasto…», computer keys)
        // only repeated the drawn console, where a tap opens the same «Premi un tasto…» (a MIDI key or a computer key
        // chooses), and never pleased: they are still made, they hold the bindings, but no longer shown
        if (_organMidi && _session.Organ != null)
        {
            var couplers = Check(Ripieno.Player.Views.CouplerBarText.Choice, _session.CouplerBar, below: 4, above: 4);
            couplers.IsCheckedChanged += (_, _) => _session.SetCouplerBar(couplers.IsChecked == true);
            left.Children.Add(Heading(Ripieno.Player.Views.CouplerBarText.Title, first: false));
            left.Children.Add(Muted(Ripieno.Player.Views.CouplerBarText.Explained));
            left.Children.Add(couplers);
        }
        var right = _organMidi ? OrganKeyboards() : GlobalKeyboards();
        return Columns(left, right);
    }

    /// <summary>The user's own console (one for every organ): how many keyboards, the pedalboard, and where each is connected.</summary>
    private Control GlobalKeyboards()
    {
        var s = _session.Settings;
        var (manuals, pedal) = GeneralSettings.GlobalLayout(s);
        var count = Box(Enumerable.Range(1, 6).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)), manuals - 1, 80);
        var withPedal = Check(L.T("con pedaliera"), pedal, below: 0);
        withPedal.Margin = new Thickness(18, 0, 0, 0);
        var picture = new Border { ClipToBounds = true, Margin = new Thickness(0, 0, 0, 10) };
        var status = Muted("");
        var currents = new List<Func<MidiBinding>>();
        var keyRows = new KeyboardRows(_session, () => Owner);
        bool filling = false, rowsPedal = pedal;
        double natural = 0;
        Control? top = null, foot = null;
        // The drawn console as tall as WPF draws it, but never taller than the tab shows: with 6 manuals and the
        // pedalboard at 1280x720 the WPF picture ran off the bottom, here the keyboards get smaller and stay whole
        void FitPicture()
        {
            double room = natural;
            if (_content.Parent is ScrollViewer { Bounds.Height: > 0 } viewer && top != null && foot != null)
                room = viewer.Bounds.Height - _content.Padding.Top - _content.Padding.Bottom - top.Bounds.Height - foot.Bounds.Height - picture.Margin.Bottom;
            picture.Height = Math.Max(160, Math.Min(natural, room));
        }
        var hint = Muted(GeneralSettings.GlobalHint);

        MidiBinding[] Current() => currents.Select(c => c()).ToArray();
        void Save()
        {
            if (filling || currents.Count == 0) return;
            status.Text = GeneralSettings.SaveGlobal(_session, count.SelectedIndex + 1, withPedal.IsChecked == true, Current());
        }
        void Build(MidiBinding[]? carry, bool carryPedal)
        {
            filling = true;
            keyRows.Clear();
            currents.Clear();
            int n = count.SelectedIndex + 1;
            bool p = withPedal.IsChecked == true;
            var bindings = GeneralSettings.GlobalRows(s, n, p, carry, carryPedal);
            // The console drawn in our theme over the rows: a tap on a keyboard = its «Premi un tasto…»
            var learners = new List<Func<Task>>();
            var drawn = GeneralSettings.GlobalDrawn(n, p);
            var keyboards = new Controls.KeyboardsView(_session, GeneralSettings.PickKeysLook, GeneralSettings.PickPedalsLook, drawn, p)
            {
                Compact = true, PickToConnect = true,
            };
            // As the WPF picture: 90 per manual + 150 for the pedalboard, as wide as the column (was 300 for any count)
            natural = 90 * n + (p ? 150 : 20);
            FitPicture();
            ToolTip.SetTip(keyboards, GeneralSettings.PickKeysTip);
            // beside each keyboard what plays it (MIDI input and channel, the computer's keys): GeneralSettings.KeyboardSource
            void Sources() => keyboards.ShowSources(currents.Select((c, k) => GeneralSettings.KeyboardSource(c(), ComputerKeysChoice.IsChosen(s, p ? k : k + 1))).ToList());
            keyboards.Tapped += async i =>
            {
                if ((uint)i >= (uint)learners.Count) return;
                await learners[i]();
                Sources();
            };
            picture.Child = keyboards;
            _lightKey = m => { if (GeneralSettings.LightGlobalKey(m, drawn, Current())) keyboards.Refresh(); };
            if (_lampPc != null) ComputerKeyboard.Played -= _lampPc;
            _lampPc = (number, note, on) =>
            {
                int row = p ? number : number - 1;
                if ((uint)row >= (uint)drawn.Count) return;
                drawn[row].SetMidiNoteState(note, on ? 100 : 0);
                keyboards.Refresh();
            };
            ComputerKeyboard.Played += _lampPc;
            for (int i = 0; i < bindings.Length; i++)
            {
                // the row is KeyboardRows' (shared with the organ settings' «Tastiere» tab)
                int number = p ? i : i + 1;
                var made = keyRows.Row(GeneralSettings.GlobalRowName(i, p), bindings[i], number, _ => Save());
                learners.Add(made.Learn);
                currents.Add(made.Current);
            }
            rowsPedal = p;
            filling = false;
            Sources();
            status.Text = GeneralSettings.GlobalShown(_session, n, p, carry == null && GeneralSettings.GlobalSaved(s, n, p));
        }
        void LayoutChanged()
        {
            if (filling) return;
            // The rows already set stay on the same keyboards (pedal on pedal, manuals from the bottom), then all is saved
            Build(Current(), rowsPedal);
            Save();
        }
        count.SelectionChanged += (_, _) => LayoutChanged();
        withPedal.IsCheckedChanged += (_, _) => LayoutChanged();
        Build(null, false);
        var forget = Small(L.T("Dimentica"), () =>
        {
            GeneralSettings.ForgetGlobal(s);
            Build(null, false);
        });
        // The drawn console under the choices, big (WPF), «Dimentica» under it; the rows go to the left column
        var choices = Row(Label(L.T("Tastiere manuali")), count, withPedal);
        choices.Margin = new Thickness(0, 0, 0, 10);
        top = new StackPanel { Children = { Heading(GeneralSettings.GlobalTitle), hint, choices, PickLine() } };
        foot = Beside(forget, status, 8);
        var column = new StackPanel { Children = { top, picture, foot } };
        column.SizeChanged += (_, _) => FitPicture();
        if (_content.Parent is ScrollViewer viewer)
        {
            void Resized(object? sender, SizeChangedEventArgs e) => FitPicture();
            viewer.SizeChanged += Resized;
            column.DetachedFromVisualTree += (_, _) => viewer.SizeChanged -= Resized;
        }
        return column;
    }

    /// <summary>
    /// The right column of the MIDI tab for one organ (Impostazioni organo › Tastiere, 30 Nov 2026): the organ's own
    /// keyboards and pedalboard drawn (a tap = «Premi un tasto…» for it, KeyboardsView.PickToConnect), the keys played
    /// light up on them; «Dimentica» = back to the general console.
    /// </summary>
    /// <summary>The one line over the drawn console that says how to connect it: a tap or a click on a keyboard.</summary>
    private static TextBlock PickLine(string? more = null) => new()
    {
        Text = GeneralSettings.PickKeysTip + (more == null ? "" : "\n" + more), FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 8),
    };

    private Control OrganKeyboards()
    {
        if (_session.Organ is not { } organ) return Muted(L.T("Nessun organo caricato."));
        bool pedal = organ.Odf.HasPedals;
        var keyboards = new Controls.KeyboardsView(_session, GeneralSettings.PickKeysLook, GeneralSettings.PickPedalsLook)
        {
            Compact = true, PickToConnect = true, RightRoom = Controls.KeyboardVolumes.RoomFor(_session),
        };
        var picture = new Border { ClipToBounds = true, Margin = new Thickness(0, 0, 0, 10), Height = 90 * Math.Max(1, organ.ConsoleManuals.Count - (pedal ? 1 : 0)) + (pedal ? 150 : 20), Child = new Controls.KeyboardVolumes(_session, keyboards) };
        var status = Muted("");
        var forget = Small(L.T("Dimentica"), () =>
        {
            _session.ForgetOrganManualMidi();
            Show(SettingsTab.Midi);
        });
        ToolTip.SetTip(forget, L.T("Questo organo torna a usare le tastiere delle impostazioni generali"));
        return new StackPanel
        {
            Children =
            {
                Heading(L.T("Tastiere di questo organo")),
                Muted(L.T("Le tastiere di questo organo e a quale ingresso e canale è collegata ognuna: valgono solo per lui e vincono sulle impostazioni generali. Ogni modifica si salva da sola.")),
                Muted(Controls.KeyboardVolumes.RoomFor(_session) > 0 ? Ripieno.Player.Views.CouplerBarText.VolumesShort : ""),
                PickLine(Ripieno.Player.Views.CouplerBarText.PickVolumeTip),
                new Controls.GeneralVolumeRow(_session),
                picture,
                Beside(forget, status, 8),
            },
        };
    }

    // ------------------------------------------------------------------ Cartelle

    private Control FoldersTab()
    {
        var s = _session.Settings;
        var cacheText = Mono(s.CacheRoot);
        var cacheSummary = Muted(GeneralSettings.CacheSummary(s.CacheRoot));
        var folders = new StackPanel();
        void FillFolders()
        {
            folders.Children.Clear();
            foreach (var folder in GeneralSettings.OrganFolders(s))
            {
                string kept = folder;
                var line = Mono(GeneralSettings.FolderLine(folder));
                line.TextWrapping = TextWrapping.NoWrap;
                line.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(line, folder);
                var remove = Folder(L.T("Rimuovi"), left: 12, clicked: () =>
                {
                    GeneralSettings.RemoveOrganFolder(s, kept);
                    FillFolders();
                    _libraryChanged?.Invoke();
                });
                remove.Padding = new Thickness(18, 8);
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                DockPanel.SetDock(remove, Dock.Right);
                line.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(remove);
                row.Children.Add(line);
                folders.Children.Add(row);
            }
            if (folders.Children.Count == 0)
            {
                var none = Muted(L.T("Nessuna."));
                none.Margin = default;
                folders.Children.Add(none);
            }
            cacheText.Text = s.CacheRoot;
            cacheSummary.Text = GeneralSettings.CacheSummary(s.CacheRoot);
        }
        FillFolders();
        var change = Folder(L.T("Cambia…"), clicked: async () =>
        {
            if (GeneralSettings.OrganImportRunning?.Invoke() == true)
            {
                await TouchChoice.Tell(Owner, GeneralSettings.ImportRunningTitle, GeneralSettings.ImportRunningText);
                return;
            }
            if (await PickFolder(L.T("Dove salvare le cache degli organi"), s.CacheRoot) is not { } folder) return;
            if (GeneralSettings.ChangeCacheFolder(s, folder) is not { } told) return;
            FillFolders();
            _libraryChanged?.Invoke();
            await TouchChoice.Tell(Owner, told.Title, told.Text);
        });
        ToolTip.SetTip(change, L.T("Dove vanno le cache nuove (per esempio un disco più grande). Quelle già fatte restano dove sono e si vedono lo stesso"));
        var add = Folder(L.T("+ Aggiungi una cartella di organi"), clicked: async () =>
        {
            if (await PickFolder(L.T("Dove cerco gli organi già pronti?"), null) is not { } folder) return;
            GeneralSettings.AddOrganFolder(s, folder);
            FillFolders();
            _libraryChanged?.Invoke();
        });
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 8, 0, 0);
        cacheText.Margin = new Thickness(0, 0, 0, 8);
        cacheSummary.Margin = new Thickness(0, 8, 0, 0);
        var others = Muted(L.T("Altre cartelle con organi"));
        others.Margin = new Thickness(0, 18, 0, 6);
        ToolTip.SetTip(others, L.T("Cartelle con file .organ di GrandOrgue o organi Hauptwerk ancora senza la loro cache Ripieno (anche nelle sottocartelle)"));
        // The WPF text, whole
        var organsHint = Muted(L.T("Ogni organo ha una sola cache Ripieno (.ripienoCache), fatta dal tuo sample set per questo computer, con tutti i microfoni alla qualità massima: si fa al primo caricamento e poi l'organo si carica da lì, a qualsiasi qualità. Qui sotto la cartella dove Ripieno le salva; Ripieno le mostra nella pagina iniziale."));
        var left = new StackPanel
        {
            Children =
            {
                Heading(L.T("Organi")), organsHint, cacheText, Row(change, Folder(L.T("Apri"), left: 10, clicked: () => _ = OpenFolder(s.CacheRoot))), cacheSummary,
                others, folders, add, AllCaches(),
            },
        };

        // The hymn archive and the recordings
        var songsText = Mono(GeneralSettings.SongsFolderLine(s));
        var moments = Muted(GeneralSettings.SongsFolderStatus(s.SongsFolder));
        var recordings = Mono(GeneralSettings.RecordingsFolder(s));
        Button? clearSongs = null, defaultRecordings = null;
        void FillRight()
        {
            songsText.Text = GeneralSettings.SongsFolderLine(s);
            moments.Text = GeneralSettings.SongsFolderStatus(s.SongsFolder);
            recordings.Text = GeneralSettings.RecordingsFolder(s);
            if (clearSongs != null) clearSongs.IsEnabled = s.SongsFolder != null;
            if (defaultRecordings != null) defaultRecordings.IsEnabled = !string.IsNullOrWhiteSpace(s.Recording.Folder);
        }
        var chooseSongs = Folder(L.T("Scegli la cartella…"), clicked: async () =>
        {
            // The archive seen as in the song bar's picker: the moments in the order of the Mass, each with its count
            string? archive = CantoLibrary.Root(s);
            var request = new PickRequest(CantiFolders.ArchiveDialogTitle, PickMode.Folder, [Ripieno.Player.Engine.Liturgy.CantoPackage.Extension])
                { Root = archive, Start = archive ?? s.MidiFolder };
            if (await TouchFilePicker.Open(Owner, request) is not { } folder) return;
            if (GeneralSettings.SetSongsFolder(s, folder) is { } notice) await TouchChoice.Tell(Owner, notice.Title, notice.Text);
            if (GeneralSettings.NetworkSongsNotice(s.SongsFolder) is { } network) await TouchChoice.Tell(Owner, network.Title, network.Text);
            FillRight();
        });
        clearSongs = Folder(L.T("Nessuna"), left: 8, clicked: () => { GeneralSettings.SetSongsFolder(s, null); FillRight(); });
        ToolTip.SetTip(clearSongs, L.T("Senza archivio, la scelta del brano si apre nella cartella dell'ultimo file scelto"));
        var chooseRecordings = Folder(L.T("Scegli la cartella…"), clicked: async () =>
        {
            if (await PickFolder(L.T("Dove salvare le registrazioni"), s.Recording.Folder ?? AudioRecorder.Folder) is not { } folder) return;
            GeneralSettings.SetRecordingsFolder(s, folder);
            FillRight();
        });
        defaultRecordings = Folder(L.T("Torna a Documenti"), left: 8, clicked: () => { GeneralSettings.SetRecordingsFolder(s, null); FillRight(); });
        FillRight();
        // Ripieno's own working files on another disk (WorkFolderChoice = owner): done at the next start
        async Task ChangeWork(string? folder)
        {
            if (GeneralSettings.OrganImportRunning?.Invoke() == true)
            {
                await TouchChoice.Tell(Owner, GeneralSettings.ImportRunningTitle, GeneralSettings.ImportRunningText);
                return;
            }
            if (WorkFolderChoice.Change(folder, OrganSession.WorkFolder, s.LibraryFolders.Append(s.CacheRoot)) is { } why) await TouchChoice.Tell(Owner, WorkFolderChoice.Title, why);
            else if (await TouchChoice.Confirm(Owner, WorkFolderChoice.Title, WorkFolderChoice.Changed, WorkFolderChoice.RestartNow, OrganImportFlow.Later)) Restart();
        }
        var work = Mono(OrganSession.WorkFolder);
        work.Margin = new Thickness(0, 0, 0, 8);
        var chooseWork = Folder(L.T("Cambia…"), clicked: async () =>
        {
            if (await PickFolder(WorkFolderChoice.Title, OrganSession.WorkFolder) is { } folder) await ChangeWork(folder);
        });
        var defaultWork = Folder(L.T("Predefinita"), left: 8, clicked: () => _ = ChangeWork(null));
        songsText.Margin = recordings.Margin = new Thickness(0, 0, 0, 8);
        moments.Margin = new Thickness(0, 8, 0, 0);
        var right = new StackPanel
        {
            Children =
            {
                Heading(L.T("Canti")), Muted(L.T("L'archivio dei canti: una cartella sola per tutti. I momenti della Messa (Ingresso, Santo…) sono scritti dentro ogni canto e si scelgono nella pagina Canti.")),
                songsText, Row(chooseSongs, clearSongs), moments,
                Heading(L.T("Registrazioni"), first: false), Muted(L.T("Dove finiscono i file del pulsante «Registra».")),
                recordings, Row(chooseRecordings, defaultRecordings, Folder(L.T("Apri"), left: 8, clicked: () => _ = OpenFolder(GeneralSettings.RecordingsFolder(s)))),
                Heading(WorkFolderChoice.Title, first: false), Muted(WorkFolderChoice.Hint),
                work, Row(chooseWork, defaultWork, Folder(L.T("Apri"), left: 8, clicked: () => _ = OpenFolder(OrganSession.WorkFolder))),
            },
        };
        return Columns(left, right);
    }

    /// <summary>«Crea tutte le cache…» (WPF SettingsView, Cartelle): the cache of every organ of the folders that has none yet.</summary>
    private Control AllCaches()
    {
        var all = Small(L.T("Crea tutte le cache…"), () => _makeAllCaches?.Invoke());
        all.Padding = new Thickness(18, 10);
        all.Margin = new Thickness(0, 10, 0, 0);
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.IsVisible = _makeAllCaches != null;
        ToolTip.SetTip(all, L.T("La cache Ripieno di ogni organo delle tue cartelle che non ce l'ha ancora, uno dopo l'altro (anche di sera, poi il PC si spegne)"));
        return all;
    }

    /// <summary>A folder of the «Cartelle» tab, with Ripieno's picker.</summary>
    /// <summary>
    /// The standard folders (caches, organs, recordings): in the system's window, as the import asks them
    /// (SystemFilePicker.Folder). The folder of the canti is chosen in Ripieno's own, which shows the archive by moments.
    /// </summary>
    private Task<string?> PickFolder(string title, string? start) =>
        Owner is { } owner ? SystemFilePicker.Folder(owner, title, start) : Task.FromResult<string?>(null);

    /// <summary>The folder in the system's file manager (made first when missing).</summary>
    private async Task OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            if (Owner?.Launcher is { } launcher && await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder))) return;
            throw new IOException(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartella non aperta " + folder, ex);
            await TouchChoice.Tell(Owner, L.T("Non riesco ad aprire la cartella"), ex.Message);
        }
    }

    // ------------------------------------------------------------------ Registrazione e altro

    private Control MoreTab()
    {
        var s = _session.Settings;
        var format = Box(GeneralSettings.AudioFormats, s.Recording.AudioFormat.ToString());
        ToolTip.SetTip(format, GeneralSettings.AudioFormatTip);
        var midi = Check(GeneralSettings.MidiFileText, s.Recording.Midi, below: 6);
        var (bpmTag, metreTag) = GeneralSettings.RecordingTags(s);
        var bpm = Box(GeneralSettings.Bpms, bpmTag, 110);
        var metre = Box(GeneralSettings.Metres, metreTag, 80);
        void Save() => GeneralSettings.SaveRecording(s, TagOf(format, GeneralSettings.AudioFormats), midi.IsChecked == true, TagOf(bpm, GeneralSettings.Bpms), TagOf(metre, GeneralSettings.Metres));
        format.SelectionChanged += (_, _) => Save();
        midi.IsCheckedChanged += (_, _) => Save();
        bpm.SelectionChanged += (_, _) => Save();
        metre.SelectionChanged += (_, _) => Save();
        // The box takes what the column leaves, up to its width: on a small screen it ran against «Lingua»
        var audioFile = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = 420 } } };
        audioFile.Children.AddRange([Sized(Label(GeneralSettings.AudioFormatLabel), 200), format]);
        audioFile.Children[0].VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(format, 1);
        var left = new StackPanel
        {
            Children =
            {
                Heading(L.T("Registrazione")), Muted(GeneralSettings.RecordingHint),
                audioFile, midi,
                Row(Sized(Label(L.T("Tempo per MIDI e partitura")), 200), bpm, Label2(L.T("Metro")), metre),
            },
        };

        // The language: a flag beside each, big enough to touch (14 Nov 2026, user); saved now, it applies at the next start
        List<(string Code, Button Button)> languages = [];
        languages.AddRange(Languages.All.Select(l => (l.Code, Language(l))));
        var choices = new WrapPanel();
        choices.Children.AddRange(languages.Select(l => l.Button));
        void Mark()
        {
            // the language kept may be one whose file is no longer there: then the one Ripieno is speaking
            string chosen = Languages.Find(s.Language)?.Code ?? L.Language;
            // As the WPF buttons: the language chosen in a brass frame, the words as on the others
            foreach (var (code, button) in languages)
            {
                button.BorderBrush = code == chosen ? Look.Brass : Look.Line;
                button.Background = code == chosen ? Look.PanelHi : global::Avalonia.Media.Brushes.Transparent;
            }
        }
        Button Language(LanguageInfo language)
        {
            var button = Look.Classic(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children = { new LanguageFlag { Language = language, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = language.Name, VerticalAlignment = VerticalAlignment.Center } },
            });
            // App.xaml «TabButton» at 52 high, 16 type (WPF SettingsView)
            button.Height = 52;
            button.FontSize = 16;
            button.Margin = new Thickness(0, 0, 12, 12);
            button.Click += async (_, _) =>
            {
                if (!GeneralSettings.ChooseLanguage(s, language.Code)) return;
                Mark();
                // asked in the language chosen
                if (await TouchChoice.Confirm(Owner, language.SwitchTitle, language.SwitchText, language.Restart, language.Later)) Restart();
            };
            return button;
        }
        Mark();
        var credits = Small(CreditsText.Title + "…", () => new CreditsWindow().ShowDialog(Owner!));
        ToolTip.SetTip(credits, L.T("Chi ha fatto quello che Ripieno contiene: codice, librerie, suoni, foto"));
        credits.HorizontalAlignment = HorizontalAlignment.Left;
        var check = Small(SelfCheck.Button, () => _ = CheckRipieno());
        // (no tip: the same words are written under it, and the tip stayed over the box that opens)
        check.HorizontalAlignment = HorizontalAlignment.Left;
        var right = new StackPanel
        {
            Children =
            {
                Heading(L.T("Lingua")), Muted(GeneralSettings.LanguageHint), choices,
                Muted(string.Join("\n", Languages.Faults)),
                new Border { Height = 12 }, credits,
                new Border { Height = 12 }, check, Muted(SelfCheck.Tip),
            },
        };
        // A newer Ripieno: looked for at the start or now (ProgramUpdate = owner, the question is the window's)
        var look = Small(ProgramUpdate.LookNow, () => { if (Owner is MainWindow main) _ = main.LookForNewerNowAsync(); });
        look.HorizontalAlignment = HorizontalAlignment.Left;
        var lookAlways = Check(ProgramUpdate.LookLabel, s.LookForUpdates, above: 6, below: 0);
        lookAlways.IsCheckedChanged += (_, _) => { s.LookForUpdates = lookAlways.IsChecked == true; s.Save(); };
        right.Children.AddRange([new Border { Height = 12 }, look, lookAlways, Muted(ProgramUpdate.LookTip)]);
        // Only a Ripieno started from an AppImage has an icon of its own to keep (LinuxLauncher = owner)
        if (LinuxLauncher.Offered)
        {
            var launcher = Check(LinuxLauncher.Label, s.Launcher != false, LinuxLauncher.Tip, above: 12);
            launcher.IsCheckedChanged += (_, _) => LinuxLauncher.Set(s, launcher.IsChecked == true);
            right.Children.Add(launcher);
        }
        return Columns(left, right);
    }

    /// <summary>«Controlla Ripieno…»: the checks of <see cref="SelfCheck"/> (the owner) in a box, the report copied or saved.</summary>
    private async Task CheckRipieno()
    {
        IReadOnlyList<CheckLine> lines = [];
        await TouchChoice.WhileBusy(Owner, SelfCheck.Checking, _ => lines = SelfCheck.Run(_session));
        await ReportBox.ShowAsync(Owner, SelfCheck.Title, SelfCheck.Shown(lines), () => SelfCheck.Report(lines), SelfCheck.Close);
    }

    /// <summary>Ripieno started again (a language chosen): this one closes, a new one opens.</summary>
    private void Restart()
    {
        if (Owner is MainWindow main) _ = main.RestartAsync(); else Ripieno.Avalonia.SingleInstance.Restart();
    }
}
