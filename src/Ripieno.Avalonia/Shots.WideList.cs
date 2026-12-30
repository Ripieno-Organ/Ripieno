using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Ripieno.Avalonia;

internal static partial class Shots
{
    /// <summary>
    /// A list wider than its box opens at the box's left edge (29 Dec 2026: on Linux it opened to one side). The place is
    /// the real one on the screen, so the window stands on it, see-through; the list is seen for an instant.
    /// </summary>
    private static async Task WideListWorks()
    {
        var box = Look.ClassicCombo(120, 36);
        box.Items.Add("Breve");
        box.Items.Add("Una scelta molto più larga della sua casella, come i nomi delle schede audio");
        box.SelectedIndex = 0;
        Canvas.SetLeft(box, 260);
        var window = new Window
        {
            Width = 700, Height = 200, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(200, 200),
            Content = new Canvas { Children = { box } },
        };
        window.Show();
        await Task.Delay(300);
        box.IsDropDownOpen = true;
        await Task.Delay(400);
        var root = (box.ContainerFromIndex(1) as Visual)?.GetVisualAncestors().OfType<Control>().LastOrDefault();
        double off = double.NaN, wider = 0;
        if (root != null)
        {
            off = (root.PointToScreen(default).X - box.PointToScreen(default).X) / window.DesktopScaling;
            wider = root.Bounds.Width - box.Bounds.Width;
        }
        box.IsDropDownOpen = false;
        window.Close();
        Console.WriteLine(FormattableString.Invariant($"tendina più larga della casella: parte a {off:0} punti dal bordo sinistro, più larga di {wider:0}: {(wider > 50 && Math.Abs(off) <= 2 ? "ok" : "SBAGLIATO")}"));
    }
}
