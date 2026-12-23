using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// Order by hand on the home page (the WPF program's card dragging): with the order «Manuale», a card pressed and held
/// follows the finger and takes the place of the card it is let go on; the new order is the shared LibraryPrefs.Move.
/// A quick drag is not a move (on a tablet it scrolls the list).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>A press held still this long moves the card under it (the WPF DragScroll.HoldMs).</summary>
    private const int HoldMs = 450;

    private Border? _pressed;
    private Point _pressedAt;
    private long _pressedTicks;
    private bool _moving;

    private void CanMove(Border view, Card card)
    {
        view.PointerPressed += (_, e) =>
        {
            if (_prefs.Sort != LibrarySort.Manual || !e.GetCurrentPoint(view).Properties.IsLeftButtonPressed) return;
            _pressed = view;
            _pressedAt = e.GetPosition(_cards);
            _pressedTicks = Environment.TickCount64;
            _moving = false;
            e.Pointer.Capture(view);
        };
        view.PointerMoved += (_, e) =>
        {
            if (_pressed != view) return;
            var at = e.GetPosition(_cards);
            var by = at - _pressedAt;
            if (!_moving)
            {
                if (Math.Abs(by.X) < 6 && Math.Abs(by.Y) < 6) return;
                // Moved before the hold: a scroll, not a move
                if (Environment.TickCount64 - _pressedTicks < HoldMs)
                {
                    Drop(view, e.Pointer);
                    return;
                }
                _moving = true;
                view.Opacity = 0.7;
                view.ZIndex = 10;
            }
            view.RenderTransform = new TranslateTransform(by.X, by.Y);
        };
        view.PointerReleased += (_, e) =>
        {
            if (_pressed != view) return;
            bool moved = _moving;
            var at = e.GetPosition(_cards);
            Drop(view, e.Pointer);
            if (!moved) return;
            var over = _cards.Children.OfType<Border>().FirstOrDefault(c => c != view && c.Bounds.Contains(at));
            if (over?.Tag is not Card target) return;
            _prefs.Move(_all.Select(c => c.Path).ToList(), card.Path, target.Path);
            _prefs.Save();
            Refresh();
        };
        view.PointerCaptureLost += (_, _) =>
        {
            if (_pressed == view) Drop(view, null);
        };
    }

    private void Drop(Border view, IPointer? pointer)
    {
        _pressed = null;
        _moving = false;
        view.RenderTransform = null;
        view.Opacity = 1;
        view.ZIndex = 0;
        pointer?.Capture(null);
    }
}
