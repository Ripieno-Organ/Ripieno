namespace Ripieno.Reader;

/// <summary>
/// One staff: where each of its five lines runs, column by column. The pages of a book are never flat, so a line is not
/// a row of the picture: every height on the staff is read against the lines at that very column.
/// </summary>
internal sealed class Staff
{
    /// <summary>First and last column of the staff.</summary>
    public int Left, Right;

    /// <summary>Row of each line (0 = top) at every column of the picture; beyond the staff's ends the last value goes on.</summary>
    public float[][] Lines = [];

    /// <summary>0 = the left page of a sheet with two pages (or the only one), 1 = the right one.</summary>
    public int Side;

    public double Y(int line, double x) => Lines[line][Math.Clamp((int)Math.Round(x), 0, Lines[line].Length - 1)];
    public double Top(double x) => Y(0, x);
    public double Bottom(double x) => Y(4, x);

    /// <summary>The distance between two lines at this column.</summary>
    public double Interline(double x) => (Bottom(x) - Top(x)) / 4;

    /// <summary>Half-interline steps above the bottom line: 0 = bottom line, 8 = top line, 10 = first ledger line above.</summary>
    public double Step(double x, double y) => (Bottom(x) - y) / (Interline(x) / 2);

    /// <summary>The row of a step (see <see cref="Step"/>) at this column.</summary>
    public double YOf(double step, double x) => Bottom(x) - step * Interline(x) / 2;
}

/// <summary>The staves played together: joined at their left end by a line or a bracket.</summary>
internal sealed class StaffSystem
{
    public List<Staff> Staves = [];
    public int Left => Staves.Min(s => s.Left);
    public int Right => Staves.Max(s => s.Right);
}

internal static class StaffFinder
{
    /// <summary>Thickness of a staff line and of the space between two: the most common runs of ink and of white down the columns.</summary>
    public static (int Line, int Space) LineAndSpace(Ink ink)
    {
        var black = new int[256];
        var white = new int[256];
        var runs = new List<(int Start, int Length)>();
        for (int x = 0; x < ink.Width; x += 3)
        {
            ink.ColumnRuns(x, 0, ink.Height - 1, runs);
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].Length < 256) black[runs[i].Length]++;
                if (i + 1 < runs.Count)
                {
                    int gap = runs[i + 1].Start - runs[i].Start - runs[i].Length;
                    if (gap < 256) white[gap]++;
                }
            }
        }
        int line = Math.Max(1, Array.IndexOf(black, black.Skip(1).Max(), 1));
        for (int i = 0; i <= line + 2 && i < white.Length; i++) white[i] = 0;
        return (line, Math.Max(2, Array.IndexOf(white, white.Max())));
    }

    /// <summary>
    /// The staves of the page. The page is cut into strips; in each, the rows where thin ink runs across most of the
    /// strip are the lines, five of them an interline apart are a piece of staff; pieces at the same height in strips
    /// side by side are one staff. Then every line is followed column by column.
    /// </summary>
    public static List<Staff> Find(Ink ink, int line, int space)
    {
        int inter = line + space, thin = line + Math.Max(2, line / 2);
        int strips = Math.Max(6, ink.Width / (10 * inter));
        int stripWidth = ink.Width / strips;
        var runs = new List<(int Start, int Length)>();
        var pieces = new List<(int Strip, double[] Y)>();
        for (int s = 0; s < strips; s++)
        {
            var rows = new int[ink.Height];
            for (int x = s * stripWidth; x < (s + 1) * stripWidth; x++)
            {
                ink.ColumnRuns(x, 0, ink.Height - 1, runs);
                foreach (var (start, length) in runs)
                    if (length <= thin)
                        for (int y = start; y < start + length; y++) rows[y]++;
            }
            var centres = new List<double>();
            for (int y = 0; y < ink.Height; y++)
            {
                if (rows[y] < 0.4 * stripWidth) continue;
                int from = y;
                long weight = 0, sum = 0;
                while (y < ink.Height && rows[y] >= 0.4 * stripWidth) { weight += rows[y]; sum += (long)rows[y] * y; y++; }
                if (y - from <= thin + 1) centres.Add((double)sum / weight);
            }
            for (int i = 0; i + 4 < centres.Count; i++)
            {
                bool even = true;
                for (int k = 0; k < 4 && even; k++) even = Math.Abs(centres[i + k + 1] - centres[i + k] - inter) < 0.25 * inter;
                if (!even) continue;
                pieces.Add((s, centres.Skip(i).Take(5).ToArray()));
                i += 4;
            }
        }

        // Pieces at the same height in neighbouring strips are one staff
        var chains = new List<List<(int Strip, double[] Y)>>();
        foreach (var piece in pieces.OrderBy(p => p.Strip))
        {
            var chain = chains.FirstOrDefault(c => piece.Strip - c[^1].Strip is 1 or 2 && Math.Abs(c[^1].Y[0] - piece.Y[0]) < 0.6 * inter);
            if (chain == null) chains.Add(chain = []);
            chain.Add(piece);
        }

        bool twoPages = ink.Width > 1.25 * ink.Height;
        // Where the music is dense the lines show in too few columns of a strip, and the staff comes out as two chains,
        // left and right of the gap: at the same height they are one staff (not across the fold of a sheet of two pages)
        chains = chains.OrderBy(c => c[0].Strip).ToList();
        for (int i = 0; i < chains.Count; i++)
            for (int j = i + 1; j < chains.Count; j++)
            {
                var (a, b) = (chains[i], chains[j]);
                if (b[0].Strip <= a[^1].Strip || Math.Abs(a[^1].Y[0] - b[0].Y[0]) >= 0.6 * inter) continue;
                if (twoPages && a[^1].Strip < strips / 2 != b[0].Strip < strips / 2) continue;
                a.AddRange(b);
                chains.RemoveAt(j--);
            }

        var staves = new List<Staff>();
        var whole = new Dictionary<Staff, int>();   // columns where all five lines of the staff are there
        foreach (var chain in chains.Where(c => c.Count >= 2))
        {
            var staff = new Staff { Lines = new float[5][] };
            for (int k = 0; k < 5; k++) staff.Lines[k] = Follow(ink, chain, k, stripWidth, inter, thin, runs);
            // Where the staff begins and ends: the columns where its lines are there
            var present = new bool[ink.Width];
            for (int x = 0; x < ink.Width; x++)
            {
                int n = 0;
                for (int k = 0; k < 5; k++)
                {
                    int y = (int)Math.Round(staff.Lines[k][x]);
                    if (ink[x, y] || ink[x, y - 1] || ink[x, y + 1]) n++;
                }
                present[x] = n >= 4;
                if (n == 5) whole[staff] = whole.GetValueOrDefault(staff) + 1;
            }
            int middle = (chain[0].Strip + chain[^1].Strip + 1) * stripWidth / 2;
            int left = middle, right = middle, gap = 0;
            for (int x = middle; x >= 0 && gap <= 2 * inter; x--) { if (present[x]) { left = x; gap = 0; } else gap++; }
            gap = 0;
            for (int x = middle; x < ink.Width && gap <= 2 * inter; x++) { if (present[x]) { right = x; gap = 0; } else gap++; }
            if (right - left < 8 * inter) continue;
            // Letters and brackets before the staff may lie on its rows: the staff begins at the line that closes it on
            // the left, or where its five lines really start together
            int edge = -1, together = -1, run = 0;
            for (int x = left; x <= left + 6 * inter && x < ink.Width && edge < 0; x++)
            {
                bool full = true;
                for (int y = (int)Math.Round(staff.Lines[0][x]); y <= (int)Math.Round(staff.Lines[4][x]) && full; y++) full = ink[x, y];
                if (full) edge = x;
                run = present[x] ? run + 1 : 0;
                if (run >= inter && together < 0) together = x - run + 1;
            }
            // (a staff with no line at its start whose five lines run for three spaces before the first upright line:
            // that line is the repeat sign after the clef, not the staff's edge)
            if (edge >= 0 && together >= 0 && edge - together > 3 * inter) edge = -1;
            left = edge >= 0 ? edge : together >= 0 ? together : left;
            staff.Left = left;
            staff.Right = right;
            staff.Side = twoPages && (left + right) / 2 > ink.Width / 2 ? 1 : 0;
            staves.Add(staff);
        }
        // A row of notes on the same ledger line makes five even lines with four of the staff next to it: two staves
        // that lie one on the other are one, the one whose five lines are all there in more columns
        for (int i = 0; i < staves.Count; i++)
            for (int j = staves.Count - 1; j > i; j--)
            {
                var (a, b) = (staves[i], staves[j]);
                int x = (Math.Max(a.Left, b.Left) + Math.Min(a.Right, b.Right)) / 2;
                if (a.Side != b.Side || Math.Min(a.Right, b.Right) <= Math.Max(a.Left, b.Left) || Math.Abs(a.Top(x) - b.Top(x)) >= 3 * inter) continue;
                bool keepA = whole.GetValueOrDefault(a) >= whole.GetValueOrDefault(b);
                staves.RemoveAt(keepA ? j : i);
                if (!keepA) { i--; break; }
            }
        return staves.OrderBy(s => s.Side).ThenBy(s => s.Lines[0][(s.Left + s.Right) / 2]).ToList();
    }

    /// <summary>One line of a staff at every column: the thin run nearest to where the pieces say it is, smoothed.</summary>
    private static float[] Follow(Ink ink, List<(int Strip, double[] Y)> chain, int k, int stripWidth, int inter, int thin, List<(int Start, int Length)> runs)
    {
        var seen = new float[ink.Width];
        Array.Fill(seen, float.NaN);
        double Guess(int x)
        {
            double centre0 = (chain[0].Strip + 0.5) * stripWidth, centreN = (chain[^1].Strip + 0.5) * stripWidth;
            if (x <= centre0) return chain[0].Y[k];
            if (x >= centreN) return chain[^1].Y[k];
            for (int i = 0; i + 1 < chain.Count; i++)
            {
                double a = (chain[i].Strip + 0.5) * stripWidth, b = (chain[i + 1].Strip + 0.5) * stripWidth;
                if (x >= a && x <= b) return chain[i].Y[k] + (chain[i + 1].Y[k] - chain[i].Y[k]) * (x - a) / (b - a);
            }
            return chain[^1].Y[k];
        }
        int from = Math.Max(0, chain[0].Strip * stripWidth - 40 * inter), to = Math.Min(ink.Width - 1, (chain[^1].Strip + 1) * stripWidth + 40 * inter);
        // Beyond the last piece on the right the line is followed from where it was last seen: the corner of a page that
        // curls in the scan takes it more than half a space away from where the last piece left it (p249). (Not on the
        // left: there the clef and the key signature lie on the lines)
        var guessed = new double[ink.Width];
        int last = (int)((chain[^1].Strip + 0.5) * stripWidth);
        double drift = 0;
        var offsets = new Queue<double>();
        for (int x = from; x <= to; x++)
        {
            double guess = guessed[x] = Guess(x) + drift;
            ink.ColumnRuns(x, (int)(guess - 0.4 * inter), (int)(guess + 0.4 * inter), runs);
            double best = double.NaN;
            foreach (var (start, length) in runs)
            {
                if (length > thin) continue;
                double centre = start + (length - 1) / 2.0;
                if (double.IsNaN(best) || Math.Abs(centre - guess) < Math.Abs(best - guess)) best = centre;
            }
            if (double.IsNaN(best)) continue;
            seen[x] = (float)best;
            // (the middle value of the last three spaces of columns: the outline of a head on the line pulls fewer than half of them)
            if (x <= last) continue;
            offsets.Enqueue(best - Guess(x));
            if (offsets.Count > 3 * inter) offsets.Dequeue();
            if (offsets.Count >= inter) drift = offsets.Order().ElementAt(offsets.Count / 2);
        }
        // Smoothed over two interlines; where nothing was seen the guess stands
        var line = new float[ink.Width];
        int half = inter;
        double sum = 0;
        int count = 0, head = from - half - 1;
        for (int x = 0; x < ink.Width; x++)
        {
            int lo = Math.Max(from, x - half), hi = Math.Min(to, x + half);
            sum = 0; count = 0;
            for (int i = lo; i <= hi; i += 2)
                if (!float.IsNaN(seen[i])) { sum += seen[i]; count++; }
            line[x] = count >= 3 ? (float)(sum / count) : (float)guessed[Math.Clamp(x, from, to)];
        }
        _ = head;
        return line;
    }

    /// <summary>The ink without the staff lines: a line is taken out wherever nothing taller than a line crosses it.</summary>
    public static Ink WithoutLines(Ink ink, List<Staff> staves, int line)
    {
        var clean = ink.Copy();
        int thin = line + Math.Max(2, line / 2);
        foreach (var staff in staves)
            for (int k = 0; k < 5; k++)
                for (int x = Math.Max(0, staff.Left - 4 * line); x <= Math.Min(ink.Width - 1, staff.Right + 4 * line); x++)
                {
                    int y = (int)Math.Round(staff.Lines[k][x]);
                    var (top, bottom) = ink.RunThrough(x, y);
                    if (top < 0) (top, bottom) = ink.RunThrough(x, y - 1);
                    if (top < 0) (top, bottom) = ink.RunThrough(x, y + 1);
                    if (top < 0 || bottom - top + 1 > thin) continue;
                    for (int r = top; r <= bottom; r++) clean.Bits[r * ink.Width + x] = false;
                }
        return clean;
    }

    /// <summary>Staves one under the other are a system when ink joins them at their left end (the system's line, a bracket).</summary>
    public static List<StaffSystem> Systems(Ink ink, List<Staff> staves, int inter)
    {
        var systems = new List<StaffSystem>();
        foreach (var staff in staves)
        {
            var last = systems.Count > 0 ? systems[^1] : null;
            var above = last?.Staves[^1];
            if (above != null && above.Side == staff.Side && Joined(ink, above, staff, inter)) last!.Staves.Add(staff);
            else systems.Add(new StaffSystem { Staves = [staff] });
        }
        return systems;
    }

    private static bool Joined(Ink ink, Staff above, Staff below, int inter)
    {
        if (Math.Abs(above.Left - below.Left) > 3 * inter) return false;
        for (int x = Math.Max(0, below.Left - inter); x <= below.Left + 2 * inter && x < ink.Width; x++)
        {
            int from = (int)above.Bottom(x) + 1, to = (int)below.Top(x) - 1;
            if (to - from > 30 * inter) return false;
            int white = 0;
            for (int y = from; y <= to; y++) if (!ink[x, y]) white++;
            if (white <= 2) return true;
        }
        return false;
    }
}
