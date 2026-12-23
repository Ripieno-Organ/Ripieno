using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace Ripieno.ScoreWriter.Engraving;

public enum HAlign { Left, Center, Right }
public enum VAlign { Top, Center, Bottom }

/// <summary>
/// Shapes of the symbols: everything becomes a Geometry, scaled to the height it must have. Music symbols come from
/// Bravura (shipped with Ripieno, its Unicode «Musical Symbols» block), with Noto Sans Symbols 2 as a fallback (both inside Ripieno); text from a
/// serif face. Ported from Score Creator (WPF) on 30 Nov 2026.
/// </summary>
public static class Glyphs
{
    public const string SymbolFont = "avares://Ripieno/Fonts#Bravura";
    const string FallbackSymbolFont = Ripieno.Player.Controls.RipienoFonts.Symbols;
    public const string TextFont = Ripieno.Player.Controls.RipienoFonts.Titles;

    public const int GClef = 0x1D11E, CClef = 0x1D121, FClef = 0x1D122;
    public const int Common = 0x1D134, Cut = 0x1D135;
    public const int RestQuarter = 0x1D13D, RestEighth = 0x1D13E, RestSixteenth = 0x1D13F, RestThirtySecond = 0x1D140;
    public const int Sharp = 0x266F, Flat = 0x266D, Natural = 0x266E, DoubleSharp = 0x1D12A, DoubleFlat = 0x1D12B;
    public const int FermataAbove = 0x1D110;
    public const int FermataBelow = 0x1D111;
    public const int BreathMark = 0x1D112;

    static readonly Dictionary<string, Geometry> Cache = new(StringComparer.Ordinal);

    public static Geometry Text(string s, string family, double size, bool bold = false, bool italic = false)
    {
        string key = $"{family}|{size}|{bold}|{italic}|{s}";
        if (Cache.TryGetValue(key, out var g)) return g;
        var tf = Ripieno.Player.Controls.RipienoFonts.Typeface(family, italic, bold ? 700 : 400);
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, Brushes.Black);
        g = ft.BuildGeometry(new Point(0, 0)) ?? new StreamGeometry();
        Cache[key] = g;
        return g;
    }

    public static Geometry Symbol(int codepoint)
    {
        string s = char.ConvertFromUtf32(codepoint);
        var g = Text(s, SymbolFont, 100);
        return Usable(g) ? g : Text(s, FallbackSymbolFont, 100);
    }

    static bool Usable(Geometry g) => g.Bounds.Width > 0 && g.Bounds.Height > 0;

    /// <summary>An empty rectangle: Avalonia's Rect has no Empty.</summary>
    public static readonly Rect None = default;

    /// <summary>Draws a shape scaled to a height, anchored by the alignments.</summary>
    public static Rect Draw(DrawingContext dc, IBrush b, Geometry g, double height, double x, double y, HAlign h, VAlign v)
    {
        var bb = g.Bounds;
        if (bb.Width <= 0 || bb.Height <= 0) return None;
        double s = height / bb.Height, w = bb.Width * s;
        double left = h switch { HAlign.Center => x - w / 2, HAlign.Right => x - w, _ => x };
        double top = v switch { VAlign.Center => y - height / 2, VAlign.Bottom => y - height, _ => y };
        using (dc.PushTransform(new Matrix(s, 0, 0, s, left - bb.Left * s, top - bb.Top * s)))
            dc.DrawGeometry(b, null, g);
        return new Rect(left, top, w, height);
    }

    /// <summary>Text at its own size (the geometry is already the right size).</summary>
    public static Rect DrawText(DrawingContext dc, IBrush b, Geometry g, double x, double y, HAlign h, VAlign v)
    {
        var bb = g.Bounds;
        if (bb.Width <= 0 && bb.Height <= 0) return None;
        double left = h switch { HAlign.Center => x - bb.Width / 2, HAlign.Right => x - bb.Width, _ => x };
        double top = v switch { VAlign.Center => y - bb.Height / 2, VAlign.Bottom => y - bb.Height, _ => y };
        using (dc.PushTransform(Matrix.CreateTranslation(left - bb.Left, top - bb.Top)))
            dc.DrawGeometry(b, null, g);
        return new Rect(left, top, bb.Width, bb.Height);
    }

    public static double WidthAtHeight(Geometry g, double height)
    {
        var bb = g.Bounds;
        return bb.Width <= 0 || bb.Height <= 0 ? 0 : bb.Width * height / bb.Height;
    }

    static Geometry Ellipse(double rx, double ry, double degrees) => new EllipseGeometry
    {
        Center = new Point(0, 0), RadiusX = rx, RadiusY = ry,
        Transform = degrees == 0 ? null : new RotateTransform(degrees),
    };

    public static Geometry BlackHead(double sp) => Ellipse(0.62 * sp, 0.42 * sp, -20);

    public static Geometry HalfHead(double sp) =>
        new CombinedGeometry(GeometryCombineMode.Exclude, Ellipse(0.62 * sp, 0.42 * sp, -20), Ellipse(0.5 * sp, 0.19 * sp, -32));

    public static Geometry WholeHead(double sp) =>
        new CombinedGeometry(GeometryCombineMode.Exclude, Ellipse(0.8 * sp, 0.46 * sp, 0), Ellipse(0.38 * sp, 0.24 * sp, -55));

    /// <summary>Eighth-note flag with its origin at the stem end.</summary>
    public static Geometry Flag(double sp, bool stemUp)
    {
        double k = stemUp ? sp : -sp;
        Point P(double x, double y) => new(x * sp, y * k);
        var sg = new StreamGeometry();
        using (var c = sg.Open())
        {
            c.BeginFigure(P(0, 0), true);
            c.CubicBezierTo(P(0.2, 1.1), P(1.35, 1.5), P(1.0, 3.0));
            c.CubicBezierTo(P(1.05, 1.9), P(0.45, 1.6), P(0, 1.25));
            c.EndFigure(true);
        }
        return sg;
    }

    /// <summary>Brace <paramref name="h"/> high, <paramref name="w"/> wide, its point on the left at (0, h/2).</summary>
    public static Geometry Brace(double w, double h)
    {
        double t = w * 0.45;
        var sg = new StreamGeometry();
        using (var c = sg.Open())
        {
            c.BeginFigure(new Point(w, 0), true);
            c.CubicBezierTo(new Point(0.05 * w, 0.06 * h), new Point(0.95 * w, 0.42 * h), new Point(0, 0.5 * h));
            c.CubicBezierTo(new Point(0.95 * w, 0.58 * h), new Point(0.05 * w, 0.94 * h), new Point(w, h));
            c.CubicBezierTo(new Point(0.05 * w + t, 0.93 * h), new Point(0.95 * w + t, 0.57 * h), new Point(0.15 * w, 0.5 * h));
            c.CubicBezierTo(new Point(0.95 * w + t, 0.43 * h), new Point(0.05 * w + t, 0.07 * h), new Point(w, 0));
            c.EndFigure(true);
        }
        return sg;
    }

    /// <summary>Tie or slur, filled, shaped like a sickle.</summary>
    public static Geometry Arc(Point a, Point b, double height, bool up, double thick)
    {
        double sgn = up ? -1 : 1, dx = b.X - a.X, dy = b.Y - a.Y;
        double ho = height / 0.75, hi = Math.Max(0, height - thick) / 0.75;
        var sg = new StreamGeometry();
        using (var c = sg.Open())
        {
            c.BeginFigure(a, true);
            c.CubicBezierTo(new Point(a.X + dx * 0.2, a.Y + dy * 0.2 + sgn * ho), new Point(a.X + dx * 0.8, a.Y + dy * 0.8 + sgn * ho), b);
            c.CubicBezierTo(new Point(a.X + dx * 0.8, a.Y + dy * 0.8 + sgn * hi), new Point(a.X + dx * 0.2, a.Y + dy * 0.2 + sgn * hi), a);
            c.EndFigure(true);
        }
        return sg;
    }

    public static Geometry Polygon(params Point[] pts)
    {
        var sg = new StreamGeometry();
        using (var c = sg.Open())
        {
            c.BeginFigure(pts[0], true);
            for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i]);
            c.EndFigure(true);
        }
        return sg;
    }
}

/// <summary>WPF's DrawingGroup.Append: here a new child group opened for drawing, added after what the page has.</summary>
static class DrawingGroupAppend
{
    public static DrawingContext Append(this DrawingGroup page)
    {
        var child = new DrawingGroup();
        page.Children.Add(child);
        return child.Open();
    }
}
