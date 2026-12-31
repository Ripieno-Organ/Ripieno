using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The drawn keyboards of Impostazioni organo › Tastiere with the loudness of each one's own pipes beside it (the user,
/// 29 Dec 2026: set once for an organ and then left alone, so not on the couplers' bar; «affianco alla tastiera»). The
/// sliders stand outside the drawing, whose tap connects a keyboard to MIDI. A keyboard with no pipes of its own has none,
/// and an organ with one division alone has nothing to balance. Kept with the voicing (<see cref="OrganSession.SetDivisionVolume"/>).
/// </summary>
internal sealed class KeyboardVolumes : Panel
{
    private const double SliderWidth = 110, SaysWidth = 54, ZeroWidth = 62, Gap = 18;

    private readonly KeyboardsView _keyboards;
    private readonly List<(ManualControl Manual, Control Row, Control Name)> _rows = [];

    /// <summary>The room the sliders need at the right of the keys: <see cref="KeyboardsView.RightRoom"/> of the view given.</summary>
    public static double RoomFor(OrganSession session) => session.Divisions().Count > 1 ? Gap + SliderWidth + 8 + SaysWidth + ZeroWidth + 6 : 0;

    public KeyboardVolumes(OrganSession session, KeyboardsView keyboards)
    {
        _keyboards = keyboards;
        Children.Add(keyboards);
        var divisions = session.Divisions();
        if (divisions.Count < 2 || session.Organ is not { } organ) return;
        foreach (var (division, manual) in divisions)
        {
            var slider = BarSlider.Compact(new Slider
            {
                Minimum = PipeVoicing.DivisionMinDb, Maximum = PipeVoicing.DivisionMaxDb, Value = session.DivisionVolume(division), Width = SliderWidth,
                TickFrequency = 0.5, IsSnapToTickEnabled = true, SmallChange = 0.5, LargeChange = 3,
            });
            ToolTip.SetTip(slider, CouplerBarText.VolumeTip(organ.TitleOf(manual)) + "\n" + CouplerBarText.VolumesTip + "\n" + CouplerBarText.VolumeMidi);
            var says = new TextBlock
            {
                Text = CouplerBarText.Db(slider.Value), Width = SaysWidth, FontSize = 13, FontFamily = Look.Body, Foreground = Look.Ink,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            };
            VolumeMidi.Connect(slider, session, division);
            void Keep() => session.SetDivisionVolume(division, (float)slider.Value);
            // Always in sight, lit when there is something to put back (hidden at 0 dB it looked missing: the user, 29 Dec 2026)
            var zero = MemoryBar.Key(CouplerBarText.VolumeReset, CouplerBarText.VolumeZero, () => { slider.Value = 0; Keep(); }, ZeroWidth);
            zero.IsEnabled = slider.Value != 0;
            // Heard while the hand moves; written to the organ's file when it lets go
            slider.ValueChanged += (_, e) =>
            {
                zero.IsEnabled = e.NewValue != 0;
                session.SetDivisionVolume(division, (float)e.NewValue, save: false);
                says.Text = CouplerBarText.Db(e.NewValue);
            };
            slider.AddHandler(PointerReleasedEvent, (_, _) => Keep(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
            slider.PointerCaptureLost += (_, _) => Keep();
            slider.KeyUp += (_, _) => Keep();
            slider.DoubleTapped += (_, _) => { slider.Value = 0; Keep(); };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, says, zero } };
            // Its name over it, as the keyboard has its own over the keys
            var name = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new TextBlock { Text = CouplerBarText.Volume, FontSize = 14, FontFamily = Look.Body, Foreground = Look.Muted, VerticalAlignment = VerticalAlignment.Center }, new ShoeMark(session, division, 13, offered: true) },
            };
            _rows.Add((manual, row, name));
            Children.Add(row);
            Children.Add(name);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var (_, row, name) in _rows)
        {
            row.Measure(Size.Infinity);
            name.Measure(Size.Infinity);
        }
        _keyboards.Measure(availableSize);
        return _keyboards.DesiredSize;
    }

    /// <summary>The keyboards over the whole room; the sliders in one column at the right of the widest, each at the height of its own keys.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        _keyboards.Arrange(new Rect(finalSize));
        var places = _keyboards.PlacesIn(finalSize);
        double left = places.Count == 0 ? 0 : places.Max(p => p.Keys.Right) + Gap;
        // The button of the shoe as tall as a finger wants, where the keyboards are far enough apart
        var heights = places.Select(p => p.Keys.Center.Y).Order().ToList();
        double tall = Math.Clamp(heights.Zip(heights.Skip(1), (a, b) => b - a).DefaultIfEmpty(60).Min() - 20, 22, 32);
        foreach (var (manual, row, name) in _rows)
        {
            var at = places.FirstOrDefault(p => p.Manual == manual);
            row.IsVisible = name.IsVisible = at.Manual != null;
            if (at.Manual == null) continue;
            row.Arrange(new Rect(new Point(left, at.Keys.Center.Y - row.DesiredSize.Height / 2), row.DesiredSize));
            name.Arrange(new Rect(new Point(left, at.Keys.Center.Y - 10 - tall), name.DesiredSize.WithHeight(tall)));
        }
        return finalSize;
    }
}
