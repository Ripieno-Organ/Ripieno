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
}
