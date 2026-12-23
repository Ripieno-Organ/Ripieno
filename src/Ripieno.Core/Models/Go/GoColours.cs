namespace Ripieno.Core.Models.Go;

/// <summary>An RGB triple as GrandOrgue resolves it from an ODF colour value.</summary>
public readonly record struct GoRgb(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>
/// The colour vocabulary GrandOrgue accepts for DispLabelColour and friends
/// (GOConfigReader::ReadColor): 17 names, or a #RRGGBB literal.
/// </summary>
public static class GoColours
{
    /// <summary>The named colours, in the order GrandOrgue lists them.</summary>
    public static readonly IReadOnlyList<(string Name, GoRgb Rgb)> Named = new List<(string, GoRgb)>
    {
        ("Black", new GoRgb(0x00, 0x00, 0x00)),
        ("Blue", new GoRgb(0x00, 0x00, 0xFF)),
        ("Dark Blue", new GoRgb(0x00, 0x00, 0x80)),
        ("Green", new GoRgb(0x00, 0xFF, 0x00)),
        ("Dark Green", new GoRgb(0x00, 0x80, 0x00)),
        ("Cyan", new GoRgb(0x00, 0xFF, 0xFF)),
        ("Dark Cyan", new GoRgb(0x00, 0x80, 0x80)),
        ("Red", new GoRgb(0xFF, 0x00, 0x00)),
        ("Dark Red", new GoRgb(0x80, 0x00, 0x00)),
        ("Magenta", new GoRgb(0xFF, 0x00, 0xFF)),
        ("Dark Magenta", new GoRgb(0x80, 0x00, 0x80)),
        ("Yellow", new GoRgb(0xFF, 0xFF, 0x00)),
        ("Dark Yellow", new GoRgb(0x80, 0x80, 0x00)),
        ("Light Grey", new GoRgb(0xC0, 0xC0, 0xC0)),
        ("Dark Grey", new GoRgb(0x80, 0x80, 0x80)),
        ("White", new GoRgb(0xFF, 0xFF, 0xFF)),
        ("Brown", new GoRgb(0xA5, 0x2A, 0x2A)),
    };

    public static bool IsNamed(string? value) =>
        value != null && Named.Any(c => c.Name.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Normalises a named colour to the spelling GrandOrgue prints ("DARK BLUE" -> "Dark Blue").</summary>
    public static string? CanonicalName(string? value)
    {
        if (value == null) return null;
        string trimmed = value.Trim();
        foreach (var (name, _) in Named)
            if (name.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                return name;
        return null;
    }

    /// <summary>
    /// Resolves a colour exactly as GrandOrgue does, quirks included: its #RRGGBB parser
    /// accumulates hex digits in base 10, so "#FF0000" really renders as (165,0,0). Returns
    /// null for a value GrandOrgue would reject outright (it raises an ODF error then).
    /// </summary>
    public static GoRgb? ResolveAsGrandOrgue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string v = value.Trim();

        foreach (var (name, rgb) in Named)
            if (name.Equals(v, StringComparison.OrdinalIgnoreCase))
                return rgb;

        if (v.Length != 7 || v[0] != '#') return null;

        byte? r = ParseGoByte(v[1], v[2]);
        byte? g = ParseGoByte(v[3], v[4]);
        byte? b = ParseGoByte(v[5], v[6]);
        return r == null || g == null || b == null ? null : new GoRgb(r.Value, g.Value, b.Value);
    }

    /// <summary>The literal RGB a #RRGGBB value is meant to mean, ignoring GrandOrgue's parser.</summary>
    public static GoRgb? ParseHexLiteral(string? value)
    {
        if (value == null) return null;
        string v = value.Trim();
        if (v.Length != 7 || v[0] != '#') return null;
        try
        {
            return new GoRgb(
                System.Convert.ToByte(v.Substring(1, 2), 16),
                System.Convert.ToByte(v.Substring(3, 2), 16),
                System.Convert.ToByte(v.Substring(5, 2), 16));
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>True when GrandOrgue would draw something other than the literal hex asked for.</summary>
    public static bool IsMisreadHex(string? value)
    {
        var literal = ParseHexLiteral(value);
        if (literal == null) return false;
        var actual = ResolveAsGrandOrgue(value);
        return actual == null || !actual.Value.Equals(literal.Value);
    }

    /// <summary>The named colour closest to an RGB, so a picked colour maps to something GO draws right.</summary>
    public static string NearestName(GoRgb rgb)
    {
        string best = "Black";
        int bestDistance = int.MaxValue;
        foreach (var (name, c) in Named)
        {
            int dr = c.R - rgb.R, dg = c.G - rgb.G, db = c.B - rgb.B;
            int distance = dr * dr + dg * dg + db * db;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = name;
        }
        return best;
    }

    /// <summary>GrandOrgue's own digit accumulation: value = d1 * 10 + d2, not d1 * 16 + d2.</summary>
    private static byte? ParseGoByte(char high, char low)
    {
        int? h = Digit(high), l = Digit(low);
        if (h == null || l == null) return null;
        // Highest reachable value is 15 * 10 + 15 = 165, so this always fits in a byte.
        return (byte)(h.Value * 10 + l.Value);
    }

    private static int? Digit(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => null,
    };
}
