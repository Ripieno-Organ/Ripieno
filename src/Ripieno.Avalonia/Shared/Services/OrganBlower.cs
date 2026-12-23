using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// Which blower an organ plays (10 Dec 2026, the user: chosen organ by organ like the reverb, no longer in General
/// Settings): none, the set's recorded one, or one of Ripieno's voices (<see cref="SyntheticBlower.Voices"/>), which can
/// also stand in for a recorded one. The one owner of the rule: the engine settings, the status bar and the organ's sound
/// page all read <see cref="Choice"/>; the choice itself is kept in <see cref="OrganAudio.Blower"/>.
/// </summary>
public static class OrganBlower
{
    /// <summary>No blower.</summary>
    public const string Off = "spento";

    /// <summary>The blower recorded in the set (only for a set that has one).</summary>
    public const string Original = "originale";

    /// <summary>
    /// Fills <see cref="OrganAudio.Blower"/> the first time the organ is loaded (whether its set has a blower is known
    /// only then). A new organ: its recorded blower if it has one, else none. An organ saved before 10 Dec 2026 keeps what
    /// it played: its old switch off = none; on = its recorded one, else Ripieno's voice of General Settings if that was on.
    /// True when it decided (to be saved).
    /// </summary>
    public static bool Decide(OrganAudio audio, bool ownBlower, PlayerSettings settings)
    {
        if (audio.Blower != null) return false;
        audio.Blower = audio.BlowerOn switch
        {
            null => ownBlower ? Original : Off,
            false => Off,
            true when ownBlower => Original,
            true when settings.RipienoBlower => SyntheticBlower.VoiceOf(settings.RipienoBlowerVoice).Key,
            true => Off,
        };
        audio.BlowerOn = null;
        return true;
    }

    /// <summary>
    /// The blower the organ plays: <see cref="Off"/>, <see cref="Original"/> or the key of one of Ripieno's voices.
    /// «Originale» on a set without a recorded blower is none; a voice no longer there is the first.
    /// </summary>
    public static string Choice(OrganAudio? audio, bool ownBlower) => audio?.Blower switch
    {
        null => ownBlower ? Original : Off,
        Off => Off,
        Original => ownBlower ? Original : Off,
        var key => SyntheticBlower.VoiceOf(key).Key,
    };

    /// <summary>The key of Ripieno's voice in <paramref name="choice"/>, or null when it is none or the recorded one.</summary>
    public static string? VoiceOf(string choice) => choice is Off or Original ? null : choice;
}
