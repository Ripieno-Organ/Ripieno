using Ripieno.Core.Parsing.Go;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// Reads ODF values with GrandOrgue's own defaults and keywords (GOConfigReader): sizes
/// Small/Medium/Medium Large/Large, font sizes Small/Normal/Large, Y/N booleans.
/// Out-of-range values are clamped instead of refusing the organ.
/// </summary>
internal sealed class GoOdfConfig
{
    private readonly IReadOnlyDictionary<string, OdfSection> _sections;

    public GoOdfConfig(IReadOnlyDictionary<string, OdfSection> sections) => _sections = sections;

    public bool HasSection(string group) => _sections.ContainsKey(group);

    public string? Str(string group, string key)
    {
        if (!_sections.TryGetValue(group, out var sec)) return null;
        var v = sec.GetString(key);
        return v?.Trim();
    }

    public string Str(string group, string key, string fallback) => Str(group, key) ?? fallback;

    /// <summary>A file name: empty counts as missing, like ReadStringTrim with a default.</summary>
    public string? File(string group, string key) => Str(group, key) is { Length: > 0 } v ? v : null;

    public int Int(string group, string key, int fallback, int min = int.MinValue, int max = int.MaxValue)
    {
        // As the loader: a trailing comment ("Stop001=011 ;Soubasse 16'", Pibrac) does not hide the number, else the
        // panel lost those stops while the organ played them
        if (!_sections.TryGetValue(group, out var sec) || sec.GetString(key) == null || sec.HasUnparsableInt(key)) return fallback;
        return Math.Clamp(sec.GetInt(key, fallback), min, Math.Max(min, max));
    }

    public bool Has(string group, string key) => Str(group, key) != null;

    public bool Bool(string group, string key, bool fallback)
    {
        var v = Str(group, key);
        if (string.IsNullOrEmpty(v)) return fallback;
        return v[0] is 'Y' or 'y' or '1' || v.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="vertical">false = DispScreenSizeHoriz, true = DispScreenSizeVert.</param>
    public int Size(string group, string key, bool vertical)
    {
        int[] sizes = vertical ? [500, 663, 855, 1095] : [800, 1007, 1263, 1583];
        string v = (Str(group, key) ?? "SMALL").ToUpperInvariant();
        return v switch
        {
            "SMALL" => sizes[0],
            "MEDIUM" => sizes[1],
            "MEDIUM LARGE" => sizes[2],
            "LARGE" => sizes[3],
            _ => int.TryParse(v, out int n) ? Math.Clamp(n, 100, 32000) : sizes[0],
        };
    }

    public int FontSize(string group, string key, string fallback)
    {
        string v = (Str(group, key) ?? fallback).ToUpperInvariant();
        return v switch
        {
            "SMALL" => 6,
            "NORMAL" => 7,
            "LARGE" => 10,
            _ => int.TryParse(v, out int n) && n > 0 ? n : 7,
        };
    }
}
