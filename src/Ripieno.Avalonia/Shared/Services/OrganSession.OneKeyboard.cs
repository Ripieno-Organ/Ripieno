using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Services;

/// <summary>
/// «Una tastiera sola» on the organ of the session: the organist's choice, kept per organ (<see cref="PlayerSettings.OneKeyboards"/>),
/// and what it means on this organ. <see cref="OneKeyboard"/> owns the rule, the MIDI router plays it (RouteMidi).
/// </summary>
public sealed partial class OrganSession
{
    /// <summary>The choice of a session that only draws an organ (no file to keep it under): it lasts as long as the session.</summary>
    private OneKeyboard _oneKeyboardHere = new();

    /// <summary>The helps chosen for the organ (all off when none was ever chosen).</summary>
    public OneKeyboard OneKeyboard =>
        Loaded is not { } loaded ? _oneKeyboardHere : Settings.OneKeyboards.TryGetValue(loaded.OrganPath, out var kept) ? kept : new OneKeyboard();

    /// <summary>The manuals the helps mean on the organ (-1 = the organ has none).</summary>
    public OneKeyboard.Manuals OneKeyboardManuals =>
        Organ is { } organ ? OneKeyboard.Keyboards(_manualMidi, organ.ConsoleManualIndexes, organ.Odf.HasPedals) : new(-1, -1, -1);

    /// <summary>What the router is told: the helps this organ can do, none when nothing is chosen.</summary>
    private MidiHelps OneKeyboardHelps() => Organ == null ? MidiHelps.None : OneKeyboard.On(OneKeyboardManuals);

    /// <summary>True when a help is on and the organ can do it.</summary>
    public bool OneKeyboardOn => OneKeyboardHelps().From >= 0;

    /// <summary>Keeps the choice for the organ and gives it to the router; the keys held are let go by it.</summary>
    public void SetOneKeyboard(OneKeyboard help)
    {
        help = help with { Point = Math.Clamp(help.Point, OneKeyboard.LowestPoint, OneKeyboard.HighestPoint) };
        if (Loaded is not { } loaded) _oneKeyboardHere = help;
        else
        {
            if (help == new OneKeyboard()) Settings.OneKeyboards.Remove(loaded.OrganPath);
            else Settings.OneKeyboards[loaded.OrganPath] = help;
            Settings.Save();
        }
        RouteMidi();
        RaiseStateChanged();
    }

    /// <summary>
    /// The organ has a pedalboard, a keyboard is connected, and nothing connected plays the feet: the moment to offer
    /// the bass from the left hand. Never turned on by itself (user, 25 Dec 2026: a button, the organist decides).
    /// </summary>
    public bool FeetHaveNoKeyboard
    {
        get
        {
            var manuals = OneKeyboardManuals;
            if (manuals.Feet < 0 || manuals.Hands < 0 || manuals.Feet >= _manualMidi.Length) return false;
            var open = Midi.OpenDevices;
            if (open.Count == 0) return false;
            var feet = _manualMidi[manuals.Feet];
            return !feet.IsSet || (feet.Device != null && !open.Contains(feet.Device, StringComparer.OrdinalIgnoreCase));
        }
    }
}
