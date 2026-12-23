using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// Where each keyboard of a keyboards view goes: one source for the WPF and the Avalonia <c>KeyboardsView</c> (19 Nov
/// 2026, rule [[rule-ssot-default]]), so both draw the same manuals in the same places, flat from above or in perspective.
/// Manuals top first, each with its name over it (in perspective they touch, the name on the case front behind the
/// keys); then the knee board and the pedalboard. Pure arithmetic: computed when the size or the look changes, never at
/// a key.
/// </summary>
public static class KeyboardsLayout
{
    // Real proportions: manual keys are about six times longer than wide and pedals are long thin bars
    // (units are naturals' widths; ConsoleLayout.KeyDepth is the shorter key of the themed console)
    private const double Gap = 1.2, SlipDepth = 0.6;

    /// <summary>
    /// A pedalboard in perspective over the width of the manuals above it (13 Nov 2026, user: as wide as the manuals it
    /// «dà l'impressione che sia più piccola delle tastiere»: seen from the bench its far end narrows, and a real
    /// pedalboard is wider than the keyboards).
    /// </summary>
    private const double PedalOverManuals = 1.22;

    /// <summary>One keyboard placed.</summary>
    /// <param name="Keys">The keys (for a manual: name board and keys; for the pedalboard the whole of it).</param>
    /// <param name="CheekBottom">Where a manual's cheeks end (under its slip).</param>
    /// <param name="Hit">The keyboard with its name: what a tap to connect it finds.</param>
    /// <param name="Name">Where the name goes over the keys; null when it is drawn on the keyboard itself (<paramref name="Inner"/>).</param>
    /// <param name="Inner">The name written on the case front of a manual in perspective, else empty.</param>
    /// <param name="Top">In perspective: the top manual of a stack (the others start at their keys).</param>
    /// <param name="Slip">The slip of thumb pistons under a manual, when it has one.</param>
    public readonly record struct Board(ManualControl Manual, bool Pedal, Rect Keys, double CheekBottom, Rect Hit, Point? Name, string Inner, bool Top, Rect? Slip);

    /// <param name="Unit">Width of a natural key.</param>
    /// <param name="Knee">The knee board over the pedalboard (shoes, toe studs); null without a pedalboard.</param>
    /// <param name="Snap">With manuals in perspective: where the one picture of all of them goes (see <see cref="KeyboardPainter.DrawManualsSnap"/>), else null.</param>
    public sealed record Placed(IReadOnlyList<Board> Boards, Rect? Knee, double Unit, Rect? Snap = null, int SnapCount = 0);

    /// <summary>Label strip over a keyboard and the margin around all, tight in <paramref name="compact"/> (the gallery's small pictures).</summary>
    public static double LabelHeight(bool compact) => compact ? 16 : 24;

    /// <summary>Where every keyboard goes in <paramref name="size"/>.</summary>
    /// <param name="manuals">The manuals, top first.</param>
    /// <param name="scale">0.3 .. 1: the share of the largest size that fits.</param>
    /// <param name="furniture">Slips of pistons and the knee board are drawn (false for keyboards that are not an organ's).</param>
    public static Placed Of(Size size, IReadOnlyList<ManualControl> manuals, ManualControl? pedal, KeyboardTheme theme, PedalboardTheme? pedals,
        double scale = 1, bool compact = false, bool furniture = true)
    {
        var rows = pedal != null ? manuals.Append(pedal).ToList() : manuals.ToList();
        var boards = new List<Board>(rows.Count);
        if (rows.Count == 0) return new Placed(boards, null, 0);
        double labelHeight = LabelHeight(compact), edge = compact ? 8 : 24;
        var pedalTheme = pedals ?? PedalboardTheme.BuiltIn[0];
        bool IsPedal(ManualControl m) => m == pedal;
        // The pedalboard is as wide as the organ's own pedals, never enlarged to the keyboards: a small pedalboard stays small
        // 13 Nov 2026, user: «le tastiere una sopra l'altra … c'è troppo spazio, devono essere più vicine» (photos of real
        // consoles): the manuals in perspective touch, each one's name on the strip of board behind its keys; and each
        // is the whole keyboard of its picture, so all are as wide and stand in line
        bool close = theme.Model == KeyModel.Perspective;
        // 13 Nov 2026, user: «la dimensione della pedaliera deve essere come quella della tastiera in larghezza»: a pedalboard
        // in perspective under manuals in perspective is as wide as they are, cheeks included (the other pedalboards
        // keep the width of the organ's own pedals)
        bool wide = close && manuals.Count > 0 && pedalTheme.PerspectivePedals != null;
        double RowUnits(ManualControl m) => IsPedal(m)
            ? wide ? (manuals.Max(KeyboardPainter.PerspectiveNaturals) + 2) * PedalOverManuals : Naturals(m) * theme.PedalPitch
            : close ? KeyboardPainter.PerspectiveNaturals(m) : Naturals(m);
        bool Slip(ManualControl m) => !close || (theme.SlipPistons && furniture);
        // 13 Nov 2026, user: «come sono nel 3d, attaccate»: below the top manual (or a slip of pistons) each one starts at
        // its keys, touching the case front of the one above, for any number of manuals
        var stack = close ? KeyboardPainter.PerspectiveStack(theme) : null;
        bool Top(ManualControl m) { int i = IndexOf(manuals, m); return i <= 0 || Slip(manuals[i - 1]); }
        // all the manuals as ONE picture (as the console shows them) when no slips of pistons come between them: the room
        // has the picture's own proportions, so it is drawn as large as the width allows and not shrunk
        bool one = close && manuals.Count > 0 && !(theme.SlipPistons && furniture) && stack != null && PerspectiveSnaps.Manuals(theme.PerspectiveLook, manuals.Count) != null;
        double fitted = 1;
        if (one)
        {
            var (pw, ph) = Paint.Pixels(PerspectiveSnaps.Manuals(theme.PerspectiveLook, manuals.Count)!);
            fitted = (manuals.Max(KeyboardPainter.PerspectiveNaturals) + 2.0) * ph / pw / (stack!.Value.Depth(true) + (manuals.Count - 1) * stack.Value.Depth(false));
        }
        double KeysOf(ManualControl m) => stack is { } s ? s.Depth(Top(m)) * fitted : KeyboardPainter.PhotoKeyLength(theme);
        double Depth(ManualControl m) => IsPedal(m) ? pedalTheme.Aspect * RowUnits(m) : KeysOf(m) + (Slip(m) ? SlipDepth : 0);
        bool Joined(ManualControl m) => close && !IsPedal(m);
        double Label(ManualControl m) => Joined(m) ? 0 : labelHeight;
        double GapAfter(ManualControl m) => Joined(m) && m != manuals[^1] ? 0 : Gap;

        // Natural widths that fit: cheeks take a unit on each side of a manual
        double widthUnits = rows.Max(m => IsPedal(m) ? RowUnits(m) : RowUnits(m) + 2);
        // Above the pedalboard a knee board with the shoes and toe studs, as on the console seen from the bench
        double knee = compact ? 1.4 : 2.4;
        double heightUnits = rows.Sum(m => Depth(m) + GapAfter(m)) + (pedal != null ? knee : 0);
        double fit = Math.Min((size.Width - 2 * edge) / widthUnits, (size.Height - 2 * edge - rows.Sum(Label)) / heightUnits);
        double u = Math.Max(2, fit * Math.Clamp(scale, 0.3, 1));

        double total = rows.Sum(m => Label(m) + (Depth(m) + GapAfter(m)) * u) + (pedal != null ? knee * u : 0);
        double y = Math.Max(edge, (size.Height - total) / 2);
        Rect? kneeBoard = null;
        foreach (var manual in rows)
        {
            bool isPedal = IsPedal(manual);
            double width = RowUnits(manual) * u;
            double x = (size.Width - width) / 2;
            if (isPedal)
            {
                double kneeWidth = widthUnits * u;
                kneeBoard = new Rect((size.Width - kneeWidth) / 2, y, kneeWidth, knee * u - Gap * u * 0.5);
                y += knee * u;
            }
            Point? name = Joined(manual) ? null : new Point(x, y);
            y += Label(manual);
            var area = new Rect(x, y, width, Depth(manual) * u);
            var keys = isPedal ? area : new Rect(x, y, width, KeysOf(manual) * u);
            Rect? slip = !isPedal && theme.SlipPistons && furniture ? new Rect(x, y + KeysOf(manual) * u, width, SlipDepth * u) : null;
            boards.Add(new Board(manual, isPedal, keys, area.Bottom, new Rect(area.X, area.Y - Label(manual), area.Width, area.Height + Label(manual)),
                name, Joined(manual) ? manual.Name : "", Top(manual), slip));
            y += area.Height + GapAfter(manual) * u;
        }
        Rect? snap = null;
        if (one && boards.Where(b => !b.Pedal).ToList() is { Count: > 0 } mb)
            snap = new Rect(mb[0].Keys.X - u, mb[0].Keys.Y, mb[0].Keys.Width + 2 * u, mb[^1].Keys.Bottom - mb[0].Keys.Y);
        return new Placed(boards, kneeBoard, u, snap, one ? manuals.Count : 0);
    }

    private static int IndexOf(IReadOnlyList<ManualControl> list, ManualControl m)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == m) return i;
        return -1;
    }

    private static int Naturals(ManualControl m) =>
        Enumerable.Range(m.FirstAccessibleMidiNote, m.AccessibleKeyCount).Count(n => (n % 12) is not (1 or 3 or 6 or 8 or 10));

    /// <summary>The manuals of an organ top first and its pedalboard (null when it has none), as a keyboards view shows them.</summary>
    public static (List<ManualControl> Manuals, ManualControl? Pedal) Rows(IReadOnlyList<ManualControl> keyboards, bool hasPedal)
    {
        var manuals = new List<ManualControl>(keyboards.Count);
        for (int i = keyboards.Count - 1; i >= (hasPedal ? 1 : 0); i--) manuals.Add(keyboards[i]);
        return (manuals, hasPedal && keyboards.Count > 0 ? keyboards[0] : null);
    }
}
