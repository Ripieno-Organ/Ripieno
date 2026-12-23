using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Controls;

/// <summary>
/// The organ's original console (its GrandOrgue panel) as an Avalonia control: what it is, draws and does is
/// GoPanelView.cs, .Layers, .Input and .Prepared, the same files as the WPF program; here the sizing, the drawing in
/// layers, the pointer and the redraws when the organ changes. Avalonia keeps an object for every command it records, so
/// the panel is recorded in layers: everything but the keyboards in one (again only when a stop, a piston, a display or a
/// shoe changes), each keyboard in its own (again when its keys move): drawn whole at every key it took 600 KB a redraw,
/// over the 100 KB of rule [[redraw-must-not-allocate]]. Right click connects a piece to MIDI (<see cref="Views.MidiLearning"/>).
/// </summary>
public sealed partial class GoPanelView : Control
{
    private DrawLayer? _still;
    private readonly List<DrawLayer> _keyboards = [];
    private Action? _redrawAll, _redrawKeys;
    private Action<ManualControl, int>? _onKey;
    private int _pendingAll, _pendingKeys;

    partial void SetUpView()
    {
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        // The wood is a patchwork of tiled rectangles: anti-aliased edges would show a seam between them
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        _still = new DrawLayer(dc => DrawPanel(dc, Bounds.Size, Dip, PanelPart.AllButKeys));
        VisualChildren.Add(_still);
        for (int i = 0; i < KeyboardCount; i++)
        {
            int keyboard = i;
            var layer = new DrawLayer(dc => DrawPanel(dc, Bounds.Size, Dip, PanelPart.Keys, keyboard));
            _keyboards.Add(layer);
            VisualChildren.Add(layer);
        }
        _redrawAll = () =>
        {
            Volatile.Write(ref _pendingAll, 0);
            Redraw();
        };
        _redrawKeys = () =>
        {
            Volatile.Write(ref _pendingKeys, 0);
            foreach (var layer in _keyboards) layer.InvalidateVisual();
        };
        _onKey = (_, _) =>
        {
            if (Interlocked.Exchange(ref _pendingKeys, 1) == 0) Dispatcher.UIThread.Post(_redrawKeys!, DispatcherPriority.Render);
        };
    }

    /// <summary>Every layer drawn again (a stop, a piston, a shoe changed here).</summary>
    private void Redraw()
    {
        _still?.InvalidateVisual();
        foreach (var layer in _keyboards) layer.InvalidateVisual();
    }

    /// <summary>The organ changed, on any thread: one redraw of every layer on the UI thread for a burst of changes, allocating nothing.</summary>
    public void Refresh()
    {
        if (Interlocked.Exchange(ref _pendingAll, 1) == 1) return;
        Dispatcher.UIThread.Post(_redrawAll!, DispatcherPriority.Render);
    }

    private double Dip => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    /// <summary>The layers a moving key redraws (the redraw measure renders only these).</summary>
    internal IReadOnlyList<Control> KeyboardLayers => _keyboards;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Organ is { } organ)
            foreach (var manual in organ.Manuals) manual.KeyChanged += _onKey;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Organ is { } organ)
            foreach (var manual in organ.Manuals) manual.KeyChanged -= _onKey;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? _scene?.Width ?? 0 : availableSize.Width;
        double h = double.IsInfinity(availableSize.Height) ? _scene?.Height ?? 0 : availableSize.Height;
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Rescale(finalSize);
        var all = new Rect(finalSize);
        _still?.Arrange(all);
        foreach (var layer in _keyboards) layer.Arrange(all);
        return finalSize;
    }

    /// <summary>Something under every point, so that the pointer reaches the panel (the layers do not take it).</summary>
    public override void Render(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        // Right click: connects the piece under it to MIDI, as GrandOrgue does
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && LearningAt(e.GetPosition(this)) is { } learning)
        {
            _ = Ripieno.Avalonia.Pages.MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, learning);
            e.Handled = true;
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !PressAt(e.GetPosition(this))) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) DragTo(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        LetGo();
        e.Pointer.Capture(null);
    }

    // A touch taken away (another window, the system): the key must not stay down
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (_pressed != null) LetGo();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (WheelAt(e.GetPosition(this), e.Delta.Y)) e.Handled = true;
    }

    /// <summary>A layer that only draws; the pointer goes to the panel under it.</summary>
    private sealed class DrawLayer : Control
    {
        private readonly Action<DrawingContext> _draw;

        public DrawLayer(Action<DrawingContext> draw)
        {
            _draw = draw;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext dc) => _draw(dc);
    }
}
