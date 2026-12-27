using Avalonia;
using Avalonia.Media;

namespace Ripieno.Player.Controls.Notation;

/// <summary>
/// The Avalonia twin of src/Ripieno.Player/Controls/Notation/MusicFont.cs: Bravura, Steinberg's SMuFL music font (SIL Open
/// Font License, Fonts\OFL.txt), here a resource of the program. The same names, so the score painter linked from the WPF
/// program (NotationLayout) draws here unchanged. One em is four staff spaces; a glyph's origin is its attachment point.
/// </summary>
internal sealed class MusicFont
{
    // SMuFL code points (the same as the WPF twin)
    public const int Brace = 0xE000, GClef = 0xE050, FClef = 0xE062, TimeSig0 = 0xE080;
    public const int HeadWhole = 0xE0A2, HeadHalf = 0xE0A3, HeadBlack = 0xE0A4, Dot = 0xE1E7;
    public const int Flag8thUp = 0xE240, Flag8thDown = 0xE241;
    public const int Flat = 0xE260, Natural = 0xE261, Sharp = 0xE262;
    public const int RestWhole = 0xE4E3, Tuplet3 = 0xE883;

    private static readonly Lazy<MusicFont?> Instance = new(Load);

    /// <summary>The font, or null when it cannot be read (the score then says so instead of drawing).</summary>
    public static MusicFont? Shared => Instance.Value;

    private readonly GlyphTypeface _face;
    private readonly double _designEm;

    private MusicFont(GlyphTypeface face)
    {
        _face = face;
        _designEm = Math.Max(1, (double)face.Metrics.DesignEmHeight);
    }

    private static MusicFont? Load()
    {
        try
        {
            var typeface = new Typeface(new FontFamily("avares://Ripieno/Fonts#Bravura"));
            return FontManager.Current.TryGetGlyphTypeface(typeface, out var face) && face.FamilyName.Contains("Bravura", StringComparison.OrdinalIgnoreCase)
                ? new MusicFont(face) : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException) { return null; }
    }

    public ushort Glyph(int codePoint) => _face.CharacterToGlyphMap.TryGetGlyph(codePoint, out ushort g) ? g : (ushort)0;

    /// <summary>Advance width of a glyph at this em size.</summary>
    public double Width(int codePoint, double em) =>
        _face.TryGetHorizontalGlyphAdvance(Glyph(codePoint), out ushort advance) ? advance / _designEm * em : 0;

    /// <summary>One glyph with its origin at <paramref name="origin"/>; made once and kept, drawn in any brush.</summary>
    public GlyphRun Run(int codePoint, Point origin, double em, double pixelsPerDip)
    {
        ushort g = Glyph(codePoint);
        return new GlyphRun(_face, em, char.ConvertFromUtf32(codePoint).AsMemory(), [g], origin);
    }

    private readonly Dictionary<int, (double Above, double Below)> _reach = new();

    /// <summary>How far a glyph's ink goes above and below its origin, in ems; measured once per glyph.</summary>
    public (double Above, double Below) InkReach(int codePoint)
    {
        if (_reach.TryGetValue(codePoint, out var known)) return known;
        using var run = Run(codePoint, new Point(0, 0), 100, 1);
        var ink = run.InkBounds;
        return _reach[codePoint] = (-ink.Top / 100, ink.Bottom / 100);
    }

    /// <summary>The width of a glyph's ink (not its advance) at this em size.</summary>
    public double InkWidth(int codePoint, double em, double pixelsPerDip)
    {
        using var run = Run(codePoint, new Point(0, 0), em, pixelsPerDip);
        return run.InkBounds.Width;
    }
}
