using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// The pedalboards of the user's pictures (<see cref="PedalboardTheme"/>), seen from above: every pedal a wooden bar
/// at an equal pitch, a wider gap at E-F and B-C, the sharps told by a black cap at the far end with a metal band
/// where it ends; the bars lit from the left and in the shade of the back rail. Measured on the pictures: bars take
/// 0.62 of the pitch, the gap at E-F is 0.45 of it.
/// </summary>
public sealed partial class KeyboardPainter
{
    // (the share of the pitch a bar takes is the theme's PedalboardTheme.Bar)
    private const double PedalOctaveGap = 0.45;

    // The radiating pedalboard of the picture: its pedals are 0.86 as wide apart (measured on the user's overlay of the picture, 28 Oct 2026) at the front as at the back,
    // and the front rail rises in the middle by this share of the pedals' length
    private const double RadialFront = 0.86, RadialArc = 0.1;

    private PedalboardTheme? _pedals;

    /// <summary>A pedalboard chosen apart from the keyboards; null = the keyboard theme's own.</summary>
    public PedalboardTheme? Pedals { get => _pedals; set => _pedals = value; }

    /// <summary>The pedalboard seen from above, the one chosen (the first one when none is); <paramref name="label"/> is written on its back rail.</summary>
    public void DrawPedalboard(DrawingContext dc, ManualControl pedal, Rect area, string label = "")
    {
        if (_pedals?.PerspectivePedals != null && DrawPedalboardPerspective(dc, pedal, area)) return;
        var theme = _pedals ?? PedalboardTheme.BuiltIn[0];
        if (SpecialSet.Owning(theme.Sprites) is { } set)
        {
            DrawPedalboardSprites(dc, set, pedal, area);
            return;
        }
        DrawPedalboardPhoto(dc, pedal, area, theme);
        // The rail along the back is a seventh of the height (of the pedalboard as drawn, not of a taller room)
        double rail = Math.Min(area.Height, area.Width * theme.Aspect) * 0.07;
        if (label.Length > 0 && rail >= 9)
            Piece(dc, new Look(LabelPart, area, 0, 0, 0, 0, label), dc =>
                DrawCentred(dc, label, new Rect(area.X, area.Y, area.Width, rail), Math.Min(rail * 0.8, 18), Color.FromArgb(225, 0xF0, 0xE4, 0xC8)));
    }

    /// <summary>Where each pedal stands across the pedalboard, in pitches from the left edge, and the whole width.</summary>
    internal static (double[] Centres, double Width) PedalSlots(int first, int last, double gap = PedalOctaveGap)
    {
        var centres = new double[last - first + 1];
        double x = 0.5;
        for (int note = first; note <= last; note++)
        {
            if (note > first && note % 12 is 0 or 5) x += gap;
            centres[note - first] = x;
            x += 1;
        }
        return (centres, x - 0.5);
    }

    private void DrawPedalboardPhoto(DrawingContext dc, ManualControl pedal, Rect room, PedalboardTheme t)
    {
        // The pedalboard keeps the proportions of its card (6 Dec 2026, user: in the themed console the sharps came out very
        // long, stretched to the console's tall room): drawn at the top of a taller room, the floor goes on under the pedals' ends
        var area = room.Height > room.Width * t.Aspect ? new Rect(room.X, room.Y, room.Width, room.Width * t.Aspect) : room;
        int first = pedal.FirstAccessibleMidiNote, last = first + pedal.AccessibleKeyCount - 1;
        if (last < first || area.Width < 10 || area.Height < 10) return;

        // The frame as in the pictures: shares of the height (rails) and of the width (sides)
        // (concave: a deep back rail and a front rail as a block, top face and front face, as in the Gemini picture)
        bool bowed = t.Frame == PedalFrame.Framed && t.Bow > 0;
        double back = area.Height * (bowed ? 0.15 : t.Frame switch { PedalFrame.Dark => 0.05, PedalFrame.Framed => 0.07, PedalFrame.Radial => 0.14, _ => 0.13 });
        double front = area.Height * (bowed ? 0.27 : t.Frame switch { PedalFrame.Framed => 0.06, PedalFrame.Radial => 0.12, _ => 0 });
        double side = area.Width * (t.Frame switch { PedalFrame.Dark => 0.0, PedalFrame.Framed => 0.018, PedalFrame.Radial => 0.06, _ => 0.045 });
        var board = new Rect(area.X + side, area.Y + back, area.Width - 2 * side, area.Height - back - front);
        Piece(dc, new Look(FramePart, room, 0, 0, 0, 0, null), dc =>
        {
            if (room.Bottom > area.Bottom) dc.DrawRectangle(new SolidColorBrush(Hex(t.Floor)), null, new Rect(room.X, area.Bottom, room.Width, room.Bottom - area.Bottom));
            DrawPedalFrame(dc, area, board, t);
        });

        var (centres, width) = PedalSlots(first, last);
        double pitch = board.Width / (width + 0.3), left = board.X + pitch * 0.15, bar = pitch * t.Bar;
        for (int note = first; note <= last; note++)
        {
            bool sharp = IsSharp(note);
            double cx = left + centres[note - first] * pitch;
            int level = Level(Depth(pedal, note));
            Piece(dc, new Look(sharp ? SharpPart : KeyPart, area, 0, 1, note, level, null), dc =>
            {
                if (t.Frame != PedalFrame.Radial)
                {
                    DrawPhotoPedal(dc, t, BowedSlot(board, cx, t.Bow), cx, bar, sharp, level / (double)Levels, note * 7 + 3);
                    return;
                }
                // A radiating pedal: as long as the arc of the front rail lets it, turned about its back end towards the middle
                var (frontX, end) = RadialEnd(board, cx);
                double angle = -Math.Atan2(frontX - cx, end - board.Y) * 180 / Math.PI;
                var turned = Paint.Rotate(dc, angle, cx, board.Y);
                DrawPhotoPedal(dc, t, new Rect(board.X, board.Y, board.Width, end - board.Y), cx, bar, sharp, level / (double)Levels, note * 7 + 3);
                Paint.Unclip(dc, turned);
            });
            var slot = t.Frame == PedalFrame.Radial ? board : BowedSlot(board, cx, t.Bow);
            _keys.Add(new KeyHit(new Rect(cx - pitch / 2, slot.Y, pitch, slot.Height), pedal, note, sharp));
        }
    }

    /// <summary>
    /// The room of the pedal standing at <paramref name="x"/> on a concave pedalboard (<see cref="PedalboardTheme.Bow"/>):
    /// as long as the board less the bow, lower the nearer it stands to the middle.
    /// </summary>
    private static Rect BowedSlot(Rect board, double x, double bow)
    {
        if (bow <= 0) return board;
        double u = (x - (board.X + board.Width / 2)) / (board.Width / 2), b = board.Height * bow;
        return new Rect(board.X, board.Y + b * (1 - u * u), board.Width, board.Height - b);
    }

    /// <summary>Where a radiating pedal standing at <paramref name="x"/> at the back ends: nearer the middle, and shorter in the middle where the front rail rises.</summary>
    private static (double X, double Y) RadialEnd(Rect board, double x)
    {
        double mid = board.X + board.Width / 2, u = (x - mid) / (board.Width / 2);
        return (mid + (x - mid) * RadialFront, board.Bottom - board.Height * RadialArc * (1 - u * u));
    }

    /// <summary>Floor, back rail, sides and front rail (or the brackets).</summary>
    private static void DrawPedalFrame(DrawingContext dc, Rect area, Rect board, PedalboardTheme t)
    {
        Color floor = Hex(t.Floor), wood = Hex(t.FrameWood);
        // The floor: plain, darker under the back rail; under a radiating pedalboard only between its brackets, which close in towards the front
        if (t.Frame == PedalFrame.Radial)
        {
            double l = RadialEnd(board, board.X).X, r = 2 * (board.X + board.Width / 2) - l;
            var under = Paint.Path(filled: true, closed: true, new Point(board.X, board.Y), new Point(board.Right, board.Y), new Point(r, area.Bottom), new Point(l, area.Bottom));
            dc.DrawGeometry(Gradient(Shade(floor, 0.6), floor), null, under);
        }
        else
            dc.DrawRectangle(Gradient(Shade(floor, 0.6), floor), null, new Rect(area.X, board.Y, area.Width, area.Bottom - board.Y));

        var rail = new Rect(area.X, area.Y, area.Width, board.Y - area.Y);
        switch (t.Frame)
        {
            case PedalFrame.Dark:
                dc.DrawRectangle(new SolidColorBrush(wood), null, rail);
                break;

            case PedalFrame.Framed:
                // Back rail: lit top edge, the wood, then its shadow on the floor; sometimes cut in an arc below
                Geometry railShape = new RectangleGeometry(rail);
                if (t.CurvedRail)
                {
                    railShape = Paint.Shape(rail.TopLeft, filled: true, closed: true, c =>
                    {
                        c.LineTo(rail.TopRight);
                        c.LineTo(new Point(rail.Right, rail.Bottom + rail.Height * 0.25));
                        c.QuadTo(new Point(rail.X + rail.Width / 2, rail.Bottom - rail.Height * 0.55), new Point(rail.X, rail.Bottom + rail.Height * 0.25));
                    });
                }
                // Concave: the lower edge sinks in the middle as the pedals' ends do
                double bow = board.Height * t.Bow;
                if (bow > 0)
                    railShape = Paint.Shape(rail.TopLeft, filled: true, closed: true, c =>
                    {
                        c.LineTo(rail.TopRight);
                        c.LineTo(rail.BottomRight);
                        c.QuadTo(new Point(rail.X + rail.Width / 2, rail.Bottom + 2 * bow), rail.BottomLeft);
                    });
                if (bow > 0)
                {
                    // The Gemini picture: a very dark walnut rail (#1B150C), its lower edge caught by the light, a black gap
                    // under it where the pedals go in
                    FillWood(dc, Shade(wood, 0.42), railShape);
                    var lowerEdge = Paint.Shape(rail.BottomLeft, filled: false, closed: false, c =>
                        c.QuadTo(new Point(rail.X + rail.Width / 2, rail.Bottom + 2 * bow), rail.BottomRight));
                    double lit = Math.Max(1, rail.Height * 0.05);
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(170, 0x6A, 0x58, 0x44)), lit), lowerEdge);
                    dc.DrawRectangle(Paint.Linear(new GradientStops
                    {
                        new(Color.FromArgb(240, 4, 2, 0), 0), new(Color.FromArgb(200, 4, 2, 0), 0.5), new(Color.FromArgb(0, 4, 2, 0), 1),
                    }, 90), null, new Rect(board.X, board.Y, board.Width, board.Height * 0.12 + bow));
                }
                else
                {
                    FillWood(dc, wood, railShape);
                    var clip = Paint.Clip(dc, railShape);
                    dc.DrawRectangle(Paint.Linear(new GradientStops
                    {
                        new(Color.FromArgb(150, 255, 236, 200), 0), new(Color.FromArgb(0, 255, 236, 200), 0.25),
                        new(Color.FromArgb(0, 0, 0, 0), 0.7), new(Color.FromArgb(120, 0, 0, 0), 1),
                    }, 90), null, new Rect(rail.X, rail.Y, rail.Width, rail.Height * 1.3));
                    Paint.Unclip(dc, clip);
                    dc.DrawRectangle(Paint.Linear(Color.FromArgb(150, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90), null,
                        new Rect(board.X, board.Y, board.Width, board.Height * 0.06));
                }
                // Side boards and front rail, each with a line of light on its inner edge
                double side = board.X - area.X;
                foreach (var r in new[] { new Rect(area.X, board.Y, side, area.Bottom - board.Y), new Rect(board.Right, board.Y, side, area.Bottom - board.Y) })
                {
                    FillWood(dc, wood, new RectangleGeometry(r), vertical: true);
                    dc.DrawRectangle(Gradient(Color.FromArgb(50, 255, 236, 200), Color.FromArgb(70, 0, 0, 0), horizontal: true), null, r);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), null, new Rect(r.X == area.X ? r.Right - side * 0.2 : r.X, r.Y, side * 0.2, r.Height));
                }
                var frontRail = new Rect(area.X, board.Bottom, area.Width, area.Bottom - board.Bottom);
                if (bow > 0)
                {
                    // Its top edge an arc: up at the sides where the pedals end sooner, down in the middle
                    var arc = new Rect(area.X, board.Bottom - bow, area.Width, area.Bottom - board.Bottom + bow);
                    var arcShape = Paint.Shape(new Point(arc.X, arc.Y), filled: true, closed: true, c =>
                    {
                        c.QuadTo(new Point(arc.X + arc.Width / 2, board.Bottom + bow), new Point(arc.Right, arc.Y));
                        c.LineTo(arc.BottomRight);
                        c.LineTo(arc.BottomLeft);
                    });
                    // A block as in the Gemini picture: its top face (#4A3623 to #57402A), a lit edge (#6D5844) where it
                    // turns down, its dark front face (#251C11); both edges follow the arc of the pedals' ends
                    FillWood(dc, wood, arcShape);
                    var arcClip = Paint.Clip(dc, arcShape);
                    dc.DrawRectangle(Paint.Linear(new GradientStops
                    {
                        new(Color.FromArgb(120, 0, 0, 0), 0), new(Color.FromArgb(0, 0, 0, 0), 0.25), new(Color.FromArgb(25, 255, 236, 200), 0.45),
                    }, 90), null, arc);
                    double faceTop = (area.Bottom - board.Bottom) * 0.42;
                    var frontFace = Paint.Shape(new Point(arc.X, arc.Y + faceTop), filled: true, closed: true, c =>
                    {
                        c.QuadTo(new Point(arc.X + arc.Width / 2, board.Bottom + bow + faceTop), new Point(arc.Right, arc.Y + faceTop));
                        c.LineTo(new Point(arc.Right, area.Bottom + faceTop));
                        c.LineTo(new Point(arc.X, area.Bottom + faceTop));
                    });
                    dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(185, 0x14, 0x0E, 0x08)), null, frontFace);
                    var faceEdge = Paint.Shape(new Point(arc.X, arc.Y + faceTop), filled: false, closed: false, c =>
                        c.QuadTo(new Point(arc.X + arc.Width / 2, board.Bottom + bow + faceTop), new Point(arc.Right, arc.Y + faceTop)));
                    double edgeWidth = Math.Max(1, frontRail.Height * 0.035);
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(210, 0x6D, 0x58, 0x44)), edgeWidth), faceEdge);
                    Paint.Unclip(dc, arcClip);
                    // the black gap where the pedals' ends go under it
                    var nose = Paint.Shape(new Point(arc.X, arc.Y), filled: false, closed: false, c =>
                        c.QuadTo(new Point(arc.X + arc.Width / 2, board.Bottom + bow), new Point(arc.Right, arc.Y)));
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(200, 8, 4, 0)), Math.Max(1, frontRail.Height * 0.05)), nose);
                    break;
                }
                FillWood(dc, Shade(wood, 0.92), new RectangleGeometry(frontRail));
                dc.DrawRectangle(Gradient(Color.FromArgb(110, 255, 236, 200), Color.FromArgb(40, 0, 0, 0)), null, frontRail);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), null, new Rect(frontRail.X, frontRail.Y, frontRail.Width, Math.Max(1, frontRail.Height * 0.12)));
                break;

            case PedalFrame.Radial:
                DrawRadialFrame(dc, area, board, rail, t);
                break;

            default:
                // Light back rail with a moulding: a lit nose, a dark groove, the face, the shadow on the floor
                FillWood(dc, wood, new RectangleGeometry(rail));
                dc.DrawRectangle(Gradient(Color.FromArgb(60, 255, 250, 240), Color.FromArgb(0, 255, 250, 240)), null, new Rect(rail.X, rail.Y, rail.Width, rail.Height * 0.45));
                dc.DrawRectangle(new SolidColorBrush(Shade(wood, 0.62)), null, new Rect(rail.X, rail.Y + rail.Height * 0.45, rail.Width, Math.Max(1, rail.Height * 0.05)));
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(80, 0xB0, 0x60, 0x38)), null, new Rect(rail.X, rail.Y + rail.Height * 0.5, rail.Width, rail.Height * 0.5));
                dc.DrawRectangle(Paint.Linear(Color.FromArgb(170, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90), null,
                    new Rect(board.X, board.Y, board.Width, board.Height * 0.12));
                // The brackets: straight on the inside, the outside swelling out in a curve towards the floor; beyond them the pale wood
                double w = board.X - area.X;
                Color bracket = Hex(t.Brackets);
                foreach (var outside in new[] { new Rect(area.X, board.Y, w, area.Bottom - board.Y), new Rect(board.Right, board.Y, w, area.Bottom - board.Y) })
                    dc.DrawRectangle(Gradient(wood, Shade(wood, 0.9)), null, outside);
                foreach (int s in new[] { -1, 1 })
                {
                    double inner = s < 0 ? board.X : board.Right, outer = s < 0 ? area.X : area.Right;
                    // A narrow post under the rail, a small step, then the outside curving out to the floor
                    double post = inner + s * w * 0.62, h = area.Bottom - board.Y;
                    var g = Paint.Shape(new Point(inner, board.Y), filled: true, closed: true, c =>
                    {
                        c.LineTo(new Point(post, board.Y));
                        c.LineTo(new Point(post, board.Y + h * 0.32));
                        c.LineTo(new Point(post + s * w * 0.1, board.Y + h * 0.36));
                        c.QuadTo(new Point(post + s * w * 0.1, area.Bottom - h * 0.08), new Point(outer, area.Bottom));
                        c.LineTo(new Point(inner, area.Bottom));
                    });
                    dc.DrawGeometry(Gradient(s < 0 ? Lift(bracket, 0.12) : Shade(bracket, 0.8), s < 0 ? Shade(bracket, 0.8) : Lift(bracket, 0.05), horizontal: true),
                        new Pen(new SolidColorBrush(Shade(bracket, 0.55)), Math.Max(0.8, w * 0.04)), g);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), null, new Rect(s < 0 ? inner - w * 0.08 : inner, board.Y, w * 0.08, board.Height));
                }
                break;
        }
    }

    /// <summary>
    /// The frame of the radiating pedalboard: a deep back rail lit along its top, side brackets whose inner edge follows the
    /// outer pedals and whose outer edge sweeps in towards the front, and a front rail whose top edge is an arc.
    /// </summary>
    private static void DrawRadialFrame(DrawingContext dc, Rect area, Rect board, Rect rail, PedalboardTheme t)
    {
        Color wood = Hex(t.FrameWood), bracket = Hex(t.Brackets);
        var edgePen = new Pen(new SolidColorBrush(Shade(wood, 0.5)), Math.Max(0.8, area.Width * 0.002));
        double mid = board.X + board.Width / 2, w = board.X - area.X;

        // Brackets first: the rails lie over their ends
        foreach (int s in new[] { -1, 1 })
        {
            double innerTop = s < 0 ? board.X : board.Right, outerTop = s < 0 ? area.X : area.Right;
            var (innerBottom, _) = RadialEnd(board, innerTop);
            double foot = board.Bottom + (area.Bottom - board.Bottom) * 0.3;
            var g = Paint.Shape(new Point(innerTop, rail.Bottom), filled: true, closed: true, c =>
            {
                c.LineTo(new Point(outerTop, rail.Bottom));
                // The outside sweeps in, then turns out a little into the foot under the front rail
                c.CubicTo(new Point(outerTop, board.Y + board.Height * 0.45), new Point(innerBottom + s * w * 0.2, board.Y + board.Height * 0.6),
                    new Point(innerBottom + s * w * 0.3, board.Bottom - board.Height * 0.05));
                c.QuadTo(new Point(innerBottom + s * w * 0.32, foot), new Point(innerBottom + s * w * 0.55, foot));
                c.LineTo(new Point(innerBottom, foot));
            });
            FillWood(dc, bracket, g, vertical: true, edgePen);
            var clip = Paint.Clip(dc, g);
            dc.DrawRectangle(Gradient(s < 0 ? Color.FromArgb(70, 255, 240, 210) : Color.FromArgb(60, 0, 0, 0),
                s < 0 ? Color.FromArgb(50, 0, 0, 0) : Color.FromArgb(40, 255, 240, 210), horizontal: true), null, new Rect(area.X, board.Y, area.Width, area.Bottom - board.Y));
            Paint.Unclip(dc, clip);
        }

        // Back rail, its top edge hollowed in the middle: lit along its top, the shade it casts over the back of the pedals
        var railShape = Paint.Shape(rail.TopLeft, filled: true, closed: true, c =>
        {
            c.QuadTo(new Point(mid, rail.Y + rail.Height * 0.6), rail.TopRight);
            c.LineTo(rail.BottomRight);
            c.LineTo(rail.BottomLeft);
        });
        FillWood(dc, wood, railShape, pen: edgePen);
        var railClip = Paint.Clip(dc, railShape);
        dc.DrawRectangle(Paint.Linear(new GradientStops
        {
            new(Color.FromArgb(110, 255, 248, 230), 0), new(Color.FromArgb(0, 255, 248, 230), 0.4), new(Color.FromArgb(0, 0, 0, 0), 0.75), new(Color.FromArgb(90, 0, 0, 0), 1),
        }, 90), null, rail);
        Paint.Unclip(dc, railClip);
        dc.DrawRectangle(Paint.Linear(Color.FromArgb(140, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90), null,
            new Rect(board.X, board.Y, board.Width, board.Height * 0.05));

        // Front rail, its top an arc that rises in the middle as the pedals' ends do
        var (left, _) = RadialEnd(board, board.X);
        double right = 2 * mid - left, lip = board.Height * 0.02;
        var front = Paint.Shape(new Point(left - w * 0.5, board.Bottom + lip), filled: true, closed: true, c =>
        {
            c.QuadTo(new Point(mid, board.Bottom - board.Height * RadialArc * 2 + lip), new Point(right + w * 0.5, board.Bottom + lip));
            c.LineTo(new Point(right + w * 0.5, area.Bottom));
            c.LineTo(new Point(left - w * 0.5, area.Bottom));
        });
        FillWood(dc, Shade(wood, 0.9), front, pen: edgePen);
        var frontClip = Paint.Clip(dc, front);
        dc.DrawRectangle(Paint.Linear(new GradientStops
        {
            new(Color.FromArgb(120, 255, 248, 230), 0), new(Color.FromArgb(0, 255, 248, 230), 0.35), new(Color.FromArgb(50, 0, 0, 0), 1),
        }, 90), null, new Rect(area.X, board.Bottom - board.Height * RadialArc, area.Width, area.Bottom - board.Bottom + board.Height * RadialArc));
        Paint.Unclip(dc, frontClip);
    }

    /// <summary>One pedal: the bar lit from the left, darker at the back; a sharp has its black cap at the back, ending in a metal band.</summary>
    private static void DrawPhotoPedal(DrawingContext dc, PedalboardTheme t, Rect board, double cx, double bar, bool sharp, double d, int seed)
    {
        Color hi = Hex(t.Highlight), wood = Hex(t.Wood), edge = Hex(t.Edge);
        if (sharp)
        {
            // The sharp's own bar is darker wood all along: the same light across it, a step lower
            var dark = Hex(t.SharpWood);
            hi = Lift(dark, 0.3);
            wood = dark;
            edge = Shade(dark, 0.7);
        }
        // Pressed, a pedal gets lighter (1 Nov 2026: it used to darken)
        hi = Lift(hi, 0.22 * d); wood = Lift(wood, 0.22 * d); edge = Lift(edge, 0.22 * d);
        double k = 1;
        // A pedal is hinged at the bench end and goes down at the far end, the end of the sharps' caps: pressed, that end
        // sinks away from the back rail (29 Oct 2026: the nose at the bench end used to move, the wrong end)
        double sink = board.Height * 0.03 * d;
        // Naturals start a little behind the sharps' caps, which run under the back rail
        double top = board.Y + (sharp ? 0 : board.Height * t.NaturalStart) + sink;
        double bottom = board.Bottom - board.Height * 0.012;
        var r = new Rect(cx - bar / 2, top, bar, bottom - top);

        // Its shadow on the floor, to the right (the light comes from the left)
        dc.DrawRectangle(Paint.Linear(Color.FromArgb((byte)(140 - 60 * d), 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 0), null,
            new Rect(r.Right - bar * 0.05, r.Y + bar * 0.2, bar * 0.35, r.Height));

        var body = Paint.Linear(new GradientStops
        {
            new(Shade(edge, k), 0), new(Shade(Mix(edge, hi, 0.7), k), 0.12), new(Shade(hi, k), 0.26), new(Shade(Mix(hi, wood, 0.6), k), 0.45),
            new(Shade(wood, k), 0.68), new(Shade(Mix(wood, edge, 0.6), k), 0.86), new(Shade(Shade(edge, 0.8), k), 1),
        }, 0);
        Paint.Rounded(dc, body, new Pen(new SolidColorBrush(Shade(edge, 0.5 * k)), Math.Max(0.5, bar * 0.03)), r, bar * 0.12, bar * 0.12);
        var pedalClip = Paint.ClipRounded(dc, r, bar * 0.12);
        Grain(dc, r, seed, 7, 42);
        // The shade of the back rail, fading towards the player; a little darker again at the front
        dc.DrawRectangle(Paint.Linear(new GradientStops
        {
            // The darker the back, the further the shade reaches towards the player
            new(Color.FromArgb((byte)(255 * t.BackShade), 20, 8, 0), 0), new(Color.FromArgb(0, 20, 8, 0), 0.45 + 0.45 * t.BackShade),
            new(Color.FromArgb(0, 20, 8, 0), 0.92), new(Color.FromArgb(45, 20, 8, 0), 1),
        }, 90), null, r);
        Paint.Unclip(dc, pedalClip);

        if (!sharp)
        {
            if (t.Tips is { } tips)
            {
                // A pale square tip on the far end, a little wider than the bar
                Color tip = Hex(tips);
                var tr = new Rect(r.X - bar * 0.06, r.Y, bar * 1.12, bar * 0.6);
                dc.DrawRectangle(Gradient(Lift(tip, 0.2), Shade(tip, 0.75)), null, tr);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), null, new Rect(tr.X, tr.Bottom - Math.Max(0.6, bar * 0.06), tr.Width, Math.Max(0.6, bar * 0.06)));
            }
            else
            {
                // The end of the bar under the rail, in the dark
                Paint.Rounded(dc, Gradient(Color.FromArgb(150, 10, 4, 0), Color.FromArgb(0, 10, 4, 0)), null,
                    new Rect(r.X, r.Y, r.Width, bar * 0.9), bar * 0.12, bar * 0.12);
            }
            return;
        }

        // The cap: black, rounded at the back, a grey streak of light along its left side
        Color cap = Lift(Hex(t.Cap), 0.25 * d);
        double capWidth = bar * 1.04, capEnd = board.Y + board.Height * t.CapEnd;
        var capRect = new Rect(cx - capWidth / 2, board.Y - board.Height * 0.005 + sink, capWidth, capEnd - board.Y);
        if (t.CapBlock)
        {
            DrawCapBlock(dc, t, capRect, cap, bar);
            return;
        }
        dc.DrawRectangle(Paint.Linear(Color.FromArgb(120, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 0), null,
            new Rect(capRect.Right - capWidth * 0.05, capRect.Y + capWidth * 0.3, capWidth * 0.4, capRect.Height));
        Paint.Rounded(dc, Paint.Linear(new GradientStops
        {
            new(Shade(cap, 0.8), 0), new(Lift(cap, 0.24), 0.18), new(Lift(cap, 0.08), 0.38), new(cap, 0.65), new(Shade(cap, 0.5), 1),
        }, 0), null, capRect, capWidth * 0.42, capWidth * 0.42);
        dc.DrawRectangle(Paint.Linear(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(90, 0, 0, 0), 90), null,
            new Rect(capRect.X, capRect.Y + capRect.Height * 0.6, capRect.Width, capRect.Height * 0.4));

        // Where the cap ends: a dark ring with a glint on the left, or a thin metal line with a screw at each end
        if (t.Ring is null) return;
        Color ring = Hex(t.Ring);
        if (t.RingScrews || t.RingThin)
        {
            double h = Math.Max(1, bar * 0.08), y = capRect.Bottom - h;
            dc.DrawRectangle(Gradient(Lift(ring, 0.3), Shade(ring, 0.6)), null, new Rect(capRect.X, y, capRect.Width, h));
            if (t.RingThin) return;
            double s = Math.Max(0.8, bar * 0.07);
            foreach (double x in new[] { capRect.X + capWidth * 0.12, capRect.Right - capWidth * 0.12 })
                dc.DrawEllipse(new SolidColorBrush(Lift(ring, 0.5)), null, new Point(x, y + h / 2), s, s);
        }
        else
        {
            double h = bar * 0.32;
            var band = new Rect(capRect.X - capWidth * 0.02, capRect.Bottom - h, capRect.Width * 1.04, h);
            Paint.Rounded(dc, Paint.Linear(new GradientStops
            {
                new(Shade(ring, 0.5), 0), new(Lift(ring, 0.25), 0.3), new(ring, 0.55), new(Shade(ring, 0.35), 1),
            }, 90), null, band, h * 0.3, h * 0.3);
            double g = Math.Max(0.8, bar * 0.09);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), null, new Point(band.X + band.Width * 0.18, band.Y + band.Height * 0.45), g, g * 0.8);
        }
    }

    /// <summary>
    /// The cap of a sharp as a raised ebony block (Gemini picture, measured 7 Dec 2026): its shadow on the bar in front, the
    /// top face going from #261B10 at the back to #362A1F, a pale line where it turns down, the dark front face (#151007).
    /// </summary>
    private static void DrawCapBlock(DrawingContext dc, PedalboardTheme t, Rect capRect, Color cap, double bar)
    {
        double topShare = 0.72, faceY = capRect.Y + capRect.Height * topShare;
        dc.DrawRectangle(Paint.Linear(Color.FromArgb(170, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90), null,
            new Rect(capRect.X, capRect.Bottom, capRect.Width, bar * 0.9));
        dc.DrawRectangle(Paint.Linear(Color.FromArgb(90, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 0), null,
            new Rect(capRect.Right - capRect.Width * 0.05, capRect.Y + capRect.Width * 0.2, capRect.Width * 0.35, capRect.Height));
        double r = capRect.Width * 0.1;
        Paint.Rounded(dc, Paint.Linear(new GradientStops
        {
            new(Shade(cap, 0.75), 0), new(cap, 0.4), new(Lift(cap, 0.08), 0.95), new(Lift(cap, 0.1), 1),
        }, 90), null, new Rect(capRect.X, capRect.Y, capRect.Width, faceY - capRect.Y), r, r);
        dc.DrawRectangle(new SolidColorBrush(Shade(cap, 0.5)), null, new Rect(capRect.X, faceY, capRect.Width, capRect.Bottom - faceY));
        // the rounded sides, darker; the light from the left
        double edge = Math.Max(0.6, capRect.Width * 0.14);
        dc.DrawRectangle(Gradient(Color.FromArgb(40, 255, 240, 220), Color.FromArgb(0, 255, 240, 220), horizontal: true), null, new Rect(capRect.X, capRect.Y, edge, capRect.Height));
        dc.DrawRectangle(Gradient(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(130, 0, 0, 0), horizontal: true), null, new Rect(capRect.Right - edge, capRect.Y, edge, capRect.Height));
        if (t.Ring is { } ring)
            dc.DrawRectangle(new SolidColorBrush(Hex(ring)), null, new Rect(capRect.X + edge * 0.5, faceY - Math.Max(0.8, bar * 0.04), capRect.Width - edge, Math.Max(1, bar * 0.07)));
    }

    /// <summary>
    /// A rail: the grain of the wood stretched over the shape, then its colour over it, so that it keeps the saturation of
    /// the picture; the pen on top. (Was one brush made of both layers, a DrawingBrush, which Avalonia draws differently.)
    /// </summary>
    private static void FillWood(DrawingContext dc, Color wood, Geometry shape, bool vertical = false, Pen? pen = null)
    {
        dc.DrawGeometry(Paint.Stretched(ThemeTextures.WoodOf(wood, vertical)), null, shape);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(190, wood.R, wood.G, wood.B)), pen, shape);
    }

    private static Color Hex(string hex) => Paint.ParseColor(hex, Colors.SaddleBrown);
}
