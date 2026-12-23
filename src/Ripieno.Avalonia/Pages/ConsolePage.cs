using Avalonia.Controls;
using Ripieno.Player.Controls;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// What the «Console» page shows (the WPF ThemedConsoleView and the console choice of its MainWindow): the organ's own
/// console (its GrandOrgue panel, the one chosen as main console) or the themed one, as chosen in the organ's settings;
/// with the plain list theme the stops as buttons, with the keyboards in a column beside them when they are shown.
/// Which one is <see cref="ConsoleLook"/> and <see cref="ScreenChoices"/>, shared with WPF: here only the layout.
/// </summary>
internal static class ConsolePage
{
    /// <summary>The view, what brings it in line with the organ after a change (any thread), and whether the organ has a console of its own.</summary>
    public sealed record Made(Control View, Action Refresh, bool HasOwn);

    /// <summary>
    /// The background <see cref="Create"/> will paint, to make ready before it (<see cref="GroundsReady"/>); null when the
    /// organ's own console is shown. «Has its own» guessed from the .organ's panels, without drawing them.
    /// </summary>
    public static ConsoleTheme? GroundOf(OrganSession session)
    {
        var view = CompositionConsole.ShownView(session, session.Settings.ViewFor(session.Loaded!.OrganPath));
        bool hasOwn = session.Organ?.Odf.Panels.Count > 0;
        return ConsoleLook.Themed(view, hasOwn) ? ConsoleLook.Of(view, ConsoleTheme.All()).Drawn : null;
    }

    /// <summary>
    /// The noise the knobs of the console <see cref="Create"/> made make when a stop moves (<see cref="ConsoleTheme.StopSound"/>):
    /// null for the organ's own console and for the plain list.
    /// </summary>
    public static string? StopSoundOf(OrganSession session, bool hasOwn)
    {
        var view = CompositionConsole.ShownView(session, session.Settings.ViewFor(session.Loaded!.OrganPath));
        if (!ConsoleLook.Themed(view, hasOwn)) return null;
        var look = ConsoleLook.Of(view, ConsoleTheme.All());
        return look.IsList ? null : look.Theme.StopSound;
    }

    public static Made Create(OrganSession session)
    {
        var view = CompositionConsole.ShownView(session, session.Settings.ViewFor(session.Loaded!.OrganPath));
        int panel = view.MainConsole is { } key ? ScreenChoices.PanelOf(key) ?? 0 : 0;
        var own = new GoPanelView(session, panel);
        if (own.Scene == null && panel != 0) own = new GoPanelView(session, 0);
        // a composition keeps its «Console originale», which CompositionConsole draws
        bool hasOwn = own.HasConsole(session.Loaded!.OrganPath) || own.Scene != null && CompositionConsole.Is(session);
        if (!ConsoleLook.Themed(view, hasOwn)) return new Made(own, own.Refresh, hasOwn);

        var look = ConsoleLook.Of(view, ConsoleTheme.All());
        if (ConsoleLookChoices.ModeOf(view, hasOwn) == ConsoleMode.Solid3D)
        {
            var (organ3D, refresh3D) = Ripieno.Player.Controls.Organ3D.Console3DPage.Create(session, view, look.Drawn);
            return new Made(organ3D, refresh3D, hasOwn);
        }
        if (!look.IsList)
        {
            var themed = new ThemedConsole(session, look.Drawn, look.Orientation) { ShowKeyboards = look.ShowKeyboards, KeyLook = look.Keys, Pedals = look.Pedals };
            // the kits «in prospettiva»: keyboards and pedalboard drawn live by the 3D, in place of the pictures
            if (look.ShowKeyboards && Ripieno.Player.Controls.Organ3D.LiveKeys3D.Wanted(look.Keys))
            {
                var (live, refresh) = Ripieno.Player.Controls.Organ3D.LiveKeys3D.Over(session, themed, look.Keys, look.Pedals, look.Drawn);
                return new Made(live, refresh, hasOwn);
            }
            return new Made(themed, themed.Refresh, hasOwn);
        }
        return List(session, hasOwn);
    }

    /// <summary>
    /// What to tell the user when some panels of the organ's own .organ could not be drawn (20 Nov 2026, user: «obiettivo
    /// è che leggiamo tutto dell'originale, se mi avvisi lo sistemiamo»): null when every panel was read. Every organ has
    /// at least its main panel (GrandOrgue's automatic console included), so a panel not read is a defect to fix, never
    /// the normal case. The WPF program drew those with PanelCanvas; the Avalonia one shows the themed console instead.
    /// </summary>
    public static string? UnreadablePanels(OrganSession session, bool hasOwn)
    {
        int inOdf = session.Organ?.Odf.Panels.Count ?? 0;
        if (inOdf == 0) return null;
        int read = GoPanelView.PanelCount(session);
        if (hasOwn && read >= inOdf) return null;
        string organ = Path.GetFileName(session.Loaded?.OrganPath ?? "");
        return !hasOwn
            ? L.F("Non riesco a disegnare la console originale di «{0}»: per ora vedi la console a tema, l'organo suona lo stesso. Dillo a chi cura Ripieno: l'obiettivo è leggere tutto dell'originale.", organ)
            : L.F("Di «{0}» riesco a disegnare {1} pannelli su {2}: quelli che mancano non si possono aprire come schermi o finestre. Dillo a chi cura Ripieno: l'obiettivo è leggere tutto dell'originale.", organ, Math.Max(read, 1), inOdf);
    }

    /// <summary>
    /// The plain list of stops (<see cref="OrganPage.Stops"/>, the one owner), always without keyboards: the list takes the
    /// whole screen so every stop fits it (13 Dec 2026, user: «senza tastiere come l'anteprima»).
    /// </summary>
    internal static Made List(OrganSession session, bool hasOwn)
    {
        Action? repaint = null;
        var stops = OrganPage.Stops(session.Organ!, session.Do, r => repaint = r, session);
        stops.Margin = new global::Avalonia.Thickness(28, 20);
        return new Made(stops, () => repaint?.Invoke(), hasOwn);
    }
}
