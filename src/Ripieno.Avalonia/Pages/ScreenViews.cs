using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player.Controls;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The views of the organ a screen or a free window can show, made afresh for each (a control has one parent), as the
/// WPF MainWindow.MakeView makes them; what is offered is <see cref="ScreenChoices"/>, shared. Also the small live
/// pictures of them the «Schermi» tab shows (the real view at 1280x720 in a Viewbox, as the theme gallery does).
/// </summary>
internal static class ScreenViews
{
    /// <summary>What a screen can show: every view of the WPF program, the scrolling score too (20 Nov 2026).</summary>
    public static List<ScreenChoices.ViewOption> Options(OrganSession session) => ScreenChoices.ViewOptions(session);

    /// <summary>A new instance of the view of a choice; null if the organ has no such view.</summary>
    public static Control? Make(OrganSession session, string choice)
    {
        var (key, themeName) = ScreenChoices.Split(choice);
        if (session.Organ == null || session.Loaded is not { } loaded) return null;
        var view = session.Settings.ViewFor(loaded.OrganPath);
        if (key == ScreenChoices.ScoreKey) return new ScoreView(session);
        // A composition's original console: the themed console in the look chosen when it was made
        if (key == CompositionConsole.Key && CompositionConsole.OriginalOf(session) is { } original)
        {
            view = CompositionConsole.DrawnView(view, original);
            key = ScreenChoices.ThemedKey;
        }
        if (ScreenChoices.PanelOf(key) is { } panel)
        {
            var own = new GoPanelView(session, panel);
            return own.Scene != null ? own : null;
        }
        if (key == "keys")
            return new Controls.KeyboardsView(session, themeName != null ? KeyboardTheme.Named(themeName) : ConsoleKit.Keys(view), ConsoleKit.Pedals(view))
            {
                Scale = view.KeyboardScale,
            };
        var part = key switch
        {
            ScreenChoices.ThemedKey => ThemedConsole.ConsolePart.Whole,
            "stops" => ThemedConsole.ConsolePart.Stops,
            "left" => ThemedConsole.ConsolePart.LeftJamb,
            "right" => ThemedConsole.ConsolePart.RightJamb,
            _ => (ThemedConsole.ConsolePart?)null,
        };
        if (part == null) return null;
        // A screen's own theme keeps its natural orientation; otherwise the main window's theme and orientation
        var look = ConsoleLook.Of(view, ConsoleTheme.All());
        var theme = themeName != null ? ConsoleTheme.All().FirstOrDefault(t => t.Name == themeName) : null;
        return new ThemedConsole(session, theme ?? look.Drawn, theme?.Orientation ?? look.Orientation)
        {
            Part = part.Value, ShowKeyboards = look.ShowKeyboards, KeyLook = look.Keys, Pedals = look.Pedals,
        };
    }

    /// <summary>What brings a view made by <see cref="Make"/> in line with the organ after a change (safe on any thread).</summary>
    public static Action? RefreshOf(Control? view) => view switch
    {
        ThemedConsole themed => themed.Refresh,
        GoPanelView own => own.Refresh,
        Controls.KeyboardsView keys => keys.Refresh,
        ScoreView score => score.InvalidateVisual,
        _ => null,
    };

    /// <summary>
    /// A small picture of a view in a frame of <paramref name="width"/> x <paramref name="height"/>: made at background
    /// priority once the frame is on screen (never after the page was left or the organ closed: posted work checks both).
    /// </summary>
    public static Border Thumb(OrganSession session, string choice, double width, double height)
    {
        // The picture is only to look at: the live console inside it must not take the press that belongs to the card (21 Nov 2026)
        var frame = new Border { Width = width, Height = height, Background = Look.GroundDeep, ClipToBounds = true, IsHitTestVisible = false };
        frame.AttachedToVisualTree += (_, _) =>
        {
            if (frame.Child != null) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (session.Organ == null || TopLevel.GetTopLevel(frame) == null || frame.Child != null) return;
                if (Make(session, choice) is { } view)
                    frame.Child = Look.Miniature(view);
            }, DispatcherPriority.Background);
        };
        return frame;
    }
}
