using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// The console on the background of a special set (<see cref="SpecialSet"/>, 7 Dec 2026): the picture is laid by its
/// bays around what the layout placed - the bay of the keyboards around the manuals with their cheeks, the knee board
/// under them, the pedals on the floor of their bay - and the stops take all the inside of the carved outer frame.
/// </summary>
public sealed partial class ThemedConsole
{
    /// <summary>Draws the set's background and gives the layout moved into it: stops in the panels, pedals on their floor, the name plate on the desk.</summary>
    /// <paramref name="jambs"/> lays the stops in two rooms (<see cref="ConsoleLayout.Jambs"/>): they are placed again in the
    /// carved panels, at the size those allow, never stretched from the plain jambs (8 Dec 2026, user: stops too small).
    private ConsoleGeometry DrawSpecialGround(DrawingContext dc, SpecialSet set, ConsoleGeometry g, Size size, ManualControl? pedals,
        Func<LayoutRect, LayoutRect, List<GroupLayout>> jambs)
    {
        if (set.Picture("sfondo.jpg") is not { } picture) return g;
        double gw = set.GroundSize.Width, gh = set.GroundSize.Height, w = size.Width, h = size.Height;
        void Part(Rect source, Rect area) => Paint.ImagePart(dc, picture, source, gw, new Rect(area.X, area.Y, area.Width + 0.6, area.Height + 0.6));

        // the frame keeps its proportions: as tall as the window asks, the corners never stretched
        double scale = h / set.FrameHeight, band = set.FrameCorner.Height * scale, corner = set.FrameCorner.Width * scale, side = set.FrameSide * scale, pad = h * 0.012;
        // one side of the console from the frame's edge to <inner>: wood, the side of the frame, the corner and the band up to the middle
        Rect Side(bool isLeft, double inner)
        {
            string name = isLeft ? "sinistra" : "destra";
            double x0 = isLeft ? 0 : inner, x1 = isLeft ? inner : w, c = Math.Min(corner, (x1 - x0) * 0.8);
            void Lay(string file, Rect area) { if (set.Picture($"{file}-{name}.png") is { } piece) Paint.Image(dc, piece, new Rect(area.X, area.Y, area.Width + 0.6, area.Height + 0.6)); }
            Lay("legno", new Rect(x0, 0, x1 - x0, h));
            Lay("cornice-lato", new Rect(isLeft ? 0 : w - side, band, side, h - band));
            double archW = Math.Min(set.FrameArch.Width * scale, (x1 - x0) * 0.4), archH = set.FrameArch.Height * scale;
            if (archW > 0) Lay("cornice-arco", new Rect(isLeft ? 0 : w - archW, band, archW, archH));
            Lay("cornice-angolo", new Rect(isLeft ? 0 : w - c, 0, c, band));
            Lay("cornice-alto", new Rect(isLeft ? c : x0, 0, x1 - x0 - c, band));
            // the shade the frame throws on the wood under it
            dc.DrawRectangle(Paint.Linear(Color.FromArgb(120, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90), null, new Rect(isLeft ? side : x0, band, x1 - x0 - side, band * 0.5));
            // under an arch the stops start a hair lower: its curve only takes the room's outer corner, and the plates sit
            // over their columns, away from it (12 Dec 2026, user: «far cominciare le targhette e i registri più in su»; was 0.6)
            double top = band + pad + archH * 0.1;
            return new Rect((isLeft ? side : x0) + pad, top, x1 - x0 - side - 2 * pad, h - top - pad);
        }

        if (g.Centre is not { } centre)
        {
            // the stops alone: the two sides meet in the middle
            double m = Math.Min(w, h) * 0.015;
            var whole = Side(true, w / 2).Union(Side(false, w / 2));
            return g with { Groups = g.Groups.Select(group => Moved(group, new Rect(m, m, w - 2 * m, h - 2 * m), whole)).ToList() };
        }

        // across: the bay of the keyboards is as wide as the manuals with their cheeks, the rest of the middle follows
        double unit = g.Manuals.Count > 0 ? g.Manuals[0].Unit : 0, mid = centre.X + centre.Width / 2, bayMid = set.KeysBay.X + set.KeysBay.Width / 2;
        double keysWidth = g.Manuals.Count > 0 ? g.Manuals.Max(m => m.Keys.Width) + 2 * unit * set.CheekWidth : 0;
        double sx = keysWidth > 0 ? keysWidth / set.KeysBay.Width : centre.Width / (set.CentreRight - set.CentreLeft);
        double X(double x) => mid + (x - bayMid) * sx;
        double left = X(set.CentreLeft), right = X(set.CentreRight);

        // down: desk, bay of the keyboards, knee board, bay of the pedals
        double[] from = [0, set.KeysBay.Y, set.KeysBay.Bottom, set.KneeBottom, gh];
        double[] to = [0, h * from[1] / gh, h * from[2] / gh, h * from[3] / gh, h];
        if (g.Manuals.Count > 0)
        {
            to[1] = g.Manuals[0].Keys.Y - unit * 0.25;
            to[2] = g.Manuals[^1].Slip.Y + g.Manuals[^1].Slip.Height + unit * 0.2;
            to[3] = to[2] + (h - to[2]) * (from[3] - from[2]) / (gh - from[2]);
        }
        if (g.Pedal is { } placed) to[3] = Math.Max(to[2] + 1, placed.Area.Y - (h - placed.Area.Y) * (set.PedalFloor.Y - from[3]) / (gh - from[3]));
        if (g.Pedal != null && pedals != null && pedals.AccessibleKeyCount > 0)
        {
            // the pedals keep the picture's proportions (8 Dec 2026): a floor deeper than they need gives the rest to the knee board
            var (_, slots) = KeyboardPainter.PedalSlots(pedals.FirstAccessibleMidiNote, pedals.FirstAccessibleMidiNote + pedals.AccessibleKeyCount - 1);
            double need = set.PedalFloor.Width * sx / (slots + 0.3) * set.PedalDepth;
            to[3] = Math.Clamp(h - need * (gh - from[3]) / set.PedalFloor.Height, to[3], h - 1);
        }
        // the keyboards sit just above the pedals, the knee board as deep as in the picture: the room left over goes to the
        // empty desk above them (8 Dec 2026, user: «avvicina le tastiere alla pedaliera, lasciamo lo spazio vuoto sopra»)
        double shift = g.Manuals.Count > 0 ? Math.Max(0, to[3] - to[2] - (from[3] - from[2]) * sx) : 0;
        to[1] += shift;
        to[2] += shift;
        LayoutRect Down(LayoutRect r) => r with { Y = r.Y + shift };
        double Y(double y)
        {
            int i = 0;
            while (i < 3 && y > from[i + 1]) i++;
            return to[i] + (y - from[i]) * (to[i + 1] - to[i]) / (from[i + 1] - from[i]);
        }

        var leftPanel = Side(true, left);
        var rightPanel = Side(false, right);
        for (int i = 0; i < 4; i++)
            Part(new Rect(set.CentreLeft, from[i], set.CentreRight - set.CentreLeft, from[i + 1] - from[i]), new Rect(left, to[i], right - left, to[i + 1] - to[i]));

        var floor = new LayoutRect(X(set.PedalFloor.X), Y(set.PedalFloor.Y), set.PedalFloor.Width * sx, Y(set.PedalFloor.Bottom) - Y(set.PedalFloor.Y));
        return g with
        {
            Groups = AtTop(jambs(Layout(leftPanel), Layout(rightPanel)), mid, leftPanel.Top, rightPanel.Top),
            Pedal = g.Pedal is { } pedal ? pedal with { Area = floor } : null,
            Manuals = g.Manuals.Select(m => m with { Keys = Down(m.Keys), Slip = Down(m.Slip) }).ToList(),
            Shoes = g.Shoes is { } shoes && shift > 0 ? shoes with { Y = to[2], Height = Math.Max(1, to[3] - to[2]) } : g.Shoes,
            // the name plate on the desk's board, not on the frame above it
            NamePlate = g.NamePlate is { } plate ? plate with { Y = Math.Max(plate.Y, Y(set.KeysBay.Y * 0.62) - plate.Height / 2) } : null,
        };
    }

    private static LayoutRect Layout(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>
    /// The divisions of each panel moved up to its top, plates first (the layout centres them in the room): on a carved
    /// panel they start right under the frame (12 Dec 2026, user: «al massimo più su»).
    /// </summary>
    private static List<GroupLayout> AtTop(List<GroupLayout> groups, double mid, double leftTop, double rightTop)
    {
        bool IsLeft(GroupLayout g) => g.Area.X + g.Area.Width / 2 < mid;
        double Lift(bool left) => groups.Where(g => IsLeft(g) == left).Select(g => Math.Min(g.Header.Y, g.Area.Y) - (left ? leftTop : rightTop))
            .DefaultIfEmpty(0).Min();
        double liftLeft = Lift(true), liftRight = Lift(false);
        return groups.Select(g =>
        {
            double up = IsLeft(g) ? liftLeft : liftRight;
            LayoutRect U(LayoutRect r) => r with { Y = r.Y - up };
            return new GroupLayout(g.Group, U(g.Area), g.Pieces.Select(U).ToList(), U(g.Header));
        }).ToList();
    }

    /// <summary>A division's stops and title moved from the room the layout gave them into another.</summary>
    private static GroupLayout Moved(GroupLayout group, Rect room, Rect into)
    {
        LayoutRect M(LayoutRect r) => new(into.X + (r.X - room.X) * into.Width / room.Width, into.Y + (r.Y - room.Y) * into.Height / room.Height,
            r.Width * into.Width / room.Width, r.Height * into.Height / room.Height);
        return new GroupLayout(group.Group, M(group.Area), group.Pieces.Select(M).ToList(), M(group.Header));
    }
}
