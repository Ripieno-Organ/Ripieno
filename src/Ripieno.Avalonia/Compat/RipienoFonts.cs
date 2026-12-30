using Avalonia.Media;
using Avalonia.Platform;
using SkiaSharp;

namespace Ripieno.Player.Controls;

/// <summary>A lettering of the stops: a font inside Ripieno, upright or italic.</summary>
public sealed record Lettering(string Name, string Family, string Kind, bool Italic = false);

/// <summary>
/// THE fonts of Ripieno (6 Dec 2026, user: «il carattere deve essere dentro ripieno se no ogni sistema operativo fa una cosa
/// diversa … togliamo quelli che avrebbe solo windows e mettiamoli dentro a ripieno»): every font Ripieno writes with is a file
/// of Fonts\ (SIL Open Font License, Fonts\Licenze), the same on Windows, Linux and Mac. Every name a drawing or a theme gives
/// (also the Windows names saved in older themes: «Georgia», «Monotype Corsiva») is read here and becomes one of them; nothing
/// is asked to the system. <see cref="Letterings"/> is what the stops can be lettered with (Aspetto › Scritte).
/// </summary>
public static class RipienoFonts
{
    private const string Folder = "avares://Ripieno/Fonts#";

    public const string Antique = "Antichi", Script = "Calligrafici", Modern = "Moderni";

    /// <summary>The letterings offered for the stops, in the order shown.</summary>
    public static IReadOnlyList<Lettering> Letterings { get; } =
    [
        new("IM Fell English", "IM FELL English", Antique),
        new("IM Fell English corsivo", "IM FELL English", Antique, Italic: true),
        new("Cardo", "Cardo", Antique),
        new("Cardo corsivo", "Cardo", Antique, Italic: true),
        new("EB Garamond", "EB Garamond", Antique),
        new("EB Garamond corsivo", "EB Garamond", Antique, Italic: true),
        new("Sorts Mill Goudy", "Sorts Mill Goudy", Antique),
        new("Sorts Mill Goudy corsivo", "Sorts Mill Goudy", Antique, Italic: true),
        new("Crimson Text", "Crimson Text", Antique),
        new("Crimson Text corsivo", "Crimson Text", Antique, Italic: true),
        new("Gelasio", "Gelasio", Antique),
        new("Gelasio corsivo", "Gelasio", Antique, Italic: true),
        new("Cinzel", "Cinzel", Antique),
        new("Cormorant", "Cormorant SC", Antique),
        new("Cormorant corsivo", "Cormorant", Antique, Italic: true),
        new("Felipa", "Felipa", Script),
        new("Quintessential", "Quintessential", Script),
        new("Marcellus", "Marcellus", Modern),
        new("Oswald", "Oswald", Modern),
        new("Playfair Display", "Playfair Display", Modern),
        new("Playfair Display corsivo", "Playfair Display", Modern, Italic: true),
        new("Barlow", "Barlow Semi Condensed", Modern),
        new("Barlow corsivo", "Barlow Semi Condensed", Modern, Italic: true),
        new("Arimo", "Arimo", Modern),
        new("Arimo corsivo", "Arimo", Modern, Italic: true),
        new("Selawik", "Selawik", Modern),
    ];

    /// <summary>The fonts of the interface (not offered for the stops).</summary>
    public const string Ui = "Selawik", Titles = "Gelasio", Figures = "Noto Sans Mono", Symbols = "Noto Sans Symbols 2", Music = "Noto Music",
        Icons = "FluentSystemIcons-Regular",
        // only for the gilt first letter of the English knobs (ConsoleTheme.InitialFont): a whole name in it is hard to read
        GothicInitial = "UnifrakturMaguntia";

    // What a name of the system becomes: the free font of Fonts\ that looks most like it
    private static readonly Dictionary<string, string> FromSystem = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Georgia"] = "Gelasio", ["Times New Roman"] = "Gelasio", ["Liberation Serif"] = "Gelasio", ["serif"] = "Gelasio",
        ["Palatino Linotype"] = "Cardo", ["Book Antiqua"] = "Cardo",
        ["Bookman Old Style"] = "Sorts Mill Goudy",
        ["Monotype Corsiva"] = "Felipa",
        ["Old English Text MT"] = "IM Fell English", ["Blackadder ITC"] = "IM Fell English", ["Gotico"] = "IM Fell English", ["Tangerine"] = "Felipa",
        ["Bahnschrift SemiCondensed"] = "Barlow", ["Bahnschrift"] = "Barlow",
        ["Arial"] = "Arimo", ["Helvetica"] = "Arimo", ["Liberation Sans"] = "Arimo",
        ["Segoe UI"] = Ui, ["Segoe UI Semibold"] = Ui, ["Inter"] = Ui, ["sans-serif"] = Ui,
        ["Consolas"] = Figures, ["Cascadia Mono"] = Figures, ["Menlo"] = Figures, ["monospace"] = Figures,
        ["Segoe UI Symbol"] = Symbols, ["DejaVu Sans"] = Symbols,
    };

    private static readonly string[] Families =
        [Ui, Titles, Figures, Symbols, Music, Icons, GothicInitial, "Bravura", .. Letterings.Select(l => l.Family).Distinct()];

    private static readonly Dictionary<string, Lettering> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FontFamily> FamilyCache = new(StringComparer.Ordinal);

    /// <summary>
    /// The lettering a name stands for: a lettering of the list, a family of Fonts\, a system name («Georgia», a list as
    /// «Old English Text MT, Blackadder ITC, Georgia» = its first name) or nothing (Gelasio).
    /// </summary>
    public static Lettering Of(string? name)
    {
        name ??= "";
        lock (Known)
        {
            if (Known.TryGetValue(name, out var known)) return known;
            var found = Find(name);
            Known[name] = found;
            return found;
        }
    }

    private static Lettering Find(string name)
    {
        foreach (string raw in name.Split(','))
        {
            string part = raw.Trim();
            if (part.StartsWith(Folder, StringComparison.Ordinal)) part = part[Folder.Length..];
            if (part.Length == 0) continue;
            if (Letterings.FirstOrDefault(l => string.Equals(l.Name, part, StringComparison.OrdinalIgnoreCase)) is { } named) return named;
            if (Letterings.FirstOrDefault(l => !l.Italic && string.Equals(l.Family, part, StringComparison.OrdinalIgnoreCase)) is { } family) return family;
            if (Families.FirstOrDefault(f => string.Equals(f, part, StringComparison.OrdinalIgnoreCase)) is { } other) return new(other, other, "");
            if (FromSystem.TryGetValue(part, out var mapped)) return Find(mapped);
        }
        return Letterings.First(l => l.Family == Titles);
    }

    /// <summary>The font family of a name (see <see cref="Of"/>), inside Ripieno.</summary>
    public static FontFamily Family(string? name) => FamilyOf(Of(name).Family);

    private static FontFamily FamilyOf(string family)
    {
        lock (FamilyCache)
        {
            if (!FamilyCache.TryGetValue(family, out var f)) FamilyCache[family] = f = new FontFamily(Folder + family);
            return f;
        }
    }

    /// <summary>The typeface of a name: italic when asked or when the lettering is an italic one.</summary>
    public static Typeface Typeface(string? name, bool italic = false, int weight = 400)
    {
        var l = Of(name);
        return new Typeface(FamilyOf(l.Family), italic || l.Italic ? FontStyle.Italic : FontStyle.Normal, (FontWeight)weight);
    }

    private static readonly Dictionary<string, SKTypeface> SkiaCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Uri> FileCache = new(StringComparer.Ordinal);

    /// <summary>The file of Fonts\ that <see cref="Skia"/> reads for a name (the phone app carries the same files).</summary>
    public static string FileOf(string? name, bool bold = false)
    {
        Skia(name, bold);
        lock (SkiaCache) return Path.GetFileName(FileCache[Of(name).Family + (bold ? "|b" : "")].AbsolutePath);
    }

    /// <summary>
    /// The same font for SkiaSharp (pictures made outside Avalonia: the 3D's name plates, the PDF of a score): read from the
    /// file inside Ripieno, never asked to the system by name.
    /// </summary>
    public static SKTypeface Skia(string? name, bool bold = false)
    {
        string family = Of(name).Family;
        string key = family + (bold ? "|b" : "");
        lock (SkiaCache)
        {
            if (SkiaCache.TryGetValue(key, out var cached)) return cached;
            SKTypeface face = SKTypeface.Default;
            int best = -1;
            try
            {
                foreach (var uri in AssetLoader.GetAssets(new Uri("avares://Ripieno/Fonts/"), null))
                {
                    if (!uri.AbsolutePath.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)) continue;
                    using var stream = AssetLoader.Open(uri);
                    using var copy = new MemoryStream();
                    stream.CopyTo(copy);
                    var candidate = SKTypeface.FromData(SKData.CreateCopy(copy.ToArray()));
                    // («Barlow Semi Condensed Medium»: Windows keeps the width and the weight apart from the family, others may not)
                    if (candidate == null || !new[] { family, family + " Medium", family.Replace(" Semi Condensed", "") }.Contains(candidate.FamilyName, StringComparer.OrdinalIgnoreCase)) { candidate?.Dispose(); continue; }
                    bool candidateBold = candidate.FontWeight >= 600;
                    // Upright before the weight: «EB Garamond» has one file of each and the italic comes first
                    int good = (candidate.IsItalic ? 0 : 2) + (candidateBold == bold ? 1 : 0);
                    if (good > best) (face, FileCache[key], best) = (candidate, uri, good);
                    if (candidateBold == bold && !candidate.IsItalic) break;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
            SkiaCache[key] = face;
            return face;
        }
    }
}
