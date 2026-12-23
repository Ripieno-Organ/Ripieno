
namespace Ripieno.Player.Controls;

/// <summary>
/// The mark of the program (one source for both programs: linked into the Avalonia project): a porcelain stop knob lettered "Ripieno" with the number of the ripieno written the Italian
/// way (the ranks of the mixture in roman numerals, as on the stop labels of Italian organs). The same knob is the loading
/// screen's picture and the program's icon.
/// </summary>
internal static class RipienoKnob
{
    /// <summary>Fifteenth, nineteenth and twenty-second: the ranks of a classic Italian ripieno.</summary>
    public const string Sigla = "XIX-XXII";

    private static readonly Color Ink = Color.FromRgb(0x1E, 0x1A, 0x16);
    private static readonly Color Red = Color.FromRgb(0x8C, 0x24, 0x1A);

    /// <summary>Draws the knob with the centre and radius given; the background around it is left as it is (transparent for the icon).</summary>
    /// <param name="face">Another lettering (its family and style; the weights stay the mark's), for the previews of the mark (ThemeShots --logo); null = the mark's own.</param>
    public static void Draw(DrawingContext dc, Point centre, double radius, double dip, global::Avalonia.Media.Typeface? face = null)
    {
        var area = new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2);
        StopPainter.Porcelain(dc, area, on: true);
        // Small sizes (icons) cannot carry the whole lettering: the name alone, then only its initial
        double pixels = radius * 2 * dip;
        if (pixels >= 96)
        {
            Text(dc, "Ripieno", radius * 0.36, 700, Ink, centre.X, centre.Y - radius * 0.2, dip, face);
            Text(dc, Sigla, radius * 0.22, 600, Red, centre.X, centre.Y + radius * 0.2, dip, face);
        }
        else if (pixels >= 40) Text(dc, "Ripieno", radius * 0.3, 700, Ink, centre.X, centre.Y, dip, face);
        else Text(dc, "R", radius * 1.0, 700, Ink, centre.X, centre.Y, dip, face);
    }

    private static void Text(DrawingContext dc, string text, double size, int weight, Color colour, double centreX, double centreY, double dip, global::Avalonia.Media.Typeface? face)
    {
        var brush = new SolidColorBrush(colour);
        var ft = face is not { } f ? Paint.Text(text, RipienoFonts.Titles, size, brush, dip, weight: weight)
            : new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, global::Avalonia.Media.FlowDirection.LeftToRight, new global::Avalonia.Media.Typeface(f.FontFamily, f.Style, (global::Avalonia.Media.FontWeight)weight), size, brush);
        dc.DrawText(ft, new Point(centreX - ft.Width / 2, centreY - ft.Height / 2));
    }
}
