using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Ripieno.Player.Controls;

/// <summary>The Avalonia control around the tiles of every bar: state and drawing are the WPF program's own file (Controls/BarStrip.Drawing.cs, linked).</summary>
public sealed partial class BarStrip : Control
{
    private void Redraw() => InvalidateVisual();

    private void Attach()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public override void Render(DrawingContext context) => Render(context, Bounds.Width, Bounds.Height, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        int bar = BarAt(e.GetPosition(this));
        if (bar <= 0) return;
        e.Handled = true;
        BarTapped?.Invoke(bar);
    }
}
