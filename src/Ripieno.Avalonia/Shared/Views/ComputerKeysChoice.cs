using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// The ONE owner of «which keyboard do the computer's keys play» (21 Nov 2026, user: the choice is made on a keyboard's row of
/// the general MIDI settings and the same way by a right click on the keyboard of the loaded console). The choice is a
/// number of the user's console, valid for every organ: 0 = the pedalboard, n = «Tastiera n», -1 = the first keyboard.
/// ComputerKeyboard plays what <see cref="ManualFor"/> says; the settings row and the right-click box only call
/// <see cref="IsChosen"/> / <see cref="Choose"/>.
/// </summary>
public static class ComputerKeysChoice
{
    public static string ButtonText => L.T("Tastiera del computer");

    public static string Tip => L.T("Le lettere del computer suonano questa tastiera dell'organo. Premi di nuovo per tornare alla prima tastiera.");

    private static bool HasPedalManual(OrganController organ) => organ.Odf.HasPedals && organ.Manuals.Count > 1;

    /// <summary>The number of the console's row a manual of this organ stands for (the organ lists its pedalboard first).</summary>
    public static int NumberOf(OrganController organ, int manualIndex) => HasPedalManual(organ) ? manualIndex : manualIndex + 1;

    /// <summary>The manual of the organ the computer's keys play (call it under the organ's lock, or with an organ not being edited).</summary>
    public static int ManualFor(PlayerSettings settings, OrganController organ)
    {
        bool pedals = HasPedalManual(organ);
        int number = settings.ComputerKeyboardNumber;
        if (number == 0) return 0;
        if (number > 0) return Math.Clamp(pedals ? number : number - 1, pedals ? 1 : 0, Math.Max(0, organ.Manuals.Count - 1));
        int index = settings.ComputerKeyboardManual;
        if (index >= 0 && index < organ.Manuals.Count) return index;
        return pedals ? 1 : 0;
    }

    public static bool IsChosen(PlayerSettings settings, int number) => settings.ComputerKeyboardNumber == number;

    /// <summary>Chooses <paramref name="number"/> for good (a key of the computer pressed in a «Premi un tasto…» box). Saved.</summary>
    public static void Select(PlayerSettings settings, int number)
    {
        settings.ComputerKeyboardNumber = number;
        settings.Save();
    }

    /// <summary>Chooses <paramref name="number"/>; the same one again goes back to «the first keyboard». Saved.</summary>
    public static void Choose(PlayerSettings settings, int number)
    {
        settings.ComputerKeyboardNumber = settings.ComputerKeyboardNumber == number ? -1 : number;
        settings.Save();
    }
}
