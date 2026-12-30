using Ripieno.Player.Themes;
using static Ripieno.Player.Controls.KeyboardPainter;

namespace Ripieno.Player.Controls;

/// <summary>
/// The drawn stop pieces of the built-in themes (when a theme brings no pictures): paper cards,
/// ivory or porcelain knobs, numbered tabs with a lamp, parchment labels over turned knobs,
/// pale tiles. Pulled (on) and pushed (off) look different the way the real ones do.
/// </summary>
internal static partial class StopPainter
{
    /// <summary>Draws the piece; returns the colour its name must be written in.</summary>
    /// <param name="r">The piece; a paper card pushed in shrinks a little.</param>
    /// <param name="number">Number of the stop on the console (the tabs show it).</param>
    public static Color Draw(DrawingContext dc, ConsoleTheme theme, ref Rect r, bool on, int number, double dip)
    {
        Color text = ConsoleTheme.ParseColor(theme.TextColor, Colors.Black);
        switch (theme.Style)
        {
            case PieceStyle.PaperCard: Card(dc, theme, ref r, on); break;
            case PieceStyle.IvoryKnob: IvoryKnob(dc, theme, r, on); break;
            case PieceStyle.Porcelain: Porcelain(dc, r, on); break;
            case PieceStyle.LampPorcelain: LampPorcelain(dc, r, on); break;
            case PieceStyle.NumberedTab: return Tab(dc, r, on, number, dip, text);
            case PieceStyle.LabelKnob: LabelKnob(dc, r, on); break;
            case PieceStyle.PlateKnob: PlateKnob(dc, theme, r, on, paper: false); break;
            case PieceStyle.PaperKnob: PlateKnob(dc, theme, r, on, paper: true); break;
            case PieceStyle.BandKnob: BandKnob(dc, theme, r, on); break;
            case PieceStyle.ParchmentKnob: ParchmentKnob(dc, theme, r, on); break;
            case PieceStyle.CollarKnob: CollarKnob(dc, r, on); break;
            case PieceStyle.JoinedTablet: return JoinedTablet(dc, r, on);
            case PieceStyle.BakeliteKnob: BakeliteKnob(dc, r, on); break;
            case PieceStyle.CatalinKnob: CatalinKnob(dc, r, on); break;
            case PieceStyle.EnamelPlate: EnamelPlate(dc, r, on); break;
            case PieceStyle.LitButton: return LitButton(dc, r, on);
            case PieceStyle.WhitePorcelain: return WhitePorcelain(dc, r, on, number, dip);
            case PieceStyle.EnglishIvory: EnglishIvory(dc, r, on); break;
            default:
                Modern(dc, r, on);
                if (on) text = Color.FromRgb(0x1B, 0x16, 0x10);
                break;
        }
        return text;
    }

    /// <summary>
    /// Label-over-knob styles: the label takes most of the piece and the knob sits in the strip under it. Raised from
    /// about 0.45 on 1 Nov 2026 so the lettering can be read from the bench (user: "le scritte devono essere molto leggibili").
    /// The themes' TextArea (ConsoleTheme) follow these shares.
    /// </summary>
    internal const double LabelShare = 0.58, KnobCentre = 0.80, KnobRadius = 0.185;

    private static void Dim(DrawingContext dc, ConsoleTheme theme, Rect r)
    {
        if (theme.OffDimming <= 0) return;
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(theme.OffDimming * 255), 40, 24, 10)), null, r);
    }

    private static SolidColorBrush Solid(Color c) => new(c);

    private static Brush Radial(Color centre, Color edge, double ox = 0.38, double oy = 0.32) =>
        Paint.Radial(centre, edge, originX: ox, originY: oy);

    /// <summary>The rectangle shrunk by <paramref name="by"/> on every side.</summary>
    private static Rect Inset(Rect r, double by) => new(r.X + by, r.Y + by, Math.Max(0, r.Width - 2 * by), Math.Max(0, r.Height - 2 * by));

    /// <summary>A paper card: pulled (on) it stands out with a shadow, pushed (off) it sinks and darkens.</summary>
    private static void Card(DrawingContext dc, ConsoleTheme theme, ref Rect r, bool on)
    {
        double lift = r.Height * (on ? 0.06 : 0.02);
        dc.DrawRectangle(Solid(Color.FromArgb(on ? (byte)120 : (byte)70, 20, 10, 0)), null, new Rect(r.X + lift, r.Y + lift * 1.4, r.Width, r.Height));
        if (!on) r = new Rect(r.X + r.Width * 0.015, r.Y + r.Height * 0.03, r.Width * 0.97, r.Height * 0.94);
        Paint.Image(dc, ThemeTextures.Card, r);
        if (on) dc.DrawRectangle(null, new Pen(Solid(Color.FromArgb(150, 255, 236, 180)), Math.Max(1, r.Height * 0.02)), r);
        else Dim(dc, theme, r);
    }

    private static void IvoryKnob(DrawingContext dc, ConsoleTheme theme, Rect r, bool on)
    {
        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        double radius = Math.Min(r.Width, r.Height) / 2 * 0.94, lift = radius * (on ? 0.12 : 0.04);
        dc.DrawEllipse(Solid(Color.FromArgb(140, 0, 0, 0)), null, new Point(centre.X + lift, centre.Y + lift * 1.3), radius, radius);
        dc.DrawEllipse(Radial(Color.FromRgb(0x6B, 0x3F, 0x22), Color.FromRgb(0x2E, 0x18, 0x0B), 0.35, 0.3), null, centre, radius, radius);
        double face = radius * 0.8;
        dc.DrawEllipse(Radial(Color.FromRgb(0xFB, 0xF4, 0xE2), Color.FromRgb(0xD9, 0xCB, 0xA8)),
            new Pen(Solid(Color.FromRgb(0x8A, 0x6E, 0x45)), Math.Max(1, radius * 0.03)), centre, face, face);
        if (!on) dc.DrawEllipse(Solid(Color.FromArgb((byte)(theme.OffDimming * 255), 0, 0, 0)), null, centre, radius, radius);
    }

    // Bureå (4 Nov 2026, the user: "pomelli bellissimi"): colours measured on the set's ExtStops pictures
    private static readonly Color CollarFaceOn = Color.FromRgb(0xFF, 0xFF, 0xA8), CollarFaceOnEdge = Color.FromRgb(0xF0, 0xDC, 0x78);
    private static readonly Color CollarFaceOff = Color.FromRgb(0xC4, 0xB2, 0x6A), CollarFaceOffEdge = Color.FromRgb(0x9E, 0x8A, 0x48);

    /// <summary>
    /// Swedish (Bureå): a pale golden-ivory face in a thin gilt edge, held in a thick turned collar almost black, the orange
    /// shank showing behind its upper right side - more of it when the stop is pulled. Pushed in, the face is a dull gold.
    /// </summary>
    internal static void CollarKnob(DrawingContext dc, Rect r, bool on)
    {
        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height * 0.54);
        double radius = Math.Min(r.Width, r.Height) / 2 * 0.86;
        // Shadow on the jamb, then the shank seen past the collar (up and to the right), then the collar
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)150 : (byte)110, 0, 0, 0)), null, new Point(centre.X - radius * 0.06, centre.Y + radius * 0.12), radius * 1.04, radius * 1.04);
        double reach = on ? 0.3 : 0.14;
        var shank = new Point(centre.X + radius * reach * 0.55, centre.Y - radius * reach);
        dc.DrawEllipse(Radial(Color.FromRgb(0xD8, 0x7A, 0x1E), Color.FromRgb(0x6A, 0x2E, 0x06), 0.6, 0.25), null, shank, radius * 0.86, radius * 0.86);
        dc.DrawEllipse(Radial(Color.FromRgb(0x4A, 0x30, 0x1A), Color.FromRgb(0x0C, 0x08, 0x05), 0.35, 0.3), null, centre, radius, radius);
        // The turned groove and the light caught on the collar's upper left
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(150, 0x00, 0x00, 0x00)), Math.Max(0.8, radius * 0.035)), centre, radius * 0.9, radius * 0.9);
        double a0 = Math.PI * 1.05, a1 = Math.PI * 1.45, rr = radius * 0.95;
        var catchLight = Paint.Shape(new Point(centre.X + rr * Math.Cos(a0), centre.Y + rr * Math.Sin(a0)), false, false,
            g => g.ArcTo(new Point(centre.X + rr * Math.Cos(a1), centre.Y + rr * Math.Sin(a1)), new Size(rr, rr), clockwise: true));
        dc.DrawGeometry(null, new Pen(Solid(Color.FromArgb(150, 0xA6, 0x7E, 0x48)), Math.Max(0.8, radius * 0.05)), catchLight);
        // The face in its gilt edge
        double face = radius * 0.76;
        dc.DrawEllipse(Solid(Color.FromRgb(0xC8, 0x8E, 0x2C)), null, centre, face * 1.04, face * 1.04);
        dc.DrawEllipse(on ? Radial(CollarFaceOn, CollarFaceOnEdge, 0.42, 0.38) : Radial(CollarFaceOff, CollarFaceOffEdge, 0.42, 0.38), null, centre, face, face);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)90 : (byte)40, 255, 255, 255)), null, new Point(centre.X - face * 0.32, centre.Y - face * 0.42), face * 0.36, face * 0.16);
    }

    /// <summary>French romantic: white porcelain face, black ring and ornament, on an ebony shank that shows when pulled.</summary>
    internal static void Porcelain(DrawingContext dc, Rect r, bool on)
    {
        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        double radius = Math.Min(r.Width, r.Height) / 2 * (on ? 1.0 : 0.94);   // 8 Dec 2026: the knob fills its place
        double lift = radius * (on ? 0.2 : 0.03);
        // Shadow, then (pulled) the ebony shank seen from the side, then the knob
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)150 : (byte)90, 0, 0, 0)), null, new Point(centre.X + lift, centre.Y + lift * 1.2), radius * 1.02, radius * 1.02);
        if (on) dc.DrawEllipse(Solid(Color.FromRgb(0x14, 0x0E, 0x0A)), null, new Point(centre.X + lift * 0.45, centre.Y + lift * 0.55), radius * 0.97, radius * 0.97);
        dc.DrawEllipse(Radial(Color.FromRgb(0x3A, 0x2C, 0x24), Color.FromRgb(0x0E, 0x0A, 0x08), 0.3, 0.25), null, centre, radius, radius);
        // A thin ebony rim: most of the knob is the lettered porcelain
        double face = radius * 0.93;
        var porcelain = on ? Radial(Colors.White, Color.FromRgb(0xE4, 0xDF, 0xD4)) : Radial(Color.FromRgb(0xA9, 0xA5, 0x9B), Color.FromRgb(0x7C, 0x78, 0x70));
        dc.DrawEllipse(porcelain, null, centre, face, face);
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(150, 0x20, 0x1A, 0x16)), Math.Max(0.8, face * 0.025)), centre, face * 0.94, face * 0.94);
        // The small diamond above the name
        double d = face * 0.06, top = centre.Y - face * 0.8;
        var diamond = Paint.Path(true, true, new Point(centre.X, top - d), new Point(centre.X + d, top), new Point(centre.X, top + d), new Point(centre.X - d, top));
        dc.DrawGeometry(Solid(Color.FromRgb(0x2A, 0x22, 0x1C)), null, diamond);
        // Gloss
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)70 : (byte)35, 255, 255, 255)), null, new Point(centre.X - face * 0.3, centre.Y - face * 0.38), face * 0.32, face * 0.18);
    }

    /// <summary>
    /// German electric-action console: a dark wooden tab with its number top left. On (2 Dec 2026, user: «togli il led rosso,
    /// si accende tutto il tasto») the whole tab lights warm from inside and its lettering turns dark. Returns the colour of the name.
    /// </summary>
    private static Color Tab(DrawingContext dc, Rect r, bool on, int number, double dip, Color offText)
    {
        double radius = r.Width * 0.04;
        Paint.Rounded(dc, Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(r.X + r.Width * 0.03, r.Y + r.Width * 0.04, r.Width, r.Height), radius, radius);
        if (on)
        {
            Paint.Rounded(dc, Radial(Color.FromArgb(130, 0xFF, 0xD2, 0x8A), Color.FromArgb(0, 0xFF, 0xC0, 0x60), 0.5, 0.5), null, Inset(r, -r.Width * 0.12), radius * 3, radius * 3);
            Paint.Rounded(dc, Radial(Color.FromRgb(0xFF, 0xF0, 0xCC), Color.FromRgb(0xE2, 0xB0, 0x68), 0.5, 0.42),
                new Pen(Solid(Color.FromRgb(0x8A, 0x5A, 0x26)), Math.Max(0.8, r.Width * 0.012)), r, radius, radius);
        }
        else
        {
            Color wood = Color.FromRgb(0x3A, 0x26, 0x1A);
            Paint.Rounded(dc, Gradient(Lift(wood, 0.08), Shade(wood, 0.7)), new Pen(Solid(Shade(wood, 0.5)), Math.Max(0.8, r.Width * 0.012)), r, radius, radius);
        }
        // The lower part of the tab, where the finger presses, stays in shadow
        dc.DrawRectangle(Solid(Color.FromArgb(on ? (byte)22 : (byte)90, 0, 0, 0)), null, new Rect(r.X, r.Y + r.Height * 0.76, r.Width, r.Height * 0.24));
        Color text = on ? Color.FromRgb(0x2A, 0x1A, 0x0C) : offText;
        var ft = Paint.Text(number.ToString(System.Globalization.CultureInfo.InvariantCulture), "Barlow", r.Width * 0.2,
            Solid(Color.FromArgb(on ? (byte)230 : (byte)190, text.R, text.G, text.B)), dip);
        dc.DrawText(ft, new Point(r.X + r.Width * 0.1, r.Y + r.Width * 0.06));
        return text;
    }

    /// <summary>Italian Baroque: a hand-written parchment label above a turned dark wooden knob.</summary>
    private static void LabelKnob(DrawingContext dc, Rect r, bool on)
    {
        var label = new Rect(r.X, r.Y, r.Width, r.Height * LabelShare);
        dc.DrawRectangle(Solid(Color.FromArgb(90, 0, 0, 0)), null, new Rect(label.X + 2, label.Y + 2, label.Width, label.Height));
        Paint.Image(dc, ThemeTextures.Card, label);
        dc.DrawRectangle(null, new Pen(Solid(Color.FromRgb(0x5A, 0x3A, 0x22)), Math.Max(1, r.Width * 0.015)), label);
        if (!on) dc.DrawRectangle(Solid(Color.FromArgb(85, 60, 35, 15)), null, label);

        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height * KnobCentre);
        double radius = Math.Min(r.Width * 0.5, r.Height * KnobRadius) * (on ? 0.92 : 0.84);
        double lift = radius * (on ? 0.22 : 0.06);
        dc.DrawEllipse(Solid(Color.FromArgb(150, 0, 0, 0)), null, new Point(centre.X + lift, centre.Y + lift * 1.2), radius, radius);
        dc.DrawEllipse(Radial(Color.FromRgb(0x5A, 0x3A, 0x26), Color.FromRgb(0x14, 0x0C, 0x08), 0.35, 0.3), null, centre, radius, radius);
        // Turned rings and the ivory centre
        var ring = new Pen(Solid(Color.FromArgb(120, 0x9A, 0x70, 0x4C)), Math.Max(0.8, radius * 0.05));
        dc.DrawEllipse(null, ring, centre, radius * 0.72, radius * 0.72);
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(160, 0, 0, 0)), Math.Max(0.8, radius * 0.06)), centre, radius * 0.5, radius * 0.5);
        dc.DrawEllipse(Radial(Color.FromRgb(0xF4, 0xEA, 0xD2), Color.FromRgb(0xB8, 0xA4, 0x80)), null, centre, radius * 0.11, radius * 0.11);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)60 : (byte)25, 255, 230, 200)), null, new Point(centre.X - radius * 0.35, centre.Y - radius * 0.4), radius * 0.3, radius * 0.16);
    }

    /// <summary>
    /// A plate with the name above a turned knob. Pulled, the knob stands out with a long shadow and a pale
    /// ring lights up around it, as on the Dutch and Silesian consoles; pushed in, it sits flat and dark.
    /// </summary>
    private static void PlateKnob(DrawingContext dc, ConsoleTheme theme, Rect r, bool on, bool paper)
    {
        Color plate = ConsoleTheme.ParseColor(theme.PlateColor, paper ? Color.FromRgb(0xF1, 0xE9, 0xD6) : Color.FromRgb(0x14, 0x17, 0x1A));
        Color knob = ConsoleTheme.ParseColor(theme.KnobColor, Color.FromRgb(0x1A, 0x15, 0x12));
        Color ring = ConsoleTheme.ParseColor(theme.RingColor, Color.FromRgb(0xF4, 0xF1, 0xE8));
        double unit = r.Width;
        var label = new Rect(r.X + unit * 0.02, r.Y + unit * 0.01, unit * 0.96, r.Height * LabelShare);
        // Plate: a raised slab with a lit upper edge and a shadow under it
        dc.DrawRectangle(Solid(Color.FromArgb(130, 0, 0, 0)), null, new Rect(label.X + unit * 0.02, label.Y + unit * 0.035, label.Width, label.Height));
        if (paper)
        {
            dc.DrawRectangle(Gradient(Lift(plate, 0.2), Shade(plate, 0.88)), new Pen(Solid(Color.FromRgb(0x8C, 0x86, 0x78)), Math.Max(1, unit * 0.02)), label);
            dc.DrawRectangle(null, new Pen(Solid(Color.FromArgb(120, 0x6A, 0x62, 0x52)), Math.Max(0.6, unit * 0.008)), Inset(label, unit * 0.02));
            dc.DrawRectangle(Solid(Color.FromArgb(50, 255, 255, 255)), null, new Rect(label.X, label.Y, label.Width, Math.Max(1, unit * 0.014)));
        }
        else
        {
            dc.DrawRectangle(Gradient(Lift(plate, 0.12), Shade(plate, 0.75)), new Pen(Solid(Shade(plate, 0.5)), Math.Max(1, unit * 0.014)), label);
            dc.DrawRectangle(Solid(Color.FromArgb(90, 255, 255, 255)), null, new Rect(label.X, label.Y, label.Width, Math.Max(1, unit * 0.012)));
            dc.DrawRectangle(Solid(Color.FromArgb(70, 255, 255, 255)), null, new Rect(label.X, label.Y, Math.Max(1, unit * 0.01), label.Height));
            // A thin engraved gold frame inside the plate, as on the old brass-framed plates
            dc.DrawRectangle(null, new Pen(Solid(Color.FromArgb(150, 0xC8, 0xAA, 0x60)), Math.Max(0.6, unit * 0.008)), Inset(label, unit * 0.03));
        }

        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height * KnobCentre);
        double radius = Math.Min(r.Width * 0.5, r.Height * KnobRadius) * 0.92 * (on ? 1 : 0.95);
        double lift = radius * (on ? 0.2 : 0.06);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)160 : (byte)110, 0, 0, 0)), null, new Point(centre.X + lift, centre.Y + lift * 1.3), radius, radius);
        if (on)
        {
            // The ring: a soft glow and a clean pale line around the knob
            dc.DrawEllipse(Radial(Color.FromArgb(90, ring.R, ring.G, ring.B), Color.FromArgb(0, ring.R, ring.G, ring.B), 0.5, 0.5), null, centre, radius * 1.35, radius * 1.35);
            dc.DrawEllipse(Solid(ring), null, centre, radius * 1.07, radius * 1.07);
        }
        dc.DrawEllipse(Radial(Lift(knob, 0.22), Shade(knob, 0.5), 0.36, 0.3), null, centre, radius, radius);
        // Turned rim, the dished face and the highlight on it
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(110, 255, 255, 255)), Math.Max(0.7, radius * 0.045)), centre, radius * 0.9, radius * 0.9);
        dc.DrawEllipse(Radial(Shade(knob, 0.35), Lift(knob, 0.1), 0.62, 0.68), null, centre, radius * 0.5, radius * 0.5);
        dc.DrawEllipse(null, new Pen(Solid(Color.FromArgb(150, 0, 0, 0)), Math.Max(0.7, radius * 0.05)), centre, radius * 0.5, radius * 0.5);
        // The ivory pin in the middle of the knob
        if (!paper) dc.DrawEllipse(Radial(Color.FromRgb(0xF8, 0xF0, 0xDA), Color.FromRgb(0xB4, 0xA2, 0x7E)), null, centre, radius * 0.15, radius * 0.15);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)70 : (byte)35, 255, 255, 255)), null, new Point(centre.X - radius * 0.38, centre.Y - radius * 0.46), radius * 0.28, radius * 0.14);
    }

    // Aged paper like the Strassburg labels of Piotr Grabowski (6 Nov 2026, user: the bottle green "non è bello")
    private static readonly Brush TabletSeam = Paint.Solid(Color.FromRgb(0x3A, 0x2A, 0x1C)),
        TabletOff = Paint.Solid(Color.FromArgb(0x52, 0x7A, 0x4E, 0x1C)),
        TabletEdge = Paint.Solid(Color.FromArgb(0x55, 0x6B, 0x4A, 0x2A)),
        TabletGlow = Paint.Solid(Color.FromArgb(0xB0, 0xFF, 0xF4, 0xD6)),
        TabletRule = Paint.Solid(Color.FromRgb(0xA8, 0x7E, 0x3E));

    /// <summary>
    /// Flat rectangular tablets joined edge to edge (6 Nov 2026, user: «registri tutti attaccati per chi ha il tablet»):
    /// aged cream paper with dark ink and the red initial, like the Strassburg labels. Pushed in, the paper is browned and
    /// the ink faded; drawn on, it is bright with a thin gilt rule inside. A thin brown seam parts one from the next.
    /// Returns the colour of the name.
    /// </summary>
    private static Color JoinedTablet(DrawingContext dc, Rect r, bool on)
    {
        double side = Math.Min(r.Width, r.Height);
        Paint.Image(dc, ThemeTextures.Card, r);
        // Darker edges, as old paper has
        double edge = Math.Max(1, side * 0.05);
        dc.DrawRectangle(null, new Pen(TabletEdge, edge), new Rect(r.X + edge / 2, r.Y + edge / 2, Math.Max(1, r.Width - edge), Math.Max(1, r.Height - edge)));
        if (on)
        {
            double inset = Math.Max(2, side * 0.07);
            var inner = new Rect(r.X + inset, r.Y + inset, Math.Max(1, r.Width - 2 * inset), Math.Max(1, r.Height - 2 * inset));
            dc.DrawRectangle(null, new Pen(TabletGlow, Math.Max(1, side * 0.05)), inner);
            dc.DrawRectangle(null, new Pen(TabletRule, Math.Max(1, side * 0.018)), inner);
        }
        else dc.DrawRectangle(TabletOff, null, r);
        dc.DrawRectangle(null, new Pen(TabletSeam, Math.Max(1, side * 0.02)), r);
        return on ? Color.FromRgb(0x1E, 0x15, 0x0E) : Color.FromRgb(0x2E, 0x22, 0x18);
    }

    private static void Modern(DrawingContext dc, Rect r, bool on)
    {
        double radius = r.Height * 0.18;
        Brush fill = on
            ? Paint.Linear(Color.FromRgb(0xE2, 0xBE, 0x72), Color.FromRgb(0xA9, 0x82, 0x3C), 90)
            : Paint.Linear(Color.FromRgb(0x34, 0x38, 0x3F), Color.FromRgb(0x26, 0x29, 0x2E), 90);
        var pen = new Pen(Solid(on ? Color.FromRgb(0xF3, 0xD9, 0x9C) : Color.FromRgb(0x45, 0x4A, 0x52)), Math.Max(1, r.Height * 0.025));
        Paint.Rounded(dc, fill, pen, r, radius, radius);
    }

    private static readonly string[] Reeds =
    [
        "tromp", "clairon", "bombard", "basson", "hautbois", "cromorne", "voix hum", "vox hum", "posaun", "fagott", "oboe",
        "regal", "dulcian", "schalm", "tromba", "clarin", "krumm", "cornopean", "tuba", "contrafag", "rankett", "zink",
        "chalumeau", "musette", "cor angl", "voce umana", "clarone",
    ];

    /// <summary>A reed stop by its name (Trompette, Posaune, Basson-Hautbois...), lettered in red on French consoles.</summary>
    public static bool IsReed(string name)
    {
        // The Dulciana is a soft flue stop; the reed is the Dulcian / Dulzian (28 Dec 2026, St Augustines: «Dulciana 8'» in red)
        string n = name.ToLowerInvariant().Replace("dulciana", "", StringComparison.Ordinal);
        return Reeds.Any(r => n.Contains(r, StringComparison.Ordinal));
    }
}

/// <summary>The lamp-lit porcelain knob of the Fourier console and the colour its name is written in by family.</summary>
internal static partial class StopPainter
{
    /// <summary>
    /// Porcelain face in an ebony ring and a gilded collar. Pulled (20 Nov 2026, user: «si accendono come lampadina») it keeps
    /// its size and lights up: warm glowing porcelain, a halo on the jamb, a bright collar; pushed in it is a shade dimmer.
    /// </summary>
    internal static void LampPorcelain(DrawingContext dc, Rect r, bool on)
    {
        var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        double radius = Math.Min(r.Width, r.Height) / 2, k = radius / 56;
        if (on) dc.DrawEllipse(Radial(Color.FromArgb(210, 255, 214, 120), Color.FromArgb(0, 255, 150, 40), 0.5, 0.5), null, c, radius, radius);
        dc.DrawEllipse(Solid(Color.FromArgb(200, 20, 12, 8)), null, c, 47 * k, 47 * k);
        dc.DrawEllipse(null, new Pen(Solid(on ? Color.FromRgb(250, 206, 110) : Color.FromRgb(176, 130, 52)), Math.Max(1, 3.2 * k)), c, 46 * k, 46 * k);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)60 : (byte)110, 0, 0, 0)), null, new Point(c.X + 2 * k, c.Y + 3 * k), 41 * k, 41 * k);
        dc.DrawEllipse(on ? Radial(Color.FromRgb(150, 104, 52), Color.FromRgb(40, 24, 10), 0.35, 0.3) : Radial(Color.FromRgb(86, 64, 50), Color.FromRgb(10, 6, 4), 0.35, 0.3),
            null, c, 41 * k, 41 * k);
        double face = 35 * k;
        var porcelain = on ? Radial(Color.FromRgb(255, 250, 214), Color.FromRgb(236, 170, 70), 0.5, 0.45) : Radial(Color.FromRgb(232, 228, 218), Color.FromRgb(150, 138, 118), 0.36, 0.3);
        dc.DrawEllipse(porcelain, new Pen(Solid(on ? Color.FromArgb(220, 255, 200, 110) : Color.FromArgb(160, 120, 100, 70)), Math.Max(0.8, k)), c, face, face);
        dc.DrawEllipse(Solid(Color.FromArgb(on ? (byte)110 : (byte)60, 255, 255, 255)), null, new Point(c.X - face * 0.3, c.Y - face * 0.45), face * 0.38, face * 0.2);
    }

    private static readonly string[] Flutes = ["flaut", "flute", "flöjt", "flote", "flöte", "bourdon", "gedakt", "gedackt", "bordone", "tibia", "melodia", "traversa"];
    private static readonly string[] Mutations = ["quint", "nasat", "nazard", "terz", "tierce", "sesqui", "cornet", "decim", "vigesim", "duodec", "mixtur", "cymbel", "scharf", "ripien", "sifflöt", "piccolo", "xv", "xix", "xxii", "xxvi", "xxix"];
    private static readonly string[] Couplers = ["union", "kopp", "coupl", "accopp", "tremol", "tremul"];

    /// <summary>The colour a stop's name is written in on the lamp porcelain, by family as on Italian consoles.</summary>
    public static Color FamilyInk(string name)
    {
        string n = name.ToLowerInvariant();
        if (Couplers.Any(w => n.Contains(w, StringComparison.Ordinal))) return Color.FromRgb(92, 36, 104);
        if (IsReed(name)) return Color.FromRgb(160, 22, 22);
        if (Flutes.Any(w => n.Contains(w, StringComparison.Ordinal))) return Color.FromRgb(24, 78, 40);
        if (Mutations.Any(w => n.Contains(w, StringComparison.Ordinal))) return Color.FromRgb(28, 52, 118);
        return Color.FromRgb(22, 18, 16);
    }
}
