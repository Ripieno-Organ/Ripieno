using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// The keyboards of the user's pictures (26 Oct 2026), seen from above, with the proportions and colours measured on them:
/// <see cref="KeyModel.Flat"/> white keys shaded grey at the back and flat black sharps on black;
/// <see cref="KeyModel.Fronted"/> ivory keys with red-brown fronts in an oak case with inlaid stars;
/// <see cref="KeyModel.Antique"/> warm old ivory with a lighter front strip, dark brown sharps, a walnut frame;
/// <see cref="KeyModel.Flame"/> Bureå's: ivory grey at the back, charcoal sharps, flame-red cheeks, mahogany slips.
/// </summary>
public sealed partial class KeyboardPainter
{
    /// <summary>Depth of a manual (name strip included) in naturals' widths, as in the picture of each model.</summary>
    public static double PhotoKeyLength(KeyboardTheme theme) =>
        theme.Model == KeyModel.Perspective ? PerspectiveLength(theme)
        : SpecialSet.Owning(theme.Sprites) is { } set ? set.Board + set.NaturalLength : PhotoKeyLength(theme.Model);

    private static double PhotoKeyLength(KeyModel model) => model switch
    {
        KeyModel.Flat => 4.1,
        KeyModel.Fronted => 3.4,
        KeyModel.Antique => 3.3,
        KeyModel.Flame => 3.9,
        KeyModel.Walnut => 3.6,
        _ => 3.4,
    };

    private void DrawManualPhoto(DrawingContext dc, ManualControl manual, Rect keys, double unit, double cheekBottom, string label)
    {
        var model = _theme.Model;
        Color natural = C(_theme.Naturals), sharp = C(_theme.Sharps), cheek = C(_theme.Cheeks);
        double board = unit * (model switch { KeyModel.Fronted => 0.45, KeyModel.Flame => 0.8, KeyModel.Walnut => 0.5, _ => 0.55 });
        // The fronts of the naturals (red-brown, or the pale face of the walnut model) and the dark line under them
        double fronts = model switch
        {
            KeyModel.Fronted => Math.Min(unit * 0.65, keys.Height * 0.22),
            KeyModel.Walnut => Math.Min(unit * 0.34, keys.Height * 0.11),
            _ => 0,
        };
        double under = model is KeyModel.Fronted or KeyModel.Walnut ? unit * 0.08 : 0;
        double keyTop = keys.Y + board, keyBottom = keys.Bottom - fronts - under, keyLength = keyBottom - keyTop;
        // The walnut blocks of the Gemini picture are as wide as the room the layout leaves them (a natural's width)
        double cheekWidth = unit * (model == KeyModel.Walnut ? 1.0 : 0.85);

        Piece(dc, new Look(FramePart, keys, unit, cheekBottom, 0, 0, label), dc =>
        {
            dc.DrawRectangle(new SolidColorBrush(model == KeyModel.Flat ? Color.FromRgb(0x08, 0x08, 0x08) : Color.FromRgb(0x14, 0x0A, 0x04)), null,
                new Rect(keys.X, keyTop, keys.Width, keys.Bottom - keyTop));
            foreach (double cx in new[] { keys.X - cheekWidth, keys.Right })
            {
                var cr = new Rect(cx, keys.Y - unit * 0.1, cheekWidth, cheekBottom - keys.Y + unit * 0.1);
                if (model == KeyModel.Walnut) WalnutCheek(dc, cr, keys.Bottom - under, cheek, unit, left: cx < keys.X);
                else DrawPhotoCheek(dc, model, cr, cheek, unit);
            }
            var strip = new Rect(keys.X, keys.Y, keys.Width, board);
            switch (model)
            {
                case KeyModel.Flat:
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x13)), null, strip);
                    DrawCentred(dc, label, strip, board * 0.6, Color.FromRgb(0x9A, 0x9A, 0x9A));
                    break;
                case KeyModel.Fronted:
                    // The oak strip behind the keys, lit, with the shadow of the manual above
                    dc.DrawRectangle(Paint.Stretched(ThemeTextures.WoodOf(Color.FromRgb(0x93, 0x7B, 0x3D))), null, strip);
                    dc.DrawRectangle(Gradient(Color.FromArgb(140, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)), null, new Rect(strip.X, strip.Y, strip.Width, strip.Height * 0.4));
                    DrawCentred(dc, label, strip, board * 0.62, Color.FromRgb(0x2A, 0x1A, 0x0C));
                    break;
                case KeyModel.Flame:
                    // Deep mahogany slip with its grain, as in the Bureå console
                    dc.DrawRectangle(Gradient(Color.FromRgb(0x52, 0x23, 0x1C), Color.FromRgb(0x4F, 0x09, 0x06)), null, strip);
                    dc.DrawRectangle(Gradient(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(120, 0, 0, 0)), null, new Rect(strip.X, strip.Bottom - board * 0.18, strip.Width, board * 0.18));
                    DrawCentred(dc, label, strip, board * 0.5, C(_theme.LabelColor));
                    break;
                case KeyModel.Walnut:
                    // Very dark walnut behind the keys (#23150D in the picture), its grain lengthwise, in the shade where it meets them
                    FillWood(dc, C(_theme.CentreWood), new RectangleGeometry(strip));
                    dc.DrawRectangle(Paint.Linear(new GradientStops
                    {
                        new(Color.FromArgb(30, 255, 230, 190), 0), new(Color.FromArgb(0, 255, 230, 190), 0.3), new(Color.FromArgb(0, 0, 0, 0), 0.55), new(Color.FromArgb(200, 0, 0, 0), 1),
                    }, 90), null, strip);
                    DrawCentred(dc, label, new Rect(strip.X, strip.Y, strip.Width, board * 0.85), board * 0.55, C(_theme.LabelColor));
                    break;
                default:
                    // The walnut rail with a dark groove along its lower edge
                    dc.DrawRectangle(Paint.Stretched(ThemeTextures.WoodOf(cheek)), null, strip);
                    dc.DrawRectangle(Gradient(Color.FromArgb(50, 255, 230, 190), Color.FromArgb(40, 0, 0, 0)), null, strip);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x25, 0x00, 0x00)), null, new Rect(strip.X, strip.Bottom - board * 0.22, strip.Width, board * 0.22));
                    DrawCentred(dc, label, new Rect(strip.X, strip.Y, strip.Width, board * 0.78), board * 0.55, Color.FromRgb(0xF0, 0xDD, 0xB0));
                    break;
            }
            if (fronts > 0)
                dc.DrawRectangle(new SolidColorBrush(model == KeyModel.Walnut ? Color.FromRgb(0x0D, 0x08, 0x04) : Color.FromRgb(0x2A, 0x2A, 0x28)), null, new Rect(keys.X, keys.Bottom - under, keys.Width, under));
        });

        int first = manual.FirstAccessibleMidiNote, last = first + manual.AccessibleKeyCount - 1;
        double line = Math.Max(0.8, unit * 0.06);
        double sharpWidth = unit * (model == KeyModel.Flat ? 0.52 : 0.56);
        double sharpLength = keyLength * (model switch { KeyModel.Flat => 0.6, KeyModel.Fronted => 0.62, KeyModel.Walnut => 0.6, _ => 0.52 });
        int index = 0;
        var sharps = new List<(double X, int Note)>();
        for (int note = first; note <= last; note++)
        {
            if (IsSharp(note)) { sharps.Add((keys.X + index * unit, note)); continue; }
            double x = keys.X + index * unit;
            int level = Level(Depth(manual, note));
            Piece(dc, new Look(KeyPart, keys, unit, 2, note, level, null), dc =>
                DrawPhotoNatural(dc, model, natural, new Rect(x + line / 2, keyTop, unit - line, keyLength), fronts, unit, level / (double)Levels));
            _keys.Add(new KeyHit(new Rect(x, keyTop, unit, keys.Bottom - keyTop), manual, note, false));
            index++;
        }
        foreach (var (x, note) in sharps)
        {
            int level = Level(Depth(manual, note));
            var body = new Rect(x - sharpWidth / 2, keyTop, sharpWidth, sharpLength);
            Piece(dc, new Look(SharpPart, keys, unit, 2, note, level, null), dc => DrawPhotoSharp(dc, model, sharp, body, unit, level / (double)Levels));
            _keys.Add(new KeyHit(body, manual, note, true));
        }
    }

    /// <summary>One natural as in the picture of its model; <paramref name="d"/> is how far it is pressed (0..1).</summary>
    private static void DrawPhotoNatural(DrawingContext dc, KeyModel model, Color natural, Rect top, double fronts, double unit, double d)
    {
        switch (model)
        {
            case KeyModel.Flat:
                // White in front, going grey towards the back as in the shade of the strip; pressed, the whole key is grey
                var flat = d > 0
                    ? (Brush)new SolidColorBrush(Mix(natural, Color.FromRgb(0x96, 0x97, 0x99), d))
                    : Paint.Linear(new GradientStops
                    {
                        new(Color.FromRgb(0x5D, 0x5A, 0x55), 0), new(Color.FromRgb(0x9B, 0x9C, 0xA0), 0.16), new(Color.FromRgb(0xB5, 0xB8, 0xBD), 0.32),
                        new(Color.FromRgb(0xC1, 0xC2, 0xC4), 0.48), new(Shade(natural, 0.98), 0.66), new(Lift(natural, 0.15), 1),
                    }, 90);
                dc.DrawRectangle(flat, null, top);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xAD, 0xAE, 0xB0)), null, new Rect(top.Right - Math.Max(0.6, unit * 0.03), top.Y, Math.Max(0.6, unit * 0.03), top.Height));
                break;

            case KeyModel.Flame:
            {
                // Bureå: cool grey at the back going to warm cream in front, a black lip on the front edge; pressed, the key
                // tips down at the front, the lip comes towards the player and the whole key is in the shade
                Color shade = Color.FromArgb((byte)(70 * d), 0, 0, 0);
                double lip = Math.Max(0.8, unit * 0.07), drop = unit * 0.12 * d;
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Color.FromRgb(0xCF, 0xD1, 0xCB), 0), new(Color.FromRgb(0xDC, 0xDD, 0xD7), 0.25), new(Color.FromRgb(0xE7, 0xD7, 0xC1), 0.6),
                    new(natural, 0.92), new(Lift(natural, 0.2), 1),
                }, 90), null, new Rect(top.X, top.Y, top.Width, top.Height - lip + drop));
                dc.DrawRectangle(new SolidColorBrush(shade), null, new Rect(top.X, top.Y, top.Width, top.Height - lip + drop));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0A, 0x08, 0x08)), null, new Rect(top.X, top.Bottom - lip + drop, top.Width, lip));
                break;
            }

            case KeyModel.Fronted:
            {
                // Ivory, a little greyer at the back; the red-brown front below. Pressed, the key tips down about its back
                // end: seen from the bench its front edge comes down towards the player and the rail under the keys hides
                // that much of the red front (29 Oct 2026: the front used to shrink from below, so the key seemed to rise)
                Color surface = Shade(natural, 1 - 0.12 * d);
                double drop = fronts * 0.5 * d;
                var surfaceRect = new Rect(top.X, top.Y, top.Width, top.Height + drop);
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Shade(surface, 0.82), 0), new(Shade(surface, 0.92), 0.3), new(surface, 0.7), new(Lift(surface, 0.12), 1),
                }, 90), null, surfaceRect);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(25 + 60 * d), 0, 0, 0)), null, surfaceRect);
                var front = new Rect(top.X, top.Bottom + drop, top.Width, fronts - drop);
                dc.DrawRectangle(Gradient(Color.FromRgb(0x5A, 0x1E, 0x08), Color.FromRgb(0x3A, 0x12, 0x03)), null, front);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 255, 220, 200)), null, new Rect(front.X, front.Y, front.Width, Math.Max(0.6, unit * 0.04)));
                break;
            }

            case KeyModel.Walnut:
            {
                // Seen from the bench (Gemini picture, 7 Dec 2026): the top in the shade of the strip at the back going to warm
                // ivory, a dark lip, the pale front face. Pressed, the key tips down about its back end: the top runs further
                // towards the player, the lip and the front face sink and slip under the rail below, the key goes into the
                // shade and the sides of its neighbours show beside it
                double lip = Math.Max(0.8, unit * 0.05), drop = (fronts + unit * 0.06) * 0.85 * d;
                Color surface = Shade(natural, 1 - 0.16 * d);
                var clip = Paint.Clip(dc, new Rect(top.X, top.Y, top.Width, top.Height + fronts));
                var surfaceRect = new Rect(top.X, top.Y, top.Width, top.Height - lip + drop);
                // measured down a key of the picture: nearly black where it leaves the board, cream after a third, the
                // rounded front edge catching the light
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Shade(surface, 0.2), 0), new(Shade(surface, 0.55), 0.1), new(Shade(surface, 0.77), 0.2), new(Shade(surface, 0.89), 0.36),
                    new(Shade(surface, 0.97), 0.56), new(Shade(surface, 0.99), 0.8), new(Lift(surface, 0.04), 0.95), new(Shade(surface, 0.92), 1),
                }, 90), null, surfaceRect);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x8E, 0x79, 0x5B)), null, new Rect(top.X, surfaceRect.Bottom, top.Width, lip));
                var face = new Rect(top.X, surfaceRect.Bottom + lip, top.Width, fronts);
                dc.DrawRectangle(Gradient(Shade(Color.FromRgb(0x9D, 0x8C, 0x6D), 1 - 0.25 * d), Shade(Color.FromRgb(0x7E, 0x6E, 0x52), 1 - 0.25 * d)), null, face);
                if (d > 0)
                {
                    double side = Math.Max(0.8, unit * 0.07);
                    var sideShade = new SolidColorBrush(Color.FromArgb((byte)(110 * d), 0x1A, 0x10, 0x04));
                    dc.DrawRectangle(sideShade, null, new Rect(top.X, top.Y, side, top.Height + fronts));
                    dc.DrawRectangle(sideShade, null, new Rect(top.Right - side, top.Y, side, top.Height + fronts));
                }
                Paint.Unclip(dc, clip);
                break;
            }

            default:
            {
                // Old ivory: in the shade at the back, warm in the middle, a pale strip at the front with a faint line above it.
                // Pressed, the front comes down towards the player and slips under the rail: the pale strip moves down and
                // is partly hidden (29 Oct 2026: the key only changed colour)
                Color surface = Shade(natural, 1 - 0.12 * d);
                double drop = unit * 0.3 * d;
                var clip = Paint.Clip(dc, top);
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Color.FromRgb(0x8A, 0x5C, 0x42), 0), new(Color.FromRgb(0xB0, 0x86, 0x5E), 0.3), new(surface, 0.45),
                    new(Lift(surface, 0.05), 0.78), new(Color.FromArgb(255, 0xCC, 0xA4, 0x5E), 0.8), new(Lift(surface, 0.55 - 0.2 * d), 0.83), new(Lift(surface, 0.7 - 0.2 * d), 1),
                }, 90), null, new Rect(top.X, top.Y, top.Width, top.Height + drop));
                Paint.Unclip(dc, clip);
                break;
            }
        }
        // The joint with the next key
        Color joint = model switch { KeyModel.Flat => Color.FromRgb(0xAD, 0xAE, 0xB0), KeyModel.Flame => Color.FromRgb(0x9C, 0x98, 0x90), KeyModel.Fronted => Color.FromRgb(0x47, 0x2E, 0x29), KeyModel.Walnut => Color.FromRgb(0x2A, 0x1E, 0x10), _ => Color.FromRgb(0x15, 0x00, 0x00) };
        double j = Math.Max(0.6, unit * 0.045);
        dc.DrawRectangle(new SolidColorBrush(joint), null, new Rect(top.Right - j / 2, top.Y, j, top.Height + fronts));
    }

    /// <summary>One sharp: flat black (Flat), black with its shadow on the ivory (Fronted), dark brown wood (Antique).</summary>
    private static void DrawPhotoSharp(DrawingContext dc, KeyModel model, Color sharp, Rect body, double unit, double d)
    {
        // Pressed, a sharp keeps its length (1 Nov 2026: it used to grow) and only gets lighter
        switch (model)
        {
            case KeyModel.Flat:
                dc.DrawRectangle(new SolidColorBrush(d > 0 ? Mix(sharp, Color.FromRgb(0x78, 0x78, 0x7A), d) : sharp), null, body);
                break;

            case KeyModel.Flame:
            {
                // Charcoal, lighter at the back where the light falls, darker edges, a soft shadow in front
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)), null, new Rect(body.X + unit * 0.04, body.Y, body.Width, body.Height + unit * 0.1));
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Lift(Color.FromRgb(0x3D, 0x3E, 0x45), 0.2 * d), 0), new(Lift(Color.FromRgb(0x2E, 0x2E, 0x32), 0.2 * d), 0.25),
                    new(Lift(Color.FromRgb(0x16, 0x14, 0x15), 0.2 * d), 0.6), new(Lift(Color.FromRgb(0x23, 0x1D, 0x19), 0.2 * d), 1),
                }, 90), null, body);
                double edge = Math.Max(0.6, body.Width * 0.12);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x1D)), null, new Rect(body.X, body.Y, edge, body.Height));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x1D)), null, new Rect(body.Right - edge, body.Y, edge, body.Height));
                break;
            }

            case KeyModel.Fronted:
            {
                // The warm shadow it throws on the ivory to its right and in front
                var shadow = new Rect(body.X + body.Width * 0.3, body.Y, body.Width * 1.25, body.Height + unit * 0.45);
                Paint.Rounded(dc, Paint.Radial(Color.FromArgb((byte)(110 - 60 * d), 0x6A, 0x40, 0x18), Color.FromArgb(0, 0x6A, 0x40, 0x18), 0.35, 0.6, 0.7, 0.6), null, shadow, unit * 0.3, unit * 0.3);
                Color c = Lift(sharp, 0.28 * d);
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Lift(c, 0.14), 0), new(Lift(c, 0.04), 0.3), new(c, 0.7), new(Shade(c, 0.6), 1),
                }, 0), null, body);
                dc.DrawRectangle(Gradient(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(40, 255, 255, 255)), null,
                    new Rect(body.X, body.Bottom - unit * 0.18, body.Width, unit * 0.18));
                break;
            }

            case KeyModel.Walnut:
            {
                // Glossy ebony seen from the bench: a long top catching a soft light, a glint where it turns down, then the dark
                // front. Pressed, it sinks towards the player and leaves a dark gap behind it; its shadow on the ivory shortens
                double drop = unit * 0.18 * d;
                var b = new Rect(body.X, body.Y + drop, body.Width, body.Height);
                if (drop > 0) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0A, 0x06, 0x02)), null, new Rect(body.X, body.Y, body.Width, drop));
                dc.DrawRectangle(Paint.Linear(Color.FromArgb((byte)(120 - 50 * d), 0x20, 0x14, 0x06), Color.FromArgb(0, 0x20, 0x14, 0x06), 90), null,
                    new Rect(b.X - unit * 0.03, b.Bottom - unit * 0.04, b.Width + unit * 0.12, unit * (0.3 - 0.15 * d)));
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 0x20, 0x14, 0x06)), null, new Rect(b.Right, b.Y + unit * 0.1, unit * 0.07, b.Height - unit * 0.1));
                // measured on the picture: dark where it leaves the board, lighter towards the player, a lit bevel, a short dark front
                Color c = Shade(sharp, 1 - 0.15 * d);
                var top = Paint.Linear(new GradientStops
                {
                    new(Shade(c, 0.6), 0), new(Shade(c, 1.05), 0.3), new(Lift(c, 0.08), 0.65), new(Lift(c, 0.12), 0.8), new(Lift(c, 0.2 - 0.1 * d), 0.88),
                    new(Shade(c, 0.85), 0.9), new(Shade(c, 0.7), 1),
                }, 90);
                double r = Math.Max(0.6, unit * 0.07);
                Paint.Rounded(dc, top, null, b, r, r);
                // The rounded edges along its sides, darker
                double edge = Math.Max(0.6, b.Width * 0.14);
                dc.DrawRectangle(Gradient(Color.FromArgb(120, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), horizontal: true), null, new Rect(b.X, b.Y, edge, b.Height));
                dc.DrawRectangle(Gradient(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(140, 0, 0, 0), horizontal: true), null, new Rect(b.Right - edge, b.Y, edge, b.Height));
                break;
            }

            default:
            {
                Color c = Lift(sharp, 0.25 * d);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), null, new Rect(body.X + unit * 0.05, body.Y, body.Width, body.Height + unit * 0.08));
                dc.DrawRectangle(Paint.Linear(new GradientStops
                {
                    new(Lift(c, 0.1), 0), new(c, 0.35), new(Shade(c, 0.8), 1),
                }, 0), null, body);
                Grain(dc, body, (int)(body.X * 13) & 0xFFFF, 5, 40);
                // The front, a lighter brown where the light falls on it
                dc.DrawRectangle(Gradient(Lift(c, 0.12), Shade(c, 0.9)), null, new Rect(body.X, body.Bottom - unit * 0.14, body.Width, unit * 0.14));
                break;
            }
        }
    }

    private static void DrawPhotoCheek(DrawingContext dc, KeyModel model, Rect r, Color cheek, double unit)
    {
        if (model == KeyModel.Flat)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x13)), null, r);
            return;
        }
        if (model == KeyModel.Flame) { FlameCheek(dc, r, unit); return; }
        dc.DrawRectangle(Paint.Stretched(ThemeTextures.WoodOf(cheek, vertical: true)), null, r);
        dc.DrawRectangle(Gradient(Color.FromArgb(60, 255, 235, 200), Color.FromArgb(50, 0, 0, 0), horizontal: true), null, r);
        if (model != KeyModel.Fronted) return;
        // Oak with a light edge and an inlaid four-pointed star: dark stringing, a pale heart
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, 0xD8, 0xB8, 0x8C)), null, new Rect(r.X, r.Y, Math.Max(1, r.Width * 0.08), r.Height));
        var c = new Point(r.X + r.Width / 2, r.Y + r.Height * 0.5);
        double s = Math.Min(r.Width * 0.32, r.Height * 0.2), inner = s * 0.3;
        var star = Polygon(new(c.X, c.Y - s), new(c.X + inner, c.Y - inner), new(c.X + s * 0.85, c.Y), new(c.X + inner, c.Y + inner),
            new(c.X, c.Y + s), new(c.X - inner, c.Y + inner), new(c.X - s * 0.85, c.Y), new(c.X - inner, c.Y - inner));
        dc.DrawGeometry(Gradient(Color.FromRgb(0xE8, 0xD6, 0xB0), Color.FromRgb(0xB8, 0x98, 0x68)), new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x22, 0x0C)), Math.Max(0.8, unit * 0.06)), star);
    }

    /// <summary>
    /// Bureå's cheek: book-matched flame veneer in orange-red whose figure makes a V pointing down, and at its foot a dark
    /// bronze-brown block with a light top edge (colours measured on the set's console background, 4 Nov 2026).
    /// </summary>
    private static void FlameCheek(DrawingContext dc, Rect r, double unit)
    {
        double blockHeight = Math.Min(r.Height * 0.35, unit * 1.1);
        var veneer = new Rect(r.X, r.Y, r.Width, r.Height - blockHeight);
        dc.DrawRectangle(Gradient(Color.FromRgb(0xB7, 0x47, 0x1B), Color.FromRgb(0x91, 0x35, 0x20)), null, veneer);
        // The V: streaks from both upper sides down to the middle, dark and light in turn
        var clip = Paint.Clip(dc, veneer);
        double step = Math.Max(2, veneer.Width * 0.16);
        for (int i = -6; i < 14; i++)
        {
            double y = veneer.Y + i * step;
            bool dark = i % 2 == 0;
            var pen = new Pen(new SolidColorBrush(dark ? Color.FromArgb(150, 0x63, 0x1F, 0x01) : Color.FromArgb(90, 0xE0, 0x70, 0x30)), step * (dark ? 0.55 : 0.35));
            dc.DrawGeometry(null, pen, Paint.Path(filled: false, closed: false, new Point(veneer.X - veneer.Width * 0.1, y),
                new Point(veneer.X + veneer.Width / 2, y + veneer.Width * 0.9), new Point(veneer.Right + veneer.Width * 0.1, y)));
        }
        Paint.Unclip(dc, clip);
        dc.DrawRectangle(Gradient(Color.FromArgb(50, 255, 220, 180), Color.FromArgb(60, 0, 0, 0), horizontal: true), null, veneer);
        // The bronze block at the foot
        var block = new Rect(r.X, veneer.Bottom, r.Width, blockHeight);
        dc.DrawRectangle(Gradient(Color.FromRgb(0x4B, 0x35, 0x1B), Color.FromRgb(0x30, 0x22, 0x13)), null, block);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xCB, 0x97, 0x71)), null, new Rect(block.X, block.Y, block.Width, Math.Max(0.8, unit * 0.06)));
    }

    /// <summary>
    /// The walnut block at each end of a manual, as in the Gemini picture (measured 7 Dec 2026): its top face runs beside the
    /// keys, nearly black at the back in the shade of the manual above and lighter towards the player (#1B130B to #5C3F2B), a
    /// lit edge where it turns down level with the keys' fronts, then its front face, dark, down to the foot of the slip; a
    /// black joint against the keys.
    /// </summary>
    private static void WalnutCheek(DrawingContext dc, Rect r, double edgeY, Color cheek, double unit, bool left)
    {
        edgeY = Math.Clamp(edgeY, r.Y + r.Height * 0.3, r.Bottom - Math.Max(2, unit * 0.2));
        var topFace = new Rect(r.X, r.Y, r.Width, edgeY - r.Y);
        var frontFace = new Rect(r.X, edgeY, r.Width, r.Bottom - edgeY);
        FillWood(dc, cheek, new RectangleGeometry(topFace), vertical: true);
        dc.DrawRectangle(Paint.Linear(new GradientStops
        {
            new(Color.FromArgb(215, 0x0E, 0x08, 0x03), 0), new(Color.FromArgb(150, 0x0E, 0x08, 0x03), 0.25), new(Color.FromArgb(70, 0x0E, 0x08, 0x03), 0.6),
            new(Color.FromArgb(0, 0x0E, 0x08, 0x03), 0.92), new(Color.FromArgb(30, 255, 225, 180), 1),
        }, 90), null, topFace);
        FillWood(dc, Shade(cheek, 0.55), new RectangleGeometry(frontFace), vertical: false);
        dc.DrawRectangle(Gradient(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(90, 0, 0, 0)), null, frontFace);
        // the lit edge between the faces
        double edge = Math.Max(1, unit * 0.07);
        dc.DrawRectangle(Gradient(Color.FromRgb(0x7A, 0x63, 0x50), Color.FromRgb(0x4A, 0x36, 0x26)), null, new Rect(r.X, edgeY - edge, r.Width, edge));
        // the side of the block lit from the left: a lighter streak on its outer edge on the left, a darker one on the right
        double side = Math.Max(0.8, r.Width * 0.1);
        dc.DrawRectangle(Gradient(Color.FromArgb(left ? (byte)40 : (byte)0, 255, 230, 190), Color.FromArgb(left ? (byte)0 : (byte)80, 0, 0, 0), horizontal: true), null,
            left ? new Rect(r.X, r.Y, side, r.Height) : new Rect(r.Right - side, r.Y, side, r.Height));
        // the black joint against the keys
        double joint = Math.Max(1, unit * 0.06);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0A, 0x06, 0x02)), null, new Rect(left ? r.Right - joint : r.X, r.Y, joint, r.Height));
    }

    /// <summary>The grain of the wood: thin lengthwise streaks, darker and lighter, always the same for the same seed.</summary>
    private static void Grain(DrawingContext dc, Rect r, int seed, int lines, int maxAlpha)
    {
        if (r.Width < 3 || r.Height < 6) return;
        var random = new Random(seed);
        for (int i = 0; i < lines; i++)
        {
            double x = r.X + r.Width * (0.1 + 0.8 * random.NextDouble());
            double y0 = r.Y + r.Height * random.NextDouble() * 0.6;
            double y1 = Math.Min(r.Bottom - 1, y0 + r.Height * (0.2 + 0.6 * random.NextDouble()));
            bool dark = random.Next(3) != 0;
            byte alpha = (byte)(maxAlpha * (0.35 + 0.65 * random.NextDouble()));
            var brush = new SolidColorBrush(dark ? Color.FromArgb(alpha, 20, 8, 0) : Color.FromArgb((byte)(alpha / 2), 255, 230, 190));
            var pen = new Pen(brush, Math.Max(0.5, r.Width * (0.012 + 0.03 * random.NextDouble())));
            dc.DrawLine(pen, new Point(x, y0), new Point(x + r.Width * (random.NextDouble() - 0.5) * 0.06, y1));
        }
    }

    private static Geometry Polygon(params Point[] points) => Paint.Path(filled: true, closed: true, points);
}
