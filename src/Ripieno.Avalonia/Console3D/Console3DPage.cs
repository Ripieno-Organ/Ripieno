using Avalonia.Controls;
using Ripieno.Avalonia;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The «Console» page in 3D (the WPF ThemedConsoleView's Console3DLayout, on Avalonia since 25 Nov 2026): the 3D organ in
/// the middle at full height, a jamb of stops in the stops' theme on each side; with «Registri ai lati» off the organ takes
/// the whole view and the stops are drawn from its knobs. Only where the 3D library is at hand (Console3DBuild).
/// </summary>
internal static class Console3DPage
{
    /// <summary>Share of the width of each jamb beside the 3D organ.</summary>
    private const double JambShare = 0.22;

    public static (Control View, Action Refresh) Create(OrganSession session, OrganView view, ConsoleTheme stopsTheme)
    {
        var (look3D, pedals) = LookOf(view);
        var organ = new Keyboards3DView(session, look3D, pedalboard: pedals);
        // the stops stand in columns on the jambs whatever the orientation chosen for the flat console
        var left = new ThemedConsole(session, stopsTheme, StopOrientation.Vertical) { ShowKeyboards = false, Part = ThemedConsole.ConsolePart.LeftJamb };
        var right = new ThemedConsole(session, stopsTheme, StopOrientation.Vertical) { ShowKeyboards = false, Part = ThemedConsole.ConsolePart.RightJamb };
        // built from numbers, not from text: «0.22*» written on an Italian PC came out «0,22*», read as SIX columns, and the
        // organ ended in a narrow strip with no jambs (26 Nov 2026)
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(), new ColumnDefinition(), new ColumnDefinition()], Children = { left, organ, right } };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(organ, 1);
        Grid.SetColumn(right, 2);
        // Only the widths change: the organ taken out of the page and put back started its 3D engine again, over a second
        // with the picture of before (25 Dec 2026)
        void Arrange()
        {
            double jamb = view.StopsBand3D ? JambShare : 0;
            left.IsVisible = right.IsVisible = view.StopsBand3D;
            grid.ColumnDefinitions[0].Width = grid.ColumnDefinitions[2].Width = new GridLength(jamb, GridUnitType.Star);
            grid.ColumnDefinitions[1].Width = new GridLength(1 - 2 * jamb, GridUnitType.Star);
        }
        organ.AddToggle(L.T("Registri ai lati"),
            L.T("I registri del tema sui due fianchi dell'organo; spenti, l'organo 3D prende tutto lo schermo e i registri si tirano dai pomelli"),
            view.StopsBand3D, on =>
            {
                view.StopsBand3D = on;
                session.Settings.Save();
                Arrange();
            });
        Arrange();
        return (grid, () => { left.Refresh(); right.Refresh(); });
    }

    /// <summary>The 3D look and pedalboard chosen for the organ (the page itself and the previews of the look page).</summary>
    public static (ConsoleLook3D Look, Pedalboard3DTheme Pedals) LookOf(OrganView view) =>
        LookOf(view.Look3DName ?? view.KeyboardThemeName, view.Pedals3DName);

    /// <summary>The 3D look and pedalboard of these names (the 3D keyboard theme's name, the pedalboard's).</summary>
    private static (ConsoleLook3D Look, Pedalboard3DTheme Pedals) LookOf(string? look3DName, string? pedals3DName)
    {
        var look = KeyboardTheme.Named3D(look3DName);
        var look3D = ConsoleLook3D.All.FirstOrDefault(l => l.Name == look.Solid3D) ?? ConsoleLook3D.All[0];
        return (look3D, Pedalboard3DTheme.Of3D(pedals3DName, look3D));   // the shape chosen, in the organ's wood
    }

    /// <summary>
    /// The picture of a card of the look page in 3D (6 Dec 2026, user: pictures instead of the named buttons): the whole organ
    /// in a look, or the keyboards with a pedalboard; made once and kept, as the previews.
    /// </summary>
    public static Control Card(OrganSession session, string? look3DName, string? pedals3DName, bool wholeOrgan)
    {
        var (look3D, pedals) = LookOf(look3DName, pedals3DName);
        return new Keyboards3DView(session, look3D, compact: true, pedalboard: pedals, wholeOrgan: wholeOrgan);
    }

    /// <summary>The two previews of the look page in 3D: the whole organ, and keyboards with pedalboard (pictures made once and kept).</summary>
    public static (Control Organ, Control Keys) Previews(OrganSession session, OrganView view)
    {
        var (look3D, pedals) = LookOf(view);
        return (new Keyboards3DView(session, look3D, compact: true, pedalboard: pedals, wholeOrgan: true),
            new Keyboards3DView(session, look3D, compact: true, pedalboard: pedals));
    }
}
