using Avalonia.Controls;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The WPF program's «BarToggle» (App.xaml) as a plain button: framed like <see cref="Look.Classic"/>, brass with a light
/// brass edge and dark text when on. <see cref="Set"/> can be called again whenever the state changes.
/// </summary>
internal static class BarToggle
{
    public static Button Make(object content, bool on, Action? clicked = null)
    {
        var button = Look.Classic(content, clicked: clicked);
        Set(button, on);
        return button;
    }

    public static void Set(Button button, bool on)
    {
        var back = on ? Look.Brass : global::Avalonia.Media.Brushes.Transparent;
        var over = on ? Look.Brass : Look.PanelHi;
        var edge = on ? Look.BrassHi : Look.Line;
        var text = on ? Look.OnBrass : Look.Ink;
        button.Background = back;
        button.BorderBrush = edge;
        button.Foreground = text;
        foreach (string state in new[] { "PointerOver", "Pressed" })
        {
            button.Resources["ButtonBackground" + state] = over;
            button.Resources["ButtonForeground" + state] = text;
            button.Resources["ButtonBorderBrush" + state] = Look.BrassHi;
        }
        button.Resources["ButtonBackgroundDisabled"] = back;
        button.Resources["ButtonForegroundDisabled"] = text;
        button.Resources["ButtonBorderBrushDisabled"] = edge;
    }
}
