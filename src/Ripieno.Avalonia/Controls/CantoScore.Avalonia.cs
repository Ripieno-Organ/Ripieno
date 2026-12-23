using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Ripieno.Player.Controls;

/// <summary>
/// The Avalonia control around the canto score: state, drawing and touch are the WPF program's own file
/// (Controls/CantoScore.Drawing.cs, linked). A frame is asked while the control is shown, as WPF's
/// CompositionTarget.Rendering; the finger and the mouse go to the shared Press/Drag/Release.
/// </summary>
public sealed partial class CantoScore : Control
{
    private bool _attached;

    private double Dip => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    private double ViewWidth => Bounds.Width;
    private void Redraw() => InvalidateVisual();
    private static void Post(Action action) => Dispatcher.UIThread.Post(action);

    private void Attach()
    {
        ClipToBounds = true;
        Focusable = false;
        AttachedToVisualTree += (_, _) => { _attached = true; NextFrame(); };
        DetachedFromVisualTree += (_, _) => _attached = false;
    }

    private void NextFrame()
    {
        if (_attached) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        if (!_attached) return;
        Frame(time.TotalSeconds);
        NextFrame();
    }

    public override void Render(DrawingContext context) => Render(context, Bounds.Width, Bounds.Height);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Press(e.GetPosition(this));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Drag(e.GetPosition(this))) Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        bool used = Release(e.GetPosition(this));
        e.Pointer.Capture(null);
        Cursor = null;
        if (used) e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Lost();
        Cursor = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // A notch is 120 in WPF and 1 here
        Wheel((Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y) * 120);
        e.Handled = true;
    }
}

/// <summary>The Avalonia control around the strip of the whole canto (CantoScore.Drawing.cs, shared).</summary>
public sealed partial class CantoOverview : Control
{
    private bool _jumping;

    private void Redraw() => InvalidateVisual();

    private void Attach()
    {
        Height = 40;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, Tip);
    }

    public override void Render(DrawingContext context) => Render(context, Bounds.Width, Bounds.Height, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _jumping = true;
        e.Pointer.Capture(this);
        Jump(e.GetPosition(this).X, Bounds.Width);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_jumping) Jump(e.GetPosition(this).X, Bounds.Width);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _jumping = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _jumping = false;
    }
}
