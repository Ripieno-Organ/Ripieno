namespace Ripieno.Player.Engine.Midi;

/// <summary>
/// Where a keyboard listens: a MIDI input device and a channel. Two USB interfaces both sending
/// on channel 1 (a pedalboard and a manual) are told apart by the device, like in GrandOrgue.
/// </summary>
/// <param name="Device">Input device name; null = any device (bindings saved before devices were tracked).</param>
/// <param name="Channel">1..16, 0 = not connected.</param>
public sealed record MidiBinding(string? Device, int Channel)
{
    public static readonly MidiBinding None = new(null, 0);

    public bool IsSet => Channel is >= 1 and <= 16;

    public bool Matches(string device, int channel) =>
        IsSet && Channel == channel && (Device == null || string.Equals(Device, device, StringComparison.OrdinalIgnoreCase));

    public override string ToString() => !IsSet ? L.T("Nessun MIDI") : $"{Device ?? L.T("qualsiasi dispositivo")} · {L.F("canale {0}", Channel)}";
}

/// <summary>Where an enclosure listens: a controller number, from a device and channel or from any.</summary>
/// <param name="Device">null = any device.</param>
/// <param name="Channel">1..16, 0 = any channel.</param>
/// <param name="Controller">CC number 0..127, -1 = not connected.</param>
public sealed record EnclosureMidiBinding(string? Device, int Channel, int Controller)
{
    public static readonly EnclosureMidiBinding None = new(null, 0, -1);

    public bool IsSet => Controller is >= 0 and <= 127;

    public bool Matches(string device, int channel, int controller) =>
        IsSet && Controller == controller
        && (Channel == 0 || Channel == channel)
        && (Device == null || string.Equals(Device, device, StringComparison.OrdinalIgnoreCase));

    public override string ToString() => !IsSet ? L.T("Nessun MIDI")
        : $"{Device ?? L.T("qualsiasi dispositivo")} · {(Channel == 0 ? L.T("ogni canale") : L.F("canale {0}", Channel))} · CC {Controller}";
}

public static class MidiDeviceNames
{
    /// <summary>
    /// Names that tell devices apart: a second interface with the same product name becomes
    /// "Name (2)", so two identical USB adapters can drive two different keyboards.
    /// </summary>
    public static IReadOnlyList<string> MakeUnique(IEnumerable<string> productNames)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var name in productNames)
        {
            int n = seen.TryGetValue(name, out int c) ? c + 1 : 1;
            seen[name] = n;
            result.Add(n == 1 ? name : $"{name} ({n})");
        }
        return result;
    }

    /// <summary>
    /// The device that stands in for one the keyboards are set on and that is not connected (28 Dec 2026, Linux: a USB
    /// keyboard plugged into another socket came back under another name, «USB Device 0x552d:0x4348 MIDI 1» then «USB
    /// Midi MIDI 1», and the organ stayed mute until every keyboard was learnt again). Only when there is no doubt:
    /// <paramref name="missing"/> is the only device set that is missing, and one connected device alone is set on
    /// nothing. Null otherwise: with two candidates the user chooses.
    /// </summary>
    /// <param name="set">The devices the organ's keyboards are set on (null = any device).</param>
    public static string? StandIn(string missing, IEnumerable<string?> set, IReadOnlyList<string> connected)
    {
        var wanted = set.Where(d => d != null).Select(d => d!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var absent = wanted.Where(d => !connected.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();
        if (absent.Count != 1 || !string.Equals(absent[0], missing, StringComparison.OrdinalIgnoreCase)) return null;
        // («Midi Through» is a port ALSA always lists on Linux, never a keyboard: with it there were always two, and nobody stood in)
        var free = connected.Where(d => !wanted.Contains(d, StringComparer.OrdinalIgnoreCase) && !d.StartsWith("Midi Through", StringComparison.OrdinalIgnoreCase)).ToList();
        return free.Count == 1 ? free[0] : null;
    }
}
