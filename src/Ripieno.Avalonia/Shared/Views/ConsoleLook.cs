using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Views;

/// <summary>
/// The look of an organ's themed console as its settings keep it, without drawing it: the stops' theme on its
/// background, the orientation, the keyboards and the pedalboard (drawn ones or a kit in perspective). One source for
/// the WPF ThemedConsoleView and the Avalonia console page (18 Nov 2026).
/// </summary>
internal sealed record ConsoleLook(ConsoleTheme Theme, ConsoleTheme? Ground, ConsoleTheme Drawn, StopOrientation Orientation,
    KeyboardTheme Keys, PedalboardTheme Pedals, bool ShowKeyboards)
{
    /// <summary>The look saved for an organ, among <paramref name="themes"/> (built in and the user's own).</summary>
    public static ConsoleLook Of(OrganView view, IReadOnlyList<ConsoleTheme> themes)
    {
        var theme = themes.FirstOrDefault(t => t.Name == ConsoleTheme.CurrentName(view.ThemeName)) ?? themes[0];
        // A removed theme keeps its background under the stops that took its place
        string? groundName = view.GroundThemeName ?? (ConsoleTheme.CurrentName(view.ThemeName) != view.ThemeName ? view.ThemeName : null);
        // a special set brings its own background (SpecialSet), whatever was chosen under «Sfondo»
        var ground = SpecialSet.Of(view)?.Ground ?? Grounds(themes).FirstOrDefault(t => t.Name == groundName);
        return new ConsoleLook(theme, ground, Mixed(theme, ground).WithLettering(view.StopLettering, view.RedInitial), view.ThemeOrientation ?? theme.Orientation,
            ConsoleKit.Keys(view), ConsoleKit.Pedals(view), view.ConsoleKeyboards);
    }

    /// <summary>The themes whose background can be chosen: every drawn one, then the backgrounds alone (<see cref="ConsoleTheme.Backgrounds"/>).</summary>
    public static IEnumerable<ConsoleTheme> Grounds(IEnumerable<ConsoleTheme> themes) =>
        themes.Where(t => t.Style != PieceStyle.List).Concat(ConsoleTheme.Backgrounds);

    /// <summary>A stops' theme (the first drawn one for the plain list) on a background (null: its own).</summary>
    public static ConsoleTheme Mixed(ConsoleTheme stops, ConsoleTheme? ground)
    {
        var drawn = stops.Style == PieceStyle.List ? ConsoleTheme.BuiltIn[0] : stops;
        return ground == null || ReferenceEquals(ground, drawn) ? drawn : drawn.WithGroundOf(ground);
    }

    /// <summary>The theme is the plain list of stops and combinations: buttons, not a drawn console.</summary>
    public bool IsList => Theme.Style == PieceStyle.List;

    /// <summary>
    /// Whether the «Console» button shows the themed console (true) or the organ's own (false): the choice made in the
    /// organ's settings, else the tab last used; always the themed one for an organ with no console of its own.
    /// </summary>
    public static bool Themed(OrganView view, bool hasOwn) => !hasOwn || (view.Themed ?? view.Tab == "Console a tema");
}
