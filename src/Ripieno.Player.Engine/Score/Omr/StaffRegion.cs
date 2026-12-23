namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// Finds where the music is on a scanned page (8 Nov 2026, user: the same hymn read from the whole page gave 36 doubtful bars, read from
/// the staves alone 1): the staff lines are the rows with by far the most dark pixels, so the music is the box round them plus the room
/// the notes, the clef and the words under the last staff need. The title, the credits, the page number and the dark edge of the book
/// are left out, they only confuse the reader. The page of a book is never quite straight (the lines slope, more so near the spine),
/// so the rows are counted along the slope that makes the lines sharpest.
/// </summary>
public static class StaffRegion
{
    /// <summary>A rectangle in pixels.</summary>
    public readonly record struct Box(int X, int Y, int Width, int Height);

    /// <summary>
    /// The music of an 8-bit grey picture (0 = black), or null when no staves are found (then the picture is read as it is).
    /// </summary>
    public static Box? Find(byte[] gray, int width, int height, byte threshold = 128)
    {
        if (width < 200 || height < 200 || gray.Length < width * height) return null;

        // Work on a smaller picture (about 1500 wide): a block is dark when any of its pixels is, so a thin line survives
        int f = Math.Max(1, width / 1500);
        int w = width / f, h = height / f;
        var mask = new bool[w * h];
        var columnDark = new int[w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool on = false;
                for (int dy = 0; dy < f && !on; dy++)
                {
                    int row = (y * f + dy) * width + x * f;
                    for (int dx = 0; dx < f; dx++)
                        if (gray[row + dx] < threshold) { on = true; break; }
                }
                if (on) { mask[y * w + x] = true; columnDark[x]++; }
            }

        // The dark edge of the book is a column dark from top to bottom: a staff column is dark only where the lines cross it
        var points = new List<int>(w * h / 20);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (mask[y * w + x] && columnDark[x] < h * 0.3) points.Add((x << 16) | y);
        if (points.Count < 500) return null;

        // The slope (up to 2 degrees either way) that makes the rows of dark pixels sharpest: the sum of their squares is largest
        double bestSlope = 0;
        long bestScore = -1;
        for (int tenth = -20; tenth <= 20; tenth++)
        {
            double slope = Math.Tan(tenth * 0.1 * Math.PI / 180);
            long score = Score(points, w, h, slope, out _);
            if (score > bestScore) { bestScore = score; bestSlope = slope; }
        }
        Score(points, w, h, bestSlope, out var rows);
        int offset = (int)Math.Ceiling(w * Math.Abs(bestSlope)) + 1;

        // Staff lines: rows holding nearly as many dark pixels as the best one
        int most = rows.Max();
        if (most < w / 5) return null;   // nothing long enough to be a staff line
        var lineRows = Enumerable.Range(0, rows.Length).Where(i => rows[i] >= most * 0.45).ToList();
        var centres = new List<double>();
        int from = lineRows[0], last = lineRows[0];
        foreach (int i in lineRows.Skip(1))
        {
            if (i - last > 1) { centres.Add((from + last) / 2.0); from = i; }
            last = i;
        }
        centres.Add((from + last) / 2.0);
        if (centres.Count < 5) return null;

        // The interline: the common gap inside a staff (the gaps between staves are larger)
        var gaps = centres.Zip(centres.Skip(1), (a, b) => b - a).OrderBy(g => g).ToList();
        double interline = gaps[Math.Min(gaps.Count - 1, gaps.Count / 4)];
        if (interline < 2) return null;

        // Where the staff lines really are on the picture: the dark pixels lying on a line row
        var onLines = points.Where(p =>
        {
            int row = (int)Math.Round((p & 0xFFFF) - (p >> 16) * bestSlope) + offset;
            return centres.Any(c => Math.Abs(row - c) <= 1.2);
        }).ToList();
        if (onLines.Count == 0) return null;
        // Sideways: the columns the staff lines really cross (every column of a staff holds about as many dark points as there are lines),
        // from the first to the last stretch of 8 such columns in a row; specks and the grey texture of a page edge are not that
        var perColumn = new int[w];
        foreach (int p in onLines) perColumn[p >> 16]++;
        var filled = perColumn.Where(c => c > 0).OrderBy(c => c).ToList();
        int typical = filled[filled.Count / 2];
        bool Wide(int x) => perColumn[x] >= Math.Max(2, typical * 0.5);
        int left = -1, right = -1;
        for (int x = 0; x + 8 <= w && left < 0; x++) if (Enumerable.Range(x, 8).All(Wide)) left = x;
        for (int x = w - 8; x >= 0 && right < 0; x--) if (Enumerable.Range(x, 8).All(Wide)) right = x + 7;
        if (left < 0 || right <= left) return null;
        double firstC = centres[0], lastC = centres[^1];
        int topY = onLines.Where(p => Math.Abs(Row(p, bestSlope, offset) - firstC) <= 1.2).Min(p => p & 0xFFFF);
        int bottomY = onLines.Where(p => Math.Abs(Row(p, bestSlope, offset) - lastC) <= 1.2).Max(p => p & 0xFFFF);

        // Room: notes and the clef above the first staff, the words (two lines of them) under the last, the brace at the left
        double il = interline * f;
        int x0 = Math.Max(0, (int)(left * f - 5 * il));
        int x1 = Math.Min(width, (int)((right + 1) * f + 3 * il));
        int y0 = Math.Max(0, (int)(topY * f - 6 * il));
        int y1 = Math.Min(height, (int)((bottomY + 1) * f + 8 * il));
        return x1 - x0 < width / 4 || y1 - y0 < height / 8 ? null : new Box(x0, y0, x1 - x0, y1 - y0);
    }

    private static double Row(int point, double slope, int offset) => Math.Round((point & 0xFFFF) - (point >> 16) * slope) + offset;

    /// <summary>The sum of the squares of the rows' dark counts along <paramref name="slope"/>; the counts per row come out too.</summary>
    private static long Score(List<int> points, int w, int h, double slope, out int[] rows)
    {
        int offset = (int)Math.Ceiling(w * Math.Abs(slope)) + 1;
        rows = new int[h + 2 * offset + 2];
        foreach (int p in points)
        {
            int row = (int)Math.Round((p & 0xFFFF) - (p >> 16) * slope) + offset;
            if ((uint)row < (uint)rows.Length) rows[row]++;
        }
        long score = 0;
        foreach (int c in rows) score += (long)c * c;
        return score;
    }
}
