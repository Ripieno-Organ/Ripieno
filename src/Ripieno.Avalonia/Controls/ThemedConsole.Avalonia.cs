using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// The themed console as an Avalonia control: what it is, draws and does is ThemedConsole.Drawing.cs (the same file as
/// the WPF program, linked); here the two layers it is drawn in, the pointer (right click: MIDI) and the wheel. The still layer (wood, jambs,
/// stops, slips, shoes) is recorded again only when more than the keys changed; the keys have a layer of their own, so a
/// key that moves does not record the whole console again (Avalonia keeps an object for every command it records:
/// rule [[redraw-must-not-allocate]]).
/// </summary>
public sealed partial class ThemedConsole : Control
{
    private Layer? _stillLayer, _keysLayer;
    private Action? _redraw;
    private Action<ManualControl, int>? _onKey;
    private int _pending;

    /// <summary>Called by the shared constructor's first use of the layers: they are made here, once.</summary>
    private void EnsureLayers()
    {
        if (_stillLayer != null) return;
        _stillLayer = new Layer(dc => { if (Prepare()) Paint.Replay(dc, _still!); });
        _keysLayer = new Layer(dc =>
        {
            if (!Prepare()) return;
            DrawKeys(dc, Dip);
            if (_keys.Moving) Refresh();   // a key half way: one more frame
        });
        VisualChildren.Add(_stillLayer);
        VisualChildren.Add(_keysLayer);
        _redraw = OnChanged;
        _onKey = (_, _) => Refresh();
    }

    /// <summary>Pixels of the screen per unit, the page's scale included: names too small to read are left out by that.</summary>
    private double Dip => Ripieno.Avalonia.PageHost.PixelsPerUnit(this);

    private bool Prepare() => PrepareStill(Bounds.Size, Dip);

    /// <summary>Everything drawn again: the look, a stop, a shoe, a piston changed here.</summary>
    private void Redraw()
    {
        _stillDirty = true;
        EnsureLayers();
        _stillLayer!.InvalidateVisual();
        _keysLayer!.InvalidateVisual();
    }

    /// <summary>
    /// The organ changed, on any thread (MIDI, a coupler, the pointer): one redraw on the UI thread for a burst of changes,
    /// the still layer only when more than the keys changed. Allocates nothing: it runs at every key.
    /// </summary>
    public void Refresh()
    {
        EnsureLayers();
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        Dispatcher.UIThread.Post(_redraw!, DispatcherPriority.Render);
    }

    private void OnChanged()
    {
        Volatile.Write(ref _pending, 0);
        if (StillChanged(Bounds.Size, Dip) != null) _stillLayer!.InvalidateVisual();
        _keysLayer!.InvalidateVisual();
    }

    /// <summary>The console as it is, put on screen again (nothing made anew): after something laid over it was moved.</summary>
    public void Repaint()
    {
        EnsureLayers();
        _stillLayer!.InvalidateVisual();
        _keysLayer!.InvalidateVisual();
        InvalidateVisual();
    }

    /// <summary>The layer a moving key redraws (the redraw measure renders only this).</summary>
    internal Control KeysLayer
    {
        get
        {
            EnsureLayers();
            return _keysLayer!;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        EnsureLayers();
        if (_session.Organ is { } organ)
            foreach (var manual in organ.Manuals) manual.KeyChanged += _onKey;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_session.Organ is { } organ)
            foreach (var manual in organ.Manuals) manual.KeyChanged -= _onKey;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        EnsureLayers();
        var all = new Rect(finalSize);
        _stillLayer!.Arrange(all);
        _keysLayer!.Arrange(all);
        return finalSize;
    }

    /// <summary>Something under every point, so that the pointer reaches the console (the layers do not take it).</summary>
    public override void Render(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

    // ---------------------------------------------------------------- the pointer plays

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        // Right click: connects the piece under it to MIDI, as GrandOrgue does
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && LearningAt(e.GetPosition(this)) is { } learning)
        {
            _ = Ripieno.Avalonia.Pages.MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, learning);
            e.Handled = true;
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !Press(e.GetPosition(this))) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Drag(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        Release();
        e.Pointer.Capture(null);
    }

    // A touch taken away (another window, the system): the key must not stay down
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (_held != null || _dragShoe != null || _furniture.Pressed != null) Release();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Wheel(e.GetPosition(this), e.Delta.Y)) e.Handled = true;
    }

    /// <summary>A layer that only draws; the pointer goes to the console under it.</summary>
    private sealed class Layer : Control
    {
        private readonly Action<DrawingContext> _draw;

        public Layer(Action<DrawingContext> draw)
        {
            _draw = draw;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext dc) => _draw(dc);
    }
}
