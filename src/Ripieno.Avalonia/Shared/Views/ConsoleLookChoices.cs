using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Views;

/// <summary>The four things of the themed console chosen apart in its gallery (26 Oct 2026).</summary>
internal enum LookPart { Ground, Stops, Lettering, Keys, Pedals }

/// <summary>
/// What the «Console» button shows (organ settings › Aspetto): the organ's own console, the themed one with drawn keyboards,
/// or the themed one with a kit in perspective (13 Nov 2026). The 3D console is out of the build (17 Nov 2026).
/// </summary>
/// <summary>Solid3D: the 3D organ (only where the 3D library is at hand, Console3DBuild).</summary>
/// <summary>Special: a special set, background keyboards and pedalboard together (<see cref="SpecialSet"/>).</summary>
internal enum ConsoleMode { Original, Themed, Perspective, Solid3D, Special }

/// <summary>A picture of the gallery: its name (what is saved) and the line under it.</summary>
internal sealed record LookChoice(string Name, string Description);

/// <summary>
/// What the theme gallery offers and how a choice is kept, without drawing anything: one source for the WPF
/// ThemedConsoleView and the Avalonia gallery page (18 Nov 2026). Every choice is saved for the organ (its view) and as
/// the last choice for new organs (the settings), then read back with <see cref="ConsoleLook.Of"/>.
/// </summary>
internal static class ConsoleLookChoices
{
    /// <summary>The choice that keeps the background of the stops' theme.</summary>
    public const string OwnGround = "Come il tema dei registri";

    /// <summary>The choice that keeps the lettering of the stops' theme.</summary>
    public const string OwnLettering = "Come il tema";

    public static readonly LookPart[] Parts = [LookPart.Ground, LookPart.Stops, LookPart.Lettering, LookPart.Keys, LookPart.Pedals];

    /// <summary>
    /// The parts that change something in a mode (6 Dec 2026, user: with «Organo 3D» the drawn keyboards were offered and
    /// touching them did nothing): with the 3D organ «Tastiere» and «Pedaliera» are the 3D organ's woods and pedalboards
    /// (pictures, as the user asked the same day), the stops and the background are those of the jambs beside it.
    /// </summary>
    public static IReadOnlyList<LookPart> PartsFor(ConsoleMode mode) =>
        mode == ConsoleMode.Solid3D ? [LookPart.Keys, LookPart.Pedals, LookPart.Stops, LookPart.Lettering, LookPart.Ground]
        // a special set (7 Dec 2026): the set itself, then only the stops and their lettering are chosen
        : mode == ConsoleMode.Special ? [LookPart.Keys, LookPart.Stops, LookPart.Lettering] : Parts;

    /// <summary>The 3D organ is what the «Console» button shows (its keyboards and pedalboard are then the 3D ones).</summary>
    public static bool Is3D(OrganView view) => Controls.Organ3D.Console3DBuild.Included && view.Console3D == true;

    /// <param name="kit">The console shows a kit in perspective: keyboards and pedalboard are its wood and its shape.</param>
    /// <param name="solid">The 3D organ: stops and background are those of the jambs at its sides.</param>
    /// <param name="special">A special set: «Tastiere» is the choice of the set.</param>
    public static string Title(LookPart part, bool kit = false, bool solid = false, bool special = false) => part switch
    {
        LookPart.Keys when special => L.T("Set speciale"),
        LookPart.Ground => solid ? L.T("Sfondo dei fianchi") : L.T("Sfondo"),
        LookPart.Stops => solid ? L.T("Registri ai lati") : L.T("Registri"),
        LookPart.Lettering => L.T("Scritte dei registri"),
        LookPart.Keys when solid => L.T("Organo 3D"),
        LookPart.Pedals when solid => L.T("Pedaliera 3D"),
        LookPart.Keys => kit ? L.T("Legni") : L.T("Tastiere"),
        _ => kit ? L.T("Forma pedaliera") : L.T("Pedaliera"),
    };

    /// <summary>The pictures of a part, in the gallery's order; with a kit the woods of the kits and the shapes of its pedalboard.</summary>
    public static IReadOnlyList<LookChoice> Of(LookPart part, IReadOnlyList<ConsoleTheme> themes, bool kit = false, bool solid = false, bool special = false) => part switch
    {
        LookPart.Keys when special => SpecialSet.All.Select(s => new LookChoice(s.Name, L.T(s.Description))).ToList(),
        // the 3D organ (6 Dec 2026, user: «al posto di farla descrittiva … le anteprime grafiche»): its woods and pedalboards
        LookPart.Keys when solid => KeyboardTheme.Looks3D.Select(t => new LookChoice(t.Name, L.T(t.Description))).ToList(),
        LookPart.Pedals when solid => Controls.Organ3D.Pedalboard3DTheme.Shapes
            .Select(s => new LookChoice(s.Name, L.T("Nello stesso legno dell'organo 3D scelto"))).ToList(),
        LookPart.Keys when kit => KeyboardTheme.Kits.Select(t => new LookChoice(t.PerspectiveLook!, L.T(t.Description))).ToList(),
        LookPart.Pedals when kit => Controls.Organ3D.Pedalboard3DTheme.Shapes
            .Select(s => new LookChoice(s.Name, L.T("Nello stesso legno delle tastiere"))).ToList(),
        LookPart.Ground => [new(OwnGround, L.T("Lo sfondo del tema dei registri")),
            .. ConsoleLook.Grounds(themes).Select(t => new LookChoice(t.Name, L.T("Lo sfondo di questo tema, con i registri scelti")))],
        LookPart.Stops => themes.Select(t => new LookChoice(t.Name, Describe(t))).ToList(),
        LookPart.Lettering => [new(OwnLettering, L.T("Il carattere che il tema dei registri ha di suo")),
            .. Controls.RipienoFonts.Letterings.Select(l => new LookChoice(l.Name, L.T(l.Kind)))],
        LookPart.Keys => KeyboardTheme.Flat.Select(t => new LookChoice(t.Name, L.T(t.Description))).ToList(),
        _ => PedalboardTheme.Flat.Select(p => new LookChoice(p.Name, L.T(p.Description))).ToList(),
    };

    /// <summary>The name of the picture in use for a part.</summary>
    public static string Selected(LookPart part, OrganView view, IReadOnlyList<ConsoleTheme> themes)
    {
        var look = ConsoleLook.Of(view, themes);
        return part switch
        {
            LookPart.Ground => look.Ground?.Name ?? OwnGround,
            LookPart.Stops => look.Theme.Name,
            LookPart.Lettering => view.StopLettering ?? OwnLettering,
            LookPart.Keys when Is3D(view) => KeyboardTheme.Named3D(view.Look3DName ?? view.KeyboardThemeName).Name,
            LookPart.Pedals when Is3D(view) => Controls.Organ3D.Pedalboard3DTheme.ShapeOf(view.Pedals3DName),
            LookPart.Keys when SpecialSet.Of(view) is { } set => set.Name,
            LookPart.Keys when ConsoleKit.IsOn(view) => ConsoleKit.NameOf(view),
            LookPart.Pedals when ConsoleKit.IsOn(view) => PedalboardTheme.ForKit(ConsoleKit.NameOf(view), view.KitPedalShape).Shape!,
            LookPart.Keys => KeyboardTheme.NamedFlat(view.KeyboardThemeName).Name,
            _ => PedalboardTheme.NamedFlat(view.PedalboardThemeName).Name,
        };
    }

    /// <summary>Keeps a choice for the organ and as the last one (saved to disk).</summary>
    public static void Choose(LookPart part, string name, PlayerSettings settings, OrganView view, IReadOnlyList<ConsoleTheme> themes)
    {
        Keep(part, name, settings, view, themes);
        settings.Save();
    }

    /// <summary>
    /// What <see cref="Choose"/> writes, without saving to disk (tests). Choosing anything of the theme turns the themed
    /// console on, as in the WPF Aspetto tab; with a kit on, keyboards and pedalboard are the kit's wood and shape.
    /// </summary>
    internal static void Keep(LookPart part, string name, PlayerSettings settings, OrganView view, IReadOnlyList<ConsoleTheme> themes)
    {
        view.Themed = true;
        bool kit = ConsoleKit.IsOn(view);
        switch (part)
        {
            case LookPart.Keys when Is3D(view):
                view.Look3DName = KeyboardTheme.Named3D(name).Name;
                break;
            case LookPart.Pedals when Is3D(view):
                view.Pedals3DName = Controls.Organ3D.Pedalboard3DTheme.ShapeOf(name);
                break;
            case LookPart.Keys when SpecialSet.IsOn(view):
                if (SpecialSet.Named(name) is not { } set) break;
                view.SpecialSetName = set.Name;
                // a set with stops of its own brings them (they can still be changed under «Registri»)
                if (set.Stops is { } stops) settings.ThemeName = view.ThemeName = stops.Name;
                break;
            case LookPart.Keys when kit:
                KeepKit(name, view);
                break;
            case LookPart.Pedals when kit:
                KeepKitShape(name, view);
                break;
            case LookPart.Ground:
                settings.GroundThemeName = view.GroundThemeName = ConsoleLook.Grounds(themes).FirstOrDefault(t => t.Name == name)?.Name;
                break;
            case LookPart.Lettering:
                view.StopLettering = name == OwnLettering ? null : Controls.RipienoFonts.Of(name).Name;
                break;
            case LookPart.Stops:
                if (themes.FirstOrDefault(t => t.Name == name) is { } theme) settings.ThemeName = view.ThemeName = theme.Name;
                break;
            case LookPart.Keys:
                settings.KeyboardThemeName = view.KeyboardThemeName = KeyboardTheme.NamedFlat(name).Name;
                break;
            default:
                settings.PedalboardThemeName = view.PedalboardThemeName = PedalboardTheme.NamedFlat(name).Name;
                break;
        }
    }

    /// <summary>The kit in perspective called so (its wood): keyboards and pedalboard together.</summary>
    public static void KeepKit(string name, OrganView view) => view.KitName = KeyboardTheme.Kit(name).PerspectiveLook;

    /// <summary>The shape of the kit's pedalboard.</summary>
    public static void KeepKitShape(string shape, OrganView view) => view.KitPedalShape = shape;

    /// <summary>What the «Console» button shows for an organ; <paramref name="hasOwn"/>: it has a console of its own.</summary>
    public static ConsoleMode ModeOf(OrganView view, bool hasOwn) =>
        !ConsoleLook.Themed(view, hasOwn) ? ConsoleMode.Original
        : Is3D(view) ? ConsoleMode.Solid3D
        : SpecialSet.IsOn(view) ? ConsoleMode.Special
        : ConsoleKit.IsOn(view) ? ConsoleMode.Perspective : ConsoleMode.Themed;

    /// <summary>Keeps what the «Console» button shows (saved to disk); the original only for an organ that has one.</summary>
    public static void ChooseMode(ConsoleMode mode, PlayerSettings settings, OrganView view, bool hasOwn)
    {
        KeepMode(mode, view, hasOwn);
        settings.Save();
    }

    /// <summary>What <see cref="ChooseMode"/> writes, without saving to disk (tests). Each mode keeps its own choices.</summary>
    internal static void KeepMode(ConsoleMode mode, OrganView view, bool hasOwn)
    {
        if (mode == ConsoleMode.Original)
        {
            if (hasOwn) view.Themed = false;
            return;
        }
        view.Themed = true;
        view.Console3D = Controls.Organ3D.Console3DBuild.Included && mode == ConsoleMode.Solid3D;
        view.ConsolePerspective = mode == ConsoleMode.Perspective;
        view.ConsoleSpecial = mode == ConsoleMode.Special;
    }

    /// <summary>The stops stand upright or lie (one of the gallery's options for the stops).</summary>
    public static void ChooseOrientation(StopOrientation orientation, PlayerSettings settings, OrganView view)
    {
        settings.ThemeOrientation = view.ThemeOrientation = orientation;
        settings.Save();
    }

    /// <summary>The keyboards are drawn under the stops or not.</summary>
    public static void ChooseKeyboards(bool shown, PlayerSettings settings, OrganView view)
    {
        settings.ConsoleKeyboards = view.ConsoleKeyboards = shown;
        settings.Save();
    }

    private static string Describe(ConsoleTheme t) => t.Style == PieceStyle.List
        ? L.T("Registri e combinazioni come pulsanti, senza disegno")
        : t.IsBuiltIn ? L.T("Tema incluso") : L.F("Tema con i tuoi disegni: {0}", t.Folder);
}
