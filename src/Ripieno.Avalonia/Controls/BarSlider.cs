using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// A slider of the console's bars as the WPF one (20 Nov 2026): Fluent's slider stood 42 high with a round thumb and
/// made the top bar, the «Suona MIDI…» row and the registration row taller than in the WPF program; here it keeps the
/// WPF size, 22 high with an upright thumb 11 x 20.
/// </summary>
internal static class BarSlider
{
    public static Slider Compact(Slider slider)
    {
        Look.ClassicSlider(slider);
        slider.Resources["SliderHorizontalHeight"] = 22.0;
        slider.Resources["SliderPreContentMargin"] = new GridLength(0);
        slider.Resources["SliderPostContentMargin"] = new GridLength(0);
        slider.Resources["SliderHorizontalThumbWidth"] = 11.0;
        slider.Resources["SliderHorizontalThumbHeight"] = 20.0;
        slider.Resources["SliderThumbCornerRadius"] = new CornerRadius(2);
        slider.MinHeight = 0;
        slider.Height = 22;
        slider.VerticalAlignment = VerticalAlignment.Center;
        return slider;
    }
}
