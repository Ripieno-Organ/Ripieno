using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The couplers' bar over the registration bar (29 Dec 2026, asked on the MPS forum; the user's design: no windows as
/// GrandOrgue's, and the original console is not touched). One row: the pitch, then a group for each keyboard with a plate
/// for every keyboard that can sound from it. Shown where the user chose it (<see cref="OrganSession.CouplerBar"/>). Which
/// couplers there are, and that the organ's own are one thing with their knobs, is <see cref="OrganController.CouplerChoices"/>.
/// </summary>
internal sealed class CouplerBar : UserControl
{
    private sealed record Plate(CouplerChoice Choice, Button Button) { public bool Lit { get; set; } }

    private readonly OrganSession _session;
    private readonly OrganController? _organ;
    private readonly StackPanel _pitches = new() { Orientation = Orientation.Horizontal }, _groups = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _scroll;
    private readonly List<(int Shift, Button Button, Ellipse Dot)> _pitchKeys = [];
    private readonly List<Plate> _plates = [];
    private readonly List<Control> _names = [];
    private readonly Action _refresh;
    private int _queued, _shift, _version = -1;
    private double _fullWidth;

    public CouplerBar(OrganSession session)
    {
        _session = session;
        _organ = session.Organ;
        _refresh = () => { Volatile.Write(ref _queued, 0); Refresh(); };
        _pitches.Children.Add(new TextBlock
        {
            Text = CouplerBarText.Name, FontSize = 14, FontFamily = Look.Body, Foreground = Look.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        });
        var choices = _organ?.CouplerChoices ?? [];
        foreach (int shift in OrganController.CouplerShifts)
        {
            if (!choices.Any(c => c.Shift == shift)) continue;   // one keyboard and no pedal: nothing at 8'
            var button = MemoryBar.Key(CouplerBarText.Pitch(shift), CouplerBarText.PitchTip(shift), () => Show(shift), 40);
            var dot = new Ellipse
            {
                Width = 7, Height = 7, Fill = Look.Brass, IsVisible = false, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 6, 0),
            };
            _pitchKeys.Add((shift, button, dot));
            _pitches.Children.Add(new Panel { Children = { button, dot } });
        }
        _scroll = new ScrollViewer { Content = _groups, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (_scroll.Extent.Width <= _scroll.Viewport.Width) return;
            _scroll.Offset = _scroll.Offset.WithX(_scroll.Offset.X - 60 * (e.Delta.Y + e.Delta.X));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        var row = new DockPanel();
        DockPanel.SetDock(_pitches, Dock.Left);
        row.Children.Add(_pitches);
        row.Children.Add(_scroll);
        Content = row;
        _scroll.SizeChanged += (_, _) => FitNames();
        // The session speaks from MIDI threads too; listened to only while the bar is in the page
        AttachedToVisualTree += (_, _) => { _session.StateChanged += Later; _version = -1; Refresh(); };
        DetachedFromVisualTree += (_, _) => _session.StateChanged -= Later;
        Show(choices.Any(c => c.Shift == 0) ? 0 : 12);
    }

    private void Later()
    {
        if (_session.StateVersion == Volatile.Read(ref _version)) return;   // only a key moved
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        Dispatcher.UIThread.Post(_refresh);
    }

    /// <summary>The couplers at the pitch <paramref name="shift"/>.</summary>
    private void Show(int shift)
    {
        _shift = shift;
        _groups.Children.Clear();
        _plates.Clear();
        _names.Clear();
        if (_organ is { } organ)
            foreach (var group in organ.CouplerChoices.Where(c => c.Shift == shift).GroupBy(c => c.Source))
            {
                var (numeral, name) = CouplerBarText.Group(organ, group.Key);
                _groups.Children.Add(new Border { Width = 1, Height = 26, Margin = new Thickness(9, 0, 10, 0), Background = Look.Line, VerticalAlignment = VerticalAlignment.Center });
                if (numeral.Length > 0) _groups.Children.Add(Title(numeral, Look.Brass, 6));
                var written = Title(name, Look.Muted, 8);
                if (numeral.Length > 0) _names.Add(written);   // the only title it has stays
                _groups.Children.Add(written);
                foreach (var choice in group)
                {
                    var plate = new Plate(choice, MemoryBar.Key(choice.Label, CouplerBarText.Tip(organ, choice), () => Press(choice)));
                    plate.Button.MinWidth = 44;
                    plate.Button.AddHandler(PointerPressedEvent, (_, e) =>
                    {
                        if (!e.GetCurrentPoint(plate.Button).Properties.IsRightButtonPressed) return;
                        _ = MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, MidiLearning.ForStop(_session, choice.Knob));
                        e.Handled = true;
                    }, RoutingStrategies.Tunnel);
                    _plates.Add(plate);
                    _groups.Children.Add(plate.Button);
                }
            }
        foreach (var name in _names) name.IsVisible = true;
        _groups.Measure(Size.Infinity);
        _fullWidth = _groups.DesiredSize.Width;
        FitNames();
        foreach (var (at, button, _) in _pitchKeys) MemoryBar.Light(button, at == shift);
        _version = -1;
        Refresh();
    }

    private static TextBlock Title(string text, IBrush brush, double right) => new()
    {
        Text = text, FontSize = 14, FontFamily = Look.Body, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, right, 0),
    };

    /// <summary>The names of the keyboards where they fit; else the numerals alone, and then the row scrolls.</summary>
    private void FitNames()
    {
        double room = _scroll.Bounds.Width;
        bool fits = room <= 0 || _fullWidth <= room;
        foreach (var name in _names) name.IsVisible = fits;
    }

    private void Press(CouplerChoice choice)
    {
        _session.Do(_ => choice.Set(!choice.IsEngaged));
        Refresh();
    }

    /// <summary>The plates as the couplers are now: only those that moved are painted again.</summary>
    public void Refresh()
    {
        IsVisible = _session.CouplerBar && _pitchKeys.Count > 0;
        int version = _session.StateVersion;
        if (!IsVisible || _organ is not { } organ) { _version = version; return; }
        foreach (var plate in _plates)
        {
            if (plate.Lit == plate.Choice.IsEngaged) continue;
            plate.Lit = !plate.Lit;
            MemoryBar.Light(plate.Button, plate.Lit);
        }
        foreach (var (shift, _, dot) in _pitchKeys)
        {
            bool elsewhere = false;
            if (shift != _shift)
                foreach (var c in organ.CouplerChoices) elsewhere |= c.Shift == shift && c.IsEngaged;
            dot.IsVisible = elsewhere;
        }
        Volatile.Write(ref _version, version);
    }
}
