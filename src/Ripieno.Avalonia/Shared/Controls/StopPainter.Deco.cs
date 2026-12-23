using Ripieno.Player.Themes;
using static Ripieno.Player.Controls.KeyboardPainter;

namespace Ripieno.Player.Controls;

/// <summary>
/// Pieces chosen by the user on 2 Dec 2026 from a page of drafts: Art Deco knobs of black bakelite and of ivory catalin
/// in a chrome ring, a lit enamel plate over a small black knob, and fixed push buttons that light from inside.
/// </summary>
internal static partial class StopPainter
{
    private static readonly Color Amber = Color.FromRgb(0xFF, 0xB3, 0x47);
    private static readonly Color ChromeLight = Color.FromRgb(0xF6, 0xF8, 0xFA), ChromeDark = Color.FromRgb(0x6A, 0x71, 0x76);

    /// <summary>
    /// A glossy Art Deco knob in a chrome ring. Pulled, it stands out of the jamb (its side shows down-right, the shadow
    /// grows) and the ring glows amber; pushed in, it lies flat and the ring is plain chrome.
    /// </summary>
    private static void DecoKnob(DrawingContext dc, Rect r, bool on, Color faceLight, Color faceDark, Color side)
    {
        var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        double outer = Math.Min(r.Width, r.Height) / 2, radius = outer * 0.9, ringR = outer * 0.96;
        double lift = radius * (on ? 0.2 : 0.07);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)150 : (byte)110, 0, 0, 0)), null, new Point(c.X + lift * 0.9, c.Y + lift * 1.3), radius * 1.03, radius * 1.03);
        if (on)
        {
            dc.DrawEllipse(Radial(Color.FromArgb(150, Amber.R, Amber.G, Amber.B), Color.FromArgb(0, Amber.R, Amber.G, Amber.B), 0.5, 0.5), null, c, outer, outer);
            // The side of the drawn knob, seen past its face
            dc.DrawEllipse(Solid(side), null, new Point(c.X + radius * 0.09, c.Y + radius * 0.13), radius, radius);
        }
        dc.DrawEllipse(null, new Pen(on ? Solid(Amber) : Paint.Linear(ChromeLight, ChromeDark, 45), Math.Max(1, outer * 0.07)), c, ringR, ringR);
        dc.DrawEllipse(Solid(Shade(faceDark, 0.6)), null, c, radius, radius);
        dc.DrawEllipse(Radial(faceLight, faceDark, 0.38, 0.3), null, c, radius * 0.92, radius * 0.92);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)70 : (byte)45, 255, 255, 255)), null,
            new Point(c.X - radius * 0.28, c.Y - radius * 0.5), radius * 0.42, radius * 0.18);
    }

    /// <summary>Black bakelite: white lettering on a deep black face.</summary>
    private static void BakeliteKnob(DrawingContext dc, Rect r, bool on) =>
        DecoKnob(dc, r, on, Color.FromRgb(0x5C, 0x5C, 0x5C), Color.FromRgb(0x05, 0x05, 0x05), Color.FromRgb(0x0B, 0x0B, 0x0B));

    /// <summary>Ivory catalin: black lettering on a warm, glossy ivory face.</summary>
    private static void CatalinKnob(DrawingContext dc, Rect r, bool on) =>
        DecoKnob(dc, r, on, Color.FromRgb(0xFF, 0xFB, 0xF2), Color.FromRgb(0xC2, 0xAA, 0x78), Color.FromRgb(0x8D, 0x75, 0x48));

    /// <summary>
    /// A cream enamel plate in a chrome frame with the name; it lights up warm when the stop is on. Under it a small black
    /// knob in a chrome ring that stands out when pulled.
    /// </summary>
    private static void EnamelPlate(DrawingContext dc, Rect r, bool on)
    {
        double w = r.Width;
        var plate = new Rect(r.X + w * 0.04, r.Y + w * 0.02, w * 0.92, r.Height * LabelShare);
        if (on) Paint.Rounded(dc, Radial(Color.FromArgb(150, 0xFF, 0xCF, 0x7A), Color.FromArgb(0, 0xFF, 0xCF, 0x7A), 0.5, 0.5), null, Inset(plate, -w * 0.06), w * 0.1, w * 0.1);
        Paint.Rounded(dc, Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(plate.X + w * 0.02, plate.Y + w * 0.03, plate.Width, plate.Height), w * 0.06, w * 0.06);
        Paint.Rounded(dc, Paint.Linear(ChromeLight, ChromeDark, 60), null, plate, w * 0.06, w * 0.06);
        var enamel = Inset(plate, w * 0.03);
        Paint.Rounded(dc, on ? Gradient(Color.FromRgb(0xFF, 0xFD, 0xF4), Color.FromRgb(0xFF, 0xE3, 0xA6)) : Gradient(Color.FromRgb(0xF1, 0xEA, 0xD8), Color.FromRgb(0xCF, 0xC2, 0xA0)),
            null, enamel, w * 0.04, w * 0.04);
        dc.DrawRectangle(Solid(Color.FromArgb(on ? (byte)90 : (byte)50, 255, 255, 255)), null, new Rect(enamel.X + w * 0.02, enamel.Y + w * 0.015, enamel.Width - w * 0.04, enamel.Height * 0.18));

        // Under it the bakelite knob, small
        var centre = new Point(r.X + w / 2, r.Y + r.Height * KnobCentre);
        double radius = Math.Min(w * 0.5, r.Height * KnobRadius) * 1.1;
        BakeliteKnob(dc, new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2), on);
    }

    /// <summary>
    /// A fixed push button set into the panel (2 Dec 2026, user: «non scompaiono, si accendono»; «non sono lisci davanti
    /// ma hanno una forma»). It never moves: on, it lights white from inside; off, it is grey. The face has a rounded brow
    /// at the top, a bulge across the middle and a lower quarter that folds back under a ridge. Returns the colour of the name.
    /// </summary>
    private static Color LitButton(DrawingContext dc, Rect r, bool on)
    {
        double w = r.Width, h = r.Height, corner = w * 0.13;
        // Contact shadow on the wood and the dark socket the button sits in
        Paint.Rounded(dc, Solid(Color.FromArgb(130, 0, 0, 0)), null, new Rect(r.X + w * 0.03, r.Y + w * 0.06, w, h), corner, corner);
        Paint.Rounded(dc, Solid(Color.FromRgb(0x1A, 0x0F, 0x07)), null, Inset(r, -Math.Max(1, w * 0.025)), corner * 1.1, corner * 1.1);
        if (on) Paint.Rounded(dc, Radial(Color.FromArgb(120, 0xFF, 0xFB, 0xE8), Color.FromArgb(0, 0xFF, 0xFB, 0xE8), 0.5, 0.5), null, Inset(r, -w * 0.1), corner * 2, corner * 2);
        Paint.Rounded(dc, on ? Gradient(Colors.White, Color.FromRgb(0xEC, 0xEB, 0xE3)) : Gradient(Color.FromRgb(0xC2, 0xC1, 0xBC), Color.FromRgb(0x8D, 0x8C, 0x87)),
            null, r, corner, corner);
        using (var clip = new ClipScope(dc, r, corner))
        {
            if (on) dc.DrawEllipse(Radial(Color.FromArgb(140, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0.5, 0.5), null,
                new Point(r.X + w / 2, r.Y + h * 0.42), w * 0.48, h * 0.4);
            // Brow: the rounded top catches the light, a soft crease under it
            double brow = r.Y + h * 0.1;
            dc.DrawGeometry(Solid(Color.FromArgb(on ? (byte)140 : (byte)75, 255, 255, 255)), null, Paint.Shape(new Point(r.X, r.Y), true, true,
                g => { g.LineTo(new Point(r.Right, r.Y)); g.LineTo(new Point(r.Right, brow)); g.QuadTo(new Point(r.X + w / 2, brow - h * 0.06), new Point(r.X, brow)); }));
            dc.DrawGeometry(null, new Pen(Solid(Color.FromArgb(on ? (byte)25 : (byte)45, 0, 0, 0)), Math.Max(0.8, w * 0.025)), Paint.Shape(new Point(r.X, brow + 1), false, false,
                g => g.QuadTo(new Point(r.X + w / 2, brow - h * 0.05), new Point(r.Right, brow + 1))));
            // The bulge across the middle
            dc.DrawRectangle(Solid(Color.FromArgb(on ? (byte)90 : (byte)35, 255, 255, 255)), null, new Rect(r.X + w * 0.05, brow + h * 0.04, w * 0.9, h * 0.22));
            // The lower quarter folds back under a ridge, so it catches less light
            double ridge = r.Y + h * 0.74;
            dc.DrawGeometry(Solid(Color.FromArgb(on ? (byte)26 : (byte)50, 0, 0, 0)), null, Paint.Shape(new Point(r.X, ridge), true, true,
                g => { g.QuadTo(new Point(r.X + w / 2, ridge + h * 0.035), new Point(r.Right, ridge)); g.LineTo(new Point(r.Right, r.Bottom)); g.LineTo(new Point(r.X, r.Bottom)); }));
            dc.DrawGeometry(null, new Pen(Solid(Color.FromArgb(on ? (byte)215 : (byte)90, 255, 255, 255)), Math.Max(0.8, w * 0.018)), Paint.Shape(new Point(r.X, ridge), false, false,
                g => g.QuadTo(new Point(r.X + w / 2, ridge + h * 0.035), new Point(r.Right, ridge))));
            // The sides curve away
            dc.DrawRectangle(Paint.Linear(Color.FromArgb(on ? (byte)40 : (byte)75, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 0), null, new Rect(r.X, r.Y, w * 0.14, h));
            dc.DrawRectangle(Paint.Linear(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(on ? (byte)45 : (byte)80, 0, 0, 0), 0), null, new Rect(r.Right - w * 0.14, r.Y, w * 0.14, h));
        }
        return on ? Color.FromRgb(0x1A, 0x18, 0x14) : Color.FromRgb(0x33, 0x32, 0x2E);
    }

    /// <summary>A rounded clip undone at the end of a using block.</summary>
    private readonly struct ClipScope(DrawingContext dc, Rect area, double radius) : IDisposable
    {
        private readonly object? _clip = Paint.ClipRounded(dc, area, radius);
        public void Dispose() => Paint.Unclip(dc, _clip);
    }
}
