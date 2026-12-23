using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Ripieno.Player.Controls;

/// <summary>
/// The Avalonia twin of src/Ripieno.Player/Controls/Paint.cs: the same names, so the painters linked from the WPF
/// program draw here unchanged. A method added there for a painter gets its twin here.
/// </summary>
public static class Paint
{
    /// <summary>From one colour to the other along the angle: 0 = left to right, 90 = top to bottom.</summary>
    public static IBrush Linear(Color from, Color to, double angle) =>
        Linear([new GradientStop(from, 0), new GradientStop(to, 1)], angle);

    public static IBrush Linear(GradientStops stops, double angle)
    {
        double radians = angle * Math.PI / 180;
        return new LinearGradientBrush
        {
            GradientStops = stops,
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(Math.Cos(radians), Math.Sin(radians), RelativeUnit.Relative),
        }.ToImmutable();
    }

    /// <summary>From the centre out; centre and radii in shares of the area painted.</summary>
    /// <param name="originX">Where the light starts, when not at the centre (a lit cap); NaN = the centre.</param>
    public static IBrush Radial(Color centre, Color edge, double centreX = 0.5, double centreY = 0.5, double radiusX = 0.5, double radiusY = 0.5,
        double originX = double.NaN, double originY = double.NaN) =>
        new RadialGradientBrush
        {
            GradientStops = [new GradientStop(centre, 0), new GradientStop(edge, 1)],
            Center = new RelativePoint(centreX, centreY, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(double.IsNaN(originX) ? centreX : originX, double.IsNaN(originY) ? centreY : originY, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(radiusX, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(radiusY, RelativeUnit.Relative),
        }.ToImmutable();

    /// <summary>A picture stretched over the area painted.</summary>
    public static IBrush Stretched(Bitmap picture) => StretchedBrushes.GetValue(picture, p => new ImageBrush(p) { Stretch = Stretch.Fill }.ToImmutable());

    /// <summary>One brush per picture, made at its first use: a key drawn at every frame allocates nothing.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, IBrush> StretchedBrushes = new();

    /// <summary>
    /// A picture stretched over the area. As a brush: the drawing context of a DrawingGroup, where the painters' pieces
    /// are cached, throws NotImplementedException on DrawImage.
    /// </summary>
    /// <para>The area is moved to the origin for the drawing (27 Nov 2026): on a screen scaled to 125 % a stretched picture
    /// drawn straight at its place came out shifted left and up by a fifth of the place's own distance from the corner of
    /// the drawing, so its right and lower edges were left bare (a dark band at the right of the console's centre, the
    /// right jamb cut short). At the origin there is nothing to shift by.</para>
    public static void Image(DrawingContext dc, Bitmap picture, Rect area)
    {
        using (dc.PushTransform(Matrix.CreateTranslation(area.X, area.Y)))
            dc.DrawRectangle(Stretched(picture), null, new Rect(0, 0, area.Width, area.Height));
    }

    /// <summary>
    /// A part of a picture stretched over the area (the bays of a special set's background). <paramref name="source"/> is
    /// measured on a picture <paramref name="pictureWidth"/> wide, whatever the size the file gives itself.
    /// </summary>
    public static void ImagePart(DrawingContext dc, Bitmap picture, Rect source, double pictureWidth, Rect area)
    {
        // The whole picture laid so that the part falls on the area, the rest cut away (23 Dec 2026): a brush of a part
        // (SourceRect) painted only a quarter of the area at twice the dots, a scaled screen or a page shot
        double kx = area.Width / source.Width, ky = area.Height / source.Height;
        double height = pictureWidth * picture.Size.Height / picture.Size.Width;
        using (dc.PushClip(area))
            Image(dc, picture, new Rect(area.X - source.X * kx, area.Y - source.Y * ky, pictureWidth * kx, height * ky));
    }

    /// <summary>
    /// A picture stretched over the area, drawn by a view at every frame (not into a drawing kept for later): drawn as a
    /// picture, which costs a fraction of a brush at every frame; a kept drawing cannot take it (see <see cref="Image"/>).
    /// </summary>
    public static void ImageLive(DrawingContext dc, Bitmap picture, Rect area) => dc.DrawImage(picture, area);

    /// <summary>A picture repeated side by side, each copy <paramref name="tileSize"/> wide.</summary>
    public static IBrush Tiled(Bitmap picture, double tileSize) => new ImageBrush(picture)
    {
        TileMode = TileMode.Tile,
        DestinationRect = new RelativeRect(0, 0, tileSize, tileSize * picture.PixelSize.Height / picture.PixelSize.Width, RelativeUnit.Absolute),
        Stretch = Stretch.Fill,
    }.ToImmutable();

    /// <summary>Straight lines through the points.</summary>
    public static Geometry Path(bool filled, bool closed, params Point[] points)
    {
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(points[0], filled);
            for (int i = 1; i < points.Length; i++) c.LineTo(points[i]);
            c.EndFigure(closed);
        }
        return shape;
    }

    // As a geometry, not DrawRectangle with radii: inside a DrawingGroup (the themed console keeps its still parts in one)
    // Avalonia drops the radii and the corners came out square (6 Dec 2026, user: «il moderno è arrotondato negli spigoli
    // ma nella console è a spigolo»)
    public static void Rounded(DrawingContext dc, IBrush? brush, IPen? pen, Rect area, double radiusX, double radiusY) =>
        dc.DrawGeometry(brush, pen, new RectangleGeometry(area) { RadiusX = radiusX, RadiusY = radiusY });

    /// <summary>What is drawn until <see cref="Unclip"/> stays inside the area; the token goes back to Unclip.</summary>
    public static object? Clip(DrawingContext dc, Rect area) => dc.PushClip(area);

    /// <summary>Clipped to any shape; undone by <see cref="Unclip"/>.</summary>
    public static object? Clip(DrawingContext dc, Geometry shape) => dc.PushGeometryClip(shape);

    /// <summary>Clipped to a rectangle with rounded corners; undone by <see cref="Unclip"/>.</summary>
    /// (As a shape: the drawing context of a DrawingGroup, where the painters' pieces are cached, has no rounded clip.)
    public static object? ClipRounded(DrawingContext dc, Rect area, double radius) =>
        dc.PushGeometryClip(new RectangleGeometry(area) { RadiusX = radius, RadiusY = radius });

    /// <summary>What is drawn until <see cref="Unclip"/> is turned by <paramref name="degrees"/> (clockwise) about the point.</summary>
    public static object? Rotate(DrawingContext dc, double degrees, double centreX, double centreY) =>
        dc.PushTransform(Matrix.CreateTranslation(-centreX, -centreY) * Matrix.CreateRotation(degrees * Math.PI / 180) * Matrix.CreateTranslation(centreX, centreY));

    /// <summary>Undoes <see cref="Clip(DrawingContext, Rect)"/>, its other forms, or <see cref="Rotate"/>.</summary>
    public static void Unclip(DrawingContext dc, object? clip) => ((IDisposable?)clip)?.Dispose();

    /// <summary>A shape made of lines and curves from <paramref name="start"/>, drawn by <paramref name="draw"/>.</summary>
    public static Geometry Shape(Point start, bool filled, bool closed, Action<Outline> draw)
    {
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(start, filled);
            draw(new Outline(c));
            c.EndFigure(closed);
        }
        return shape;
    }

    /// <summary>The pen of <see cref="Shape"/>: the same calls in both programs.</summary>
    public readonly struct Outline(StreamGeometryContext c)
    {
        public void LineTo(Point to) => c.LineTo(to);
        public void QuadTo(Point control, Point to) => c.QuadraticBezierTo(control, to);
        public void CubicTo(Point control1, Point control2, Point to) => c.CubicBezierTo(control1, control2, to);
        public void ArcTo(Point to, Size radius, bool clockwise) =>
            c.ArcTo(to, radius, 0, false, clockwise ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
    }

    /// <summary>A brush of one colour, made once and never changed (shared by every drawing).</summary>
    public static IBrush Solid(Color colour) => new SolidColorBrush(colour).ToImmutable();

    /// <summary>A pen of one colour, made once and never changed.</summary>
    public static Pen Stroke(Color colour, double thickness) => new(Solid(colour), thickness);

    /// <summary>Text in a font: <paramref name="weight"/> as OpenType counts it (400 normal, 600 semi-bold, 700 bold).</summary>
    public static FormattedText Text(string text, string font, double size, IBrush brush, double dip, bool italic = false, int weight = 400) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            RipienoFonts.Typeface(font, italic, weight), size, brush);

    /// <summary>
    /// The narrowest the text can be wrapped without breaking a word: Avalonia breaks a word too long for the width, so
    /// the widest word is measured alone, in the same type (<paramref name="word"/>).
    /// </summary>
    public static double MinWidth(FormattedText text, string content, Func<string, FormattedText> word)
    {
        double widest = 0;
        foreach (string w in content.Split([' ', '\n', '-'], StringSplitOptions.RemoveEmptyEntries))
            widest = Math.Max(widest, word(w).Width);
        return widest;
    }

    /// <summary>
    /// A picture repeated from <paramref name="viewport"/> (where one copy lies, at its pixel size), to fill
    /// <paramref name="area"/>: GrandOrgue's tiled bitmaps. (Avalonia places a brush from the top left of the shape it
    /// fills, WPF from the drawing's origin: hence the area.)
    /// </summary>
    public static IBrush TiledFrom(Bitmap picture, Rect viewport, Rect area) => new ImageBrush(picture)
    {
        TileMode = TileMode.Tile, Stretch = Stretch.Fill,
        DestinationRect = new RelativeRect(viewport.X - area.X, viewport.Y - area.Y, viewport.Width, viewport.Height, RelativeUnit.Absolute),
    }.ToImmutable();

    /// <summary>The font of the system's messages (what GrandOrgue writes with when an ODF names none).</summary>
    public static string UiFont => RipienoFonts.Ui;

    /// <summary>The distance between two lines of the font, in ems.</summary>
    public static double LineSpacing(string font)
    {
        try
        {
            var m = RipienoFonts.Typeface(font).GlyphTypeface.Metrics;
            return m.DesignEmHeight > 0 ? (m.Descent - m.Ascent + m.LineGap) / (double)m.DesignEmHeight : 1.2;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return 1.2; }
    }

    /// <summary>The width of a line (Avalonia has no GDI-like measure: the ideal one).</summary>
    public static double DisplayWidth(string text, string font, double em) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, RipienoFonts.Typeface(font), em, Brushes.Black).WidthIncludingTrailingWhitespace;

    /// <summary>A filled shape made of several polygons (non-zero fill): the keys' outlines and their zones.</summary>
    public static Geometry Polygons(IEnumerable<Point[]> polygons)
    {
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.SetFillRule(FillRule.NonZero);
            foreach (var poly in polygons)
            {
                if (poly.Length < 3) continue;
                c.BeginFigure(poly[0], true);
                for (int i = 1; i < poly.Length; i++) c.LineTo(poly[i]);
                c.EndFigure(true);
            }
        }
        return shape;
    }

    /// <summary>What is drawn until <see cref="Unclip"/> is scaled by (<paramref name="scaleX"/>, <paramref name="scaleY"/>) then moved by (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static object? Transform(DrawingContext dc, double scaleX, double scaleY, double x, double y) =>
        dc.PushTransform(new Matrix(scaleX, 0, 0, scaleY, x, y));

    /// <summary>What is drawn until <see cref="Unclip"/> is see-through by <paramref name="opacity"/>.</summary>
    public static object? Opacity(DrawingContext dc, double opacity) => dc.PushOpacity(opacity);

    /// <summary>One line of text, centred in the width and cut with an ellipsis when it does not fit.</summary>
    public static FormattedText Line(string text, string font, double size, Color colour, double dip, double width) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, RipienoFonts.Typeface(font), size, new SolidColorBrush(colour).ToImmutable())
        {
            MaxTextWidth = Math.Max(1, width), TextAlignment = TextAlignment.Center, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };

    /// <summary>A picture from its pixels, blue-green-red-alpha, four bytes each.</summary>
    /// (Copied row by row into a picture Avalonia owns: a picture made over the array, pinned only while it is made, could
    /// keep reading it after the collector moved it - 18 Nov 2026, suspected of «Internal CLR error» after the consoles.)
    public static Bitmap Bitmap(int width, int height, byte[] pixels)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var frame = bitmap.Lock())
            for (int y = 0; y < height; y++)
                Marshal.Copy(pixels, y * width * 4, frame.Address + y * frame.RowBytes, width * 4);
        return bitmap;
    }

    /// <summary>A picture file read whole now. Throws IOException (also for a file that is not a picture) or ArgumentException.</summary>
    public static Bitmap Load(string path)
    {
        return Ripieno.Player.Services.SkiaPictures.Open(path);   // TIFF too
    }

    /// <summary>Width and height of a picture in its own pixels.</summary>
    public static (int Width, int Height) Pixels(Bitmap picture) => (picture.PixelSize.Width, picture.PixelSize.Height);

    /// <summary>A drawing made once is never changed again (nothing to do here: Avalonia has no freezing).</summary>
    public static void Freeze(DrawingGroup drawing) { }

    public static void Replay(DrawingContext dc, DrawingGroup drawing) => drawing.Draw(dc);

    /// <summary>The area a drawing covers, null when it has nothing in it.</summary>
    public static Rect? Bounds(DrawingGroup drawing)
    {
        var bounds = drawing.GetBounds();
        return bounds.Width > 0 || bounds.Height > 0 ? bounds : null;
    }

    public static Color ParseColor(string? text, Color fallback) => Color.TryParse(text, out var colour) ? colour : fallback;
}
