namespace Ripieno.Player.Engine.Layout;

/// <summary>One keyboard in the centre of the console: the keys and the slip of pistons under them.</summary>
/// <param name="Manual">Index into the organ's manuals.</param>
/// <param name="Unit">Width of one natural key.</param>
public sealed record ManualPlace(int Manual, LayoutRect Keys, LayoutRect Slip, double Unit);

/// <summary>The pedalboard, seen from above like the keyboards.</summary>
public sealed record PedalPlace(int Manual, LayoutRect Area);

/// <summary>
/// Manuals that touch, as on a real console (13 Nov 2026, the keyboards in perspective): the top one
/// <paramref name="TopDepth"/> deep, the others <paramref name="Depth"/>, no slip or gap between them; the slip of
/// pistons lies on the case front of each, the last <paramref name="Band"/> of its depth. In natural-key widths.
/// </summary>
public sealed record ManualStack(double TopDepth, double Depth, double Band);

/// <summary>Where everything goes on a generated console.</summary>
/// <param name="Desk">The music desk between the name plate and the top keyboard (may be empty).</param>
/// <param name="Groups">Stop groups placed on the jambs, in console coordinates (group index = position in the input list).</param>
/// <param name="Manuals">Top keyboard first.</param>
public sealed record ConsoleGeometry(
    LayoutRect? LeftJamb, LayoutRect? RightJamb, LayoutRect? Centre, LayoutRect? NamePlate, LayoutRect? Desk,
    IReadOnlyList<ManualPlace> Manuals, LayoutRect? Shoes, PedalPlace? Pedal,
    IReadOnlyList<GroupLayout> Groups);

/// <summary>
/// Lays out a generated console the way a real one is built (and the way Piotr Grabowski's
/// Hauptwerk consoles show it): drawstops on a left and a right jamb, in the centre a name
/// plate, the keyboards stacked from the top one down, each with its key slip of pistons, the
/// expression shoes, and the pedalboard at the bottom. Without keyboards the stops take it all.
/// </summary>
public static class ConsoleLayout
{
    // Proportions in natural-key widths (a natural is about 23 mm): long keys, as the real ones seen from above
    public const double KeyDepth = 5.8, SlipDepth = 1.1, ManualGap = 0.2;
    // The pedalboard: whole (both ends seen) and at least as wide as the keyboards, as on a real console (user, 26 Oct 2026)
    private const double PedalCutShare = 0.2, PedalShare = 0.3, PedalWidthShare = 0.82, PlateShare = 0.07, MaxDeskShare = 0.2;

    /// <summary>Width of a natural pedal in natural manual keys (a real pedal is about 35 mm, a manual key 23.5 mm).</summary>
    public const double PedalPitch = 1.5;
    /// <summary>
    /// A stop is never taller than this share of the console's short side: few stops stay a sensible size. Raised from
    /// 0.12 on 1 Nov 2026: with 9 stops a jamb the plates were small and the lettering hard to read on a touch screen.
    /// </summary>
    public const double MaxPieceShare = 0.19;

    /// <summary>
    /// Part of the width given to the keyboards: 36% for a small organ, down to 26% for a large
    /// one, so that many stops still get knobs big enough to read (the user asked for smaller keyboards, more stops).
    /// </summary>
    public static double CentreShare(int stops) => Math.Clamp(0.36 - (stops - 30) * 0.0025, 0.26, 0.36);   // 8 Dec 2026 «stringi»: 26% from 70 stops on

    /// <param name="stopGroups">Pieces of each division in console order (pedal, lowest manual... upper, shared).</param>
    /// <param name="manualNaturals">Natural keys of each manual, top keyboard first; the pedal is not in it.</param>
    /// <param name="manualIndices">Index into the organ's manuals of each entry of <paramref name="manualNaturals"/>.</param>
    /// <param name="pedal">Organ manual index and natural count of the pedal, or null.</param>
    /// <param name="header">Title band above each division, in piece heights (see <see cref="ThemeLayout.Arrange"/>).</param>
    /// <param name="split">First group of the right jamb (from the organ's own panel), null = the jambs as even as possible.</param>
    /// <param name="slipDepth">The key slip under each manual and <paramref name="manualGap"/> the gap after it, in natural-key widths (a special set gives its own).</param>
    /// <param name="lines">Columns (or rows) of each group's pieces on the organ's own panel, see <see cref="ThemeLayout.Arrange"/>.</param>
    public static ConsoleGeometry Arrange(double width, double height, IReadOnlyList<int> stopGroups,
        IReadOnlyList<int> manualNaturals, IReadOnlyList<int> manualIndices, (int Manual, int Naturals)? pedal,
        int enclosures, bool showKeyboards, double aspect, StopOrientation orientation, double header = 0, double keyDepth = KeyDepth,
        int? split = null, IReadOnlyList<IReadOnlyList<int>?>? lines = null, ManualStack? stack = null,
        double slipDepth = SlipDepth, double manualGap = ManualGap)
    {
        double margin = Math.Min(width, height) * 0.015;
        if (!showKeyboards || (manualNaturals.Count == 0 && pedal == null) || width < 200 || height < 150)
        {
            var all = Offset(ThemeLayout.Arrange(stopGroups, width - 2 * margin, height - 2 * margin, aspect, orientation, header: header,
                maxPiece: Math.Min(width, height) * MaxPieceShare, lines: lines), margin, margin);
            return new ConsoleGeometry(null, null, null, null, null, [], null, null, all);
        }

        double centreWidth = width * CentreShare(stopGroups.Sum());
        double centreX = (width - centreWidth) / 2;
        double top = margin, bottom = height - margin;
        double plate = (bottom - top) * PlateShare;
        // manuals in perspective: the pedalboard is cut (its far end shows, the bars towards the bench are left out), so the
        // keyboards get the room and stand as large as the width allows (28 Nov 2026, user)
        double pedalHeight = pedal != null ? (bottom - top) * (stack != null ? PedalCutShare : PedalShare) : 0;
        int widest = manualNaturals.Count > 0 ? manualNaturals.Max() : 1;
        double shoes = (bottom - top) * (enclosures > 0 ? 0.08 : 0.05);

        // Natural width: the keyboards fill 92% of the centre, unless they would not fit in height
        double unit = stack != null ? centreWidth * 0.97 / (widest + 2) : centreWidth * 0.92 / widest;   // in perspective the cheeks (a unit each side) are inside the share
        double manualsRoom = bottom - top - plate - pedalHeight - shoes;
        double perManual = keyDepth + slipDepth + manualGap;
        // the depth of all the manuals together, in units
        double stackDepth = stack != null && manualNaturals.Count > 0 ? stack.TopDepth + (manualNaturals.Count - 1) * stack.Depth : manualNaturals.Count * perManual;
        if (manualNaturals.Count > 0) unit = Math.Min(unit, manualsRoom / stackDepth);

        // Room the keyboards do not need becomes the music desk above them, as on a real console; but an empty desk
        // taller than a fifth of the console is wasted: the rest goes to the pedalboard, so it is seen whole
        double spare = Math.Max(0, manualsRoom - shoes - stackDepth * unit);
        double maxDesk = (bottom - top) * MaxDeskShare;
        if (pedal != null && spare > maxDesk)
        {
            pedalHeight += spare - maxDesk;
            spare = maxDesk;
        }
        var manuals = new List<ManualPlace>();
        double y = top + plate + spare;
        for (int i = 0; i < manualNaturals.Count; i++)
        {
            double keysWidth = manualNaturals[i] * unit;
            double x = centreX + (centreWidth - keysWidth) / 2;
            if (stack != null)
            {
                double depth = (i == 0 ? stack.TopDepth : stack.Depth) * unit, band = Math.Min(stack.Band * unit, depth);
                manuals.Add(new ManualPlace(manualIndices[i], new LayoutRect(x, y, keysWidth, depth), new LayoutRect(x, y + depth - band, keysWidth, band), unit));
                y += depth;
                continue;
            }
            var keys = new LayoutRect(x, y, keysWidth, keyDepth * unit);
            var slip = new LayoutRect(x, y + keyDepth * unit, keysWidth, slipDepth * unit);
            manuals.Add(new ManualPlace(manualIndices[i], keys, slip, unit));
            y += perManual * unit;
        }
        // Whatever room the keyboards leave goes to the shoes, so the pedal stays at the bottom
        var shoesArea = new LayoutRect(centreX, y, centreWidth, Math.Max(shoes, bottom - pedalHeight - y));
        PedalPlace? pedalPlace = null;
        if (pedal is { } p)
        {
            // A real 30-note pedalboard is wider than a 56-note keyboard (1.1 m against 0.8): never narrower than the
            // keyboards above it, wider when the organ's own pedals ask for it, within the centre
            double near = manualNaturals.Count > 0 && p.Naturals > 0
                ? (stack != null ? centreWidth * 0.97 : Math.Min(centreWidth * 0.96, Math.Max(p.Naturals * PedalPitch, widest) * unit))
                : centreWidth * PedalWidthShare;
            var area = new LayoutRect(centreX + (centreWidth - near) / 2, bottom - pedalHeight, near, pedalHeight);
            pedalPlace = new PedalPlace(p.Manual, area);
        }

        double jambWidth = centreX - 2 * margin;
        var left = new LayoutRect(margin, top, jambWidth, bottom - top);
        var right = new LayoutRect(centreX + centreWidth + margin, top, jambWidth, bottom - top);
        var groups = Jambs(stopGroups, left, right, split, aspect, orientation, header, lines, Math.Min(width, height) * MaxPieceShare);

        return new ConsoleGeometry(left, right, new LayoutRect(centreX, top, centreWidth, bottom - top),
            new LayoutRect(centreX + centreWidth * 0.2, top, centreWidth * 0.6, plate * 0.8),
            spare > plate ? new LayoutRect(centreX + centreWidth * 0.08, top + plate, centreWidth * 0.84, spare - unit) : null,
            manuals, shoesArea, pedalPlace, groups);
    }

    /// <summary>
    /// The stops of the two jambs, <paramref name="left"/> and <paramref name="right"/> (any rooms: a special set gives the
    /// panels of its picture), in console coordinates. One size for both jambs, the one that fits the fuller jamb and never
    /// above <paramref name="cap"/>. The organ's own <paramref name="split"/> is kept only while it costs (almost) no size
    /// (8 Dec 2026, user: an organ with only the pedal on the left and every manual on the right had small stops; rule of
    /// 31 Oct: size first): otherwise the divisions go to the jambs as evenly as possible.
    /// </summary>
    public static List<GroupLayout> Jambs(IReadOnlyList<int> stopGroups, LayoutRect left, LayoutRect right, int? split,
        double aspect, StopOrientation orientation, double header, IReadOnlyList<IReadOnlyList<int>?>? lines, double cap)
    {
        List<int> Side(int side, bool isLeft) => stopGroups.Select((n, i) => (i < side) == isLeft ? n : 0).ToList();
        double PieceOf(int side)
        {
            double piece = cap;
            foreach (var (counts, jamb) in new[] { (Side(side, true), left), (Side(side, false), right) })
            {
                double fit = ThemeLayout.FitHeight(counts, jamb.Width, jamb.Height, aspect, orientation, header: header, lines: lines);
                if (fit > 0) piece = Math.Min(piece, fit);
            }
            return piece;
        }
        int even = Split(stopGroups), chosen = split ?? even;
        if (chosen != even && PieceOf(chosen) < PieceOf(even) * 0.97) chosen = even;
        double size = PieceOf(chosen);
        return Offset(ThemeLayout.Arrange(Side(chosen, true), left.Width, left.Height, aspect, orientation, header: header, maxPiece: size, lines: lines), left.X, left.Y)
            .Concat(Offset(ThemeLayout.Arrange(Side(chosen, false), right.Width, right.Height, aspect, orientation, header: header, maxPiece: size, lines: lines), right.X, right.Y))
            .OrderBy(g => g.Group).ToList();
    }

    /// <summary>
    /// The first group of the right jamb: divisions stay whole and in order (pedal and lower
    /// manuals on the left, upper ones on the right) with the two jambs as even as possible.
    /// </summary>
    public static int Split(IReadOnlyList<int> counts)
    {
        int total = counts.Sum(), best = counts.Count, bestDiff = int.MaxValue, left = 0;
        for (int s = 0; s <= counts.Count; s++)
        {
            int diff = Math.Abs(total - 2 * left);
            if (diff < bestDiff) { bestDiff = diff; best = s; }
            if (s < counts.Count) left += counts[s];
        }
        return best;
    }

    private static List<GroupLayout> Offset(IReadOnlyList<GroupLayout> groups, double dx, double dy) =>
        groups.Select(g => new GroupLayout(g.Group, Move(g.Area, dx, dy), g.Pieces.Select(p => Move(p, dx, dy)).ToList(), Move(g.Header, dx, dy))).ToList();

    private static LayoutRect Move(LayoutRect r, double dx, double dy) => r with { X = r.X + dx, Y = r.Y + dy };
}
