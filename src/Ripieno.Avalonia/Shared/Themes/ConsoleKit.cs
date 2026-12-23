using Ripieno.Player.Services;

namespace Ripieno.Player.Themes;

/// <summary>
/// The console in perspective (13 Nov 2026, user: «meglio far scegliere un kit unico così non abbini legni diversi …
/// facciamo una sezione a parte come quella per il 3D»): keyboards and pedalboard drawn from the 3D model are chosen
/// together as a kit, the case of both in the same wood; only the shape of the pedalboard is chosen apart. A mode of its
/// own beside the drawn console and the 3D one; the drawn keyboards and pedalboards keep their own separate choices.
/// </summary>
public static class ConsoleKit
{
    /// <summary>
    /// Whether an organ shows the kit. Not chosen yet (null): on only where an older version had the keyboard in
    /// perspective chosen among the drawn ones.
    /// </summary>
    public static bool IsOn(OrganView view) =>
        // the 3D console wins over the kit, in a Ripieno built with it (else an organ saved in 3D shows what it had before)
        !(Controls.Organ3D.Console3DBuild.Included && view.Console3D == true) && view.ConsoleSpecial != true && (view.ConsolePerspective ?? KeyboardTheme.Named(view.KeyboardThemeName).Model == KeyModel.Perspective);

    /// <summary>The kit of an organ: the one chosen, else the one of the old keyboard in perspective, else the first.</summary>
    public static string NameOf(OrganView view) =>
        KeyboardTheme.Kit(view.KitName ?? KeyboardTheme.Named(view.KeyboardThemeName).PerspectiveLook).PerspectiveLook!;

    /// <summary>The keyboards an organ shows: its special set's, its kit's, or the drawn ones chosen.</summary>
    public static KeyboardTheme Keys(OrganView view) => SpecialSet.Of(view) is { } set ? set.Keys : IsOn(view) ? KeyboardTheme.Kit(NameOf(view)) : KeyboardTheme.NamedFlat(view.KeyboardThemeName);

    /// <summary>The pedalboard an organ shows: its special set's, its kit's in the shape chosen, or the drawn one chosen.</summary>
    public static PedalboardTheme Pedals(OrganView view) =>
        SpecialSet.Of(view) is { } set ? set.Pedals : IsOn(view) ? PedalboardTheme.ForKit(NameOf(view), view.KitPedalShape) : PedalboardTheme.NamedFlat(view.PedalboardThemeName);
}
