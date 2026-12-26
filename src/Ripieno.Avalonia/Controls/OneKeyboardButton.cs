using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// «Una tastiera» on the registration bar (25 Dec 2026, user: a button on the console, the organist turns it on): lit
/// while a help is on, its edge in brass when the organ's pedalboard has no keyboard to play it. A touch opens the box
/// of the helps, each on a line with what it does (the lines of «Altro…»); a change is heard at once and kept for the
/// organ. The rule is <see cref="OneKeyboard"/>, the choice is the session's (<see cref="OrganSession.SetOneKeyboard"/>),
/// the words are <see cref="OneKeyboardText"/>.
/// </summary>
internal sealed class OneKeyboardButton : UserControl
{
    private readonly OrganSession _session;
    private readonly Button _button;
    private readonly StackPanel _lines = new() { Spacing = 14 };
    private int _queued;

    public OneKeyboardButton(OrganSession session)
    {
        _session = session;
        _button = MemoryBar.Key(OneKeyboardText.Button, OneKeyboardText.Tip, () => _ = OpenAsync());
        _button.Margin = new Thickness(0);
        Content = _button;
        VerticalAlignment = VerticalAlignment.Center;
        // The session speaks from MIDI threads too; listened to only while the button is on the screen
        AttachedToVisualTree += (_, _) => { _session.StateChanged += Later; Refresh(); };
        DetachedFromVisualTree += (_, _) => _session.StateChanged -= Later;
        Refresh();
    }

    private void Later()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        Dispatcher.UIThread.Post(() => { Volatile.Write(ref _queued, 0); Refresh(); });
    }

    /// <summary>The button as the organ is now, and the box when it is open.</summary>
    public void Refresh()
    {
        bool on = _session.OneKeyboardOn, offer = !on && _session.FeetHaveNoKeyboard;
        MemoryBar.Light(_button, on);
        if (offer) _button.BorderBrush = Look.Brass;
        ToolTip.SetTip(_button, offer ? OneKeyboardText.Offer + "\n" + OneKeyboardText.Tip : OneKeyboardText.Tip);
        if (_lines.Parent != null) Fill();
    }

    /// <summary>What the box shows, as it is now and free to be put in a page (the checks press its buttons and draw it).</summary>
    internal Control Lines
    {
        get
        {
            switch (_lines.Parent)
            {
                case Panel panel: panel.Children.Remove(_lines); break;
                case Decorator decorator: decorator.Child = null; break;
            }
            Fill();
            return _lines;
        }
    }

    private void Set(OneKeyboard help)
    {
        _session.SetOneKeyboard(help);
        Refresh();
    }

    private void Fill()
    {
        var help = _session.OneKeyboard;
        var manuals = _session.OneKeyboardManuals;
        string hands = _session.KeyboardName(manuals.Hands), other = _session.KeyboardName(manuals.Other);
        _lines.Children.Clear();

        var bass = Choice(OneKeyboardText.Bass, help.Bass && manuals.Feet >= 0, () => Set(help with { Bass = !help.Bass }));
        bass.IsEnabled = manuals.Feet >= 0 && manuals.Hands >= 0;
        _lines.Children.Add(MemoryBar.Line(bass, manuals.Feet >= 0 ? OneKeyboardText.BassExplained(_session.KeyboardName(manuals.Feet)) : OneKeyboardText.NoFeet, LineWidth));

        // What the organ cannot do is shown off, whatever was kept (another organ may have been in its place)
        var shown = manuals.Other >= 0 ? help.Right : RightHand.Together;
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var kind in new[] { RightHand.Together, RightHand.Melody, RightHand.Split })
        {
            var choice = Choice(OneKeyboardText.Name(kind), shown == kind, () => Set(help with { Right = kind }));
            choice.IsEnabled = manuals.Hands >= 0 && (kind == RightHand.Together || manuals.Other >= 0);
            right.Children.Add(choice);
        }
        _lines.Children.Add(MemoryBar.Line(right, manuals.Other >= 0 ? OneKeyboardText.Explained(shown, hands, other) : OneKeyboardText.NoOther, LineWidth));

        var lower = Choice("−", false, () => Set(help with { Point = help.Point - 1 }), OneKeyboardText.PointLower, 44);
        var higher = Choice("+", false, () => Set(help with { Point = help.Point + 1 }), OneKeyboardText.PointHigher, 44);
        lower.IsEnabled = help.Point > OneKeyboard.LowestPoint;
        higher.IsEnabled = help.Point < OneKeyboard.HighestPoint;
        var key = new TextBlock
        {
            Text = OneKeyboardText.Point(help.Point), FontSize = 15, FontFamily = Look.Mono, Foreground = Look.Ink, MinWidth = 170,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 7, 0),
        };
        _lines.Children.Add(MemoryBar.Line(new StackPanel { Orientation = Orientation.Horizontal, Children = { lower, key, higher } }, OneKeyboardText.PointExplained, LineWidth));
    }

    /// <summary>The room of the buttons of a line: the three choices of the right hand side by side.</summary>
    private const double LineWidth = 420;

    /// <summary>A button of the box: one of the bar, taller for the finger, lit when chosen.</summary>
    private static Button Choice(string text, bool on, Action click, string? tip = null, double width = double.NaN)
    {
        var button = MemoryBar.Key(text, tip ?? text, click, width);
        button.Height = 44;
        button.FontSize = 14;
        if (double.IsNaN(width)) button.Padding = new Thickness(12, 0);
        MemoryBar.Light(button, on);
        return button;
    }

    private async Task OpenAsync()
    {
        var window = TopLevel.GetTopLevel(this) as Window;
        (_lines.Parent as Panel)?.Children.Remove(_lines);
        await TouchBox.Show<bool>(window, done =>
        {
            var stack = new StackPanel { Spacing = 14 };
            stack.Children.Add(TouchBox.Title(OneKeyboardText.Title));
            stack.Children.Add(new TextBlock { Text = OneKeyboardText.Intro, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(_lines);
            Fill();
            stack.Children.Add(TouchBox.Row(L.T("Chiudi"), primary: true, () => done(true)));
            return TouchBox.Frame(stack, 940);
        }, false);
        (_lines.Parent as Panel)?.Children.Remove(_lines);
    }
}
