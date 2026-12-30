using Ripieno.Player.Themes;
using static Ripieno.Player.Controls.KeyboardPainter;

namespace Ripieno.Player.Controls;

/// <summary>
/// Two knobs drawn after photographs the user liked (6 Dec 2026: «sembrano più realistici, proviamo a farne un paio
/// realistici»), in our own drawing: the white porcelain of an Italian 20th-century console in its brass bezel, and the
/// cream ivory of an English Victorian one in a turned wooden collar. Soft shadows on the jamb, a bevel of light on the
/// rim and the gloss of the glaze are what make them read as objects rather than flat discs.
/// </summary>
internal static partial class StopPainter
{
    /// <summary>
    /// Italian porcelain: a dark collar, a thin brass bezel, the white face lettered with the stop's number small over the
    /// name. Pushed in, the face goes grey as if out of the light, as on the real console. Returns the colour of the name.
    /// </summary>
    private static Color WhitePorcelain(DrawingContext dc, Rect r, bool on, int number, double dip)
    {
        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        double radius = Math.Min(r.Width, r.Height) / 2 * 0.96;
        SoftShadow(dc, centre, radius, on ? 0.16 : 0.07);
        // Pulled, the knob stands off the jamb: the side of its collar shows down and to the right
        if (on) dc.DrawEllipse(Solid(Color.FromRgb(0x16, 0x0F, 0x0A)), null, new Point(centre.X + radius * 0.05, centre.Y + radius * 0.07), radius, radius);
        // Collar: dark, lit on its upper left edge
        dc.DrawEllipse(Radial(Color.FromRgb(0x4A, 0x36, 0x28), Color.FromRgb(0x0E, 0x09, 0x06), 0.32, 0.26), null, centre, radius, radius);
        // Brass bezel: light from the upper left, a darker lower right, a fine line where it meets the porcelain
        double bezel = radius * 0.93;
        dc.DrawEllipse(Paint.Linear(Color.FromRgb(0xF1, 0xD8, 0x8E), Color.FromRgb(0x7E, 0x58, 0x1E), 45), null, centre, bezel, bezel);
        double face = radius * 0.86;
        dc.DrawEllipse(Solid(Color.FromArgb(140, 0x3A, 0x28, 0x0E)), null, centre, face * 1.015, face * 1.015);
        var porcelain = on
            ? Radial(Colors.White, Color.FromRgb(0xE2, 0xDE, 0xD5), 0.42, 0.36)
            : Radial(Color.FromRgb(0xC4, 0xC1, 0xB9), Color.FromRgb(0x86, 0x83, 0x7C), 0.42, 0.36);
        dc.DrawEllipse(porcelain, null, centre, face, face);
        // The glaze curves away at the edge: a soft darker band inside the bezel
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(on ? (byte)34 : (byte)50, 0, 0, 0)), Math.Max(0.8, face * 0.07)), centre, face * 0.95, face * 0.95);
        // Gloss of the glaze, upper left
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)95 : (byte)40, 255, 255, 255)), null, new Point(centre.X - face * 0.34, centre.Y - face * 0.44), face * 0.3, face * 0.14);
        // The stop's number, small, over the name (0 = none: the phone leaves the room to the name)
        Color ink = on ? Color.FromRgb(0x1E, 0x1E, 0x1E) : Color.FromRgb(0x2C, 0x2A, 0x26);
        if (number <= 0) return ink;
        var ft = Paint.Text(number.ToString(System.Globalization.CultureInfo.InvariantCulture), "Oswald", face * 0.2, Solid(ink), dip);
        dc.DrawText(ft, new Point(centre.X - ft.Width / 2, centre.Y - face * 0.72));
        return ink;
    }

    /// <summary>
    /// English ivory: a turned wooden collar with its groove, a dark line round the cream face, the glaze's gloss. Pushed in,
    /// the face sits lower in the collar and dulls.
    /// </summary>
    private static void EnglishIvory(DrawingContext dc, Rect r, bool on)
    {
        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        double radius = Math.Min(r.Width, r.Height) / 2 * 0.96;
        SoftShadow(dc, centre, radius, on ? 0.15 : 0.06);
        if (on) dc.DrawEllipse(Solid(Color.FromRgb(0x1C, 0x10, 0x08)), null, new Point(centre.X + radius * 0.05, centre.Y + radius * 0.07), radius, radius);
        // The collar of turned wood, lit on the upper left, with a groove
        dc.DrawEllipse(Radial(Color.FromRgb(0x6A, 0x40, 0x22), Color.FromRgb(0x1A, 0x0E, 0x06), 0.3, 0.25), null, centre, radius, radius);
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(150, 0, 0, 0)), Math.Max(0.7, radius * 0.03)), centre, radius * 0.93, radius * 0.93);
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(70, 0xD8, 0xA8, 0x70)), Math.Max(0.6, radius * 0.02)), centre, radius * 0.97, radius * 0.97);
        double face = radius * (on ? 0.84 : 0.82);
        dc.DrawEllipse(Solid(Color.FromRgb(0x2A, 0x1A, 0x0E)), null, centre, face * 1.03, face * 1.03);
        var ivory = on
            ? Radial(Color.FromRgb(0xFD, 0xF8, 0xEA), Color.FromRgb(0xDF, 0xD2, 0xB6), 0.42, 0.36)
            : Radial(Color.FromRgb(0xD2, 0xC8, 0xB0), Color.FromRgb(0x9E, 0x92, 0x7A), 0.42, 0.36);
        dc.DrawEllipse(ivory, null, centre, face, face);
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(on ? (byte)30 : (byte)45, 0x3A, 0x22, 0x08)), Math.Max(0.8, face * 0.06)), centre, face * 0.96, face * 0.96);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)110 : (byte)45, 255, 255, 255)), null, new Point(centre.X - face * 0.3, centre.Y - face * 0.46), face * 0.32, face * 0.13);
    }

    /// <summary>A soft shadow on the jamb, down and to the right: three ever smaller and darker discs instead of a blur.</summary>
    private static void SoftShadow(DrawingContext dc, Point centre, double radius, double lift)
    {
        for (int i = 0; i < 3; i++)
        {
            double grow = 1.1 - i * 0.05, shift = radius * lift * (1.2 - i * 0.2);
            dc.DrawEllipse(Solid(Color.FromArgb((byte)(45 + i * 25), 0, 0, 0)), null, new Point(centre.X + shift * 0.7, centre.Y + shift), radius * grow, radius * grow);
        }
    }

    /// <summary>
    /// A division's name on a brass plate screwed to the jamb (English consoles): the plate, its bevel, a screw at each end.
    /// Returns the colour to engrave the name in.
    /// </summary>
    internal static Color BrassPlate(DrawingContext dc, Rect plate)
    {
        double h = plate.Height, round = h * 0.18;
        Paint.Rounded(dc, Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(plate.X + h * 0.06, plate.Y + h * 0.1, plate.Width, plate.Height), round, round);
        Paint.Rounded(dc, Paint.Linear(Color.FromRgb(0xE6, 0xC8, 0x74), Color.FromRgb(0x8A, 0x64, 0x24), 80),
            new Pen(Solid(Color.FromRgb(0x5E, 0x42, 0x14)), Math.Max(0.8, h * 0.04)), plate, round, round);
        Paint.Rounded(dc, null, new Pen(Solid(Color.FromArgb(110, 255, 240, 190)), Math.Max(0.6, h * 0.025)), Inset(plate, h * 0.08), round * 0.7, round * 0.7);
        double screw = h * 0.13;
        foreach (double x in new[] { plate.X + h * 0.32, plate.Right - h * 0.32 })
        {
            var at = new Point(x, plate.Y + h / 2);
            dc.DrawEllipse(Radial(Color.FromRgb(0xD8, 0xBC, 0x70), Color.FromRgb(0x5A, 0x40, 0x14), 0.35, 0.3), new Pen(Solid(Color.FromRgb(0x4A, 0x32, 0x0E)), Math.Max(0.5, screw * 0.15)), at, screw, screw);
            dc.DrawLine(new Pen(Solid(Color.FromRgb(0x3A, 0x26, 0x0A)), Math.Max(0.6, screw * 0.25)), new Point(at.X - screw * 0.7, at.Y + screw * 0.3), new Point(at.X + screw * 0.7, at.Y - screw * 0.3));
        }
        return Color.FromRgb(0x2E, 0x1E, 0x08);
    }
}
