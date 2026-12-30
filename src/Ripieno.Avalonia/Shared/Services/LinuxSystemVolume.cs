using System.Globalization;

namespace Ripieno.Player.Services;

/// <summary>
/// What the Linux desktop does to the sound after Ripieno, the one owner (28 Dec 2026, first clean Ubuntu): its own volume
/// (40 % there = some 24 dB lower, and the organ «sounded low» with Ripieno at its top) and the output it has when no card is
/// there («Uscita dummy»: everything plays, nothing is heard). Read from the tools every PipeWire or PulseAudio desktop has
/// (<c>wpctl</c>, <c>pactl</c>); a system with neither says nothing. Windows has its own way in <see cref="AudioOutput"/>.
/// </summary>
internal static class LinuxSystemVolume
{
    /// <summary>Under this the user is told: PipeWire's scale is cubic, a half is already 18 dB down.</summary>
    internal const double Low = 0.5;

    /// <summary>What to tell the user now, null when the system is loud enough or cannot be asked.</summary>
    public static string? Notice()
    {
        if (!OperatingSystem.IsLinux()) return null;
        if (NoCard()) return L.T("NESSUNA SCHEDA AUDIO: il sistema ha solo un'uscita finta, da cui non si sente niente. Collega o accendi la scheda audio");
        return SystemTool.Run("wpctl", "get-volume", "@DEFAULT_AUDIO_SINK@") is { } said && Parse(said) is { } volume ? Text(volume.Muted, volume.Level) : null;
    }

    /// <summary>
    /// The system has only its made-up output. Asked to <c>pactl</c> and, where that is not installed (28 Dec 2026: a clean
    /// Ubuntu 26.04 has only <c>wpctl</c>, and the notice never came), to what <c>wpctl</c> says of the default output.
    /// </summary>
    private static bool NoCard() =>
        SystemTool.Run("pactl", "get-default-sink") is { } sink ? IsNoCard(sink)
        : Inspected() is { } node && Property(node, "node.name") is { } name && IsNoCard(name);

    /// <summary>
    /// The name of the card the sound goes out of, as the desktop shows it («M-Track Duo HD Analog Stereo»); null when it
    /// cannot be asked or there is no card. PortAudio only knows it as «default».
    /// </summary>
    public static string? CardName() =>
        OperatingSystem.IsLinux() && Inspected() is { } node && !(Property(node, "node.name") is { } name && IsNoCard(name))
            ? Property(node, "node.description") : null;

    /// <summary>The kernel's number of the card the desktop's sound goes out of; null when it cannot be asked.</summary>
    internal static int? CardNumber() =>
        Inspected() is { } node && int.TryParse(Property(node, "alsa.card") ?? Property(node, "api.alsa.pcm.card"), NumberStyles.None, CultureInfo.InvariantCulture, out int card) ? card : null;

    private static string? Inspected() => SystemTool.Run("wpctl", "inspect", "@DEFAULT_AUDIO_SINK@");

    /// <summary>A property out of <c>wpctl inspect</c>: «  * node.name = "auto_null"» gives «auto_null»; null when it is not there.</summary>
    internal static string? Property(string inspected, string key)
    {
        foreach (string line in inspected.Split('\n'))
        {
            string text = line.Trim().TrimStart('*').TrimStart();
            if (!text.StartsWith(key, StringComparison.Ordinal)) continue;
            string rest = text[key.Length..].TrimStart();
            if (!rest.StartsWith('=')) continue;
            string value = rest[1..].Trim().Trim('"').Trim();
            return value.Length > 0 ? value : null;
        }
        return null;
    }

    /// <summary>The sink PulseAudio and PipeWire make up when there is no card.</summary>
    internal static bool IsNoCard(string defaultSink) => defaultSink.Trim() == "auto_null";

    /// <summary>«Volume: 0.40» or «Volume: 0.40 [MUTED]», as wpctl says it.</summary>
    internal static (bool Muted, double Level)? Parse(string said)
    {
        const string head = "Volume:";
        int at = said.IndexOf(head, StringComparison.Ordinal);
        if (at < 0) return null;
        string[] parts = said[(at + head.Length)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double level)) return null;
        return (said.Contains("[MUTED]", StringComparison.Ordinal), level);
    }

    internal static string? Text(bool muted, double level) =>
        muted ? L.T("il suono è MUTO nel sistema")
        : level < Low ? L.F("volume del computer al {0:0}%: alzalo dalle impostazioni del sistema", level * 100)
        : null;
}
