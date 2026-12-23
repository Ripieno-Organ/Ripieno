using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// Ripieno's drawstop noise (12 Dec 2026, <see cref="SyntheticStopAction"/>): the knobs of the console shown make their
/// noise when a stop is drawn or pushed in, if their theme has one (<c>ConsoleTheme.StopSound</c>) and the organ's set
/// has no recorded drawstop noise. The console page tells which sound its knobs make (<see cref="UseStopSound"/>); the
/// organ's «Rumore dei registri» switches it on and off and sets its level, as it does for a recorded one.
/// </summary>
public sealed partial class OrganSession
{
    private string? _stopSound;

    /// <summary>
    /// The knobs of the console now shown make this sound (a voice of <see cref="SyntheticStopAction.Voices"/>), null when
    /// they make none (the organ's own console, tabs, the plain list). Called each time the console is shown.
    /// </summary>
    public void UseStopSound(string? voice)
    {
        voice = SyntheticStopAction.VoiceOf(voice)?.Key;
        if (voice == _stopSound) return;
        _stopSound = voice;
        ApplyOrganAudio();   // its level follows the organ's loudness, as Ripieno's blower does
    }

    /// <summary>The stops make Ripieno's drawstop noise now: the console's knobs have one and the set has none of its own.</summary>
    public bool PlaysRipienoStopSound => _stopSound != null && Loaded?.Sound is { SyntheticStopActions: >= 0, OwnStopActions: false };

    /// <summary>A drawstop moved (any thread): its knob's noise, unless it is a noise of the set kept as a stop.</summary>
    private void SoundStopAction(Drawstop drawstop)
    {
        if (!PlaysRipienoStopSound || drawstop is StopControl { IsNoise: true } || Loaded?.Sound is not { } sound) return;
        Engine?.StopAction(sound, drawstop.IsEngaged, SyntheticStopAction.TakeOf(drawstop.Name));
    }

    /// <summary>The level of the drawstop noise for the engine, in dB: the organ's «Rumore dei registri», and Ripieno's one kept under the organ as its blower is.</summary>
    private double StopNoiseDb(OrganAudio a) =>
        Math.Clamp(a.StopNoiseDb, -24, 12) + (PlaysRipienoStopSound ? OrganLevel.RipienoNoiseDb(a.MeasuredFullDb, a.MeasuredTrimDb) : 0);
}
