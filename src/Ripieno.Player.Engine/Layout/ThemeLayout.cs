namespace Ripieno.Player.Engine.Layout;

public enum StopOrientation
{
    /// <summary>Each division is a block of columns, pieces stacked top to bottom (Sonus Paradisi style).</summary>
    Vertical,

    /// <summary>Each division is a block of rows, pieces side by side (a classic drawstop jamb seen from the front).</summary>
    Horizontal,
}

public readonly record struct LayoutRect(double X, double Y, double Width, double Height);

/// <summary>Where every piece of one division goes.</summary>
/// <param name="Header">Band right above the pieces for the division's title (zero height when not asked for).</param>
public sealed record GroupLayout(int Group, LayoutRect Area, IReadOnlyList<LayoutRect> Pieces, LayoutRect Header = default);

/// <summary>
/// Places the stops of a themed console: every piece has the theme's proportions and the same
/// size, as large as the screen allows with ALL the stops visible. Divisions never share a
/// column (or a row) and are separated by a wider gap.
/// </summary>
public static class ThemeLayout
{
    /// <summary>Space between pieces and extra space between divisions, in piece heights: tight, the room goes to the pieces
    /// (8 Dec 2026, user: «ingrandire un po i registri»; were 0.08 and 0.35).</summary>
    public const double Gap = 0.05, GroupGap = 0.25;

    /// <param name="groupCounts">Pieces of each division, in display order.</param>
    /// <param name="aspect">Width / height of one piece.</param>
    /// <param name="gap">Space between pieces, as a fraction of the piece height.</param>
    /// <param name="groupGap">Extra space between divisions, as a fraction of the piece height.</param>
    /// <param name="header">Height of the title band above each division, as a fraction of the piece height (0 = none).</param>
    /// <param name="maxPiece">Largest piece height allowed (0 = as large as the room allows); few stops do not become enormous.</param>
    /// <param name="lines">Per division, the line of each piece on the organ's own panel (columns for a vertical layout,
    /// rows for a horizontal one; <see cref="OriginalStopOrder.Lines"/>), or null: kept whenever the room allows.</param>
    public static IReadOnlyList<GroupLayout> Arrange(IReadOnlyList<int> groupCounts, double width, double height,
        double aspect, StopOrientation orientation, double gap = Gap, double groupGap = GroupGap, double header = 0, double maxPiece = 0,
        IReadOnlyList<IReadOnlyList<int>?>? lines = null)
    {
        if (orientation == StopOrientation.Horizontal)
        {
            // A horizontal console is a vertical one turned on its side (the gaps stay fractions of
            // the real piece height, which is the turned width; the title band comes before each group)
            // The divisions are stacked as on the real console: the pedal at the bottom, the first manual
            // just above it and the others up from there, so the list is turned upside down
            int last = groupCounts.Count - 1;
            var turned = Columns(groupCounts.Reverse().ToList(), height, width, 1 / aspect, gap / aspect, groupGap / aspect, 0, header, maxPiece * aspect,
                lines?.Reverse().ToList());
            return turned.Select(g => new GroupLayout(last - g.Group, Swap(g.Area), g.Pieces.Select(Swap).ToList(), Swap(g.Header)))
                .OrderBy(g => g.Group).ToList();
        }
        return Columns(groupCounts, width, height, aspect, gap, groupGap, header, 0, maxPiece, lines);
    }

    /// <summary>The piece height <see cref="Arrange"/> would give these divisions in this room (0 when there is none).</summary>
    public static double FitHeight(IReadOnlyList<int> groupCounts, double width, double height,
        double aspect, StopOrientation orientation, double gap = Gap, double groupGap = GroupGap, double header = 0,
        IReadOnlyList<IReadOnlyList<int>?>? lines = null)
    {
        var first = Arrange(groupCounts, width, height, aspect, orientation, gap, groupGap, header, lines: lines);
        return first.Count == 0 || first[0].Pieces.Count == 0 ? 0 : first[0].Pieces[0].Height;
    }

    /// <param name="above">Title band above each group, in piece heights.</param>
    /// <param name="before">Title band left of each group, in piece widths (the turned horizontal layout).</param>
    private static List<GroupLayout> Columns(IReadOnlyList<int> groupCounts, double width, double height,
        double aspect, double gap, double groupGap, double above, double before, double maxHeight, IReadOnlyList<IReadOnlyList<int>?>? lines)
    {
        var groups = groupCounts.Select((n, i) => (Count: n, Index: i)).Where(g => g.Count > 0).ToList();
        if (groups.Count == 0 || width <= 0 || height <= 0) return [];
        // 0 = the panel's own columns as they are, 1 = the same columns without wrapping and the short ones sharing a column,
        // 2 = every division packed evenly
        int mode = 0;
        IReadOnlyList<int>? LinesOf(int index) =>
            mode != 2 && lines != null && index < lines.Count && lines[index] is { } l && l.Count == groupCounts[index] ? l : null;
        int ColumnsOf(int count, int index, int rows) => Cells(count, LinesOf(index), rows, mode == 1).Columns;

        // Tallest panel column: the rows needed to keep every column of the panel in one piece
        int minRows = groups.Max(g => LongestLine(LinesOf(g.Index), g.Count));
        // Try every possible number of pieces per column and keep the one giving the biggest pieces
        (int Rows, int Columns, double Height) Best()
        {
            int bestRows = 1, bestColumns = int.MaxValue;
            double bestHeight = 0;
            for (int rows = mode == 1 ? minRows : 1; rows <= Math.Max(minRows, groups.Max(g => g.Count)); rows++)
            {
                int columns = groups.Sum(g => ColumnsOf(g.Count, g.Index, rows));
                // rows*h + (rows-1)*gap*h + above*h <= height
                // columns*a*h + (columns-1)*gap*h + (groups-1)*groupGap*h + groups*before*a*h <= width
                double byHeight = height / (rows + (rows - 1) * gap + above);
                double byWidth = width / (columns * aspect + (columns - 1) * gap + (groups.Count - 1) * groupGap + groups.Count * before * aspect);
                double h = Math.Min(byHeight, byWidth);
                if (maxHeight > 0) h = Math.Min(h, maxHeight);
                // Among equal sizes (the cap) the layout with fewer columns packs the stops tighter
                bool bigger = h > bestHeight * 1.0001, same = !bigger && h >= bestHeight * 0.9999;
                if (bigger || (same && columns < bestColumns))
                {
                    bestHeight = h;
                    bestRows = rows;
                    bestColumns = columns;
                }
            }
            return (bestRows, bestColumns, bestHeight);
        }

        // Faithful to the panel first: its own columns when they cost under 3% of the size; else the same columns
        // kept whole; else every division packed evenly (couplers last, stops in panel order)
        mode = 2;
        var packed = Best();
        mode = 0;
        var withLines = Best();
        mode = 1;
        minRows = groups.Max(g => LongestLine(LinesOf(g.Index), g.Count));
        var whole = Best();
        // Size comes first (user rule 31 Oct): the panel's columns only when they cost practically nothing
        mode = withLines.Height >= packed.Height * 0.97 ? 0 : whole.Height >= packed.Height * 0.97 ? 1 : 2;
        var chosen = mode == 0 ? withLines : mode == 1 ? whole : packed;
        int bestRows = chosen.Rows;
        double bestHeight = chosen.Height;

        double ph = bestHeight, pw = ph * aspect, g1 = ph * gap, g2 = ph * groupGap, ha = ph * above, hb = pw * before;
        int totalColumns = groups.Sum(g => ColumnsOf(g.Count, g.Index, bestRows));
        double usedWidth = totalColumns * pw + (totalColumns - 1) * g1 + (groups.Count - 1) * g2 + groups.Count * hb;
        double x = (width - usedWidth) / 2;

        double tallestGroup = groups.Max(g => { int r = Cells(g.Count, LinesOf(g.Index), bestRows, mode == 1).Rows; return r * ph + (r - 1) * g1; });
        var result = new List<GroupLayout>();
        foreach (var (count, index) in groups)
        {
            x += hb;
            var (columns, perColumn, cells) = Cells(count, LinesOf(index), bestRows, mode == 1);
            double groupHeight = perColumn * ph + (perColumn - 1) * g1;
            // All divisions start at the same line (no staggered blocks), the whole set centred as one
            double top = (height - tallestGroup - ha) / 2 + ha;
            var pieces = cells.Select(cell => new LayoutRect(x + cell.Column * (pw + g1), top + cell.Row * (ph + g1), pw, ph)).ToList();
            double groupWidth = columns * pw + (columns - 1) * g1;
            var headerRect = before > 0 ? new LayoutRect(x - hb, top, hb, groupHeight) : new LayoutRect(x, top - ha, groupWidth, ha);
            result.Add(new GroupLayout(index, new LayoutRect(x, top, groupWidth, groupHeight), pieces, headerRect));
            x += groupWidth + g1 + g2;
        }
        return result;
    }

    /// <summary>
    /// Column and row of each piece with at most <paramref name="rows"/> a column. Each line of the panel (or the whole
    /// division when there are none) takes columns of its own, filled evenly (7 stops in 2 columns: 4 + 3, not 6 + 1):
    /// a panel column too tall for the room wraps into the next column, never mixing with the stops of another.
    /// </summary>
    private static (int Columns, int Rows, (int Column, int Row)[] Cells) Cells(int count, IReadOnlyList<int>? lines, int rows, bool merge = false)
    {
        var cells = new (int Column, int Row)[count];
        int column = 0, tallest = 0, used = 0;
        for (int i = 0; i < count;)
        {
            int end = i + 1;
            while (end < count && lines != null && lines[end] == lines[i]) end++;
            if (lines == null) end = count;
            int n = end - i, columns = (n + rows - 1) / rows, perColumn = (n + columns - 1) / columns;
            if (merge && lines != null && n <= rows)
            {
                // Short lines share a column while they fit; a line never splits
                if (used > 0 && used + n > rows) { column++; used = 0; }
                for (int k = 0; k < n; k++) cells[i + k] = (column, used + k);
                used += n;
                tallest = Math.Max(tallest, used);
                i = end;
                continue;
            }
            if (used > 0) { column++; used = 0; }
            for (int k = 0; k < n; k++) cells[i + k] = (column + k / perColumn, k % perColumn);
            column += columns;
            tallest = Math.Max(tallest, perColumn);
            i = end;
        }
        if (used > 0) column++;
        return (column, tallest, cells);
    }

    private static int LongestLine(IReadOnlyList<int>? lines, int count)
    {
        if (lines == null) return 1;
        int best = 1, run = 1;
        for (int i = 1; i < count; i++) { run = lines[i] == lines[i - 1] ? run + 1 : 1; best = Math.Max(best, run); }
        return best;
    }

    private static LayoutRect Swap(LayoutRect r) => new(r.Y, r.X, r.Height, r.Width);
}
