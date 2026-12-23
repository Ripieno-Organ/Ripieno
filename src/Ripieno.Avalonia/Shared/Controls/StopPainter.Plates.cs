using Ripieno.Player.Themes;
using static Ripieno.Player.Controls.KeyboardPainter;

namespace Ripieno.Player.Controls;

/// <summary>
/// The three plate-and-knob pieces drawn after real Dutch and German consoles: a continuous black
/// band with gold dividers (Kampen), small engraved plates with an ivory button on the knob
/// (Dirksland) and parchment labels with a double rule (Lubin). In all of them the pulled knob
/// shows a pale ring and casts a longer shadow.
/// </summary>
internal static partial class StopPainter
{
    private static Color Line(ConsoleTheme theme, Color fallback) => ConsoleTheme.ParseColor(theme.LineColor, fallback);

    /// <summary>The knob seen from the front: shadow, the pale ring when pulled, the body and its lathe rings.</summary>
    /// <param name="rings">Turned grooves between the rim and the centre.</param>
    private static void TurnedKnob(DrawingContext dc, Point centre, double radius, Color body, Color ring, bool on, int rings)
    {
        double lift = radius * (on ? 0.22 : 0.07);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)170 : (byte)110, 0, 0, 0)), null, new Point(centre.X + lift, centre.Y + lift * 1.3), radius, radius);
        if (on)
        {
            // The ring that shows when the stop is drawn: a soft glow and a clean pale band, a dark gap inside it
            dc.DrawEllipse(Radial(Color.FromArgb(80, ring.R, ring.G, ring.B), Color.FromArgb(0, ring.R, ring.G, ring.B), 0.5, 0.5), null, centre, radius * 1.4, radius * 1.4);
            dc.DrawEllipse(Solid(ring), null, centre, radius * 1.12, radius * 1.12);
            dc.DrawEllipse(Solid(Color.FromRgb(0x10, 0x0C, 0x0A)), null, centre, radius * 1.02, radius * 1.02);
        }
        dc.DrawEllipse(Radial(Lift(body, 0.2), Shade(body, 0.45), 0.36, 0.3), null, centre, radius, radius);
        // Lathe rings: a dark groove with a lit edge just outside it
        for (int i = 0; i < rings; i++)
        {
            double f = 0.9 - i * (0.5 / Math.Max(1, rings));
            dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(150, 0, 0, 0)), Math.Max(0.7, radius * 0.045)), centre, radius * f, radius * f);
            dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(70, 255, 255, 255)), Math.Max(0.6, radius * 0.03)), centre, radius * (f + 0.05), radius * (f + 0.05));
        }
        dc.DrawEllipse(Radial(Shade(body, 0.4), Lift(body, 0.08), 0.62, 0.68), null, centre, radius * 0.36, radius * 0.36);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)75 : (byte)40, 255, 255, 255)), null, new Point(centre.X - radius * 0.38, centre.Y - radius * 0.46), radius * 0.28, radius * 0.14);
    }

    /// <summary>Kampen: the plates touch, so a row of stops reads as one black band cut by thin gold marks.</summary>
    public static void BandKnob(DrawingContext dc, ConsoleTheme theme, Rect r, bool on)
    {
        Color plate = ConsoleTheme.ParseColor(theme.PlateColor, Color.FromRgb(0x0C, 0x0E, 0x10));
        Color gold = Line(theme, Color.FromRgb(0xC7, 0xA5, 0x4F));
        double w = r.Width, gap = w * 0.072;
        var band = new Rect(r.X - gap, r.Y, w + gap * 2, r.Height * LabelShare);
        dc.DrawRectangle(Gradient(Lift(plate, 0.1), Shade(plate, 0.7)), null, band);
        dc.DrawRectangle(Solid(Color.FromArgb(40, 255, 255, 255)), null, new Rect(band.X, band.Y, band.Width, Math.Max(1, w * 0.012)));
        dc.DrawRectangle(Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(band.X, band.Bottom, band.Width, Math.Max(1.5, w * 0.03)));
        // The divider between this plate and the one before it: a thin gold stroke (the next plate is drawn after, so it sits on the left edge)
        double x = band.X + Math.Max(0.5, w * 0.006), pad = band.Height * 0.16;
        var pen = new Pen(Solid(Color.FromArgb(210, gold.R, gold.G, gold.B)), Math.Max(0.8, w * 0.011));
        dc.DrawLine(pen, new Point(x, band.Y + pad), new Point(x, band.Bottom - pad));

        var centre = new Point(r.X + w / 2, r.Y + r.Height * KnobCentre);
        double radius = Math.Min(w * 0.42, r.Height * KnobRadius) * (on ? 1 : 0.96);
        TurnedKnob(dc, centre, radius, ConsoleTheme.ParseColor(theme.KnobColor, Color.FromRgb(0x3A, 0x20, 0x14)),
            ConsoleTheme.ParseColor(theme.RingColor, Color.FromRgb(0xF1, 0xE9, 0xD2)), on, rings: 3);
    }

    /// <summary>Lubin: a parchment label with a thin double rule for blackletter, over a black knob turned in rings.</summary>
    public static void ParchmentKnob(DrawingContext dc, ConsoleTheme theme, Rect r, bool on)
    {
        Color paper = ConsoleTheme.ParseColor(theme.PlateColor, Color.FromRgb(0xEF, 0xE7, 0xD2));
        Color ink = Line(theme, Color.FromRgb(0x4A, 0x40, 0x34));
        double w = r.Width;
        var label = new Rect(r.X + w * 0.02, r.Y + w * 0.01, w * 0.96, r.Height * LabelShare);
        dc.DrawRectangle(Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(label.X + w * 0.02, label.Y + w * 0.035, label.Width, label.Height));
        dc.DrawRectangle(Gradient(Lift(paper, 0.15), Shade(paper, 0.9)), null, label);
        // Aged paper: the card texture, very light, over the flat colour
        var faint = Paint.Opacity(dc, 0.35);
        Paint.Image(dc, ThemeTextures.Card, label);
        Paint.Unclip(dc, faint);
        double t = Math.Max(0.7, w * 0.009);
        dc.DrawRectangle(null, new Pen(Solid(ink), t * 1.3), Inset(label, w * 0.018));
        dc.DrawRectangle(null, new Pen(Solid(Color.FromArgb(200, ink.R, ink.G, ink.B)), t * 0.8), Inset(label, w * 0.034));

        var centre = new Point(r.X + w / 2, r.Y + r.Height * KnobCentre);
        double radius = Math.Min(w * 0.46, r.Height * KnobRadius) * (on ? 1 : 0.96);
        TurnedKnob(dc, centre, radius, ConsoleTheme.ParseColor(theme.KnobColor, Color.FromRgb(0x0C, 0x0C, 0x0C)),
            ConsoleTheme.ParseColor(theme.RingColor, Color.FromRgb(0xF7, 0xF4, 0xEC)), on, rings: 4);
    }
}
