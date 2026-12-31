using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>What a reset of the organ settings puts back (any mix of the groups).</summary>
internal sealed record ResetGroups(bool Audio = false, bool Look = false, bool Memories = false, bool Midi = false, bool Load = false)
{
    /// <summary>Memories, MIDI links and loading choices are read at load: the organ is loaded again.</summary>
    public bool NeedsReload => Memories || Midi || Load;
}

/// <summary>
/// Impostazioni organo › «Memorie e ripristino» without drawing anything (one source for the WPF tab and the Avalonia
/// one, 18 Nov 2026): the buttons offered, what each puts back, and the reset itself on the settings.
/// </summary>
internal static class OrganReset
{
    /// <summary>One button of the tab: its text, what it puts back said in words (for the question), the groups.</summary>
    public sealed record Choice(string Text, string What, ResetGroups Groups);

    public static string Title => L.T("Ripristina le impostazioni di questo organo");

    /// <param name="withCancel">The page has «Annulla» (WPF: sound and look come back with it).</param>
    public static string Explanation(bool withCancel) => withCancel
        ? L.T("Le memorie (generali e divisionali) si salvano da sole ogni volta che ne registri una. Qui puoi tornare ai valori di partenza, tutti insieme o a gruppi. "
            + "Suono e aspetto si possono ancora annullare con «Annulla»; memorie e collegamenti MIDI richiedono di ricaricare l'organo.")
        : L.T("Le memorie (generali e divisionali) si salvano da sole ogni volta che ne registri una. Qui puoi tornare ai valori di partenza, tutti insieme o a gruppi. Memorie, caricamento e collegamenti MIDI richiedono di ricaricare l'organo.");

    public static IReadOnlyList<Choice> Choices =>
    [
        new(L.T("Ripristina tutto"), L.T("tutto: suono, aspetto, caricamento, memorie e collegamenti MIDI"), new(true, true, true, true, true)),
        new(L.T("Solo le memorie"), L.T("le memorie (combinazioni salvate)"), new(Memories: true)),
        new(L.T("Solo il caricamento"), L.T("le impostazioni di caricamento (microfoni, memoria, cache): verranno chieste di nuovo"), new(Load: true)),
        new(L.T("Solo il suono"), L.T("il suono (volume, accordatura, riverbero, rumori, arricchimento)"), new(Audio: true)),
        new(L.T("Solo l'aspetto"), L.T("l'aspetto (sfondo, registri, tastiere e pedaliera)"), new(Look: true)),
        new(L.T("Solo i collegamenti MIDI"), L.T("i collegamenti MIDI di tastiere, casse, registri e pistoni"), new(Midi: true)),
    ];

    /// <summary>The question asked before a reset: its title and what will happen.</summary>
    public static (string Title, string Warning) Question(Choice choice) =>
        (L.F("Ripristino {0}?", choice.What),
         choice.Groups.NeedsReload ? L.T("L'organo verrà ricaricato e questa pagina si chiude.") : L.T("Le scelte fatte qui tornano come all'inizio."));

    /// <summary>
    /// Puts the groups back for the organ at <paramref name="path"/> and saves the settings. The sound is applied at once;
    /// the look and the reload are the caller's. Returns the error met deleting the memories, if any.
    /// </summary>
    public static string? Apply(PlayerSettings settings, string path, ResetGroups groups, Action? applyAudio = null)
    {
        string? error = Keep(settings, path, groups, applyAudio);
        settings.Save();
        return error;
    }

    /// <summary>What <see cref="Apply"/> does, without saving the settings to disk (tests).</summary>
    internal static string? Keep(PlayerSettings settings, string path, ResetGroups groups, Action? applyAudio = null)
    {
        string? error = null;
        if (groups.Audio)
        {
            settings.OrganAudios.Remove(path);
            applyAudio?.Invoke();
        }
        if (groups.Look) ClearLook(settings.ViewFor(path));
        if (groups.Midi)
        {
            settings.ManualChannels.Remove(path);
            settings.EnclosureControllers.Remove(path);
            settings.ManualMidi.Remove(path);
            settings.EnclosureMidi.Remove(path);
            settings.ControlMidi.Remove(path);
            settings.VolumeMidi.Remove(path);
        }
        if (groups.Load) settings.ForgetLoad(path);
        if (groups.Memories)
        {
            try { File.Delete(CombinationStore.FileFor(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
        }
        return error;
    }

    /// <summary>The look of an organ as a new one has it.</summary>
    internal static void ClearLook(OrganView view)
    {
        view.ThemeName = null;
        view.ThemeOrientation = null;
        view.ConsoleKeyboards = true;
        view.KeyboardScale = 0.75;
        view.KeyboardThemeName = null;
        view.PedalboardThemeName = null;
        view.GroundThemeName = null;
        view.StopLettering = null;
        view.RedInitial = null;
        view.Console3D = false;
        view.Look3DName = null;
        view.Pedals3DName = null;
        view.ConsolePerspective = false;
        view.KitName = null;
        view.KitPedalShape = null;
        view.ConsoleSpecial = false;
        view.SpecialSetName = null;
        view.Themed = null;
        view.MainConsole = null;
    }
}
