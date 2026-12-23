namespace Ripieno.Core.Models.Go;

public enum GroupResizeAnchor
{
    /// <summary>The group grows around its centre (symmetric drawstop jambs stay symmetric).</summary>
    Centre,
    /// <summary>The group's top-left corner stays where it is.</summary>
    TopLeft,
}

public readonly record struct LayoutRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
}

/// <summary>
/// Enlarges (or shrinks) a group of panel items without making them overlap: the items are
/// sorted into columns and rows by how they overlap, every item is scaled, and the columns and
/// rows are laid out again with the chosen gap between them. Layouts that are not a strict grid
/// (staggered drawstops, a label above a row) still work: each item keeps its offset inside its
/// column and row, scaled.
/// </summary>
public static class GroupResizeLayout
{
    /// <summary>
    /// The gaps the group has now, to propose them: the average space between neighbouring
    /// columns and between neighbouring rows (0 when there is a single column or row).
    /// </summary>
    public static (int Horizontal, int Vertical) CurrentGaps(IReadOnlyList<LayoutRect> rects)
    {
        if (rects.Count == 0) return (0, 0);
        return (AverageGap(Bands(rects, horizontal: true)), AverageGap(Bands(rects, horizontal: false)));
    }

    /// <summary>How many columns (horizontal) or rows the group is made of.</summary>
    public static int CountBands(IReadOnlyList<LayoutRect> rects, bool horizontal) => Bands(rects, horizontal).Count;

    public static LayoutRect[] Compute(IReadOnlyList<LayoutRect> rects, double scale,
        int gapH, int gapV, GroupResizeAnchor anchor)
    {
        if (rects.Count == 0) return Array.Empty<LayoutRect>();
        scale = Math.Max(0.05, scale);

        var xs = Place(rects, scale, gapH, horizontal: true);
        var ys = Place(rects, scale, gapV, horizontal: false);
        var result = new LayoutRect[rects.Count];
        for (int i = 0; i < rects.Count; i++)
            result[i] = new LayoutRect(xs[i].Pos, ys[i].Pos, xs[i].Size, ys[i].Size);

        // Anchor: same centre, or same top-left corner, as the group had
        int oldL = rects.Min(r => r.X), oldT = rects.Min(r => r.Y);
        int oldR = rects.Max(r => r.Right), oldB = rects.Max(r => r.Bottom);
        int newL = result.Min(r => r.X), newT = result.Min(r => r.Y);
        int newR = result.Max(r => r.Right), newB = result.Max(r => r.Bottom);
        int dx = anchor == GroupResizeAnchor.Centre ? (int)Math.Round((oldL + oldR - newL - newR) / 2.0) : oldL - newL;
        int dy = anchor == GroupResizeAnchor.Centre ? (int)Math.Round((oldT + oldB - newT - newB) / 2.0) : oldT - newT;
        // Never past the panel's top-left edge
        dx = Math.Max(dx, -newL);
        dy = Math.Max(dy, -newT);

        for (int i = 0; i < result.Length; i++)
            result[i] = result[i] with { X = result[i].X + dx, Y = result[i].Y + dy };
        return result;
    }

    /// <summary>New position and size of every item along one axis.</summary>
    private static (int Pos, int Size)[] Place(IReadOnlyList<LayoutRect> rects, double scale, int gap, bool horizontal)
    {
        var bands = Bands(rects, horizontal);
        var result = new (int Pos, int Size)[rects.Count];
        double next = bands.Count > 0 ? bands[0].Start : 0;
        foreach (var band in bands)
        {
            double extent = 0;
            foreach (int i in band.Members)
            {
                var (pos, size) = Axis(rects[i], horizontal);
                int newSize = Math.Max(1, (int)Math.Round(size * scale));
                double offset = (pos - band.Start) * scale;
                result[i] = ((int)Math.Round(next + offset), newSize);
                extent = Math.Max(extent, offset + newSize);
            }
            next += extent + gap;
        }
        return result;
    }

    private sealed record Band(int Start, int End, List<int> Members);

    /// <summary>Columns (horizontal) or rows: items whose extents overlap on that axis, in order.</summary>
    private static List<Band> Bands(IReadOnlyList<LayoutRect> rects, bool horizontal)
    {
        var order = Enumerable.Range(0, rects.Count).OrderBy(i => Axis(rects[i], horizontal).Pos).ToList();
        var bands = new List<Band>();
        foreach (int i in order)
        {
            var (pos, size) = Axis(rects[i], horizontal);
            var last = bands.LastOrDefault();
            // Joins the band when its centre falls inside it: a tiny overlap does not merge two columns
            if (last != null && pos + size / 2.0 < last.End)
            {
                last.Members.Add(i);
                bands[^1] = last with { End = Math.Max(last.End, pos + size) };
            }
            else bands.Add(new Band(pos, pos + size, new List<int> { i }));
        }
        return bands;
    }

    private static int AverageGap(List<Band> bands)
    {
        if (bands.Count < 2) return 0;
        double sum = 0;
        for (int b = 1; b < bands.Count; b++) sum += bands[b].Start - bands[b - 1].End;
        return (int)Math.Round(sum / (bands.Count - 1));
    }

    private static (int Pos, int Size) Axis(LayoutRect r, bool horizontal) =>
        horizontal ? (r.X, r.W) : (r.Y, r.H);
}
