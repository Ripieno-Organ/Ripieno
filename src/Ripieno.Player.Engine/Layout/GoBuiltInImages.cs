using System.Text.RegularExpressions;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// GrandOrgue's own bitmaps (wood, drawstops, pistons, labels, enclosures, keys) by the names
/// GOGuiImageCache registers them under, mapped to the files of refs/grandorgue/src/images that
/// the player ships in its GoImages folder. Even wood numbers are the previous odd one turned 90°.
/// </summary>
public static partial class GoBuiltInImages
{
    public const string Prefix = "GO:";

    public static bool IsBuiltIn(string? name) => name != null && Strip(name) != null;

    /// <summary>The shipped file and whether it must be rotated 90° clockwise, or null for an unknown name.</summary>
    public static (string File, bool Rotate)? FileFor(string name)
    {
        string? n = Strip(name);
        if (n == null) return null;

        var m = WoodRx().Match(n);
        if (m.Success)
        {
            int wood = int.Parse(m.Groups[1].Value);
            if (wood is < 1 or > 64) return null;
            return wood % 2 == 1 ? ($"Wood{wood:D2}.jpg", false) : ($"Wood{wood - 1:D2}.jpg", true);
        }
        m = ButtonRx().Match(n);
        if (m.Success)
            return ($"{m.Groups[1].Value.ToLowerInvariant()}{m.Groups[2].Value}{m.Groups[3].Value.ToLowerInvariant()}.png", false);
        m = LabelRx().Match(n);
        if (m.Success) return ($"label{m.Groups[1].Value}.png", false);
        m = EnclosureRx().Match(n);
        if (m.Success) return ($"Enclosure{m.Groups[1].Value.ToUpperInvariant()}{m.Groups[2].Value}.png", false);
        m = KeyRx().Match(n);
        if (m.Success)
        {
            bool pedal = m.Groups[1].Value.Equals("Pedal", StringComparison.OrdinalIgnoreCase);
            bool inverted = m.Groups[2].Success;
            bool wood = m.Groups[3].Success;
            string set = m.Groups[4].Value;
            string state = m.Groups[5].Value.Equals("On", StringComparison.OrdinalIgnoreCase) ? "Down" : "Up";
            string kind = Capitalise(m.Groups[6].Value);
            bool sharp = kind == "Sharp";
            if (pedal && kind is "C" or "D" or "E") return null;
            string colour = (pedal, inverted, wood, sharp) switch
            {
                (true, false, _, false) => "Wood",
                (true, false, _, true) => "Black",
                (true, true, _, false) => "Black",
                (true, true, _, true) => "Wood",
                (false, false, false, false) => "White",
                (false, false, false, true) => "Black",
                (false, true, false, false) => "Black",
                (false, true, false, true) => "White",
                (false, false, true, false) => "Wood",
                (false, false, true, true) => "Black",
                (false, true, true, false) => "Black",
                (false, true, true, true) => "Wood",
            };
            return ($"{(pedal ? "Pedal" : "Manual")}{kind}{colour}{state}{set}.png", false);
        }
        return null;
    }

    /// <summary>Pixel size of a built-in bitmap, so the layout needs no image decoder.</summary>
    public static (int Width, int Height)? Size(string name)
    {
        var file = FileFor(name);
        if (file == null) return null;
        string f = file.Value.File;
        if (f.StartsWith("Wood", StringComparison.Ordinal)) return (256, 256);
        if (f.StartsWith("drawstop", StringComparison.Ordinal)) return (65, 65);
        if (f.StartsWith("piston", StringComparison.Ordinal)) return (32, 32);
        if (f.StartsWith("Enclosure", StringComparison.Ordinal)) return (46, 61);
        if (f.StartsWith("label", StringComparison.Ordinal))
            return int.Parse(f.AsSpan(5, 2)) switch
            {
                4 or 8 or 11 => (160, 25),
                2 or 6 or 9 => (80, 50),
                5 or 12 => (200, 50),
                13 or 14 or 15 => (400, 50),
                _ => (80, 25),
            };
        if (f.StartsWith("ManualSharp", StringComparison.Ordinal)) return (6, 19);
        if (f.StartsWith("Manual", StringComparison.Ordinal)) return (12, 32);
        if (f.StartsWith("PedalSharp", StringComparison.Ordinal)) return f.Contains("02.") ? (7, 40) : (7, 18);
        if (f.StartsWith("Pedal", StringComparison.Ordinal)) return (7, 40);
        return null;
    }

    private static string? Strip(string name)
    {
        string n = name.Trim();
        if (n.StartsWith("../", StringComparison.Ordinal) || n.StartsWith("..\\", StringComparison.Ordinal)) n = n[3..];
        return n.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? n[Prefix.Length..] : null;
    }

    private static string Capitalise(string s) => s.Length == 1 ? s.ToUpperInvariant() : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();

    [GeneratedRegex(@"^wood(\d\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex WoodRx();

    [GeneratedRegex(@"^(drawstop|piston)(\d\d)_(on|off)$", RegexOptions.IgnoreCase)]
    private static partial Regex ButtonRx();

    [GeneratedRegex(@"^label(\d\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex LabelRx();

    [GeneratedRegex(@"^enclosure([A-D])(\d\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex EnclosureRx();

    [GeneratedRegex(@"^(Manual|Pedal)(Inverted)?(Wood)?(0[12])(On|Off)_(C|D|E|Natural|Sharp)$", RegexOptions.IgnoreCase)]
    private static partial Regex KeyRx();
}
