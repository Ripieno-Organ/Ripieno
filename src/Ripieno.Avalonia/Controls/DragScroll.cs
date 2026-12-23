using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ripieno.Player.Controls;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// Scrolling by dragging with the finger or the mouse, as on a tablet: the Avalonia port of the WPF DragScroll (14 Nov 2026,
/// user: «deve essere come un tablet»; 20 Nov 2026: lost in the Avalonia program, «dovresti rimetterlo dappertutto»).
/// Press, drag up or down, the page follows; let go and it glides on and slows down. A press that does not move past a few
/// pixels stays a normal click, a press held still first (<see cref="HoldMs"/>) belongs to what is under it (moving a card).
/// Every window and popup: the page dragged is the nearest scroller under the pointer that can really scroll up or down.
/// Not over a scroll bar, a slider or a text box, nor over keys, stops or scores (a held note must never turn into a scroll),
/// nor where <c>DragScroll.SetIsEnabled(control, false)</c>.
/// </summary>
public static class DragScroll
{
    private const double Threshold = 8;       // pixels before a press becomes a drag
    private const double Friction = 0.92;     // speed kept per frame while gliding
    public const int HoldMs = 450;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEnabled", typeof(DragScroll), true);

    public static bool GetIsEnabled(Control c) => c.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Control c, bool value) => c.SetValue(IsEnabledProperty, value);

    // One pointer, one drag at a time
    private static ScrollViewer? _viewer;
    private static IPointer? _pointer;
    private static Point _start;
    private static double _startOffset, _lastY, _speed;
    private static long _lastTicks, _downTicks;
    private static bool _dragging;
    private static DispatcherTimer? _glide;
    private static ScrollViewer? _gliding;

    /// <summary>Hooks every window and popup of the program; called once at start.</summary>
    public static void HookAll()
    {
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((_, e) => OnDown(e), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>((_, e) => OnMove(e), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<TopLevel>((_, e) => OnUp(e), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerCaptureLostEvent.AddClassHandler<TopLevel>((_, e) => { if (e.Pointer == _pointer && _dragging) Reset(); }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static void Reset() { _viewer = null; _pointer = null; _dragging = false; }

    private static void OnDown(PointerPressedEventArgs e)
    {
        if (e.Source is not Visual source) return;
        if (!e.GetCurrentPoint(source).Properties.IsLeftButtonPressed) return;
        _glide?.Stop();
        Reset();
        if (FindViewer(source) is not { } viewer) return;
        _viewer = viewer;
        _pointer = e.Pointer;
        _start = e.GetPosition(viewer);
        _startOffset = viewer.Offset.Y;
        _lastY = _start.Y;
        _lastTicks = _downTicks = Environment.TickCount64;
        _speed = 0;
    }

    private static void OnMove(PointerEventArgs e)
    {
        if (_viewer is not { } viewer || e.Pointer != _pointer) return;
        if (!e.GetCurrentPoint(viewer).Properties.IsLeftButtonPressed) { Reset(); return; }
        Point now = e.GetPosition(viewer);
        if (!_dragging)
        {
            if (Math.Abs(now.Y - _start.Y) < Threshold) return;
            if (Environment.TickCount64 - _downTicks > HoldMs) { Reset(); return; }
            _dragging = true;
            e.Pointer.Capture(viewer);   // the button under the finger loses the press: no click at the end
        }
        ScrollTo(viewer, _startOffset - (now.Y - _start.Y));
        long ticks = Environment.TickCount64;
        long dt = Math.Max(1, ticks - _lastTicks);
        _speed = 0.6 * _speed + 0.4 * ((_lastY - now.Y) / dt * 16);   // pixels per frame
        _lastY = now.Y;
        _lastTicks = ticks;
        e.Handled = true;
    }

    private static void OnUp(PointerReleasedEventArgs e)
    {
        if (e.Pointer != _pointer) return;
        var viewer = _viewer;
        bool dragged = _dragging;
        Reset();
        if (!dragged || viewer == null) return;
        e.Pointer.Capture(null);
        e.Handled = true;   // what is under the pointer is not clicked at the end of a drag
        if (Environment.TickCount64 - _lastTicks > 120) return;   // held still before letting go: no glide
        _gliding = viewer;
        _glide ??= MakeGlide();
        _glide.Start();
    }

    private static void ScrollTo(ScrollViewer viewer, double y)
    {
        double max = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        viewer.Offset = new Vector(viewer.Offset.X, Math.Clamp(y, 0, max));
    }

    private static DispatcherTimer MakeGlide()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            _speed *= Friction;
            if (_gliding == null || Math.Abs(_speed) < 0.5) { timer.Stop(); return; }
            ScrollTo(_gliding, _gliding.Offset.Y + _speed);
        };
        return timer;
    }

    /// <summary>The nearest scroller under the pointer that can scroll up or down, or null when the press is on a control that drags by itself.</summary>
    private static ScrollViewer? FindViewer(Visual source)
    {
        for (Visual? v = source; v != null; v = v.GetVisualParent())
        {
            if (v is ScrollBar or Thumb or Slider or TextBox) return null;
            if (v is GoPanelView or ThemedConsole or KeyboardsView or CantoScore or ScoreView) return null;
            if (v is Control c && !GetIsEnabled(c)) return null;
            if (v is ScrollViewer viewer && viewer.Extent.Height - viewer.Viewport.Height > 0.5
                && viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
                return viewer;
        }
        return null;
    }
}
