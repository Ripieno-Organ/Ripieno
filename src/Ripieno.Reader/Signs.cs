namespace Ripieno.Reader;

/// <summary>A sharp, a flat or a natural found on the page: where it stands and what it does (+1, -1, 0).</summary>
internal sealed record Sign(double X, double Y, int Alter, Blob Blob);

/// <summary>A rest found on the page: where it stands and how long it is, in quarters (0 = a whole bar).</summary>
internal sealed record Rest(double X, double Y, double Quarters, Blob Blob);

/// <summary>Sharps, flats, naturals and rests: pieces of ink told apart by their upright strokes and their size.</summary>
internal sealed class SignFinder(Ink clean, int inter)
{
    /// <summary>The upright strokes of a piece: runs of ink at least <paramref name="share"/> of its height, grouped by column.</summary>
    private List<(int Left, int Right, int Top, int Bottom)> Strokes(Blob b, double share)
    {
        var strokes = new List<(int Left, int Right, int Top, int Bottom)>();
        var runs = new List<(int Start, int Length)>();
        int start = -1, top = 0, bottom = 0;
        for (int x = b.Left; x <= b.Right + 1; x++)
        {
            (int Start, int Length) longest = (0, 0);
            if (x <= b.Right)
            {
                clean.ColumnRuns(x, b.Top, b.Bottom, runs);
                foreach (var r in runs) if (r.Length > longest.Length) longest = r;
            }
            bool tall = longest.Length >= share * b.Height;
            if (tall && start < 0) { start = x; top = longest.Start; bottom = longest.Start + longest.Length - 1; }
            else if (tall) { top = Math.Min(top, longest.Start); bottom = Math.Max(bottom, longest.Start + longest.Length - 1); }
            else if (start >= 0) { strokes.Add((start, x - 1, top, bottom)); start = -1; }
        }
        return strokes;
    }

    /// <summary>
    /// The accidentals of the page. A sharp has two upright strokes nearly as tall as itself; a natural has two shorter
    /// ones, the left from the top and the right to the bottom; a flat has one on its left and its bowl low on the right.
    /// </summary>
    /// <param name="heads">The filled heads found: a piece with a head in it is a note. What passed for a head on the stroke of a sharp is taken out of the list.</param>
    /// <param name="pieceOf">The piece each point of the clean ink belongs to (the labels the blobs were found with).</param>
    public List<Sign> Signs(List<Blob> blobs, List<(double X, double Y)> heads, int[]? pieceOf = null)
    {
        var signs = new List<Sign>();
        // The ink of one piece inside a box: what another sign printed close to it has there is not its own
        // (the foot of the bracket «(» over the stroke of the next flat, p244)
        int Own(Blob b, double left, double top, double right, double bottom)
        {
            if (pieceOf == null) return clean.Count(left, top, right, bottom);
            int x0 = Math.Max(0, (int)Math.Round(left)), x1 = Math.Min(clean.Width - 1, (int)Math.Round(right));
            int y0 = Math.Max(0, (int)Math.Round(top)), y1 = Math.Min(clean.Height - 1, (int)Math.Round(bottom));
            int n = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++) if (pieceOf[y * clean.Width + x] == b.Label) n++;
            return n;
        }
        foreach (var b in blobs)
        {
            if (b.Height < 1.7 * inter || b.Height > 4.0 * inter || b.Width < 0.4 * inter || b.Width > 1.5 * inter) continue;
            var strokes = Strokes(b, 0.5);
            var inside = heads.Where(h => h.X >= b.Left - 0.2 * inter && h.X <= b.Right + 0.2 * inter && h.Y >= b.Top && h.Y <= b.Bottom).ToList();
            // (where a cross bar of a bold sharp meets one of its strokes the ink is as thick as a small head: a head
            // stands beside its stem, and this lies on the stroke itself, in a piece with the two tall strokes of a sharp,
            // one as long as the other - the stem of an eighth and the inner edge of its bold flag are not)
            if (inside.Count > 0 && strokes.Count == 2 && strokes[1].Left - strokes[0].Right >= 0.15 * inter
                && strokes.All(s => s.Bottom - s.Top + 1 >= 0.68 * b.Height)
                && Math.Abs((strokes[0].Bottom - strokes[0].Top) - (strokes[1].Bottom - strokes[1].Top)) <= 0.15 * b.Height
                && inside.All(h => strokes.Any(s => h.X >= s.Left - 1 && h.X <= s.Right + 1)))
            {
                heads.RemoveAll(inside.Contains);
                inside.Clear();
            }
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - b.X) < 1.5 * inter && Math.Abs(probe.Y - b.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  segno? pezzo x {b.Left}..{b.Right} y {b.Top}..{b.Bottom}, teste dentro {inside.Count}, tratti dritti: {string.Join(" ", strokes.Select(s => $"x {s.Left}..{s.Right} y {s.Top}..{s.Bottom}"))}"));
            if (inside.Count > 0) continue;   // a note
            if (strokes.Count == 2 && strokes[1].Left - strokes[0].Right >= 0.15 * inter)
            {
                var (l, r) = (strokes[0], strokes[1]);
                double tallL = (l.Bottom - l.Top + 1.0) / b.Height, tallR = (r.Bottom - r.Top + 1.0) / b.Height;
                // The left stroke of a natural stands higher than its right one; in a sharp it is the right one that
                // stands a little higher, and both are nearly as tall as the sign
                double lean = ((l.Top + l.Bottom) - (r.Top + r.Bottom)) / 2.0 / b.Height;
                // (and its right stroke is its right side: an eighth rest whose hook reaches further right than the
                // stroke of its stem has the same two strokes - of 2138 naturals of a book, 34 have ink a third of
                // their width past the right stroke)
                if (lean < -0.1 && l.Top - b.Top <= 0.15 * b.Height && b.Bottom - r.Bottom <= 0.15 * b.Height && b.Right - r.Right <= 0.34 * b.Width)
                    signs.Add(new Sign(b.X, (b.Top + b.Bottom) / 2.0, 0, b));
                else if (lean >= -0.1 && tallL >= 0.68 && tallR >= 0.68) signs.Add(new Sign(b.X, (b.Top + b.Bottom) / 2.0, 1, b));
            }
            else if (strokes.Count == 1 && strokes[0].Right - b.Left <= 0.4 * b.Width && strokes[0].Bottom - strokes[0].Top + 1 >= 0.8 * b.Height && b.Height <= 3.6 * inter)
            {
                // The bowl: ink low on the right, none high on the right
                double middle = (b.Top + b.Bottom) / 2.0, edge = strokes[0].Right + 1;
                int low = Own(b, edge, middle, b.Right, b.Bottom), high = Own(b, edge, b.Top, b.Right, middle - 0.2 * b.Height);
                if (low > 0.25 * inter * inter && high < 0.15 * low) signs.Add(new Sign(b.X, b.Bottom - 0.5 * inter, -1, b));
            }
        }
        // A flat whose bowl meets its stem only where two staff lines pass (the flat of a space): with the lines taken
        // away it is a bare stem and, touching it low on the right, a small piece - the bowl
        foreach (var stem in blobs)
        {
            if (stem.Width > 0.55 * inter || stem.Height < 2.3 * inter || stem.Height > 3.6 * inter || stem.Area < 0.6 * stem.Width * stem.Height) continue;
            foreach (var bowl in blobs)
            {
                if (bowl.Left - stem.Right is < 0 or > 3 || bowl.Width < 0.6 * inter || bowl.Width > 1.3 * inter || bowl.Height < 1.2 * inter || bowl.Height > 2.0 * inter) continue;
                if (Math.Abs(bowl.Bottom - stem.Bottom) > 0.3 * inter || bowl.Top < stem.Top + 0.3 * stem.Height || bowl.Area > 0.75 * bowl.Width * bowl.Height) continue;
                if (heads.Any(h => h.X >= stem.Left - 0.2 * inter && h.X <= bowl.Right + 0.2 * inter && h.Y >= stem.Top && h.Y <= stem.Bottom)) continue;
                var whole = new Blob(stem.Left, stem.Top, bowl.Right, stem.Bottom, stem.Area + bowl.Area, (stem.Left + bowl.Right) / 2.0, (stem.Top + stem.Bottom) / 2.0, stem.Label);
                signs.Add(new Sign(whole.X, whole.Bottom - 0.5 * inter, -1, whole));
            }
        }
        return signs;
    }

    /// <summary>
    /// The stems of the flats of a key signature: thin upright strokes, taller than a time figure and shorter than a
    /// clef, a flat's width apart, in a row that holds the column <paramref name="at"/> (a flat already found). Flats
    /// printed close together run into one piece of ink, or lose their bowl with the staff lines; their stems stay.
    /// </summary>
    public List<int> FlatStems(Staff staff, double at, double from, double to, List<(double X, double Y)> heads)
    {
        var stems = new List<(int Left, int Right, int Top, int Bottom)>();
        var runs = new List<(int Start, int Length)>();
        int start = -1, top = 0, bottom = 0;
        for (int x = (int)from; x <= (int)to + 1; x++)
        {
            double si = staff.Interline(x);
            (int Start, int Length) longest = (0, 0);
            if (x <= (int)to)
            {
                clean.ColumnRuns(x, (int)(staff.Top(x) - 2.5 * si), (int)(staff.Bottom(x) + 1.5 * si), runs);
                foreach (var r in runs) if (r.Length > longest.Length) longest = r;
            }
            bool tall = longest.Length >= 2.35 * si && longest.Length <= 3.9 * si;
            if (tall && start < 0) { start = x; top = longest.Start; bottom = longest.Start + longest.Length - 1; }
            else if (tall) { top = Math.Min(top, longest.Start); bottom = Math.Max(bottom, longest.Start + longest.Length - 1); }
            else if (start >= 0)
            {
                var stem = (Left: start, Right: x - 1, Top: top, Bottom: bottom);
                start = -1;
                if (stem.Right - stem.Left + 1 > 0.5 * si) continue;
                // The stem of a note has its head beside one of its ends
                if (heads.Any(h => Math.Abs(h.X - stem.Left) < 1.3 * si && h.Y > stem.Top - 0.6 * si && h.Y < stem.Bottom + 0.6 * si)) continue;
                stems.Add(stem);
            }
        }
        int first = stems.FindIndex(s => Math.Abs(s.Left - at) < 0.6 * inter);
        if (first < 0) return [];
        int last = first;
        bool Next(int a, int b) => stems[b].Left - stems[a].Left is var gap && gap >= 0.6 * staff.Interline(at) && gap <= 1.7 * staff.Interline(at);
        while (first > 0 && Next(first - 1, first)) first--;
        while (last + 1 < stems.Count && Next(last, last + 1)) last++;
        return stems.Skip(first).Take(last - first + 1).Select(s => s.Left).ToList();
    }

    /// <summary>
    /// The rests of a staff: a block hanging from a line (a whole bar) or sitting on one (a half), the tall squiggle of
    /// a quarter, the shorter hook of an eighth. Only inside the staff, away from the notes.
    /// </summary>
    /// <param name="keyboardTop">The upper staff of a keyboard: the quarter rest of its lower voice may be printed between the two staves.</param>
    public List<Rest> Rests(Staff staff, List<Blob> blobs, List<Head> heads, List<Stem> stems, List<Sign> signs, double from, bool keyboardTop = false, Staff? above = null, Staff? below = null)
    {
        var rests = new List<Rest>();
        // A page may print the choir on larger staves than the organ, and a rest is as large as the staff it stands on:
        // on a staff clearly larger than most of the page (a tenth and more) the rests are measured by its own interline
        double own = staff.Interline((staff.Left + staff.Right) / 2.0), u = own - inter >= 0.1 * inter ? own : inter;
        // Taking the staff lines out cuts a rest into pieces where it crosses them: pieces one above the other are one sign
        var pieces = new List<Blob>();
        // (a bold print on a small staff draws its rests larger: up to 1.4 interlines wide and 3.8 tall)
        bool Squiggle(Blob b) => b.Width >= 0.55 * u && b.Width <= 1.4 * u && b.Height >= 2.3 * u && b.Height <= 3.8 * u;
        // The bends of a bold quarter rest overlap in its middle columns, which look like one upright stroke; a sharp or
        // a natural has two, a flat or a bracket has its stroke at one side
        bool Bends(Blob b)
        {
            var strokes = Strokes(b, 0.55);
            if (strokes.Count == 0) return true;
            double middle = (strokes[0].Left + strokes[0].Right) / 2.0 - b.Left;
            return strokes.Count == 1 && middle >= 0.36 * b.Width && middle <= 0.64 * b.Width;
        }
        // A quarter rest begins with a thin stroke at its top; the two figures of a time signature run together, as
        // tall and as wide, begin with the arc of a figure
        bool ThinTop(Blob b)
        {
            // (where it crosses a staff line what is left of the line makes it wide: two thin rows over the line are
            // its thin top already, and the rows on the line never tell)
            int rows = 1 + (int)(0.1 * b.Height), seen = 0;
            for (int y = b.Top; seen < rows && y <= b.Top + (int)(0.25 * b.Height); y++)
            {
                double step = staff.Step(b.X, y);
                if (step > -0.5 && step < 8.5 && Math.Abs(step - Math.Round(step / 2) * 2) < 0.4)
                {
                    if (seen >= 2) return true;
                    continue;
                }
                seen++;
                int left = b.Left, right = b.Right;
                while (left <= right && !clean[left, y]) left++;
                while (right >= left && !clean[right, y]) right--;
                if (right - left + 1 > 0.45 * u) return false;
            }
            return true;
        }
        // The foot of an eighth rest is one thin stroke that slants down to the left; a quarter rest ends in a thick
        // hook, and the stem of a note whose head was not seen stands upright
        bool ThinFoot(Blob b)
        {
            int rows = 0;
            double first = 0, last = 0;
            for (int y = b.Bottom - (int)(0.4 * b.Height); y <= b.Bottom; y++)
            {
                int left = b.Left, right = b.Right;
                while (left <= right && !clean[left, y]) left++;
                while (right >= left && !clean[right, y]) right--;
                if (right < left) continue;
                if (right - left + 1 > 0.45 * u) return false;
                last = (left + right) / 2.0;
                if (rows++ == 0) first = last;
            }
            if (rows < 0.2 * b.Height || first - last < 0.2 * u) return false;
            // (and it hangs from a thick dot with its hook: a bracket «)» slants the same way, thin all along)
            for (int y = b.Top; y <= b.Top + (int)(0.45 * b.Height); y++)
            {
                int left = b.Left, right = b.Right;
                while (left <= right && !clean[left, y]) left++;
                while (right >= left && !clean[right, y]) right--;
                if (right - left + 1 >= 0.6 * u) return true;
            }
            return false;
        }
        // A sixteenth rest has two hooks, each hanging from a thick dot, one a staff space under the other; an eighth
        // rest has one. The dots are the only rows of the sign with a stretch of ink half a space wide
        int Hooks(Blob b)
        {
            int hooks = 0, rows = 0;
            for (int y = b.Top; y <= b.Bottom + 1; y++)
            {
                int longest = 0, run = 0;
                for (int x = b.Left; y <= b.Bottom && x <= b.Right; x++)
                {
                    run = clean[x, y] ? run + 1 : 0;
                    longest = Math.Max(longest, run);
                }
                if (longest >= 0.4 * u) rows++;
                else { if (rows >= 0.25 * u) hooks++; rows = 0; }
            }
            return hooks;
        }
        // The sixteenth rest of a bold print: wider than any other rest (its upper hook stands right of the lower one),
        // nearly three spaces tall, two thick knobs one under the other and a thin foot under them. Its stroke is as
        // thick as the rows `Hooks` counts, so the knobs are counted here by rows 0.6 of a space wide. Inside the
        // staff or, with two voices, across its top or bottom line (p250 b4-b6)
        bool BoldSixteenth(Blob b)
        {
            if (b.Width < 1.25 * u || b.Width > 1.85 * u || b.Height < 2.6 * u || b.Height > 3.3 * u) return false;
            if (b.Area < 0.35 * b.Width * b.Height || b.Area > 0.6 * b.Width * b.Height) return false;
            if (b.Bottom < staff.Top(b.X) + 0.4 * u || b.Top > staff.Bottom(b.X) - 0.4 * u || b.Top < staff.Top(b.X) - 2.3 * u || b.Bottom > staff.Bottom(b.X) + 2.3 * u) return false;
            // (the foot: what is left under the lower knob, most of a space tall)
            return BoldKnobs(b, out int last) == 2 && b.Bottom - last >= 0.6 * u && !SlantsRight(b);
        }
        // Its eighth rest: one such knob at the top and its foot, nearly half a space thick - `Hooks` counts the foot
        // for a second hook and `ThinFoot` finds it too wide. Inside the staff or across its top or bottom line (p251 b7)
        bool BoldEighth(Blob b)
        {
            if (b.Width < 1.0 * u || b.Width > 1.45 * u || b.Height < 1.8 * u || b.Height > 2.45 * u) return false;
            if (b.Area < 0.35 * b.Width * b.Height || b.Area > 0.58 * b.Width * b.Height) return false;
            if (b.Bottom < staff.Top(b.X) + 0.4 * u || b.Top > staff.Bottom(b.X) - 0.4 * u || b.Top < staff.Top(b.X) - 1.3 * u || b.Bottom > staff.Bottom(b.X) + 1.3 * u) return false;
            if (BoldKnobs(b, out int last) != 1 || last - b.Top > 0.55 * b.Height || b.Bottom - last < 0.6 * u || SlantsRight(b)) return false;
            // (its foot is thin and slants down to the left - the bold figure «1» of a psalm tone stands upright on a
            // wide flat foot, p018, p030: measured off the staff lines, where what is left of a line widens it)
            double first = double.NaN, end = double.NaN;
            for (int y = b.Bottom - (int)(0.45 * b.Height); y <= b.Bottom; y++)
            {
                double step = staff.Step(b.X, y);
                if (Math.Abs(step - Math.Round(step / 2) * 2) < 0.3) continue;
                int left = b.Left, right = b.Right;
                while (left <= right && !clean[left, y]) left++;
                while (right >= left && !clean[right, y]) right--;
                if (right < left) continue;
                if (right - left + 1 > 0.6 * u) return false;
                end = (left + right) / 2.0;
                if (double.IsNaN(first)) first = end;
            }
            return first - end >= 0.2 * u;
        }
        // The knobs of a bold rest: runs of rows with a stretch of ink 0.6 of a space wide, 0.4 of a space tall or more
        // (`last`: the row under the lowest)
        int BoldKnobs(Blob b, out int last)
        {
            int knobs = 0, rows = 0;
            last = b.Top;
            for (int y = b.Top; y <= b.Bottom + 1; y++)
            {
                int longest = 0, run = 0;
                for (int x = b.Left; y <= b.Bottom && x <= b.Right; x++)
                {
                    run = clean[x, y] ? run + 1 : 0;
                    longest = Math.Max(longest, run);
                }
                if (longest >= 0.6 * u) rows++;
                else { if (rows >= 0.4 * u) { knobs++; last = y; } rows = 0; }
            }
            return knobs;
        }
        // The stroke of an eighth rest goes down to the left from its hook. A foot that slants down to the right is the
        // beginning of a slur that an augmentation dot stands over, the two taken for one sign
        bool SlantsRight(Blob b)
        {
            int rows = 0;
            double first = 0, last = 0;
            for (int y = b.Bottom - (int)(0.4 * b.Height); y <= b.Bottom; y++)
            {
                int left = b.Left, right = b.Right;
                while (left <= right && !clean[left, y]) left++;
                while (right >= left && !clean[right, y]) right--;
                if (right < left) continue;
                last = (left + right) / 2.0;
                if (rows++ == 0) first = last;
            }
            return rows >= 3 && last - first > 0.25 * u;
        }
        // The quarter rest of a voice may be pushed wholly out of the staff, right over or under a note of the other
        // voice: all bends, thin at its top, in the column of a head of this staff, and nearer to this staff than to
        // the next one (whose own voice may have its rest pushed out towards this one)
        // (or mostly out: a tall one whose middle is beyond the outer line still has its end a space and a half inside -
        // then always in the column of a head, and as full of ink as a rest is: a scratch of the pen is a thin line)
        bool Outside(Blob b) => Squiggle(b) && (Beyond(b, 0.8, 3.9, 0.3) || (Beyond(b, 1.5, 3.9) && b.Area >= 0.27 * b.Width * b.Height))
            && Strokes(b, 0.45).Count <= 1 && Bends(b) && ThinTop(b);
        // So may its eighth rest be, beside the quarter rest of the same voice: one hook with its thin foot, close under
        // the staff (further away the commas and brackets of the words have that shape, and over the staff the comma
        // of a breath; a «t» of «legato» has it too, with the letters of its word right beside it)
        bool OutsideEighth(Blob b) => b.Width >= 0.55 * u && b.Width <= 1.25 * u && b.Height >= 1.4 * u && b.Height < 2.3 * u && b.Area <= 0.5 * b.Width * b.Height
            && b.Top > staff.Bottom(b.X) && Beyond(b, 0, 2.5) && Hooks(b) == 1 && !SlantsRight(b)
            && !blobs.Any(o => o != b && Math.Max(o.Left - b.Right, b.Left - o.Right) < 0.8 * u && Math.Min(o.Bottom, b.Bottom) - Math.Max(o.Top, b.Top) >= 0.5 * Math.Min(o.Height, b.Height));
        // Over the staff the comma of a breath has that shape: there it is a rest only on the side of the staff where
        // the quarter rest of the same voice was pushed out too, not far from it
        var pushed = blobs.Where(Outside).ToList();
        bool OverEighth(Blob b) => b.Width >= 0.55 * u && b.Width <= 1.25 * u && b.Height >= 1.4 * u && b.Height < 2.3 * u && b.Area <= 0.5 * b.Width * b.Height
            && b.Bottom < staff.Top(b.X) + 0.3 * u && b.Top >= staff.Top(b.X) - 2.8 * u && Hooks(b) == 1 && !SlantsRight(b)
            && (above == null || (b.Top + b.Bottom) / 2.0 - above.Bottom(b.X) > staff.Top(b.X) - (b.Top + b.Bottom) / 2.0)
            && pushed.Any(q => q.Bottom < staff.Top(q.X) + 0.8 * u && Math.Abs(q.X - b.X) < 14 * u);
        // With two voices on the staff the eighth rest of each is moved up or down too, until it stands across the
        // top or the bottom line: still partly inside the staff, which no comma of the words or of a breath is
        // (as wide as the eighth rest inside the staff may be, with its thin foot)
        bool EdgeEighth(Blob b) => b.Width >= 0.55 * u && (b.Width <= 1.25 * u || b.Width <= 1.4 * u && ThinFoot(b)) && b.Height >= 1.4 * u && b.Height < 2.3 * u && b.Area <= 0.5 * b.Width * b.Height
            && b.Bottom >= staff.Top(b.X) + 0.4 * u && b.Top <= staff.Bottom(b.X) - 0.4 * u && b.Top >= staff.Top(b.X) - 1.3 * u && b.Bottom <= staff.Bottom(b.X) + 1.3 * u
            && Hooks(b) == 1 && !SlantsRight(b)
            // (a flat the signs did not know stands as high before a note on the top line: it has an upright stroke, the
            // foot of a rest slants - printed steep it is one thin stroke too, but in the middle of the sign, under its
            // hook: the stroke of a flat is its left edge, p250 b4)
            && Strokes(b, 0.7) is var upright && (upright.Count == 0 || upright is [var foot] && foot.Left - b.Left >= 0.3 * b.Width && foot.Right - foot.Left + 1 <= 0.25 * u);
        // (touch: a rest whose end stands that near the staff needs no head in its column - the other voice may be
        // silent for the whole bar, its block rest in the middle of the staff)
        bool Beyond(Blob b, double inside, double far, double touch = -1)
        {
            double top = staff.Top(b.X), bottom = staff.Bottom(b.X), middle = (b.Top + b.Bottom) / 2.0;
            bool over = b.Bottom < top + inside * u && b.Top >= top - far * u, under = b.Top > bottom - inside * u && b.Bottom <= bottom + far * u;
            if (!over && !under) return false;
            if (over && above != null && middle - above.Bottom(b.X) <= top - middle) return false;
            if (under && below != null && below.Top(b.X) - middle <= middle - bottom) return false;
            if (over ? top - b.Bottom <= touch * u : b.Top - bottom <= touch * u) return true;
            return heads.Any(h => Math.Abs(h.X - b.X) < 1.0 * u && h.Y > top - 1.5 * u && h.Y < bottom + 1.5 * u);
        }
        // Pushed half out of the staff, it is told as the one wholly out is: all bends, thin at its top, right over or
        // under a note of the other voice (in its very column, and touching no stem: a flag hangs from one)
        bool OverNote(Blob b) => Strokes(b, 0.45).Count <= 1 && Bends(b) && ThinTop(b) && !stems.Any(s => s.X >= b.Left - 0.2 * u && s.X <= b.Right + 0.2 * u && s.Top <= b.Bottom && s.Bottom >= b.Top)
            && heads.Any(h => Math.Abs(h.X - (b.Left + b.Right) / 2.0) < 0.5 * u && (h.Y > b.Bottom || h.Y < b.Top) && h.Y > staff.Top(b.X) - 1.5 * u && h.Y < staff.Bottom(b.X) + 1.5 * u);
        foreach (var b in blobs)
        {
            if (b.X <= from || b.X >= staff.Right - 0.5 * u || b.Width > 1.9 * u) continue;
            double top = staff.Top(b.X), bottom = staff.Bottom(b.X);
            void Why(string reason)
            {
                if (PageReading.Probe is { } p && Math.Abs(p.X - b.X) < 1.5 * u && Math.Abs(p.Y - b.Y) < 1.5 * u)
                    Console.Error.WriteLine(FormattableString.Invariant($"  pausa? pezzo x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} (rigo {top:0}..{bottom:0}): {reason}"));
            }
            // (with two voices on the staff each has its own quarter rest, moved up or down until it stands half out of
            // the staff: the tall squiggle may reach further out than any other rest)
            double reach = (Squiggle(b) ? 1.9 : 0.4) * u;
            if ((b.Top < top - reach || b.Bottom > bottom + (keyboardTop && Squiggle(b) ? 5 * u : reach)) && !Outside(b) && !OutsideEighth(b) && !EdgeEighth(b) && !OverEighth(b) && !BoldSixteenth(b) && !BoldEighth(b)) { Why("fuori dal rigo"); continue; }
            // (the block of a half or whole-bar rest on a large staff is as thick as a filled head, and passes for a
            // stemless one: a head is round and leaves the corners of its box empty, the block fills it)
            bool block = b.Width >= 0.9 * u && b.Height <= 0.8 * u && b.Area >= 0.88 * b.Width * b.Height;
            // (so is the lower knob of a bold sixteenth rest, between two lines with its hook: a hollow head with no
            // stem, p250 b6)
            if (heads.Any(h => !(h.Stem == null && (block && !h.Void || BoldSixteenth(b))) && h.X >= b.Left - 0.6 * u && h.X <= b.Right + 0.6 * u && h.Y >= b.Top - 0.3 * u && h.Y <= b.Bottom + 0.3 * u)) { Why("una testa"); continue; }
            if (stems.Any(s => s.X >= b.Left && s.X <= b.Right && s.Top <= b.Bottom && s.Bottom >= b.Top)) { Why("un gambo"); continue; }
            // (nor is the flag of a stem worn thin at its top: the flag is a piece of its own, and the stem rises into
            // its upper part right at its left edge and runs on down out of it, p193 b15)
            if (stems.Any(s => s.X >= b.Left - 0.2 * u && s.X < b.Left + 0.2 * u && s.Top >= b.Top && s.Top <= b.Top + 1.2 * u && s.Bottom > b.Bottom)) { Why("codetta di un gambo"); continue; }
            // (or a part of one: the bowl of a flat that meets its stem only on the staff lines is a piece of its own, p163 b6)
            if (signs.Any(s => s.Blob == b || b.Left >= s.Blob.Left && b.Right <= s.Blob.Right && b.Top >= s.Blob.Top && b.Bottom <= s.Blob.Bottom)) continue;
            // The brackets round a courtesy accidental «(♮)»: a thin piece right beside a sign, as tall as it
            if (b.Width <= 0.75 * u && b.Height >= 1.5 * u && signs.Any(s => b.Top < s.Blob.Bottom && b.Bottom > s.Blob.Top
                && (b.Left - s.Blob.Right is >= -2 and var after && after < 0.9 * u || s.Blob.Left - b.Right is >= -2 and var before && before < 0.5 * u))) continue;
            // (dust of a point or two is no piece of a rest: joined to the block of a half rest it makes it too tall for one)
            if (b.Area <= 2) continue;
            pieces.Add(b);
        }
        var merged = new List<Blob>();
        foreach (var piece in pieces.OrderBy(b => b.Top))
        {
            // (a whole quarter rest is no piece of another sign: the rest of the other voice stands right over or under it)
            // (nor is a whole sixteenth rest, with the other voice's under it)
            int i = Squiggle(piece) || BoldSixteenth(piece) ? -1 : merged.FindIndex(m => !Squiggle(m) && !BoldSixteenth(m) && Math.Min(m.Right, piece.Right) - Math.Max(m.Left, piece.Left) >= 0.4 * Math.Min(m.Width, piece.Width)
                && piece.Top - m.Bottom <= 0.4 * u);
            if (i < 0) { merged.Add(piece); continue; }
            var m = merged[i];
            int area = m.Area + piece.Area;
            merged[i] = new Blob(Math.Min(m.Left, piece.Left), Math.Min(m.Top, piece.Top), Math.Max(m.Right, piece.Right), Math.Max(m.Bottom, piece.Bottom), area,
                (m.X * m.Area + piece.X * piece.Area) / area, (m.Y * m.Area + piece.Y * piece.Area) / area, m.Label);
        }
        // The two brackets round a courtesy accidental «(b)»: thin, tall, side by side at one height. A rest stands alone
        bool Bracket(Blob b) => b.Width <= 0.75 * u && b.Height >= 1.8 * u && b.Height <= 3 * u;
        merged.RemoveAll(b => Bracket(b) && merged.Any(o => o != b && Bracket(o) && Math.Abs(o.Top - b.Top) < 0.4 * u
            && Math.Abs(o.X - b.X) > 0.8 * u && Math.Abs(o.X - b.X) < 3.8 * u));
        foreach (var b in merged)
        {
            double step = staff.Step(b.X, (b.Top + b.Bottom) / 2.0);
            double w = (double)b.Width / u, h = (double)b.Height / u;
            if (PageReading.Probe is { } probe && probe.X > b.Left - 1.5 * u && probe.X < b.Right + 1.5 * u && probe.Y > b.Top - 1.5 * u && probe.Y < b.Bottom + 1.5 * u)
                Console.Error.WriteLine(FormattableString.Invariant($"  pausa? x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} larga {w:0.00} alta {h:0.00} posto {step:0.0} piena {(double)b.Area / (b.Width * b.Height):0.00} interlinea {u:0.0}, piede sottile {ThinFoot(b)}, uncini {Hooks(b)}, pende a destra {SlantsRight(b)}, sul bordo {EdgeEighth(b)}, semicroma larga {BoldSixteenth(b)}, croma grassa {BoldEighth(b)}, tratti dritti {Strokes(b, 0.7).Count}"));
            // (a thin dash right over or under a head is its tenuto mark: the block of a rest is thicker and stands
            // in a column of its own)
            bool tenuto = h < 0.45 && heads.Any(o => Math.Abs(o.X - b.X) < 0.8 * u && Math.Abs(o.Y - b.Y) < 1.7 * u);
            // (printed bold it is a hair thicker, and then stands in the very column of its head)
            tenuto |= h < 0.5 && heads.Any(o => Math.Abs(o.X - (b.Left + b.Right) / 2.0) < 0.4 * u && Math.Abs(o.Y - b.Y) < 1.7 * u);
            // (or right past the tip of its stem, where the mark goes when the stem points to it)
            tenuto |= h < 0.5 && stems.Any(s => Math.Abs(s.X - b.X) < 0.8 * u && (b.Bottom <= s.Top && s.Top - b.Bottom < u || b.Top >= s.Bottom && b.Top - s.Bottom < u));
            if (!tenuto && w >= 0.9 && w <= 1.8 && h >= 0.3 && h <= 0.8 && b.Area >= 0.8 * b.Width * b.Height && step >= 2.5 && step <= 7.5)
            {
                // Hanging from a line = a whole bar; sitting on one = a half
                double upper = staff.Step(b.X, b.Top), lower = staff.Step(b.X, b.Bottom);
                bool hangs = Math.Abs(upper - Math.Round(upper / 2) * 2) < Math.Abs(lower - Math.Round(lower / 2) * 2);
                rests.Add(new Rest(b.X, b.Y, hangs ? 0 : 2, b));
            }
            // (away from the middle of the staff only what has no upright stroke: a sharp or a natural the signs did not
            // know, a bracket are as tall and as narrow, a quarter rest is all bends)
            // (larger than the usual print's, only what has no upright stroke either; an eighth rest of such a print is
            // as tall as a small quarter rest and is told by its thin foot)
            bool tallEighth = h >= 2.3 && h < 3.0 && ThinFoot(b);
            if (BoldSixteenth(b)) rests.Add(new Rest(b.X, b.Y, 0.25, b));
            else if (!tallEighth && Outside(b) && (step < -0.5 || step > 8.5)) rests.Add(new Rest(b.X, b.Y, 1, b));
            else if ((OutsideEighth(b) || OverEighth(b)) && (step < -0.5 || step > 8.5)) rests.Add(new Rest(b.X, b.Y, 0.5, b));
            else if (!tallEighth && Squiggle(b) && step >= (keyboardTop ? -7 : -0.5) && step <= 9
                // (the end of a slur as tall and as narrow is a thin line in its box: the rests of a whole book fill
                // 28 % of theirs at least, most of them 40 %)
                && b.Area >= 0.27 * b.Width * b.Height
                // (a quarter rest moved down or up for its voice may keep one upright stroke, the thick slant of its
                // middle: in the middle of its width, under a thin top - no sign and no bracket has that)
                // (a flat the signs did not know - squeezed between two notes of a beam - is as tall and stands as
                // high: its one upright stroke is its left edge, nearly as tall as itself)
                && !(Strokes(b, 0.8) is [var edge] && edge.Right - b.Left < 0.3 * b.Width)
                && (w <= 1.3 && h <= 3.4 ? (step >= 2.5 && step <= 5.5) || Strokes(b, 0.45).Count == 0 || (Strokes(b, 0.45).Count == 1 && Bends(b) && ThinTop(b)) || OverNote(b)
                    : step >= 2.5 && step <= 5.5 && Bends(b) && ThinTop(b)))
                rests.Add(new Rest(b.X, b.Y, 1, b));
            // (the letters that name the voices, «S» over «C», «T» over «B», stand two in a column inside the staff: a
            // rest has no sign of its size right over or under it)
            // (a little wider than most only with the thin foot of its stem: the figure «1» of a psalm tone is as
            // wide and stands on a flat foot)
            else if (w >= 0.55 && (w <= 1.25 || tallEighth && w <= 1.4 || w <= 1.4 && ThinFoot(b) || BoldEighth(b)) && h >= 1.4 && (h < 2.3 || tallEighth || BoldEighth(b))
                && (step >= 2.5 && step <= 6.5 || EdgeEighth(b) || BoldEighth(b)) && (b.Area <= 0.5 * b.Width * b.Height || BoldEighth(b)) && !SlantsRight(b)
                // (it hangs from its knob; a light print draws it as one thin stroke with no knob to count, and then it is
                // narrow: the ends of two ties one over the other, cut by the staff lines (p218 b16), a flat of the key
                // signature that lost its bowl's edge (p235 b1) are wider)
                && (Hooks(b) >= 1 || b.Width <= 0.7 * u)
                // (nothing stands right over or under it in its column - but the eighth rest of the other voice, each across
                // its own outer line of the staff, p251)
                && !blobs.Any(o => o != b && o.Width <= 1.9 * u && !EdgeEighth(o) && !BoldEighth(o) && !heads.Any(h => h.X >= o.Left - 0.3 * u && h.X <= o.Right + 0.3 * u && h.Y >= o.Top - 0.3 * u && h.Y <= o.Bottom + 0.3 * u) && Math.Abs(o.X - b.X) < 0.5 * u && o.Height >= 0.6 * u && o.Width >= 0.5 * u
                    && Math.Max(o.Top - b.Bottom, b.Top - o.Bottom) is var gap && gap > 0 && gap < 0.9 * u))
                rests.Add(new Rest(b.X, b.Y, Hooks(b) == 2 && h >= 2.3 && !BoldEighth(b) ? 0.25 : 0.5, b));
        }
        return rests;
    }
}
