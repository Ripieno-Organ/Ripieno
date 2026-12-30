using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Impostazioni organo › «Suono» (WPF SettingsView, organ mode): volume, brightness, detune, tail, temperament and
/// diapason; the enrichment of the sound; reverb, noises and the level of each microphone. Every change is heard at once
/// and kept for the organ. Ranges, lists, texts and what a change writes: <see cref="OrganSoundSettings"/>, shared with
/// the WPF tab. Three columns, nothing to scroll.
/// </summary>
internal sealed class OrganSoundPage
{
    private readonly OrganSession _session;
    private readonly OrganAudio _audio;
    private bool _filling;

    public Control View { get; }

    public OrganSoundPage(OrganSession session)
    {
        _session = session;
        _audio = session.OrganAudio!;
        // As the WPF tab (19 Nov 2026): two columns 40 apart in a page that scrolls; the sound on the left, the
        // enrichment, the reverb and the noises on the right
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,40,*") };
        grid.Children.Add(SoundColumn());
        var right = new StackPanel { Children = { EnrichmentColumn(), RoomColumn() } };
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        View = new ScrollViewer { Margin = new Thickness(24, 12), AllowAutoHide = false, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = grid };
    }

    /// <summary>The page, or a line when no organ is loaded with its sound.</summary>
    public static Control Create(OrganSession session) =>
        session.OrganAudio == null ? Look.Text(L.T("Carica un organo per provare l'audio."), 17, Look.Muted) : new OrganSoundPage(session).View;

    private void Changed()
    {
        if (!_filling) OrganSoundSettings.Changed(_session);
    }

    // ------------------------------------------------------------------ pieces

    /// <summary>A heading of the right column (WPF: 16, semi-bold).</summary>
    private static TextBlock Heading(string text, bool first = true) => new()
    {
        Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, Margin = new Thickness(0, first ? 0 : 14, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>App.xaml «MutedText».</summary>
    private static TextBlock Muted(string text) => new()
    {
        Text = text, FontSize = 13, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The rows of the WPF tab: 200 for the name, the slider, 90 for the value, at most 560 wide.</summary>
    /// <remarks>Left-aligned as in WPF: the slider and the box take their own width, not the whole column.</remarks>
    private static Grid RowGrid() => new() { ColumnDefinitions = new ColumnDefinitions("200,*,90"), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>A row: name, slider, value; <paramref name="changed"/> gets the new value (not while the page fills itself).</summary>
    private Control SliderRow(Control name, double min, double max, double step, double value, Func<double, string> show, Action<double> changed, out Slider slider)
    {
        var shown = new TextBlock { Text = show(value), FontSize = 14, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var made = new Slider
        {
            Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, Value = Math.Clamp(value, min, max),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0), MinHeight = 0, Height = 30,
            // WPF: the star column of a left-aligned grid = about the slider's own width
            Width = 110, HorizontalAlignment = HorizontalAlignment.Left,
        };
        made.ValueChanged += (_, e) =>
        {
            shown.Text = show(e.NewValue);
            if (!_filling) changed(e.NewValue);
        };
        slider = made;
        var row = RowGrid();
        name.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        Grid.SetColumn(made, 1);
        row.Children.Add(made);
        Grid.SetColumn(shown, 2);
        row.Children.Add(shown);
        return row;
    }

    private Control SliderRow(string name, double min, double max, double step, double value, Func<double, string> show, Action<double> changed, string? tip = null)
    {
        var label = Muted(name);
        if (tip != null) ToolTip.SetTip(label, tip);
        return SliderRow(label, min, max, step, value, show, changed, out _);
    }

    private static ComboBox Box(IReadOnlyList<GeneralSettings.Choice> choices, string? tag)
    {
        var box = new ComboBox { MinHeight = 34, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(0) };
        foreach (var c in choices) box.Items.Add(c.Text);
        box.SelectedIndex = tag == null ? 0 : GeneralSettings.IndexOf(choices, tag);
        return box;
    }

    private static Control Labelled(string name, Control control, string? tip = null)
    {
        var label = Muted(name);
        if (tip != null) ToolTip.SetTip(label, tip);
        var row = RowGrid();
        row.Children.Add(label);
        Grid.SetColumn(control, 1);
        Grid.SetColumnSpan(control, 2);
        control.Margin = new Thickness(0, 6);
        row.Children.Add(control);
        return row;
    }

    private static CheckBox Check(string text, bool on, string? tip = null)
    {
        var check = new CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, Margin = new Thickness(0, 6),
        };
        if (tip != null) ToolTip.SetTip(check, tip);
        return check;
    }

    // ------------------------------------------------------------------ volume, tuning

    private Control SoundColumn()
    {
        var a = _audio;
        var tail = Box(OrganSoundSettings.Tails, OrganSoundSettings.TailTag(a));
        tail.SelectionChanged += (_, _) =>
        {
            a.ReleaseTailMs = OrganSoundSettings.TailOf(OrganSoundSettings.Tails[Math.Max(0, tail.SelectedIndex)].Tag);
            Changed();
        };
        string? organPath = _session.Loaded?.OrganPath;
        var temperaments = OrganSoundSettings.TemperamentChoices(organPath, _session.Loaded?.Sound.Pipes);
        var temperament = Box(temperaments, OrganSoundSettings.TemperamentTag(a, organPath));
        temperament.SelectionChanged += (_, _) =>
        {
            if (temperament.SelectedIndex >= 0) a.Temperament = temperaments[temperament.SelectedIndex].Tag;
            Changed();
        };
        // The row says the A the cents give (28 Dec 2026, user: «voglio 440 Hz»)
        var pitchName = Muted(OrganSoundSettings.PitchTextAt(a.PitchCents));
        var pitch = SliderRow(pitchName, OrganSoundSettings.PitchMin, OrganSoundSettings.PitchMax, 1, a.PitchCents,
            OrganSoundSettings.Cents, v => { a.PitchCents = v; pitchName.Text = OrganSoundSettings.PitchTextAt(v); Changed(); }, out var pitchSlider);
        ToolTip.SetTip(pitch, OrganSoundSettings.PitchTip);
        var presets = Box(OrganSoundSettings.PitchPresets, null);
        ToolTip.SetTip(presets, OrganSoundSettings.PresetTip);
        presets.SelectionChanged += (_, _) =>
        {
            // a preset moves the slider, which keeps and applies the diapason
            if (presets.SelectedIndex > 0 && int.TryParse(OrganSoundSettings.PitchPresets[presets.SelectedIndex].Tag, out int cents)) pitchSlider.Value = cents;
        };
        // The WPF title (App.xaml «Title», 40 from the top) and its hint
        var title = new TextBlock { Text = OrganSoundSettings.Title(_session), FontFamily = Look.Display, FontSize = 34, Foreground = Look.Ink, Margin = new Thickness(0, 40, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var hint = Muted(OrganSoundSettings.Hint);
        hint.Margin = new Thickness(0, 8, 0, 12);
        return new StackPanel
        {
            Children =
            {
                title,
                hint,
                // The top bar's volume, the same value (OrganSession.SetMasterVolume): the bar follows through VolumeChanged
                SliderRow(OrganSoundSettings.VolumeText, PlayerSettings.VolumeMinDb, PlayerSettings.VolumeMaxDb, 1, _session.VolumeDb, OrganSoundSettings.Db,
                    v => _session.SetMasterVolume(v), OrganSoundSettings.VolumeTip),
                SliderRow(OrganSoundSettings.GainText, OrganSoundSettings.GainMin, OrganSoundSettings.GainMax, 1, a.GainDb, OrganSoundSettings.Db, v => { a.GainDb = v; Changed(); },
                    OrganSoundSettings.GainTip),
                SliderRow(OrganSoundSettings.BrightnessText, OrganSoundSettings.BrightnessMin, OrganSoundSettings.BrightnessMax, 1, a.BrightnessDb, OrganSoundSettings.Db, v => { a.BrightnessDb = v; Changed(); }),
                SliderRow(OrganSoundSettings.DetuneText, 0, OrganSoundSettings.DetuneMax, OrganSoundSettings.DetuneStep, a.RandomDetuneCents, OrganSoundSettings.Detune,
                    v => { a.RandomDetuneCents = v; Changed(); }, OrganSoundSettings.DetuneTip),
                Labelled(OrganSoundSettings.TailText, tail),
                Labelled(OrganSoundSettings.TemperamentText, temperament, OrganSoundSettings.TemperamentTipFor(_session)),
                Labelled("", Muted(OrganSoundSettings.TemperamentNote(_session))),
                pitch,
                Labelled("", presets),
            },
        };
    }

    // ------------------------------------------------------------------ enrichment

    private Control EnrichmentColumn()
    {
        var a = _audio;
        var stack = new StackPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 24, 0, 0) };
        void Fill()
        {
            _filling = true;
            stack.Children.Clear();
            stack.Children.Add(Heading(OrganSoundSettings.EnrichmentTitle));
            string set = OrganSoundSettings.DescribeSet(_session.Loaded?.Analysis);
            if (set.Length > 0)
            {
                var analysis = Muted(set);
                analysis.Margin = new Thickness(0, 4, 0, 0);
                stack.Children.Add(analysis);
            }
            // Spento / Naturale / Ricco as the WPF round buttons
            var levels = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (level, text, tip) in OrganSoundSettings.Levels)
            {
                var button = new RadioButton { Content = text, GroupName = "Enrichment", FontSize = 13, Foreground = Look.Ink, MinHeight = 0, Margin = new Thickness(0, 0, 16, 0), IsChecked = a.EnrichmentLevel == level };
                button.IsCheckedChanged += (_, _) =>
                {
                    if (button.IsChecked != true || _filling) return;
                    // the session sets everything at once, then the controls are read back
                    _session.SetEnrichmentLevel(level);
                    Dispatcher.UIThread.Post(() => { Fill(); RoomRefill?.Invoke(); });
                };
                ToolTip.SetTip(button, tip);
                levels.Children.Add(button);
            }
            stack.Children.Add(levels);
            var stereo = Check(OrganSoundSettings.StereoText, a.SimulatedStereoOn, OrganSoundSettings.StereoTip);
            var width = SliderRow(stereo, 0, 100, 5, Math.Clamp(a.StereoWidth, 0, 1) * 100, OrganSoundSettings.Percent, v => { a.StereoWidth = v / 100; Changed(); }, out var widthSlider);
            widthSlider.IsEnabled = a.SimulatedStereoOn;
            stereo.IsCheckedChanged += (_, _) =>
            {
                a.SimulatedStereoOn = stereo.IsChecked == true;
                widthSlider.IsEnabled = a.SimulatedStereoOn;
                Changed();
            };
            width.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(width);
            var room = Check(OrganSoundSettings.StereoRoomText, a.StereoRoom, OrganSoundSettings.StereoRoomTip);
            room.IsEnabled = a.SimulatedStereoOn;
            room.IsCheckedChanged += (_, _) => { a.StereoRoom = room.IsChecked == true; Changed(); };
            stereo.IsCheckedChanged += (_, _) => room.IsEnabled = stereo.IsChecked == true;
            stack.Children.Add(room);
            void Switch(string text, bool on, string tip, Action<bool> set)
            {
                var check = Check(text, on, tip);
                check.IsCheckedChanged += (_, _) => { set(check.IsChecked == true); Changed(); };
                stack.Children.Add(check);
            }
            Switch(OrganSoundSettings.AllStereoText, a.AllStereo, OrganSoundSettings.AllStereoTip + "\n" + OrganSoundSettings.SurroundNow(_session), v => a.AllStereo = v);
            Switch(OrganSoundSettings.ReleaseExtText, a.ReleaseExtensionOn, OrganSoundSettings.ReleaseExtTip, v => a.ReleaseExtensionOn = v);
            Switch(OrganSoundSettings.LoopSmoothText, a.LoopSmoothingOn, OrganSoundSettings.LoopSmoothTip, v => a.LoopSmoothingOn = v);
            Switch(OrganSoundSettings.SwellBoxText, a.SwellBoxDarkens, OrganSoundSettings.SwellBoxTip, v => a.SwellBoxDarkens = v);
            Switch(OrganSoundSettings.AutoLevelText(a, _session.LevelTrimDb(a)), a.AutoLevelOn, OrganSoundSettings.AutoLevelTip, v => a.AutoLevelOn = v);
            _filling = false;
        }
        Fill();
        return stack;
    }

    /// <summary>Fills the room column again (an enrichment level changes the reverb too).</summary>
    private Action? RoomRefill;

    // ------------------------------------------------------------------ reverb, noises, microphones

    private Control RoomColumn()
    {
        var a = _audio;
        var stack = new StackPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        TextBlock status = Muted("");
        void Fill()
        {
            _filling = true;
            stack.Children.Clear();
            // a new line each time: the old one still belongs to the row just thrown away
            string said = status.Text ?? "";
            status = Muted(said);
            var rooms = OrganSoundSettings.ReverbRooms(a);
            var on = Check(OrganSoundSettings.ReverbText, a.ReverbOn, OrganSoundSettings.ReverbTip);
            var room = Box(rooms, OrganSoundSettings.ReverbTag(a));
            room.IsEnabled = a.ReverbOn;
            var wet = SliderRow(Muted(OrganSoundSettings.WetText), OrganSoundSettings.WetMin, OrganSoundSettings.WetMax, 1, a.ReverbWetDb, OrganSoundSettings.Db,
                v => { a.ReverbWetDb = v; ReverbChanged(); }, out var wetSlider);
            wetSlider.IsEnabled = a.ReverbOn;
            on.IsCheckedChanged += (_, _) =>
            {
                a.ReverbOn = on.IsChecked == true;
                room.IsEnabled = wetSlider.IsEnabled = a.ReverbOn;
                ReverbChanged();
            };
            room.SelectionChanged += (_, _) =>
            {
                if (room.SelectedIndex >= 0) a.ReverbRoom = rooms[room.SelectedIndex].Tag;
                ReverbChanged();
            };
            var roomRow = RowGrid();
            on.VerticalAlignment = VerticalAlignment.Center;
            roomRow.Children.Add(on);
            Grid.SetColumn(room, 1);
            room.Margin = new Thickness(0, 6);
            room.HorizontalAlignment = HorizontalAlignment.Left;
            roomRow.Children.Add(room);
            stack.Children.Add(roomRow);
            stack.Children.Add(wet);
            var file = Look.Classic(OrganSoundSettings.ReverbFileText, clicked: () => _ = PickReverbFile(Fill));
            ToolTip.SetTip(file, OrganSoundSettings.ReverbFileTip);
            var fileRow = RowGrid();
            Grid.SetColumn(file, 1);
            Grid.SetColumnSpan(file, 2);
            file.HorizontalAlignment = HorizontalAlignment.Left;
            fileRow.Children.Add(file);
            stack.Children.Add(fileRow);
            stack.Children.Add(status);

            stack.Children.Add(new Border { Height = 24 });
            BlowerRows(stack);
            var noises = OrganSoundSettings.Noises(_session);
            foreach (var (kind, text) in noises)
            {
                var (noiseOn, db) = OrganSoundSettings.NoiseOf(a, kind);
                var check = Check(text, noiseOn);
                var row = SliderRow(check, OrganSoundSettings.NoiseMin, OrganSoundSettings.NoiseMax, 1, db, OrganSoundSettings.Db,
                    v => { OrganSoundSettings.SetNoise(a, kind, OrganSoundSettings.NoiseOf(a, kind).On, v); Changed(); }, out var slider);
                slider.IsEnabled = noiseOn;
                check.IsCheckedChanged += (_, _) =>
                {
                    OrganSoundSettings.SetNoise(a, kind, check.IsChecked == true, slider.Value);
                    slider.IsEnabled = check.IsChecked == true;
                    Changed();
                };
                stack.Children.Add(row);
            }

            // One level per microphone loaded for real, as Hauptwerk's perspective faders
            var microphones = OrganSoundSettings.HeardMicrophones(_session);
            if (microphones.Count > 1)
            {
                var heading = Heading(L.T("Microfoni"), first: false);
                ToolTip.SetTip(heading, OrganSoundSettings.MicrophonesTip);
                stack.Children.Add(heading);
                foreach (string label in microphones)
                    stack.Children.Add(SliderRow(OrganSoundSettings.MicrophoneText(label), OrganSoundSettings.MicMin, OrganSoundSettings.MicMax, 1,
                        OrganSoundSettings.MicrophoneDb(a, label), OrganSoundSettings.Db, v => { OrganSoundSettings.SetMicrophone(a, label, v); Changed(); }));
            }
            _filling = false;
        }
        void ReverbChanged()
        {
            if (_filling) return;
            OrganSoundSettings.Changed(_session);
            _ = OrganSoundSettings.ReportReverb(_session, text => status.Text = text);
        }
        RoomRefill = Fill;
        Fill();
        return stack;
    }

    /// <summary>
    /// The organ's blower (<see cref="OrganBlower"/>, 10 Dec 2026): the choice with «Ascolta» for Ripieno's models, then
    /// its volume, dimmed when it is off.
    /// </summary>
    private void BlowerRows(StackPanel stack)
    {
        var a = _audio;
        var choices = OrganSoundSettings.BlowerChoices(_session);
        var box = Box(choices, _session.BlowerChoice);
        ToolTip.SetTip(box, OrganSoundSettings.BlowerTip);
        string? Chosen() => box.SelectedIndex >= 0 ? choices[box.SelectedIndex].Tag : null;
        var words = Muted("");
        Button? listen = null;
        listen = Look.Classic(OrganSoundSettings.BlowerListen, clicked: async () =>
        {
            if (_session.BlowerPreviewing) { _session.StopBlowerPreview(); return; }
            if (Chosen() is not { } choice || OrganBlower.VoiceOf(choice) is not { } key) return;
            listen!.Content = OrganSoundSettings.BlowerStop;
            words.Text = "";
            if (!await _session.PreviewBlower(key)) words.Text = OrganSoundSettings.BlowerNoAudio;
            listen.Content = OrganSoundSettings.BlowerListen;
        });
        ToolTip.SetTip(listen, OrganSoundSettings.BlowerListenTip);
        var volume = SliderRow(Muted(OrganSoundSettings.BlowerVolumeText), OrganSoundSettings.NoiseMin, OrganSoundSettings.NoiseMax, 1, a.BlowerDb, OrganSoundSettings.Db,
            v => { a.BlowerDb = v; Changed(); }, out var slider);
        void Enable(string? choice)
        {
            slider.IsEnabled = choice is not (null or OrganBlower.Off);
            listen.IsEnabled = choice != null && OrganBlower.VoiceOf(choice) != null;
        }
        Enable(Chosen());
        box.SelectionChanged += (_, _) =>
        {
            if (_filling || Chosen() is not { } choice) return;
            _session.StopBlowerPreview();
            a.Blower = choice;
            Changed();
            Enable(choice);
        };
        stack.Children.Add(Labelled(OrganSoundSettings.BlowerText, box, OrganSoundSettings.BlowerTip));
        var listenRow = RowGrid();
        var beside = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { listen, words } };
        Grid.SetColumn(beside, 1);
        Grid.SetColumnSpan(beside, 2);
        listenRow.Children.Add(beside);
        stack.Children.Add(listenRow);
        stack.Children.Add(volume);
    }

    /// <summary>«Carica la tua chiesa…»: a WAV of an impulse response, with Ripieno's picker.</summary>
    private async Task PickReverbFile(Action refill)
    {
        if (await TouchFilePicker.Open(TopLevel.GetTopLevel(View) as Window, new PickRequest(L.T("Scegli la risposta all'impulso della tua chiesa"), PickMode.Open, [".wav"])) is not { } path) return;
        OrganSoundSettings.UseReverbFile(_session, _audio, path);
        refill();
    }
}
