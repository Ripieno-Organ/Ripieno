namespace Ripieno.Core.Models.Go;

/// <summary>
/// What a noise stop of a converted Hauptwerk set makes sound: the blower, the drawstop actions or
/// the key actions. Written as the comment <c>;RipienoNoise=Kind</c> right after the [StopNNN]
/// header, so GrandOrgue ignores it; the player reads it to switch each kind on and off.
/// </summary>
public enum GoNoiseKind { None, Blower, StopAction, KeyAction }

public static class GoNoise
{
    public const string MarkerPrefix = ";RipienoNoise=";

    public static string Marker(GoNoiseKind kind) => MarkerPrefix + kind;

    /// <summary>The kind in a marker comment line, or None.</summary>
    public static GoNoiseKind FromMarker(string commentLine) =>
        commentLine.StartsWith(MarkerPrefix, StringComparison.OrdinalIgnoreCase)
        && Enum.TryParse<GoNoiseKind>(commentLine[MarkerPrefix.Length..].Trim(), true, out var kind) ? kind : GoNoiseKind.None;

    /// <summary>
    /// True when the stop makes a noise, not music: marked by the conversion, or named as one (sets that carry the blower
    /// and the actions as plain stops). The one rule for whatever lists stops to play: the Liturgia's registrations and
    /// the stops a composition can take (6 Dec 2026, user: the noises were offered there and became stops).
    /// </summary>
    public static bool IsNoise(GoStop stop) => stop.NoiseKind != GoNoiseKind.None || SaysNoise(stop.Name);

    /// <summary>True when a stop name says noise (any language the sets use), even of a kind <see cref="FromName"/> cannot tell: «Pedal action», «Great action» (Bureå Extended) are the trackers of a keyboard.</summary>
    public static bool SaysNoise(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string n = name.ToUpperInvariant();
        return n.Contains("NOISE") || n.Contains("RUMOR") || n.Contains("TRACKER") || SaysBlower(name)
            || n.Contains("KEY ACTION") || n.TrimEnd().EndsWith(" ACTION", StringComparison.Ordinal) || n.Contains("GERÄUSCH") || n.Contains("BRUIT");
    }

    /// <summary>
    /// The words that name a blower, in the languages of the sets: English, Italian (elettroventilatore, mantice, soffieria), German (Motor,
    /// Gebläse, Kalkant), Polish (dmuchawa), Dutch (ventilator). Each must begin a word or a capitalised part of one
    /// (MainBlower; «Romantic» is not a blower), the rest of the word is free (BlowerNoise, Gebläse, DmuchawaWe). The one list for the converter and the player
    /// (8 Dec 2026: the player knew only BLOWER and MANTICE, and added Ripieno's own blower on top of a set's «Motor»).
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex BlowerWords = new(
        @"(?:(?<!\p{L})|(?<=\p{Ll})(?=\p{Lu}))(?i:blower|motor|gebl|kalkant|calcant|dmuchaw|soffier|ventilat|elettrovent|mantic)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);   // case only inside: the camel-case start needs it

    /// <summary>True when a name (of a stop, switch, rank or sample file) says blower.</summary>
    public static bool SaysBlower(string? name) => !string.IsNullOrWhiteSpace(name) && BlowerWords.IsMatch(name);

    /// <summary>
    /// Fallback for organs converted elsewhere, by stop name: Sonus Paradisi "Noises: Blower",
    /// Prague "Special: BlowerNoise / DrawStop-On noise / TrackerMan KeyOn noise", plain "Blower", "Motor", "Gebläse".
    /// </summary>
    public static GoNoiseKind FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return GoNoiseKind.None;
        if (SaysBlower(name)) return GoNoiseKind.Blower;
        string n = name.ToUpperInvariant();
        bool noisy = n.Contains("NOISE") || n.Contains("RUMOR") || n.Contains("TRACKER");
        if (!noisy) return GoNoiseKind.None;
        if (n.Contains("KEY") || n.Contains("TRACKER") || n.Contains("TAST")) return GoNoiseKind.KeyAction;
        if (n.Contains("STOP") || n.Contains("DRAWSTOP") || n.Contains("REGISTR") || n.Contains("TIRANT")) return GoNoiseKind.StopAction;
        return GoNoiseKind.None;
    }
}
