using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// Keyboards and pedalboard of a special set (<see cref="SpecialSet"/>, 7 Dec 2026): every key and pedal is a picture cut
/// from the set's own picture, laid at the right place for the organ's compass; pressed, it slips towards the player and
/// goes into the shade. The measures are the set's.
/// </summary>
public sealed partial class KeyboardPainter
{
    private static readonly SolidColorBrush SpriteGap = new(Color.FromRgb(0x08, 0x05, 0x02));

    private void DrawManualSprites(DrawingContext dc, SpecialSet set, ManualControl manual, Rect keys, double unit, string label)
    {
        double board = unit * set.Board, keyTop = keys.Y + board, keyLength = keys.Bottom - keyTop;
        Piece(dc, new Look(FramePart, keys, unit, 0, 0, 0, label), dc =>
        {
            dc.DrawRectangle(SpriteGap, null, new Rect(keys.X, keys.Y, keys.Width, keys.Height));
            var strip = new Rect(keys.X, keys.Y, keys.Width, board);
            if (set.Picture("listello.png") is { } wood) Paint.Image(dc, wood, strip);
            DrawCentred(dc, label, strip, board * 0.55, C(_theme.LabelColor));
            // the cheek blocks: their top face beside the keys, their front face going down past the keys' foot
            double width = unit * set.CheekWidth, top = keyTop + unit * set.CheekTop, height = keys.Bottom + unit * set.CheekBelow - top;
            if (set.Picture("guancia-sinistra.png") is { } left) Paint.Image(dc, left, new Rect(keys.X - width, top, width, height));
            if (set.Picture("guancia-destra.png") is { } right) Paint.Image(dc, right, new Rect(keys.Right, top, width, height));
        });

        int first = manual.FirstAccessibleMidiNote, last = first + manual.AccessibleKeyCount - 1, index = 0;
        var sharps = new List<(double X, int Note)>();
        for (int note = first; note <= last; note++)
        {
            double x = keys.X + index * unit;
            if (IsSharp(note)) { sharps.Add((x, note)); continue; }
            int level = Level(Depth(manual, note));
            var place = new Rect(x, keyTop, unit, keyLength);
            Piece(dc, new Look(KeyPart, keys, unit, 2, note, level, null), dc =>
                Sprite(dc, set.Piece("naturale", set.Naturals, note), place, place, unit * 0.24, level / (double)Levels, pivot: true));
            _keys.Add(new KeyHit(place, manual, note, false));
            index++;
        }
        foreach (var (x, note) in sharps)
        {
            int level = Level(Depth(manual, note));
            // the picture is wider than the sharp by its shadow on the ivory
            var picture = new Rect(x - unit * set.SharpWidth / 2, keyTop - unit * set.SharpLead, unit * set.SharpWidth, unit * set.SharpLength);
            var body = new Rect(x - unit * set.SharpBody / 2, keyTop - unit * set.SharpLead, unit * set.SharpBody, unit * set.SharpBodyLength);
            Piece(dc, new Look(SharpPart, keys, unit, 2, note, level, null), dc =>
                Sprite(dc, set.Piece("diesis", set.Sharps, note), picture, body, unit * 0.18, level / (double)Levels, pivot: true));
            _keys.Add(new KeyHit(body, manual, note, true));
        }
    }

    /// <summary>
    /// One piece from its picture. Pressed by <paramref name="d"/> (0..1) it slips down by <paramref name="travel"/> inside
    /// its place, leaves a dark gap behind and its <paramref name="body"/> goes into the shade; with <paramref name="pivot"/>
    /// only its front goes down (a manual key), the back stays.
    /// </summary>
    private static void Sprite(DrawingContext dc, global::Avalonia.Media.Imaging.Bitmap? picture, Rect place, Rect body, double travel, double d, bool pivot = false)
    {
        if (picture == null) return;
        if (d <= 0)
        {
            Paint.Image(dc, picture, place);
            return;
        }
        double drop = travel * d;
        var clip = Paint.Clip(dc, place);
        if (pivot)
        {
            // a manual key turns on its far end (8 Dec 2026, user: «davanti ok, dietro non dovrebbe scendere»): the back
            // stays where it is, only the front goes down, and the shade grows from nothing at the back to full at the front
            Paint.Image(dc, picture, new Rect(place.X, place.Y, place.Width, place.Height + drop));
            dc.DrawRectangle(Gradient(Color.FromArgb(0, 0x12, 0x0A, 0x02), Color.FromArgb((byte)(120 * d), 0x12, 0x0A, 0x02)), null,
                new Rect(body.X, body.Y, body.Width, body.Height + drop));
            Paint.Unclip(dc, clip);
            return;
        }
        dc.DrawRectangle(SpriteGap, null, new Rect(body.X, body.Y, body.Width, drop));
        Paint.Image(dc, picture, new Rect(place.X, place.Y + drop, place.Width, place.Height));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(105 * d), 0x12, 0x0A, 0x02)), null, new Rect(body.X, body.Y + drop, body.Width, body.Height));
        Paint.Unclip(dc, clip);
    }

    private void DrawPedalboardSprites(DrawingContext dc, SpecialSet set, ManualControl pedal, Rect room)
    {
        int first = pedal.FirstAccessibleMidiNote, last = first + pedal.AccessibleKeyCount - 1;
        if (last < first || room.Width < 10 || room.Height < 10) return;
        var (centres, width) = PedalSlots(first, last, set.PedalGap);
        double pitch = room.Width / (width + 0.3), left = room.X + pitch * 0.15, bar = pitch * set.PedalBar;
        // every pedal ends just before the top edge of the front rail, following its arc (8 Dec 2026, user: «mi vai sopra il
        // legno e non è reale, fermati prima»); never longer than in the picture (8 Dec 2026, user: «la pedaliera è
        // migliorabile», they came out twice as long and thin): a deeper room is left empty behind them
        double k = room.Height / set.PedalFloor.Height, edge = room.Y + (set.RailEdge - set.PedalFloor.Y) * k, rise = set.RailRise * k;
        double lead = set.PedalSharpLead / set.PedalLength, before = Math.Max(1, pitch * 0.06);
        double length = Math.Min((edge - rise - before - room.Y) / (1 + lead), pitch * set.PedalLength * set.PedalStretch);
        double mid = room.X + room.Width / 2;
        for (int note = first; note <= last; note++)
        {
            bool sharp = IsSharp(note);
            double cx = left + centres[note - first] * pitch, u = (cx - mid) / (room.Width / 2);
            // concave: the pedals in the middle stand nearer the player
            double y = edge - rise * u * u - before - length;
            var place = sharp ? new Rect(cx - bar / 2, y - length * lead, bar, length * (1 + lead)) : new Rect(cx - bar / 2, y, bar, length);
            int level = Level(Depth(pedal, note));
            Piece(dc, new Look(sharp ? SharpPart : KeyPart, room, 0, 1, note, level, null), dc =>
            {
                var picture = sharp ? set.Piece("pedale-diesis", set.PedalSharps, note) : set.Piece("pedale", set.PedalNaturals, note);
                // pressed, a pedal goes down under the front rail: it gets no longer, its far end leaves a gap
                Sprite(dc, picture, place, place, length * 0.04, level / (double)Levels);
            });
            _keys.Add(new KeyHit(new Rect(cx - pitch / 2, place.Y, pitch, place.Height), pedal, note, sharp));
        }
    }
}
