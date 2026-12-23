using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Sound;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The metronome panel (the WPF program's Views/MetronomeView): tempo with −/+, typed or tapped, metre, subdivision,
/// sound, count-in, volume, accent, in the recording or not, start/stop, and a lamp on every beat. Every change is
/// saved in <see cref="PlayerSettings.Metronome"/> and pushed to the engine's metronome at once; the engine is replaced
/// when the audio restarts, so the panel re-applies the settings whenever it sees a new one. The choices and how they go
/// into the options are <see cref="MetronomeChoices"/>, shared with the WPF panel.
/// </summary>
internal sealed class MetronomeView : UserControl
{
    private readonly OrganSession _session;
    private readonly Ellipse _lamp = new() { Width = 22, Height = 22, Fill = Look.Line, Stroke = Look.Muted, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _lampTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly TextBox _bpmBox = new()
    {
        Width = 58, Height = 34, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), FontSize = 16, FontWeight = FontWeight.SemiBold,
        TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        Background = Look.PanelHi, Foreground = Look.Ink, BorderBrush = Look.Line, CornerRadius = new CornerRadius(0), CaretBrush = Look.Ink,
    };
    private readonly Slider _bpm = BarSlider.Compact(new Slider { Minimum = MetronomeChoices.MinBpm, Maximum = MetronomeChoices.MaxBpm, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 12) });
    private readonly ComboBox _metre = Menu(MetronomeChoices.Metres), _subdivision = Menu(MetronomeChoices.Subdivisions),
        _sound = Menu(MetronomeChoices.Sounds), _countIn = Menu(MetronomeChoices.CountIns);
    private readonly TextBlock _volumeLabel = Muted("");
    private readonly Slider _volume = BarSlider.Compact(new Slider { Minimum = 0, Maximum = 100, Margin = new Thickness(0, 0, 0, 8) });
    private readonly CheckBox _accent = Check(L.T("Accento sul primo battito")), _record = Check(L.T("Nel file registrato"));
    private readonly Button _start;
    private Metronome? _bound;
    private bool _filling;

    public MetronomeView(OrganSession session)
    {
        _session = session;
        _filling = true;
        // As the WPF panel (Views/MetronomeView.xaml, 20 Nov 2026): 340 wide, the classic pieces, one thing under the other
        _start = Look.Classic(MetronomeChoices.StartText(false), primary: true, clicked: () => _ = StartAsync());
        _start.HorizontalAlignment = HorizontalAlignment.Stretch;
        _start.HorizontalContentAlignment = HorizontalAlignment.Center;
        _start.MinHeight = 44;
        _start.FontSize = 16;
        // «▶» from Segoe UI Symbol, plain as in WPF: the default fallback took the coloured emoji
        _start.FontFamily = Look.Body;
        var tap = Small(L.T("Tap"), Tap, 54);
        ToolTip.SetTip(tap, MetronomeChoices.TapTip);
        ToolTip.SetTip(_record, MetronomeChoices.RecordTip);
        var minus = Small("−", () => SetBpm(Options.Bpm - 1), 34);
        var plus = Small("+", () => SetBpm(Options.Bpm + 1), 34);

        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_lamp, Dock.Right);
        title.Children.Add(_lamp);
        title.Children.Add(new TextBlock { Text = L.T("Metronomo"), FontSize = 20, FontFamily = Look.Display, Foreground = Look.Ink });
        var tempo = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(minus, Dock.Left);
        DockPanel.SetDock(plus, Dock.Right);
        DockPanel.SetDock(tap, Dock.Right);
        plus.Margin = tap.Margin = new Thickness(4, 0, 0, 0);
        tempo.Children.Add(minus);
        tempo.Children.Add(plus);
        tempo.Children.Add(tap);
        tempo.Children.Add(_bpmBox);
        _accent.Margin = new Thickness(0, 0, 0, 6);
        _record.Margin = new Thickness(0, 0, 0, 12);

        Content = new Border
        {
            Width = 340, Background = Look.Panel, Padding = new Thickness(16),
            Child = new StackPanel
            {
                Children =
                {
                    title, Muted(L.T("Battiti al minuto")), tempo, _bpm,
                    Pair(L.T("Metro"), _metre, L.T("Suddivisione"), _subdivision),
                    Pair(L.T("Suono"), _sound, L.T("Conteggio iniziale"), _countIn),
                    _volumeLabel, _volume, _accent, _record, _start,
                },
            },
        };

        _lampTimer.Tick += (_, _) => { _lamp.Fill = Look.Line; _lampTimer.Stop(); };
        _bpm.ValueChanged += (_, e) => { if (!_filling) SetBpm(e.NewValue); };
        _bpmBox.LostFocus += (_, _) => ReadBpmBox();
        _bpmBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ReadBpmBox(); e.Handled = true; } };
        foreach (var menu in new[] { _metre, _subdivision, _sound, _countIn }) menu.SelectionChanged += (_, _) => Apply();
        _volume.ValueChanged += (_, _) => Apply();
        _accent.IsCheckedChanged += (_, _) => Apply();
        _record.IsCheckedChanged += (_, _) => Apply();
        AttachedToVisualTree += (_, _) => { Current(); Fill(); };
        DetachedFromVisualTree += (_, _) => Unbind();
        Fill();
    }

    private MetronomeOptions Options => _session.Settings.Metronome;

    /// <summary>The engine's metronome, re-bound (settings applied, lamp hooked) when audio restarted.</summary>
    private Metronome? Current()
    {
        var m = _session.Engine?.Metronome;
        if (m != _bound)
        {
            Unbind();
            if (m != null)
            {
                Options.ApplyTo(m);
                m.Beat += OnBeat;
                _bound = m;
            }
        }
        return m;
    }

    private void Unbind()
    {
        if (_bound != null) _bound.Beat -= OnBeat;
        _bound = null;
    }

    // Audio thread: only lights the lamp on the UI thread
    private void OnBeat(int beat, bool accent) => Dispatcher.UIThread.Post(() =>
    {
        _lamp.Fill = accent ? Look.BrassHi : Look.Muted;
        _lampTimer.Stop();
        _lampTimer.Start();
    });

    private void Fill()
    {
        _filling = true;
        var o = Options;
        _bpm.Value = o.Bpm;
        _bpmBox.Text = o.Bpm.ToString("0");
        var (metre, subdivision, sound, countIn) = MetronomeChoices.TagsOf(o);
        Select(_metre, metre);
        Select(_subdivision, subdivision);
        Select(_sound, sound);
        Select(_countIn, countIn);
        _volume.Value = o.Volume * 100;
        _volumeLabel.Text = MetronomeChoices.VolumeText(o.Volume);
        _accent.IsChecked = o.AccentFirst;
        _record.IsChecked = o.IncludeInRecording;
        _start.Content = MetronomeChoices.StartText(Current()?.Running == true);
        _filling = false;
    }

    private void Apply()
    {
        if (_filling) return;
        var o = Options;
        MetronomeChoices.Apply(o, TagOf(_metre), TagOf(_subdivision), TagOf(_sound), TagOf(_countIn));
        o.Volume = _volume.Value / 100;
        o.AccentFirst = _accent.IsChecked == true;
        o.IncludeInRecording = _record.IsChecked == true;
        _volumeLabel.Text = MetronomeChoices.VolumeText(o.Volume);
        if (Current() is { } m) o.ApplyTo(m);
        _session.Settings.Save();
    }

    private void SetBpm(double bpm)
    {
        bpm = MetronomeChoices.Bpm(bpm);
        Options.Bpm = bpm;
        _filling = true;
        _bpm.Value = bpm;
        _bpmBox.Text = bpm.ToString("0");
        _filling = false;
        if (Current() is { } m) m.Bpm = bpm;
        _session.Settings.Save();
    }

    private void ReadBpmBox()
    {
        if (double.TryParse(_bpmBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double bpm)) SetBpm(bpm);
        else _bpmBox.Text = Options.Bpm.ToString("0");
    }

    private void Tap()
    {
        if (Current() is not { } m) return;
        m.Tap();
        SetBpm(m.Bpm);
    }

    private async Task StartAsync()
    {
        if (Current() is not { } m)
        {
            await TouchChoice.Tell(TopLevel.GetTopLevel(this) as Window, L.T("Metronomo"), MetronomeChoices.NoAudio);
            return;
        }
        if (m.Running) m.Running = false;
        else
        {
            Options.ApplyTo(m);
            m.Running = true;
        }
        _start.Content = MetronomeChoices.StartText(m.Running);
    }

    // ------------------------------------------------------------------ building blocks

    private static ComboBox Menu(IReadOnlyList<(string Text, string Tag)> items)
    {
        var box = Look.ClassicCombo(double.NaN, 36);
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        foreach (var (text, tag) in items) box.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        return box;
    }

    private static void Select(ComboBox box, string tag)
    {
        foreach (var item in box.Items)
            if (item is ComboBoxItem { Tag: string t } i && t == tag) { box.SelectedItem = i; return; }
        if (box.ItemCount > 0 && box.SelectedIndex < 0) box.SelectedIndex = 0;
    }

    private static string TagOf(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: string t } ? t : "";

    private static Grid Pair(string left, Control leftBox, string right, Control rightBox)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 0, 0, 8) };
        var a = new StackPanel { Children = { Muted(left), leftBox } };
        var b = new StackPanel { Children = { Muted(right), rightBox } };
        Grid.SetColumn(b, 2);
        grid.Children.Add(a);
        grid.Children.Add(b);
        return grid;
    }

    private static TextBlock Muted(string text) => new() { Text = text, FontSize = 13, Foreground = Look.Muted, Margin = new Thickness(0, 0, 0, 4) };

    private static CheckBox Check(string text) => new() { Content = text, FontSize = 13, Foreground = Look.Ink, MinHeight = 0 };

    private static Button Small(string text, Action click, double width)
    {
        var button = Look.Classic(text, clicked: click);
        button.Width = width;
        button.Height = 34;
        button.MinHeight = 0;
        button.MinWidth = 0;
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }
}
