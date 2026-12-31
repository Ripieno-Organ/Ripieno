using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// Connects a volume to a MIDI shoe or knob: a right click on its slider, as on every piece of the console, or a tap on the
/// <see cref="ShoeMark"/> beside it, for who plays on a touch screen.
/// </summary>
internal static class VolumeMidi
{
    /// <param name="volume"><see cref="OrganSession.GeneralVolume"/> or a division.</param>
    public static void Connect(Control slider, OrganSession session, int volume) =>
        slider.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(slider).Properties.IsRightButtonPressed) return;
            Ask(slider, session, volume);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

    public static void Ask(Control over, OrganSession session, int volume) =>
        _ = MidiLearnBox.Ask(TopLevel.GetTopLevel(over) as Window, MidiLearning.ForVolume(session, volume));
}

/// <summary>
/// The small button beside a volume: «Collega staffa» where the page offers it, «staffa 43 %» once a shoe is connected, open or
/// not; a tap opens the box that connects it, changes it or takes it away (31 Dec 2026, the user: as for the keyboards). Apart from the dB, which
/// are the volume set and never move with it (31 Dec 2026, the user: the percentage in their place was not clear).
/// </summary>
internal sealed class ShoeMark : Decorator
{
    private readonly OrganSession _session;
    private readonly int _volume;
    private readonly bool _offered;
    private readonly TextBlock _text;

    /// <summary>What it says now.</summary>
    public string Says => _text.Text ?? "";

    /// <param name="offered">Shown also with no shoe, to connect one (the page of the volumes); else only once there is one (the top bar).</param>
    public ShoeMark(OrganSession session, int volume, double size, bool offered)
    {
        (_session, _volume, _offered) = (session, volume, offered);
        _text = new TextBlock { FontSize = size, FontFamily = Look.Body, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var button = Look.Classic(_text, clicked: () => VolumeMidi.Ask(this, session, volume));
        button.Padding = new Thickness(8, 0);
        button.MinHeight = 22;   // taller where the page has room (KeyboardVolumes)
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.MinWidth = size * 7;   // nothing moves while the number does
        ToolTip.SetTip(button, CouplerBarText.VolumeMidiTap);
        Margin = new Thickness(8, 0, 0, 0);
        Child = button;
        Say();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Say();
        _session.VolumeShoesMoved += Say;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _session.VolumeShoesMoved -= Say;
        base.OnDetachedFromVisualTree(e);
    }

    private void Say()
    {
        bool connected = _session.VolumeMidiFor(_volume).IsSet;
        IsVisible = connected || _offered;
        _text.Text = connected ? CouplerBarText.Shoe(_session.VolumeShoe(_volume)) : CouplerBarText.ConnectShoe;
        _text.Foreground = connected ? Look.Brass : Look.Muted;
    }
}

/// <summary>
/// The general volume over those of the keyboards, in Impostazioni organo › Tastiere: the same value as the top bar's
/// (<see cref="OrganSession.SetMasterVolume"/>), each following the other. Until 0.9.272 it stood in «Suono», among what is of one organ only.
/// </summary>
internal sealed class GeneralVolumeRow : StackPanel
{
    private readonly OrganSession _session;
    private readonly Slider _slider;
    private readonly TextBlock _says;

    protected override Type StyleKeyOverride => typeof(StackPanel);

    public GeneralVolumeRow(OrganSession session)
    {
        _session = session;
        Orientation = Orientation.Horizontal;
        Margin = new Thickness(0, 4, 0, 10);
        var name = new TextBlock { Text = CouplerBarText.GeneralVolume, FontSize = 15, FontFamily = Look.Body, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        _slider = BarSlider.Compact(new Slider { Minimum = PlayerSettings.VolumeMinDb, Maximum = PlayerSettings.VolumeMaxDb, Value = session.VolumeDb, Width = 180, SmallChange = 1, LargeChange = 3, VerticalAlignment = VerticalAlignment.Center });
        _says = new TextBlock { Width = 54, FontSize = 14, FontFamily = Look.Body, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        ToolTip.SetTip(name, OrganSoundSettings.VolumeTip);
        ToolTip.SetTip(_slider, OrganSoundSettings.VolumeTip + "\n" + CouplerBarText.VolumeMidi);
        VolumeMidi.Connect(_slider, session, OrganSession.GeneralVolume);
        _slider.ValueChanged += (_, e) =>
        {
            if (e.NewValue != session.VolumeDb) session.SetMasterVolume(Math.Round(e.NewValue));
            _says.Text = OrganSoundSettings.Db(e.NewValue);
        };
        _says.Text = OrganSoundSettings.Db(_slider.Value);
        Children.AddRange([name, _slider, _says, new ShoeMark(session, OrganSession.GeneralVolume, 14, offered: true) { Height = 32 }]);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(_session.VolumeDb);
        _session.VolumeChanged += Follow;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _session.VolumeChanged -= Follow;
        base.OnDetachedFromVisualTree(e);
    }

    private void Follow(double db) => _slider.Value = db;
}
