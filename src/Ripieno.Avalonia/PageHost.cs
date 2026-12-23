using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Ripieno.Avalonia;

/// <summary>
/// What every window of Ripieno puts its page in (17 Nov 2026, user: «le schermate devono considerare sempre la
/// risoluzione per far apparire sempre allo stesso modo, i pulsanti si devono sempre vedere, non andare fuori schermo
/// o essere piccoli»). A page is laid out for a screen of at least <see cref="ReferenceWidth"/> x
/// <see cref="ReferenceHeight"/> units and the whole of it is scaled to the window: on a small screen everything gets
/// smaller together, on a big one bigger, and nothing designed for the reference size can fall outside the window.
/// A window wider or taller than the reference shape gives the page more room, never less.
/// </summary>
public sealed class PageHost : LayoutTransformControl
{
    /// <summary>The size every page is designed for, in units: what fits here fits on any screen.</summary>
    public const double ReferenceWidth = 1280, ReferenceHeight = 720;

    public PageHost(Control? page = null)
    {
        Child = page;
        // the scale follows the room this host is given (the window's client area)
        PropertyChanged += (_, e) => { if (e.Property == BoundsProperty || e.Property == ChildProperty) Rescale(); };
    }

    /// <summary>
    /// The class of a page rebuilt on the WPF layout (19 Nov 2026): drawn at its real size, as the WPF window draws it,
    /// never scaled to the reference screen.
    /// </summary>
    public const string Unscaled = "unscaled";

    /// <summary>How many pixels a unit is in a room of this size.</summary>
    public static double ScaleFor(Size room) =>
        room.Width <= 0 || room.Height <= 0 ? 1 : Math.Min(room.Width / ReferenceWidth, room.Height / ReferenceHeight);

    /// <summary>
    /// How many pixels of the screen a unit of <paramref name="visual"/> is: the screen's own scaling times every scale
    /// above it (the page's <see cref="PageHost"/>, a <see cref="Viewbox"/>). What WPF calls PixelsPerDip, which the
    /// shared drawings use to leave out text too small to read. Allocates nothing: called at every redraw.
    /// </summary>
    public static double PixelsPerUnit(Visual visual)
    {
        double scale = 1;
        for (Visual? v = visual; v != null; v = v.GetVisualParent())
        {
            if (v is TopLevel top) return scale * top.RenderScaling;
            if (v.RenderTransform is { } render) scale *= Math.Abs(render.Value.M11);
            if (v is LayoutTransformControl { LayoutTransform: { } layout }) scale *= Math.Abs(layout.Value.M11);
        }
        return scale;
    }

    private void Rescale()
    {
        double scale = Child?.Classes.Contains(Unscaled) == true ? 1 : ScaleFor(Bounds.Size);
        if (LayoutTransform is ScaleTransform now && Math.Abs(now.ScaleX - scale) < 1e-4) return;
        LayoutTransform = new ScaleTransform(scale, scale);
    }
}
