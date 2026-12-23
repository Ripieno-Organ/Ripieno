using Avalonia.Controls;
using Ripieno.Player.Controls;
using Ripieno.Player.Themes;

namespace Ripieno.Avalonia;

/// <summary>
/// The themed console on the small silent organ of <see cref="LiturgyShots"/> (no samples, no sound card): drawn also
/// when the PC has no RAM to load a real organ; the names of the keyboards must be on their slips.
/// </summary>
internal static partial class Shots
{
    private static (string Name, Func<Control> Make)[] ConsolePages()
    {
        var theme = ConsoleTheme.BuiltIn[0];
        var kit = KeyboardTheme.Kits[0];
        var kitPedals = PedalboardTheme.Kits.First(p => p.Kit == kit.PerspectiveLook);
        return
        [
            ("console di prova - dall'alto", () => new PageHost(new ThemedConsole(LiturgyShots.SilentSession(), theme, theme.Orientation) { ShowKeyboards = true })),
            ("console di prova - prospettiva", () => new PageHost(new ThemedConsole(LiturgyShots.SilentSession(), theme, theme.Orientation)
                { ShowKeyboards = true, KeyLook = kit, Pedals = kitPedals })),
            // The plain list theme: the stops as buttons, a column per keyboard, never keyboards beside them (13 Dec 2026)
            ("console di prova - elenco semplice", () => new PageHost(Ripieno.Avalonia.Pages.ConsolePage.List(LiturgyShots.SilentSession(), hasOwn: false).View)),
            // The «Tastiere» page: flat from above, and the kit in perspective (manuals touching, pedalboard as wide as them)
            ("console di prova - tastiere dall'alto", () => new PageHost(Look.Page("Prova", new Controls.KeyboardsView(LiturgyShots.SilentSession(), KeyboardTheme.Flat[0], PedalboardTheme.Flat[0])))),
            ("console di prova - tastiere in prospettiva", () => new PageHost(Look.Page("Prova", new Controls.KeyboardsView(LiturgyShots.SilentSession(), kit, kitPedals)))),
        ];
    }
}
