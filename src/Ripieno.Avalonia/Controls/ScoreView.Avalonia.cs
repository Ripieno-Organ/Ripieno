using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Ripieno.Player.Controls;

/// <summary>
/// The Avalonia control around the scrolling score: state, frame clock and drawing are the WPF program's own file
/// (Controls/ScoreView.Drawing.cs, linked), the same for both. A frame of the screen is asked while the control is shown
/// (<see cref="TopLevel.RequestAnimationFrame"/>), as WPF's CompositionTarget.Rendering.
/// </summary>
public sealed partial class ScoreView : Control
{
    private bool _attached;

    private double Dip => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    private void Attach()
    {
        ClipToBounds = true;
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
        if (Advance(time.TotalSeconds)) InvalidateVisual();
        NextFrame();
    }

    public override void Render(DrawingContext context) => Render(context, Bounds.Width, Bounds.Height);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (!PressButton(e.GetPosition(this)))
        {
            PressSheet(e.GetPosition(this), e.ClickCount == 2);
            return;
        }
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        ReleaseSheet(e.GetPosition(this));
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (DragSheet(e.GetPosition(this), Bounds.Width)) InvalidateVisual();
    }
}
