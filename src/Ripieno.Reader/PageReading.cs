using System.Globalization;
using System.Text;
using SkiaSharp;

namespace Ripieno.Reader;

/// <summary>What was read on one staff of a system.</summary>
internal sealed class StaffReading
{
    public Staff Staff = null!;
    public char Clef = 'G';
    /// <summary>A figure 8 under the treble clef: the staff sounds an octave lower than written (the tenor).</summary>
    public bool OctaveLower;
    /// <summary>The clefs printed further on in the staff: the columns each holds, and what it is.</summary>
    public List<(double Left, double Right, char Clef)> ClefChanges = [];
    public double HeaderEnd;
    /// <summary>Where the time signature stands on this staff (first and last column); null when none is printed.</summary>
    public (double Left, double Right)? Time;
    /// <summary>The lower figure of the time signature (common time = 4); 0 when none is printed or it is not two figures.</summary>
    public int BeatType;
    /// <summary>The key signature: sharps (positive) or flats (negative).</summary>
    public int Fifths;
    public List<Head> Heads = [];
    public List<Rest> Rests = [];
    /// <summary>Stems that carry no head, only a flag (the declaimed syllables of a reciting tone): no rest is read in their ink.</summary>
    public List<Stem> FlagStems = [];

    /// <summary>The clef a note printed at <paramref name="x"/> is read in: the last one printed before it.</summary>
    public char ClefAt(double x) => ClefChanges.LastOrDefault(c => c.Left < x) is { Clef: not '\0' } change ? change.Clef : Clef;

    /// <summary>Name of a head in the clef that holds where it stands.</summary>
    public string Name(Head head) => Piece.NameOf(head.Step, ClefAt(head.X));
}

/// <summary>What was read in one system: its staves and the bar lines they share.</summary>
internal sealed class SystemReading
{
    public List<StaffReading> Staves = [];
    public List<double> Bars = [];
    /// <summary>The arcs between the staves of this system (ties and slurs).</summary>
    public List<Blob> Arcs = [];
    /// <summary>A psalm tone: stemless notes without metre, every voice moving with the others.</summary>
    public bool Chant;
    /// <summary>The repeat signs: where the two dots stand, and whether the repeat begins there (|:) or ends there (:|).</summary>
    public List<(double X, bool Forward)> Repeats = [];
    /// <summary>The staves (0-based) joined to the next one by a brace: the upper staff of a keyboard.</summary>
    public List<int> Braces = [];
    /// <summary>Changes of metre printed after a bar line inside the system: the columns their figures hold.</summary>
    public List<(double Left, double Right)> Times = [];
    /// <summary>The brackets of the endings «1.» «2.» over the system: the columns each spans.</summary>
    public List<(double Left, double Right)> Endings = [];
    /// <summary>The figures of the tuplets («3» of a triplet, «2» of a duplet, «4»): where each stands, the staff (0-based) it belongs to and the figure.</summary>
    public List<(double X, double Y, int Staff, int Figure)> Tuplets = [];
    /// <summary>
    /// The figures 3 with no bracket and no beam beside them: a triplet's figure under a slur or a slanted bracket, or a
    /// fingering. The music tells which (<see cref="Piece.From"/>).
    /// </summary>
    public List<(double X, double Y, int Staff, int Figure)> BareThrees = [];
}

/// <summary>A page read: its systems in reading order, and how the reading went.</summary>
internal sealed class PageReading
{
    public List<SystemReading> Systems = [];
    public double Degrees;
    public int Interline;
    /// <summary>How thick a staff line is, in pixels.</summary>
    public int Line;
    public double Seconds;
    /// <summary>A place of the page to explain (test bench): why a head candidate near it was not taken is written to the error stream.</summary>
    internal static (double X, double Y)? Probe;
    internal Ink Ink = null!;
    /// <summary>The ink without the staff lines: what the symbols are looked for in.</summary>
    internal Ink Clean = null!;
    /// <summary>Every place that looked like a head, taken or not (drawn small on the check picture: why was a note not read?).</summary>
    internal List<(double X, double Y, bool Void)> Candidates = [];
    /// <summary>Every small round piece of ink that may be a dot (drawn as a small square on the check picture).</summary>
    internal List<Blob> DotCandidates = [];

    /// <summary>Reads a picture of a page (or of a sheet with two pages side by side).</summary>
    public static PageReading Read(SKBitmap bitmap)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (ink, degrees) = Ink.Straightened(bitmap);
        var (line, space) = StaffFinder.LineAndSpace(ink);
        int inter = line + space;
        var staves = StaffFinder.Find(ink, line, space);
        var clean = StaffFinder.WithoutLines(ink, staves, line);
        var find = new SymbolFinder(ink, clean, line, inter);
        var blacks = find.BlackHeads(staves);
        var pieceOf = new int[clean.Bits.Length];
        var uprights = new List<Stem>();   // every stroke as tall as a stem, the sides of touching heads too
        var blobs = clean.Blobs(labels: pieceOf);
        // The piece of ink that closes a hole from above (-1) or from below (1)
        Blob? Rim(double x, double y, int direction)
        {
            for (int row = (int)y, k = 0; k <= inter && row >= 0 && row < clean.Height; row += direction, k++)
                if (pieceOf[row * clean.Width + (int)x] is > 0 and var label) return blobs[label - 1];
            return null;
        }
        // The foot of an italic «f», the bowls of an «S» that names a voice close a hole as large as a head (with a staff
        // line, or by themselves): the letter is thin strokes much taller than a head, none of them upright as a stem
        // is - a whole note is ink no taller than itself, unless it touches the stem of the note beside it
        bool InLetter(double x, double y) => new[] { -1, 1 }.Any(d => Rim(x, y, d) is { } rim && rim.Height >= 2.3 * inter && rim.Width <= 4 * inter
            && rim.Area < 0.35 * rim.Width * rim.Height && !uprights.Any(s => s.X >= rim.Left - 1 && s.X <= rim.Right + 1 && s.Bottom >= rim.Top && s.Top <= rim.Bottom));
        var signFinder = new SignFinder(clean, inter);
        var signs = signFinder.Signs(blobs, blacks, pieceOf);
        find.FindStems(signs, staves);
        uprights.AddRange(find.Stems);
        var voids = find.VoidHeads(blacks, staves);
        // Two half notes a second or a third apart on two stems, the lower one's ring worn open: no hole is left of it,
        // only a stem going down with no head at its top and thin ink where the head should be, right under the
        // hollow head of the other voice
        var lone = new List<(double X, double Y)>();
        foreach (var s in find.Stems.Where(s => s.Length >= 2.5 * inter).ToList())
        {
            double hx = s.X + 0.6 * inter;
            if (blacks.Any(b => Math.Abs(b.X - hx) < 0.9 * inter && Math.Abs(b.Y - s.Top) < 0.9 * inter)
                || voids.Any(v => Math.Abs(v.X - hx) < 0.9 * inter && Math.Abs(v.Y - s.Top) < 0.7 * inter)) continue;
            // (or alone inside its staff: a stem with no head at either end and no flag, since a flag has a head under it)
            bool alone = s.Length <= 4.5 * inter && staves.Any(t => hx > t.Left && hx < t.Right && s.Top > t.Top(hx) - 0.7 * inter && s.Top < t.Bottom(hx) + 0.7 * inter
                    // (not a bar line, from the top line to the bottom one, where a slur ends)
                    && !(s.Top < t.Top(hx) + 0.4 * inter && s.Bottom > t.Bottom(hx) - 0.4 * inter))
                && !blacks.Any(b => Math.Abs(b.X - s.X) < 1.3 * inter && Math.Abs(b.Y - s.Bottom) < 1.2 * inter)
                && !voids.Any(v => Math.Abs(v.X - s.X) < 1.3 * inter && (Math.Abs(v.Y - s.Bottom) < 1.2 * inter || Math.Abs(v.Y - s.Top) < 1.2 * inter));
            bool under = voids.Any(v => Math.Abs(v.X - hx) < 0.6 * inter && s.Top - v.Y is var up && up > 0.7 * inter && up < 2.6 * inter);
            if (!alone && !under) continue;
            // (the flag of a stem printed with no head, in a reciting tone, goes on down the stem's side: a ring ends a head lower)
            if (!under)
            {
                int flagged = 0;
                for (int y = (int)(s.Top + 1.1 * inter); y <= (int)(s.Top + 2.2 * inter) && y < clean.Height; y++)
                    for (int x = (int)(s.X + 0.35 * inter); x <= (int)(s.X + 1.5 * inter) && x < clean.Width; x++)
                        if (clean[x, y]) { flagged++; break; }
                if (Probe is { } pf && Math.Abs(pf.X - hx) < 1.5 * inter && Math.Abs(pf.Y - s.Top) < 1.5 * inter) Console.Error.WriteLine(FormattableString.Invariant($"  anello aperto? gambo x {s.X:0} da {s.Top:0}: righe di codetta {flagged}"));
                if (flagged >= 0.4 * inter) continue;
            }
            int x0 = (int)(s.X + 2), x1 = (int)(s.X + 1.2 * inter), y0 = (int)(s.Top - 0.4 * inter), y1 = (int)(s.Top + 0.7 * inter);
            if (x0 < 0 || y0 < 0 || x1 >= clean.Width || y1 >= clean.Height) continue;
            int n = 0, first = -1, last = -1;
            for (int y = y0; y <= y1; y++)
            {
                int row = 0;
                for (int x = x0; x <= x1; x++) if (clean[x, y]) row++;
                n += row;
                if (row >= 0.25 * inter) { if (first < 0) first = y; last = y; }
            }
            double share = n / (double)((x1 - x0 + 1) * (y1 - y0 + 1));
            int core = 0, coreAll = 0;
            if (first >= 0)
                for (int y = (int)((first + last) / 2.0 - 0.2 * inter); y <= (int)((first + last) / 2.0 + 0.2 * inter); y++)
                    for (int x = (int)(hx - 0.25 * inter); x <= (int)(hx + 0.25 * inter); x++) { coreAll++; if (clean[x, y]) core++; }
            double middle = coreAll == 0 ? 1 : core / (double)coreAll;
            if (Probe is { } pw && Math.Abs(pw.X - hx) < 1.5 * inter && Math.Abs(pw.Y - s.Top) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  anello aperto? gambo x {s.X:0} da {s.Top:0}: inchiostro {share:0.00}, nel mezzo {middle:0.00}, righe {first}..{last}"));
            // (a lone stem's worn filled head keeps its ink in the middle: a ring does not)
            if (share >= 0.2 && share <= 0.6 && first >= 0 && last - first >= 0.5 * inter && (under || middle <= 0.75))
                {
                voids.Add((hx, (first + last) / 2.0));
                if (!under) lone.Add(voids[^1]);
            }
        }
        // A bold half note that two voices share, on a ledger line that fills its ring: no hole is left of it, but its
        // two stems are there - one going down on the left, one going up on the right, a head apart, both ending at
        // one height with ink between them and no head found there. Nothing else brings two stems together like that
        foreach (var down in find.Stems.Where(s => s.Length >= 2.5 * inter && s.Length <= 6 * inter).ToList())
            foreach (var rise in find.Stems.Where(s => s.Length >= 2.5 * inter && s.Length <= 6 * inter))
            {
                double apart = rise.X - down.X, at = (rise.Bottom + down.Top) / 2.0, hx = (rise.X + down.X) / 2;
                if (apart < 1.0 * inter || apart > 1.7 * inter || Math.Abs(rise.Bottom - down.Top) > 0.5 * inter) continue;
                if (blacks.Concat(voids).Any(k => Math.Abs(k.X - hx) < 1.3 * inter && Math.Abs(k.Y - at) < 1.2 * inter)) continue;
                int x0 = (int)down.X + 2, x1 = (int)rise.X - 2, y0 = (int)(at - 0.4 * inter), y1 = (int)(at + 0.4 * inter);
                if (x0 < 0 || y0 < 0 || x1 >= clean.Width || y1 >= clean.Height) continue;
                double share = clean.Count(x0, y0, x1, y1) / (double)((x1 - x0 + 1) * (y1 - y0 + 1));
                // (a staff line between the system's left line and the clef, the corner of a box over a stem are ink
                // between two strokes too: the head's ink ends a little beyond its stems, and each stem ends at it)
                int far = (int)(1.2 * inter), band = (int)(0.6 * inter);
                if (x0 - 2 - far < 0 || x1 + 2 + far >= clean.Width || y0 - far < 0 || y1 + far >= clean.Height) continue;
                int beside = clean.Count(x0 - 2 - far, y0, x0 - 2 - far + 1, y1) + clean.Count(x1 + 2 + far - 1, y0, x1 + 2 + far, y1);
                int beyond = clean.Count((int)down.X - 1, (int)at - far, (int)down.X + 1, (int)at - band)
                    + clean.Count((int)rise.X - 1, (int)at + band, (int)rise.X + 1, (int)at + far);
                if (Probe != null)
                    Console.Error.WriteLine(FormattableString.Invariant($"  due gambi senza testa: giu x {down.X:0} da {down.Top}, su x {rise.X:0} fino a {rise.Bottom}, inchiostro in mezzo {share:0.00}, ai lati {beside}, oltre i capi {beyond}"));
                if (share < 0.45 || beside > 0 || beyond > 0) continue;
                voids.Add((hx, at));
            }
        blacks.AddRange(find.WornHeads(blacks.Concat(voids).ToList()));
        var dots = find.SmallDots();
        var tiedDots = find.TiedDots();
        if (Probe is { } near)
        {
            foreach (var k in blacks.Where(k => Math.Abs(near.X - k.X) < 1.5 * inter && Math.Abs(near.Y - k.Y) < 1.5 * inter))
                Console.Error.WriteLine(FormattableString.Invariant($"  piena x {k.X:0} y {k.Y:0}"));
            foreach (var v in voids.Where(v => Math.Abs(near.X - v.X) < 1.5 * inter && Math.Abs(near.Y - v.Y) < 1.5 * inter))
                Console.Error.WriteLine(FormattableString.Invariant($"  buco x {v.X:0} y {v.Y:0}{(signs.FirstOrDefault(s => v.X >= s.Blob.Left && v.X <= s.Blob.Right && v.Y >= s.Blob.Top && v.Y <= s.Blob.Bottom) is { } sg ? $" dentro un segno {sg.Alter}" : "")}"));
            foreach (var s in signs.Where(s => Math.Abs(near.X - s.X) < 1.5 * inter && Math.Abs(near.Y - s.Y) < 2 * inter))
                Console.Error.WriteLine(FormattableString.Invariant($"  segno {s.Alter} x {s.Blob.Left}..{s.Blob.Right} y {s.Blob.Top}..{s.Blob.Bottom}"));
        }
        // The window of a sharp or of a natural, the bowl of a flat are holes as wide as a head
        voids.RemoveAll(v => signs.Any(s => v.X >= s.Blob.Left && v.X <= s.Blob.Right && v.Y >= s.Blob.Top && v.Y <= s.Blob.Bottom));
        // (and the gap a bracket closes against the sign it holds, «(♮)»: a hole just left of a sign, at its height)
        voids.RemoveAll(v => signs.Any(s => s.Blob.Left - v.X is > 0 and var gap && gap < 0.7 * inter && v.Y >= s.Blob.Top && v.Y <= s.Blob.Bottom));
        // (the closing bracket makes the same gap on the sign's right: nearer than the middle of a real head can be)
        // and with the bracket itself, thin and tall, right after the gap)
        voids.RemoveAll(v => signs.Any(s => v.X - s.Blob.Right is > 0 and var gap && gap < 0.45 * inter && v.Y >= s.Blob.Top && v.Y <= s.Blob.Bottom)
            && blobs.Any(b => b.Width <= 0.75 * inter && b.Height >= 1.5 * inter && b.Left > v.X - 0.1 * inter && b.Left < v.X + inter && b.Top <= v.Y && b.Bottom >= v.Y));
        // (the pocket between a sign and the stem of the head it stands before, where the sign's right stroke all but
        // touches the stem: a hole on the wrong side of that stem, nearer to the sign than the middle of a head can be, p244)
        voids.RemoveAll(v => signs.Any(s => v.X - s.Blob.Right is > 0 and var gap && gap < 0.45 * inter && v.Y >= s.Blob.Top && v.Y <= s.Blob.Bottom)
            && find.StemOf(v.X, v.Y) is { Far: var wrong } && wrong >= 10 * inter);
        // (and the pocket between a sign and the hollow head it stands before, both touching the same two staff lines:
        // as near to the sign, with the head right after it at its height)
        voids.RemoveAll(v => signs.Any(s => v.X - s.Blob.Right is > 0 and var gap && gap < 0.45 * inter && v.Y >= s.Blob.Top && v.Y <= s.Blob.Bottom)
            && find.StemOf(v.X, v.Y) == null && voids.Any(o => o.X - v.X > 0.6 * inter && o.X - v.X < 1.3 * inter && Math.Abs(o.Y - v.Y) < 0.3 * inter));
        // The dot of a note stands clear of its head: a hole with a dot inside what would be its outline is the pocket
        // that the head, its stem, its dot and a staff line close (p233)
        voids.RemoveAll(v => dots.Any(d => d.Width >= 0.3 * inter && d.X - v.X is > 0 and var inside && inside < 0.6 * inter && Math.Abs(d.Y - v.Y) < 0.4 * inter));
        // (a natural that touches its head is one piece with it and no sign: its window is a small hole left of its
        // right stroke, the pocket between that stroke and the head a hole on the other side, a third higher - both
        // nearer to the stroke than the middle of a real head is to its stem, and a third is never printed across a stem)
        bool Within(double value, double low, double high) => value >= low * inter && value <= high * inter;
        voids.RemoveAll(v => find.Stems.Any(r => Within(v.X - r.X, -0.2, 0.45) && Within(v.Y - r.Top, -0.4, 0.5) && Within(r.Length, 1.8, 3.2)
            && voids.Any(w => Within(r.X - w.X, 0.1, 0.45) && Within(w.Y - v.Y, 0.8, 1.4))));
        // The sides of two heads that touch, one on the other, make an upright stroke as tall as a short stem. A stem goes
        // on past its heads, the outline of the heads does not: such a stroke is taken from the stems
        // (asked where one of the two is a filled head: the windows of a natural, the two sides of a breve are holes one
        // on the other beside a stroke too)
        var rims = find.Stems.Where(s =>
        {
            if (s.Length >= 2.75 * inter) return false;
            bool Beside((double X, double Y) c) => Math.Abs(c.X - s.X) < 0.9 * inter && c.Y >= s.Top - inter && c.Y <= s.Bottom + inter;
            if (!blacks.Any(Beside)) return false;
            var column = blacks.Where(Beside).Select(c => c.Y).Concat(voids.Where(v => Beside((v.X, v.Y))).Select(v => v.Y)).OrderBy(y => y).ToList();
            // (the heads that touch, one on the other, with the stroke along them: a head further off in the column - the
            // beamed note of the other voice a fourth above a chord, p221 - is not one of them)
            for (int first = 0, last; first < column.Count; first = last + 1)
            {
                last = first;
                while (last + 1 < column.Count && column[last + 1] - column[last] <= 1.25 * inter) last++;
                if (last > first && column[last] - column[first] > 0.4 * inter && s.Top >= column[first] - 0.8 * inter && s.Bottom <= column[last] + 0.8 * inter
                    && blacks.Any(c => Beside(c) && c.Y >= column[first] && c.Y <= column[last])) return true;
            }
            return false;
        }).ToList();
        find.Stems.RemoveAll(rims.Contains);
        var arcs = find.Arcs();
        var figures = find.TupletFigures(blobs, arcs, out var bareFigures);
        List<Blob>? brackets = null, bracketStrokes = null;
        // From inside a hole outwards across the thin stroke that closes it: is the paper beyond open, one with the page
        // around (not a window closed by more ink a little further on)?
        bool OpenBeyond(int x, int y, int dir)
        {
            int at = y;
            while (Math.Abs(at - y) < inter && !ink[x, at]) at += dir;
            int edge = at;
            while (Math.Abs(at - edge) < 0.3 * inter && ink[x, at]) at += dir;
            if (ink[x, at] || Math.Abs(at - y) >= inter) return false;
            int reach = 2 * inter;
            var seen = new HashSet<(int, int)> { (x, at) };
            var todo = new Stack<(int X, int Y)>();
            todo.Push((x, at));
            while (todo.Count > 0)
            {
                var (px, py) = todo.Pop();
                if (Math.Abs(px - x) >= reach || Math.Abs(py - at) >= reach) return true;
                foreach (var (nx, ny) in new[] { (px + 1, py), (px - 1, py), (px, py + 1), (px, py - 1) })
                    if (!ink[nx, ny] && (dir > 0 ? ny >= edge : ny <= edge) is var outside && outside && seen.Add((nx, ny))) todo.Push((nx, ny));
            }
            return false;
        }
        // A round bracket bows away from what it holds: the ink of its middle row lies further out than the ink of its ends
        bool Bowed(Blob b, bool closing)
        {
            int Edge(int y)
            {
                if (closing) { for (int x = b.Right; x >= b.Left; x--) if (clean[x, y]) return x; }
                else for (int x = b.Left; x <= b.Right; x++) if (clean[x, y]) return x;
                return closing ? b.Left : b.Right;
            }
            int middle = Edge((b.Top + b.Bottom) / 2), top = Edge(b.Top + 1), bottom = Edge(b.Bottom - 1);
            return closing ? middle >= top + 0.15 * inter && middle >= bottom + 0.15 * inter : middle <= top - 0.15 * inter && middle <= bottom - 0.15 * inter;
        }
        var page = new PageReading { Degrees = degrees, Interline = inter, Line = line, Ink = ink, Clean = clean };
        page.DotCandidates = dots;
        page.Candidates.AddRange(blacks.Select(b => (b.X, b.Y, false)));
        page.Candidates.AddRange(voids.Select(v => (v.X, v.Y, true)));
        foreach (var system in StaffFinder.Systems(ink, staves, inter))
        {
            var reading = new SystemReading();
            var seen = new List<double>();
            var strokes = new List<List<double>>();   // staff by staff, every stroke that looks like a bar line
            var headers = new List<(StaffReading Reading, List<Sign> Own, List<Sign> Key)>();   // staff by staff: where its notes begin
            for (int n = 0; n + 1 < system.Staves.Count; n++)
            {
                // (a choir's bracket over the keyboard carries the system's left end further out than the keyboard's
                // own staves begin: the brace is looked for from the two staves' own end too)
                int own = Math.Min(system.Staves[n].Left, system.Staves[n + 1].Left);
                if (find.Braced(system.Staves[n], system.Staves[n + 1], system.Left)
                    || (own != system.Left && find.Braced(system.Staves[n], system.Staves[n + 1], own))) reading.Braces.Add(n);
            }
            for (int n = 0; n < system.Staves.Count; n++)
            {
                var staff = system.Staves[n];
                var sr = new StaffReading { Staff = staff, Clef = find.Clef(staff, dots), HeaderEnd = find.HeaderEnd(staff, blobs) };
                sr.OctaveLower = sr.Clef == 'G' && find.OctaveLower(staff, blobs);
                var own = signs.Where(s => s.X > staff.Left && s.X < staff.Right && Math.Abs(staff.Step(s.X, s.Y) - 4) <= 9
                    && (n == 0 || s.Y > (system.Staves[n - 1].Bottom(s.X) + staff.Top(s.X)) / 2)
                    && (n + 1 == system.Staves.Count || s.Y <= (staff.Bottom(s.X) + system.Staves[n + 1].Top(s.X)) / 2)).OrderBy(s => s.X).ToList();
                // The key signature: sharps or flats in a row right after the clef
                var key = new List<Sign>();
                foreach (var s in own)
                {
                    if (s.Alter == 0 || s.X > staff.Left + 13 * inter) break;
                    if (key.Count == 0 ? s.X > staff.Left + (sr.Clef is 'A' or 'T' ? 7.5 : 6.5) * inter :   // (a C clef is wider: p251 staff 4)
                        s.Alter != key[0].Alter || s.X - key[^1].X > 1.6 * inter) break;
                    key.Add(s);
                }
                if (key.Count > 0)
                {
                    sr.Fifths = key[0].Alter * key.Count;
                    sr.HeaderEnd = Math.Max(sr.HeaderEnd, key[^1].Blob.Right + 0.4 * inter);
                    // Flats close together: counted by their stems (the pieces of ink run together or fall apart)
                    if (key[0].Alter < 0 && signFinder.FlatStems(staff, key[0].Blob.Left, staff.Left + 3.5 * inter, staff.Left + 13 * inter, blacks) is { Count: > 0 and <= 7 } flats
                        && flats.Count > key.Count)
                    {
                        sr.Fifths = -flats.Count;
                        sr.HeaderEnd = Math.Max(sr.HeaderEnd, flats[^1] + 1.3 * staff.Interline(flats[^1]));
                    }
                }
                else if (system.Staves.Count > 1)
                {
                    // No flat known here (its bowl read as a hollow head, the row run into one piece) while every other
                    // staff of the system begins with flats: the key stands in the same column, counted by its stems
                    var mates = system.Staves.Where(o => o != staff).Select(o => signs.Where(s => s.Alter < 0 && s.X > o.Left && s.X < o.Left + 6.5 * inter
                        && Math.Abs(o.Step(s.X, s.Y) - 4) <= 5).Select(s => (double)s.Blob.Left).DefaultIfEmpty(double.NaN).Min()).ToList();
                    if (mates.All(x => !double.IsNaN(x)) && mates.Max() - mates.Min() < inter
                        && signFinder.FlatStems(staff, mates.Average(), staff.Left + 3.5 * inter, staff.Left + 13 * inter, blacks) is { Count: >= 2 and <= 7 } flats)
                    {
                        sr.Fifths = -flats.Count;
                        sr.HeaderEnd = Math.Max(sr.HeaderEnd, flats[^1] + 1.3 * staff.Interline(flats[^1]));
                    }
                }
                // (the two stacked figures HeaderEnd saw by themselves end the header beyond the clef)
                double clefEnd = staff.Left + 4.5 * inter, keyEnd = sr.HeaderEnd;
                sr.HeaderEnd = find.CommonTimeEnd(staff, blobs, blacks, sr.HeaderEnd, out char kind);
                bool common = sr.HeaderEnd > keyEnd + 0.01;
                sr.HeaderEnd = find.TimeSignatureEnd(staff, sr.HeaderEnd);
                if (sr.HeaderEnd > keyEnd + 0.01) sr.Time = (kind == 'C' || kind == '1' ? keyEnd - 0.3 * inter : find.TimeLeft - 0.2 * inter, sr.HeaderEnd);
                else if (key.Count == 0 && keyEnd > clefEnd + 0.01) sr.Time = (keyEnd - 3 * inter, keyEnd);
                else if (key.Count > 0 && keyEnd > key[^1].Blob.Right + 0.4 * inter + 0.01) sr.Time = (key[^1].Blob.Right + 0.1 * inter, keyEnd);
                if (sr.Time is { } time) sr.BeatType = kind == '1' ? 0 : kind == 'C' ? 4 : find.BeatType(staff, time.Left, time.Right);
                headers.Add((sr, own, key));
            }
            // A time signature stands in one column on every staff of the system: where two staves or more show it at
            // the same place, the notes of a staff on which it was not known (a small cut «C», a figure run into the
            // key) begin after it too - its ink is no rest and no note
            // (a staff with a longer key pushes the column further right than «right after the key» of the others: where
            // one staff shows the figures, the others are asked for theirs from that column on, by the same test of the ink)
            if (headers.FirstOrDefault(h => h.Reading.Time != null).Reading is { } shown)
                foreach (var (sr, _, _) in headers.Where(h => h.Reading.Time == null))
                {
                    double from = shown.Time!.Value.Left;
                    if (from <= sr.HeaderEnd || from - sr.HeaderEnd > 8 * inter) continue;
                    double end = find.TimeSignatureEnd(sr.Staff, from);
                    if (end <= from + 0.01) continue;
                    sr.Time = (find.TimeLeft - 0.2 * inter, end);
                    sr.HeaderEnd = end;
                    sr.BeatType = find.BeatType(sr.Staff, sr.Time.Value.Left, end);
                }
            foreach (var (sr, _, _) in headers.Where(h => h.Reading.Time == null))
            {
                var ends = headers.Where(h => h.Reading.Time != null).Select(h => h.Reading.Time!.Value.Right).OrderBy(x => x).ToList();
                if (ends.Count >= 2 && ends[^1] - ends[0] < 1.5 * inter && ends[0] > sr.HeaderEnd && ends[0] - sr.HeaderEnd < 8 * inter) sr.HeaderEnd = ends[0];
            }
            for (int n = 0; n < system.Staves.Count; n++)
            {
                var staff = system.Staves[n];
                var (sr, own, key) = headers[n];
                // A clef printed further on in the staff: its loops are no hollow heads, its pieces no signs
                sr.ClefChanges = find.ClefChanges(staff, blobs, blacks, dots, sr.HeaderEnd, sr.Clef);
                bool InClef(double x) => sr.ClefChanges.Any(c => x >= c.Left - 0.2 * inter && x <= c.Right + 0.2 * inter);
                own.RemoveAll(s => InClef(s.X));
                // (so does the edge of a whole note with the filled head of the other voice, a second under it: a stroke not
                // even as long as the shortest stem)
                // (the twin of a wall of a breve «|8|»: a stroke like it on the heads' other side, both ends together)
                bool Twin(double x, Stem edge) => find.Stems.Any(o => o != edge && (o.X - x) * (edge.X - x) < 0 && Math.Abs(o.X - edge.X) < 2.6 * inter
                    && Math.Abs(o.X - edge.X) > 1.5 * inter && Math.Abs(o.Top - edge.Top) <= 0.25 * inter && Math.Abs(o.Bottom - edge.Bottom) <= 0.25 * inter);
                bool Outline(double x, Stem edge)
                {
                    bool mixed = edge.Length < 2.2 * inter;
                    var column = (mixed ? voids.Concat(blacks) : voids).Where(v => Math.Abs(v.X - x) < 0.6 * inter && v.Y >= edge.Top - inter && v.Y <= edge.Bottom + inter
                        // (the window of a fermata over the staff is no head: it has no ledger lines, and the stroke from it down
                        // to the half note under it is that note's stem, p257)
                        && find.HasLedger(v.X, v.Y, staff)).ToList();
                    // (the two heads touch, a second apart: a third and more apart they are a filled note and a pocket)
                    if (mixed && column.Any(blacks.Contains) && column.Max(v => v.Y) - column.Min(v => v.Y) > 1.2 * inter) return false;
                    // (the outline of heads runs along the heads: a stroke that goes on for an interline and a half with no
                    // head of the column within reach is a stem - the half note with its lower octave printed in brackets
                    // far under it on the same stem, p248)
                    double bare = 0, from = edge.Top;
                    foreach (double y in column.Select(v => v.Y).OrderBy(y => y))
                    {
                        bare = Math.Max(bare, Math.Min(edge.Bottom, y - 0.8 * inter) - from);
                        from = Math.Max(from, y + 0.8 * inter);
                    }
                    if (Math.Max(bare, edge.Bottom - from) > 1.5 * inter) return false;
                    // (the two walls of a breve «|8|» reach a little further than the heads between them: a stroke with its
                    // twin on the heads' other side, both ends together, is a wall - a stem has no such twin, p061 b3)
                    // (a little more than an interline, p061 b8; and they hold one head as well as two: a breve alone, or the
                    // two breves of a second side by side, p172 b18 - no stem is that short on both sides of its head. The
                    // head stands in the middle between them: a hole right against a wall is the pocket beside a head, p053 b3)
                    bool wall = Twin(x, edge) && Math.Abs(edge.X - x) > 0.6 * inter;
                    double reach = (wall ? 1.2 : 0.8) * inter;
                    return (column.Count >= 2 || wall) && edge.Top >= column.Min(v => v.Y) - reach && edge.Bottom <= column.Max(v => v.Y) + reach;
                }
                var outlines = voids.Where(v => v.X > sr.HeaderEnd && v.X < staff.Right && Math.Abs(staff.Step(v.X, v.Y) - 4) < 14)
                    .Select(v => find.StemOf(v.X, v.Y) is { Stem: var edge } && Outline(v.X, edge) ? edge : null).Where(e => e != null).ToHashSet();
                var spared = new List<Head>();
                foreach (var (candidates, isVoid) in new[] { (blacks, false), (voids, true) })
                    foreach (var (x, y) in candidates)
                    {
                        void Why(string reason)
                        {
                            if (Probe is { } p && Math.Abs(p.X - x) < 1.5 * inter && Math.Abs(p.Y - y) < 1.5 * inter)
                                Console.Error.WriteLine(FormattableString.Invariant($"  {(isVoid ? "vuota" : "piena")} x {x:0} y {y:0} rigo {n + 1}: {reason}"));
                        }
                        if (x <= sr.HeaderEnd || x >= staff.Right) { Why("prima dell'inizio delle note o oltre il rigo"); continue; }
                        double lo = staff.Top(x) - 4.5 * inter, hi = staff.Bottom(x) + 4.5 * inter;
                        if (n > 0) lo = Math.Max(lo, (system.Staves[n - 1].Bottom(x) + staff.Top(x)) / 2);
                        if (n + 1 < system.Staves.Count) hi = Math.Min(hi, (staff.Bottom(x) + system.Staves[n + 1].Top(x)) / 2);
                        if (y < lo || y > hi) continue;
                        if (InClef(x)) { Why("dentro una chiave"); continue; }
                        if (!find.HasLedger(x, y, staff)) { Why("senza tagli addizionali"); continue; }
                        var stem = find.StemOf(x, y) ?? find.SlipOf(x, y) ?? (isVoid ? null : find.TwinOf(x, y));
                        // (the first note after a bar line, touching the head of the other voice: the seam between the two
                        // heads passes for a stroke through their middle - a stem stands at the side of its head - and the
                        // head is nearer to the end of its own stem)
                        if (!isVoid && stem is { Far: var seam, Stem: var through } && Math.Abs(x - through.X) < 0.3 * inter && find.SlipOf(x, y, seam) is { } slipped) stem = slipped;
                        // (a whole note beside the outline of two heads has no upright stroke of a letter beside it)
                        bool outline = isVoid && stem == null && outlines.Any(s => Math.Abs(s.X - x) < 0.9 * inter && y >= s.Top - inter && y <= s.Bottom + inter);
                        // (the heads of a breve «|8|» stand in the middle between its two walls, an interline from each, too far
                        // to have them for a stem: p060 b2)
                        bool between = isVoid && stem == null && find.Stems.Any(s => Math.Abs(s.X - x) is var aside && aside > 0.6 * inter && aside < 1.3 * inter
                            && y >= s.Top && y <= s.Bottom && Twin(x, s) && Outline(x, s));
                        // (one of the heads that make the outline stands a third from the filled one; nearer, the hole is
                        // the pocket a tie or a slur closes against them)
                        if (outline && !between && !blacks.Any(k => Math.Abs(k.X - x) < 0.6 * inter && Math.Abs(k.Y - y) is var apart && apart > 0.85 * inter && apart < 1.25 * inter))
                        {
                            Why("tasca accanto al contorno di due teste");
                            continue;
                        }
                        outline |= between;
                        if (outline) Why("il tratto accanto è solo il contorno delle teste");
                        // (so with any stroke that stays inside the outline of two hollow heads one on the other)
                        if (isVoid && stem is { Stem: var edge })
                        {
                            if (Outline(x, edge))
                            {
                                Why("il gambo è solo il contorno delle teste");
                                stem = null;
                                outline = true;
                            }
                            // (and it is the stem of nothing else: the pocket a tie closes beside it is no half note)
                            else if (outlines.Contains(edge))
                            {
                                Why("il gambo è il contorno di altre teste");
                                stem = null;
                            }
                        }
                        // (a head stands inside the walls of its breve: the hole at their very end is the pocket between the last
                        // head, the walls and the staff line or the tie beyond it, p172 b18, p212 b11 -
                        // only where the strokes are the outline of heads: a half note stands at the end of its stem, and the stem of the
                        // next note of the beam may well be as long, p209 b8)
                        // (or where a hollow head stands well inside the two walls: the hole in a corner of the breve, p062 b10)
                        if (isVoid && find.Stems.Any(s => Math.Abs(s.X - x) < 1.3 * inter && Twin(x, s) && y >= s.Top - 0.3 * inter && y <= s.Bottom + 0.3 * inter
                            && (y < s.Top + 0.3 * inter || y > s.Bottom - 0.3 * inter)
                            && (outline && stem == null || voids.Any(v => (v.X - s.X) * (x - s.X) > 0 && Math.Abs(v.X - s.X) < 2.6 * inter
                                && v.Y > s.Top + 0.4 * inter && v.Y < s.Bottom - 0.4 * inter))))
                        {
                            Why("tasca in fondo ai muri di una breve");
                            continue;
                        }
                        // A hollow head just past the end of a stem that holds a filled head at that end is the whole note of
                        // the other voice, right over or under it: hollow and filled heads never share a stem
                        if (isVoid && stem is { Stem: var held, Up: var heldUp } && (y < held.Top - 0.3 * inter || y > held.Bottom + 0.3 * inter)
                            && blacks.Any(k => Math.Abs(k.X - x) < 0.6 * inter && Math.Abs(k.Y - (heldUp ? held.Bottom : held.Top)) < 0.6 * inter && Math.Abs(k.Y - y) is var apart && apart > 0.85 * inter && apart < 1.25 * inter))
                        {
                            Why("oltre la fine di un gambo che porta una testa piena");
                            stem = null;
                            outline = true;
                        }
                        // Ink as thick as a head with no stem is a letter, a clef's dot - unless it lies on the staff itself,
                        // where no letter is printed: the stemless notes of a psalm tone
                        // (nor right against its outer lines; and further out a note has its ledger line, thin and
                        // sticking out on both its sides, as a whole note has)
                        if (!isVoid && stem == null && Math.Abs(staff.Step(x, y) - 4) > 5.4 && !find.LedgerSticksOut(x, y, staff)) { Why("senza gambo, fuori dal rigo"); continue; }
                        // A filled head with no stem, in line with the end of a stem that has no head of its own and stops a
                        // space short of it: the stem's ink is worn away where it leaves the head (p121, a beamed eighth)
                        if (!isVoid && stem == null)
                            foreach (var broken in find.Stems)
                            {
                                bool down = broken.X < x;
                                if (Math.Abs(Math.Abs(x - broken.X) - 0.55 * inter) > 0.3 * inter) continue;
                                double gap = down ? broken.Top - y : y - broken.Bottom, end = down ? broken.Top : broken.Bottom;
                                if (gap < 0.6 * inter || gap > 1.3 * inter) continue;
                                if (blacks.Any(k => (k.X != x || k.Y != y) && Math.Abs(k.X - x) < 1.2 * inter && Math.Abs(k.Y - end) < 0.9 * inter)
                                    || voids.Any(v => Math.Abs(v.X - x) < 1.2 * inter && Math.Abs(v.Y - end) < 0.9 * inter)) continue;
                                Why(FormattableString.Invariant($"gambo interrotto: x {broken.X:0} da {broken.Top} a {broken.Bottom}"));
                                stem = (broken, !down, 0);
                                break;
                            }
                        // Three ledger lines out or more, a stem that turns towards the staff reaches it (engravers draw it to
                        // the middle line): one that ends more than a space short of the staff is the upright of a bold letter
                        // of the words, and the head its bowl («B»)
                        if (stem is { Stem: var toStaff, Up: var goesUp } && (y < staff.Top(x) - 2.6 * inter && !goesUp && toStaff.Bottom < staff.Top(x) - inter
                            || y > staff.Bottom(x) + 2.6 * inter && goesUp && toStaff.Top > staff.Bottom(x) + inter))
                        {
                            Why("lontana dal rigo, e il gambo che va verso il rigo non lo raggiunge");
                            continue;
                        }
                        // A stem leaves a hollow head at its middle, or runs on along its rim to the top of a slanted head (p248). A stroke that
                        // runs on past the middle of the hole and ends off any line, where a thin stroke closes the hole that has open
                        // paper right beyond it (no rim, no window of the head over a line), is the hooked end of a manual's bracket
                        // «⌐ II»: the hole is the pocket between its hook and a staff line (p113)
                        if (isVoid && stem is { Stem: var hook, Up: var hookUp } && (hookUp ? hook.Bottom - y : y - hook.Top) is var past
                            && past >= 0.3 * inter && past <= 0.5 * inter
                            && staff.Step(hook.X, hookUp ? hook.Bottom : hook.Top) is var endStep && Math.Abs(endStep - 2 * Math.Round(endStep / 2)) > 0.45
                            && OpenBeyond((int)x, (int)y, hookUp ? 1 : -1))
                        {
                            Why("il gambo passa il mezzo del buco e finisce fuori da ogni linea, sotto un tratto sottile con la carta aperta oltre: il gancio di una parentesi");
                            continue;
                        }
                        // (a head out there with a stroke shorter than a stem at its side: its stem runs into the words, or was printed short)
                        if (stem == null && Math.Abs(staff.Step(x, y) - 4) > 5.4 && (!isVoid || (!outline && find.LedgerSticksOut(x, y, staff))) && find.ShortStemOf(x, y) is { } cut)
                        {
                            Why("gambo corto");
                            find.Stems.Add(cut.Stem);
                            stem = cut;
                        }
                        // A stem leaves its head: it begins at the head's side, about its middle. A stroke shorter than any
                        // stem that runs on past the middle of the hole by half its height is the upright of a letter or
                        // of a figure, the hole the pocket under its arm or in its bowl («T», «3», «8», «(8)»)
                        // (two bold whole notes one on the other have such a stroke too, their thick side - and another like
                        // it, no longer, at the other side of the hole, which no letter has)
                        // The small brace «I{» that names a manual between the staves: the «stem» is the straight part of a
                        // thin piece that runs on for spaces past its end, and the head the pocket between it and a staff line
                        if (isVoid && stem is { Stem: var arm } && new[] { 0, -1, 1 }.Select(d => pieceOf[(arm.Top + arm.Bottom) / 2 * clean.Width + (int)arm.X + d]).FirstOrDefault(l => l > 0) is > 0 and var braceLabel
                            && blobs[braceLabel - 1] is var brace && brace.Width <= 1.1 * inter && Math.Max(brace.Bottom - arm.Bottom, arm.Top - brace.Top) >= 2.5 * inter)
                        {
                            Why("sul tratto dritto di una graffa");
                            continue;
                        }
                        if (isVoid && stem is { Stem: var bar, Up: var barUp, Far: var along } && along < 10 * inter && bar.Length < 2.4 * inter
                            && (barUp ? bar.Bottom - y : y - bar.Top) >= 0.4 * inter
                            && !Enumerable.Range(1, inter).Select(d => (int)(x + (bar.X > x ? -d : d))).Any(cx => cx >= 0 && cx < clean.Width
                                && Enumerable.Range(bar.Top + inter / 3, Math.Max(1, bar.Length - 2 * (inter / 3))).All(cy => clean[cx, cy])
                                && bar.Top - inter / 2 >= 0 && bar.Bottom + inter / 2 < clean.Height && !clean[cx, bar.Top - inter / 2] && !clean[cx, bar.Bottom + inter / 2]))
                        {
                            Why("su un tratto più corto di un gambo che la oltrepassa: una lettera o una cifra");
                            continue;
                        }
                        // A hollow head inside the staff whose short stroke runs out of the staff: its stem, covered from there on
                        // by a mark printed over it (the circled «T» of the tenors, p192). The upright of a figure or of a letter
                        // inside the staff stops short of its outer line
                        if (isVoid && stem == null && !outline && Math.Abs(staff.Step(x, y) - 4) <= 4 && find.ShortStemOf(x, y) is { } hidden
                            && (hidden.Up ? hidden.Stem.Top <= staff.Top(x) + 0.25 * inter : hidden.Stem.Bottom >= staff.Bottom(x) - 0.25 * inter)
                            // (the mark is there: just past the outer line, nearer than a ledger line, ink runs across the
                            // stroke's column for an interline or more - the pockets of sharps, rests and figures have none)
                            && Enumerable.Range((int)(0.1 * inter), (int)(0.6 * inter)).Any(d =>
                            {
                                int cx = (int)hidden.Stem.X, cy = (int)(hidden.Up ? staff.Top(x) - d : staff.Bottom(x) + d), run = 0;
                                if (cy < 0 || cy >= clean.Height) return false;
                                for (int k = cx; k >= 0 && clean[k, cy]; k--) run++;
                                for (int k = cx + 1; k < clean.Width && clean[k, cy]; k++) run++;
                                return run >= inter;
                            }))
                        {
                            Why("gambo corto che esce dal rigo, coperto da un segno");
                            find.Stems.Add(hidden.Stem);
                            stem = hidden;
                        }
                        bool barely = false;
                        // (the two short walls of a breve alone «|o|» are no letter's strokes: p062 b11)
                        // (not beside a sharp or a natural: the pocket between the sign and its note has the sign's stroke on one side
                        // and the note's on the other, p222 b20 - a sign is taller than the wall of a breve alone)
                        // (nor with another hollow head at its height close by: the long reciting note «|oo|» and the bold whole note
                        // seen twice have their own rules further on, p033 b2, p161 b25)
                        bool breve = isVoid && stem == null && !outline && find.BetweenWalls(x, y)
                            && !voids.Any(v => (v.X != x || v.Y != y) && Math.Abs(v.X - x) < 3.2 * inter && Math.Abs(v.Y - y) < 0.3 * inter)
                            && !own.Any(s => s.Blob.Height > 2.2 * inter && s.Blob.Right >= x - 1.3 * inter && s.Blob.Left <= x + 1.3 * inter && y >= s.Blob.Top && y <= s.Blob.Bottom);
                        if (breve) Why("fra i due muri di una breve");
                        if (isVoid && stem == null && !outline && !breve && find.HasUpright(x, y, out barely)) { Why("vuota senza gambo accanto a un tratto dritto"); continue; }
                        if (isVoid && stem == null && !outline && InLetter(x, y)) { Why("vuota senza gambo, chiusa dai tratti di una lettera"); continue; }
                        if (isVoid && stem == null && !find.LedgerSticksOut(x, y, staff)) { Why("vuota senza gambo, fuori dal rigo, e il taglio addizionale non sporge ai due lati"); continue; }
                        Why(stem is { } st ? FormattableString.Invariant($"candidata, gambo x {st.Stem.X:0} da {st.Stem.Top} a {st.Stem.Bottom} {(st.Up ? "su" : "giu")} lontana {st.Far:0.0}") : "candidata senza gambo");
                        bool aside = stem is { Far: var f } && f >= 10 * inter;
                        Head On(Stem? s, bool up, double far) => new()
                        {
                            X = x, Y = y, Void = isVoid, Staff = staff, Step = find.LedgerStep(x, y, staff) ?? (int)Math.Round(staff.Step(x, y)), Stem = s, Up = up, Far = far, Aside = aside && s == stem?.Stem,
                        };
                        sr.Heads.Add(On(stem?.Stem, stem?.Up ?? false, (stem?.Far ?? 0) - (aside ? 10 * inter : 0)));
                        if (barely) spared.Add(sr.Heads[^1]);
                        // (a wall of a breve with the rim of its head, cut off the head where the staff lines were taken away, has the
                        // two upright strokes of a sharp: a sign stands clear of its note, this piece reaches the head, p147 b11)
                        if (isVoid && stem == null && (breve || between || find.Stems.Any(s => Math.Abs(s.X - x) < 1.3 * inter && Twin(x, s) && y >= s.Top && y <= s.Bottom)))
                            own.RemoveAll(s => s.Blob.Right > x - 0.9 * inter && s.Blob.Left < x + 0.9 * inter && y >= s.Blob.Top && y <= s.Blob.Bottom);
                        // Two voices on one note: the head has a stem up and a stem down, and is a note of each
                        // (a stem leaves its heads: a stroke that ends inside the head a third away is the side of the
                        // two heads where they touch, as tall as a short stem)
                        if (stem is { } one && !aside && one.Far < 0.3 * inter && find.OtherStemOf(x, y, one.Stem, one.Up) is { } other
                            && !blacks.Concat(voids).Any(k => Math.Abs(k.X - x) < 0.5 * inter && Math.Abs(k.Y - y) > 0.5 * inter
                                && Math.Abs(k.Y - (one.Up ? other.Bottom : other.Top)) < 0.75 * inter))
                            sr.Heads.Add(On(other, !one.Up, Math.Abs(y - (one.Up ? other.Top : other.Bottom))));
                    }
                // A whole note kept although a column of ink barely taller than a head stands at it (see HasUpright) is
                // one of a pair a third apart, or a note alone out of the staff. Beside another stemless hollow head at
                // its own height it is the same note seen twice: the two halves of a bold whole note, of one closed
                // between brackets, of the long reciting note printed «|oo|» (p047 b21, p053 b1, p161 b25, p172 b20)
                foreach (var h in spared)
                    if (sr.Heads.Any(o => o != h && o.Void && o.Stem == null && o.Step == h.Step && Math.Abs(o.X - h.X) < 3.2 * inter && (!spared.Contains(o) || o.X < h.X)))
                    {
                        if (Probe is { } asked && Math.Abs(asked.X - h.X) < 2 * inter && Math.Abs(asked.Y - h.Y) < 2 * inter)
                            Console.Error.WriteLine(FormattableString.Invariant($"  vuota senza gambo x {h.X:0} y {h.Y:0}: la stessa semibreve vista due volte"));
                        sr.Heads.Remove(h);
                    }
                // (so is a head whose second stem begins at its very outline - a head printed large, a page a little
                // askew - when that stroke, as long as a stem, is the stem of no head of its own: nobody else claims it)
                foreach (var h in sr.Heads.Where(h => h.Stem != null && !h.Aside && h.Far < 0.36 * inter).ToList())
                {
                    if (sr.Heads.Any(o => o != h && o.X == h.X && o.Y == h.Y)) continue;
                    // (not with another head right beyond it on that side: there the stroke is the stem of that head's chord)
                    if (sr.Heads.Any(o => o != h && Math.Abs(o.X - h.X) < 0.7 * inter && (h.Up ? o.Y > h.Y : o.Y < h.Y) && Math.Abs(o.Y - h.Y) < 1.6 * inter)) continue;
                    if (find.OtherStemOf(h.X, h.Y, h.Stem!, h.Up, loose: true) is not { } other || other.Length < 2.7 * inter || sr.Heads.Any(o => o.Stem == other)) continue;
                    if (Probe is { } asked && Math.Abs(asked.X - h.X) < 1.5 * inter && Math.Abs(asked.Y - h.Y) < 1.5 * inter)
                        Console.Error.WriteLine(FormattableString.Invariant($"  secondo gambo senza testa propria x {other.X:0} da {other.Top} a {other.Bottom}: la testa x {h.X:0} y {h.Y:0} e' di due voci"));
                    sr.Heads.Add(new Head { X = h.X, Y = h.Y, Void = h.Void, Staff = h.Staff, Step = h.Step, Stem = other, Up = !h.Up, Far = Math.Abs(h.Y - (h.Up ? other.Top : other.Bottom)) });
                }
                OneEndPerStem(sr.Heads, inter, find.FlagStrokeOf, sr.FlagStems);
                // Notes printed between two round brackets «( ... )», two or more in a row, are another way to sing
                // the place, beside the notes that fill the bar: they are not played
                brackets ??= clean.Blobs().Where(b => b.Width >= 0.2 * inter && b.Width <= 0.75 * inter && b.Height >= 1.5 * inter && b.Height <= 3.2 * inter && 2 * b.Area <= b.Width * b.Height).ToList();
                foreach (var open in brackets.Where(b => Bowed(b, false)))
                {
                    // (the bracket that closes it is the next one at its height: «(#)» closes right away and holds no note)
                    var after = brackets.Where(b => b.Left > open.Right && b.Left - open.Right < 16 * inter && Math.Abs(b.Top - open.Top) < 0.6 * inter).OrderBy(b => b.Left).ToList();
                    if (after.Count == 0) continue;
                    var close = after[0];
                    if (close.Left - open.Right > 3 * inter && Bowed(close, true))
                    {
                        bool Inside(Head h) => h.X > open.Right && h.X < close.Left && h.Y > open.Top - 0.5 * inter && h.Y < open.Bottom + 0.5 * inter;
                        if (sr.Heads.Where(Inside).Select(h => (int)(h.X / inter)).Distinct().Count() < 2) continue;
                        if (Probe != null) Console.Error.WriteLine(FormattableString.Invariant($"  note fra parentesi da x {open.Left} a {close.Right}, y {open.Top}..{open.Bottom}: tolte"));
                        sr.Heads.RemoveAll(Inside);
                    }
                }

                // The sign between the brackets of a courtesy accidental «(♮)» closes a pocket with the bracket before it,
                // and its upright stroke passes for the stem: a head is wider than the room between that bracket and
                // the stroke
                // (a small bracket printed bold, round the cue note «(b E)», is a short upright stroke barely bowed: there
                // the hole's left side is such a stroke, as tall as a bracket, that carries no head - p251)
                bracketStrokes ??= clean.Blobs().Where(b => b.Width >= 0.2 * inter && b.Width <= 0.5 * inter && b.Height >= 1.5 * inter && b.Height <= 3.2 * inter).ToList();
                sr.Heads.RemoveAll(h =>
                {
                    if (!h.Void || h.Stem is not { } stroke || !h.Up || stroke.X <= h.X) return false;
                    bool pocket = brackets.Any(b => Bowed(b, false) && b.Right < h.X && stroke.X - b.Right < 1.0 * inter && h.Y > b.Top - 0.3 * inter && h.Y < b.Bottom + 0.3 * inter)
                        || bracketStrokes.Any(b => b.Right < h.X && stroke.X - b.Right < 1.0 * inter && h.Y > b.Top + 0.3 * inter && h.Y < b.Bottom - 0.3 * inter
                            && !sr.Heads.Any(o => o.Stem is { } own && own.X >= b.Left - 1 && own.X <= b.Right + 1));
                    if (pocket && Probe is { } pp && Math.Abs(pp.X - h.X) < 1.5 * inter && Math.Abs(pp.Y - h.Y) < 1.5 * inter)
                        Console.Error.WriteLine(FormattableString.Invariant($"  vuota x {h.X:0} y {h.Y:0}: tasca fra una parentesi e il tratto del segno che racchiude"));
                    return pocket;
                });
                if (Probe is { } probe)
                    foreach (var h in sr.Heads.Where(h => Math.Abs(probe.X - h.X) < 1.5 * inter && Math.Abs(probe.Y - h.Y) < 1.5 * inter))
                        Console.Error.WriteLine(FormattableString.Invariant($"  tenuta: {(h.Void ? "vuota" : "piena")} x {h.X:0} y {h.Y:0} rigo {n + 1}"));
                // One place on one stem is one head, however many pieces the ink of it fell into
                sr.Heads = sr.Heads.GroupBy(h => (h.Stem, h.Step, h.Stem == null ? (int)(h.X / inter) : 0))
                    .Select(g => g.OrderBy(h => h.Stem == null && !h.Void ? 1 : 0).First()).ToList();   // (of a whole note and its thick side taken for a filled head, the whole note)
                // A stem that leans falls into two pieces, the lower end of one beside the upper end of the other. When
                // each piece carries filled heads at the same end and on the same side, as the heads of one chord are,
                // the two are one stem: its flags are at the free end of the far piece (two voices a second apart have
                // their stems in one line too, but one goes up and the other down)
                foreach (var upper in sr.Heads.Where(h => h.Stem != null && !h.Void && !h.Aside).Select(h => h.Stem!).Distinct().ToList())
                    foreach (var lower in sr.Heads.Where(h => h.Stem != null && !h.Void && !h.Aside).Select(h => h.Stem!).Distinct().ToList())
                    {
                        if (upper.Top >= lower.Top || lower.Bottom <= upper.Bottom || Math.Abs(upper.X - lower.X) > 0.17 * inter) continue;
                        if (upper.Bottom - lower.Top + 1 is var shared && (shared < 1 || shared > 0.9 * inter)) continue;
                        var mine = sr.Heads.Where(h => h.Stem == upper).ToList();
                        var theirs = sr.Heads.Where(h => h.Stem == lower).ToList();
                        if (mine.Concat(theirs).Any(h => h.Void || h.Aside || h.Up != mine[0].Up || h.Far > 0.5 * inter)) continue;
                        var whole = new Stem(upper.Length >= lower.Length ? upper.X : lower.X, upper.Top, lower.Bottom);
                        if (Probe != null)
                            Console.Error.WriteLine(FormattableString.Invariant($"  gambo in due pezzi: x {upper.X:0} {upper.Top}..{upper.Bottom} + x {lower.X:0} {lower.Top}..{lower.Bottom}, teste {mine.Count}+{theirs.Count} {(mine[0].Up ? "su" : "giu")}"));
                        find.Stems.Add(whole);
                        foreach (var h in mine.Concat(theirs))
                        {
                            h.Stem = whole;
                            h.Far = Math.Abs(h.Y - (h.Up ? whole.Bottom : whole.Top));
                        }
                    }
                // Flags and beams are counted between the tip of the stem and the head nearest to it (further on, the
                // other heads of the chord would pass for strokes)
                foreach (var chord in sr.Heads.Where(h => h.Stem != null && !h.Void).GroupBy(h => (h.Stem, h.Up)))
                {
                    int flags = find.Flags(chord.Key.Stem!, chord.Key.Up, chord.Key.Up ? chord.Min(h => h.Y) : chord.Max(h => h.Y));
                    foreach (var head in chord) head.Flags = flags;
                }
                // The pocket a head, its dot and two staff lines close is no whole note: a stemless hollow head just right
                // of a stemmed one, at its height, goes
                sr.Heads.RemoveAll(h => h.Void && h.Stem == null && sr.Heads.Any(o => o.Stem != null && h.X - o.X > 0 && h.X - o.X < 1.8 * inter && Math.Abs(h.Y - o.Y) < 0.7 * inter));
                // (with a stroke shorter than a stem taken for its stem too, when it stands right beside a filled head)
                // (a shorter stroke still - the side of two heads one under the other - with the pocket half a space off the head's
                // middle: under the tie that leaves the head)
                sr.Heads.RemoveAll(h => h.Void && h.Stem is { } slip && slip.Length < 2.7 * inter && sr.Heads.Any(o => !o.Void && o.Stem != null && o.Stem != slip && h.X - o.X > 0 && h.X - o.X < 1.3 * inter
                    && Math.Abs(h.Y - o.Y) < (slip.Length < 2.3 * inter ? 0.5 : 0.4) * inter));
                // So is the pocket a flag closes with its own stem and two staff lines: a hollow head on such a short stroke,
                // right beside the stem of a note with a flag, between that note's head and the tip of its stem
                sr.Heads.RemoveAll(h => h.Void && h.Stem is { } slip && slip.Length < 2.7 * inter && sr.Heads.Any(o => !o.Void && o.Flags > 0 && o.Stem is { } stem && stem != slip
                    && h.X - stem.X > 0 && h.X - stem.X < 0.9 * inter && h.Y > stem.Top && h.Y < stem.Bottom && (o.Up ? h.Y < o.Y - 0.6 * inter : h.Y > o.Y + 0.6 * inter)));
                // So is the pocket a bracket «(» closes with the filled head it stands before (small notes in brackets)
                sr.Heads.RemoveAll(h => h.Void && h.Stem == null && sr.Heads.Any(o => !o.Void && o.Stem != null && o.X - h.X > 0 && o.X - h.X < 1.3 * inter && Math.Abs(h.Y - o.Y) < 0.4 * inter));
                // (and the one a natural or a sharp closes with it, where the edge of the filled heads of the chord, shorter
                // than a stem, passes for the stem of the pocket: nearer the filled head than two heads side by side)
                sr.Heads.RemoveAll(h => h.Void && h.Stem is { } slip && slip.Length < 2.7 * inter && sr.Heads.Any(o => !o.Void && o.Stem != null && o.Stem != slip && o.X - h.X > 0 && o.X - h.X < 1.1 * inter && Math.Abs(h.Y - o.Y) < 0.4 * inter)
                    && own.Any(g => g.X < h.X && h.X - g.Blob.Right < 0.9 * inter && g.Blob.Top < h.Y && g.Blob.Bottom > h.Y));
                // Two whole notes on one line or space stand side by side, a head apart at least: two stemless hollow heads
                // nearer than that are the pockets left and right of a small sign in brackets «(•)»; three in a row are two
                // bold whole notes that touch (the unison of two voices) and the pocket between them, which goes
                List<Head> Row(Head h) => sr.Heads.Where(o => o.Void && o.Stem == null && Math.Abs(o.X - h.X) < 2.5 * inter && Math.Abs(o.Y - h.Y) < 0.3 * inter).OrderBy(o => o.X).ToList();
                bool Near(Head a, Head b) => Math.Abs(a.X - b.X) < 1.25 * inter;
                var pockets = sr.Heads.Where(h => h.Void && h.Stem == null && Row(h) is var row
                    && (row.Count == 2 && Near(row[0], row[1]) || row.Count == 3 && row[1] == h && Near(row[0], h) && Near(h, row[2]))).ToList();
                sr.Heads.RemoveAll(pockets.Contains);
                // And the other half of a half note's window when a ledger line runs through it: a stemless hollow head
                // nearer the stemmed hollow one than two heads can stand
                sr.Heads.RemoveAll(h => h.Void && h.Stem == null && sr.Heads.Any(o => o.Void && o.Stem != null && Math.Abs(o.X - h.X) < 0.9 * inter && Math.Abs(h.Y - o.Y) < 0.7 * inter));
                // (or one on a stroke shorter than a stem, where the head of the other voice stands right over it)
                sr.Heads.RemoveAll(h => h.Void && h.Stem is { } slip && slip.Length < 2.2 * inter && sr.Heads.Any(o => o.Void && o.Stem is { } stem && stem != slip && stem.Length >= 2.7 * inter && Math.Abs(o.X - h.X) < 0.7 * inter && Math.Abs(h.Y - o.Y) < 0.7 * inter
                    // (another hole, not the one head two voices share on two stems; nearer than two heads a second apart)
                    && Math.Abs(o.X - h.X) + Math.Abs(o.Y - h.Y) > 0.3 * inter));
                foreach (var head in sr.Heads) head.Dots = find.Dots(head, dots);
                // A head with no dot may have one joined to the tie leaving from it: the knob of a piece that is no
                // part of any head (one dot only: the second would stand where the tie runs)
                foreach (var head in sr.Heads.Where(h => h.Dots == 0))
                    head.Dots = Math.Min(1, find.Dots(head, tiedDots.Where(t => !sr.Heads.Any(o => o.X >= t.Piece.Left && o.X <= t.Piece.Right && o.Y >= t.Piece.Top && o.Y <= t.Piece.Bottom)).Select(t => t.Knob).ToList()));
                // Nothing stands between a head and its dot: a hollow head there, at the height of a dotted filled one, is
                // the pocket the two close with the staff lines, whatever stroke passes for its stem
                sr.Heads.RemoveAll(h => h.Void && sr.Heads.Any(o => !o.Void && o.Stem != null && o.Dots > 0 && h.X - o.X > 0.3 * inter && h.X - o.X < 1.6 * inter && Math.Abs(h.Y - o.Y) < 0.7 * inter));
                // The notes of a chord are all as long: where two heads stand a step apart their dots are pushed together
                // and one head may seem to have none
                foreach (var chord in sr.Heads.Where(h => h.Stem != null).GroupBy(h => (h.Stem, h.Up)))
                {
                    int most = chord.Max(h => h.Dots);
                    foreach (var head in chord) head.Dots = most;
                }
                // Every head of a dotted chord has its own dot, one over the other in a column. A dot of that column that
                // no head claims, at a height along the stem, tells of a hollow head lost beside the stem there (its
                // thin ring worn open, or its window not hanging at the stem's end): it stands in the dot's space or on
                // the line just under it, where the ink beside the stem is - more than a passing arc, less than a filled head
                foreach (var chord in sr.Heads.Where(h => h.Stem != null && h.Void && !h.Aside && h.Dots > 0).GroupBy(h => (h.Stem, h.Up)).ToList())
                {
                    var (stem, up) = (chord.Key.Stem!, chord.Key.Up);
                    var end = chord.MinBy(h => h.Far)!;
                    if (end.Far > 0.7 * inter || sr.Heads.Any(h => h.Stem == stem && (!h.Void || h.Aside || h.Up != up))) continue;
                    bool Claimed(Blob d, Head h) => d.X - h.X is var dx && dx > 0.7 * inter && dx < 1.9 * inter && d.Y - h.Y is var dy && dy > -0.75 * inter && dy < 0.75 * inter;
                    var mine = dots.Where(d => Claimed(d, end)).OrderBy(d => d.X).Cast<Blob?>().FirstOrDefault();
                    if (mine is not { } first) continue;
                    foreach (var d in dots.Where(d => Math.Abs(d.X - first.X) < 0.35 * inter && d.Y > stem.Top + 0.3 * inter && d.Y < stem.Bottom - 0.3 * inter).OrderBy(d => d.Y).ToList())
                    {
                        if (sr.Heads.Any(h => Claimed(d, h))) continue;
                        double top = staff.Top(d.X), half = staff.Interline(d.X) / 2;
                        int slot = (int)Math.Round((d.Y - top) / half);
                        if (slot % 2 == 0) continue;
                        // (the ink beside the stem, on the side the chord's heads stand)
                        int x0 = Math.Max(0, (int)Math.Round(up ? stem.X - 1.3 * inter : stem.X + 0.2 * inter)), x1 = Math.Min(clean.Width - 1, (int)Math.Round(up ? stem.X - 0.2 * inter : stem.X + 1.3 * inter));
                        (double Ink, double Middle) Beside(double from, double to)
                        {
                            double sum = 0, weight = 0;
                            for (int yy = Math.Max(0, (int)Math.Round(top + from * half)); yy <= Math.Min(clean.Height - 1, (int)Math.Round(top + to * half)); yy++)
                                for (int xx = x0; xx <= x1; xx++)
                                    if (clean[xx, yy]) { sum += yy; weight++; }
                            return (weight, weight == 0 ? 0 : (sum / weight - top) / half);
                        }
                        // (a place a second from a head of the column is not free: of the two, the other one is it)
                        var free = new[] { slot, slot + 1 }.Where(k => (int)Math.Round(staff.Step(end.X, top + k * half)) is var at
                            && !sr.Heads.Any(h => Math.Abs(h.X - end.X) < 1.5 * inter && Math.Abs(h.Step - at) < 2)).ToList();
                        if (free.Count == 0) continue;
                        int place = free.Count == 1 ? free[0] : (int)Math.Round(Beside(slot - 1.2, slot + 2.2).Middle);
                        if (place != slot && place != slot + 1) continue;
                        double y = top + place * half, full = Beside(place - 1, place + 1).Ink / ((x1 - x0 + 1) * (2 * half + 1));
                        if (full < 0.3 || full > 0.7) continue;
                        if (Probe != null) Console.Error.WriteLine(FormattableString.Invariant($"  punto senza testa a x {d.X:0} y {d.Y:0}: testa vuota a x {end.X:0} y {y:0}"));
                        sr.Heads.Add(new Head { X = end.X, Y = y, Void = true, Staff = staff, Step = (int)Math.Round(staff.Step(end.X, y)), Stem = stem, Up = up, Far = Math.Abs(y - (up ? stem.Bottom : stem.Top)), Dots = end.Dots });
                    }
                }
                // One head on two stems, a beamed one and a longer one, and one dot: a dotted eighth is followed by a
                // shorter note on its beam; where the next note on that side is as long, the dot is the longer voice's only
                foreach (var shorter in sr.Heads.Where(h => h.Dots > 0 && h.Flags > 0 && h.Stem != null).ToList())
                {
                    if (!sr.Heads.Any(o => o != shorter && o.Stem != null && o.Stem != shorter.Stem && o.X == shorter.X && o.Y == shorter.Y && o.Flags == 0 && o.Dots > 0)) continue;
                    var next = sr.Heads.Where(o => o.Stem != null && o.Stem != shorter.Stem && o.Up == shorter.Up && o.Flags > 0 && o.X > shorter.X + 0.5 * inter && o.X - shorter.X < 8 * inter).MinBy(o => o.X);
                    if (next != null && next.Flags == shorter.Flags && next.Dots == 0)
                    {
                        if (Probe != null) Console.Error.WriteLine(FormattableString.Invariant($"  punto a x {shorter.X:0} y {shorter.Y:0}: della voce lunga, non della croma"));
                        foreach (var h in sr.Heads.Where(o => o.Stem == shorter.Stem && o.Up == shorter.Up)) h.Dots = 0;
                    }
                }
                // A sharp, flat or natural belongs to the head just after it at its height
                foreach (var s in own.Except(key))
                {
                    double step = staff.Step(s.X, s.Y);
                    var head = sr.Heads.Where(h => h.X - s.X > 0.6 * inter && h.X - s.X < 2.8 * inter && Math.Abs(h.Step - step) <= 1.2)
                        .OrderBy(h => Math.Abs(h.Step - step) > 0.6 ? 1 : 0).ThenBy(h => h.X - s.X).FirstOrDefault();
                    // (the signs of two heads in one column are printed one before the other: the one further left reaches
                    // its head across the other sign, p244)
                    head ??= sr.Heads.Where(h => h.X - s.X >= 2.8 * inter && h.X - s.X < 4.6 * inter && Math.Abs(h.Step - step) <= 0.6
                        && own.Any(o => o != s && o.X > s.X + 0.5 * inter && o.X < h.X - 0.5 * inter && Math.Abs(o.Y - s.Y) < 3.5 * inter)).MinBy(h => h.X - s.X);
                    if (head != null) head.Accidental = s.Alter;
                }
                // (only the stems that carry a note: the thick middle of a quarter rest is as tall as a short stem)
                // (and the headless stems of declaimed syllables, known by the pocket of their flag)
                sr.Rests = signFinder.Rests(staff, blobs, sr.Heads, sr.Heads.Where(h => h.Stem != null).Select(h => h.Stem!).Distinct()
                        .Concat(sr.FlagStems).ToList(),
                    own, sr.HeaderEnd, reading.Braces.Contains(n),
                    n > 0 ? system.Staves[n - 1] : null, n + 1 < system.Staves.Count ? system.Staves[n + 1] : null);
                sr.Rests.RemoveAll(r => InClef(r.X));
                // (the block of a rest is no stemless filled head, nor the knob of a bold sixteenth rest a stemless head)
                sr.Heads.RemoveAll(h => h.Stem == null && sr.Rests.Any(r => (r.Quarters is 0 or 2 && !h.Void || r.Quarters == 0.25) && h.X >= r.Blob.Left && h.X <= r.Blob.Right && h.Y >= r.Blob.Top && h.Y <= r.Blob.Bottom));
                sr.Heads.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : b.Step.CompareTo(a.Step));
                reading.Staves.Add(sr);
                var lines = find.BarLines(staff, n > 0 ? system.Staves[n - 1] : null, n + 1 < system.Staves.Count ? system.Staves[n + 1] : null);
                strokes.Add(lines.Select(b => b.X).ToList());
                // A repeat sign: two dots one above the other in the two middle spaces, beside a thick stroke - after it
                // the repeat begins, before it the repeat ends
                foreach (var high in dots.Where(d => d.X > staff.Left && d.X < staff.Right + inter && Math.Abs(staff.Step(d.X, d.Y) - 5) < 0.6))
                {
                    if (!dots.Any(d => Math.Abs(d.X - high.X) < 0.3 * inter && Math.Abs(staff.Step(d.X, d.Y) - 3) < 0.6)) continue;
                    bool forward = lines.Any(b => b.Width >= 0.3 * inter && high.X - b.X > 0.4 * inter && high.X - b.X < 2.2 * inter);
                    bool backward = lines.Any(b => b.Width >= 0.3 * inter && b.X - high.X > 0.4 * inter && b.X - high.X < 2.2 * inter);
                    if (forward != backward && !reading.Repeats.Any(r => r.Forward == forward && Math.Abs(r.X - high.X) < 2 * inter))
                        reading.Repeats.Add((high.X, forward));
                }
            }
            // A time signature stands on every staff of its system, at one place. Where half the staves or more show it
            // and another does not (its figures bolder, or a little out of the staff), the hollow «heads» and the
            // «rests» found at that place on the other are the bowls and the pieces of its figures
            var timed = reading.Staves.Where(s => s.Time != null).ToList();
            if (timed.Count < reading.Staves.Count && timed.Count * 2 >= reading.Staves.Count)
            {
                double left = timed.Min(s => s.Time!.Value.Left), right = timed.Max(s => s.Time!.Value.Right);
                if (right - left <= 4 * inter)
                    foreach (var sr in reading.Staves.Where(s => s.Time == null))
                    {
                        sr.Heads.RemoveAll(h => h.Void && h.X >= left - 0.2 * inter && h.X <= right);
                        sr.Rests.RemoveAll(r => r.X >= left - 0.2 * inter && r.X <= right);
                    }
            }
            // A psalm tone: stemless filled notes, and the long reciting note written as a block, which elsewhere is a rest
            // (a few such heads among many stemmed ones are something else: the knot of a beam, the end of a thick slur)
            int stemless = reading.Staves.Sum(s => s.Heads.Count(h => !h.Void && h.Stem == null));
            if (stemless < 3 || stemless * 3 < reading.Staves.Sum(s => s.Heads.Count(h => !h.Void)))
                foreach (var sr in reading.Staves) sr.Heads.RemoveAll(h => !h.Void && h.Stem == null);
            else
            {
                reading.Chant = true;
                foreach (var sr in reading.Staves)
                {
                    foreach (var block in sr.Rests.Where(r => r.Quarters is 0 or 2))
                        sr.Heads.Add(new Head { X = block.X, Y = block.Y, Void = true, Staff = sr.Staff, Step = (int)Math.Round(sr.Staff.Step(block.X, block.Y)) });
                    sr.Rests.RemoveAll(r => r.Quarters is 0 or 2);
                    sr.Heads.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : b.Step.CompareTo(a.Step));
                }
            }
            // A half rest with a dot lasts three quarters: the dot stands in the block's own space, just right of it
            if (!reading.Chant)
                foreach (var sr in reading.Staves)
                    for (int i = 0; i < sr.Rests.Count; i++)
                        if (sr.Rests[i] is { Quarters: 2 } block && dots.Any(d => d.Left - block.Blob.Right > 0.2 * inter && d.Left - block.Blob.Right < 1.3 * inter
                            && Math.Abs(d.Y - block.Y) < 0.6 * inter && d.Width >= 0.3 * inter))
                            sr.Rests[i] = block with { Quarters = 3 };
            for (int n = 0; n < strokes.Count; n++)
                foreach (double x in strokes[n])
                {
                    var heads = reading.Staves[n].Heads;
                    // A stroke at the same place on most staves of the system is a bar line whatever stands beside it:
                    // the pocket it closes with a staff line and the next stem is no hollow head
                    int agree = strokes.Count(o => o.Any(ox => Math.Abs(ox - x) < 0.5 * inter));
                    // (not the stem of a filled note that reaches from the bottom line to the top one: where the organ
                    // doubles the voice two staves show it at the same place)
                    if (heads.Any(h => !h.Void && h.Stem != null && Math.Abs(h.Stem.X - x) < 0.3 * inter)) continue;
                    if (strokes.Count > 1 && agree * 2 > strokes.Count)
                    {
                        heads.RemoveAll(h => h.Void && Math.Abs(h.X - x) < 0.9 * inter);
                        // (on a staff where the stroke was not seen as one - a slur ends on it - the same pocket hangs
                        // on the bar line as on its stem: p257 b11)
                        foreach (var other in reading.Staves)
                            other.Heads.RemoveAll(h => h.Void && h.Stem != null && Math.Abs(h.Stem.X - x) < 0.3 * inter && Math.Abs(h.X - x) < 0.9 * inter);
                        seen.Add(x);
                    }
                    // Alone on its staff: two stems in one column, one up and one down, make a stroke as tall as the
                    // staff, but a bar line has no head hanging on it
                    // (among three staves or more a stroke no other staff has is no bar line: the headless stem of a
                    // declaimed syllable is as tall as the staff)
                    else if ((strokes.Count < 3 || agree >= 2) && !heads.Any(h => Math.Abs(h.X - x) < 1.0 * inter)) seen.Add(x);
                }
            // The strokes across the top line that divide a chant without metre: where every staff of the system has one
            // at the same place the music is divided as by a bar line
            if (system.Staves.Count > 1)
            {
                var ticks = system.Staves.Select(find.Ticks).ToList();
                foreach (double x in ticks[0])
                    if (ticks.All(t => t.Any(o => Math.Abs(o - x) < 0.7 * inter)) && !seen.Any(b => Math.Abs(b - x) < inter)) seen.Add(x);
            }
            double above = system.Staves[0].Top(system.Left) - 6 * inter, under = system.Staves[^1].Bottom(system.Left) + 6 * inter;
            reading.Arcs = arcs.Where(a => a.Y > above && a.Y < under && a.Right > system.Left && a.Left < system.Right).ToList();
            // The bar lines of the system: what any of its staves shows (a slur or a note may hide one on a staff)
            foreach (double x in seen.OrderBy(x => x))
                if (reading.Bars.Count == 0 || x - reading.Bars[^1] >= inter) reading.Bars.Add(x);
            MidSystemTimes(reading, find, inter, blobs, blacks);
            reading.Endings = Endings(ink, system.Staves[0], inter, line);
            // The number «1.» «2.» under the start of a bracket, above the staff, is no note
            foreach (var (eLeft, _) in reading.Endings)
                reading.Staves[0].Heads.RemoveAll(h => h.X >= eLeft && h.X <= eLeft + 2 * inter && h.Y < system.Staves[0].Top(h.X) - 0.2 * inter);
            // The figure of a tuplet goes with the staff it stands nearest to; it is no rest and no note
            var sure = figures.Where(t => t.Blob.X > system.Left && t.Blob.X < system.Right).ToList();
            var beside = bareFigures.Where(t => sure.Any(o => o.Figure == t.Figure && Math.Abs(o.Blob.X - t.Blob.X) < 2 * inter)).ToList();
            foreach (var (three, figure) in sure.Concat(beside).Concat(bareFigures.Where(t => t.Figure == 3 && t.Blob.X > system.Left && t.Blob.X < system.Right).Except(beside)))
            {
                double Away(Staff st) => Math.Max(0, Math.Max(st.Top(three.X) - three.Y, three.Y - st.Bottom(three.X)));
                int n = Enumerable.Range(0, system.Staves.Count).MinBy(k => Away(system.Staves[k]));
                if (Away(system.Staves[n]) > 4.5 * inter || three.X < reading.Staves[n].HeaderEnd) continue;
                // (a 3 that stands alone is kept aside: it takes nothing from the page until the music says what it is)
                if (!sure.Contains((three, figure)) && !beside.Contains((three, figure))) { reading.BareThrees.Add((three.X, three.Y, n, figure)); continue; }
                reading.Tuplets.Add((three.X, three.Y, n, figure));
                foreach (var sr in reading.Staves)
                {
                    sr.Rests.RemoveAll(r => r.X >= three.Left - 2 && r.X <= three.Right + 2 && r.Y >= three.Top - 2 && r.Y <= three.Bottom + 2);
                    sr.Heads.RemoveAll(h => h.Stem == null && h.X >= three.Left - 2 && h.X <= three.Right + 2 && h.Y >= three.Top - 2 && h.Y <= three.Bottom + 2);
                }
            }
            page.Systems.Add(reading);
        }
        page.Seconds = clock.Elapsed.TotalSeconds;
        return page;
    }

    /// <summary>
    /// The brackets of the endings over a system (19 Nov 2026): a thin line above the top staff, 2.5 interlines long or
    /// more, with a hook going down at its left end («1.», «2.» are written under it, not read). A beam is thick, a slur
    /// is bent and has no hook.
    /// </summary>
    private static List<(double Left, double Right)> Endings(Ink ink, Staff top, int inter, int line)
    {
        var found = new List<(double Left, double Right)>();
        int gap = Math.Max(2, inter / 4), thin = Math.Max(line + 2, (int)(0.3 * inter));
        double centre = (top.Left + top.Right) / 2.0;
        int y0 = (int)(top.Top(centre) - 4.5 * inter), y1 = (int)(top.Top(centre) - 0.8 * inter);
        for (int y = Math.Max(1, y0); y <= y1 && y < ink.Height - 1; y++)
        {
            int x = top.Left;
            while (x <= top.Right)
            {
                if (!ink[x, y]) { x++; continue; }
                int start = x, end = x, holes = 0;
                while (x <= top.Right && (ink[x, y] || holes < gap)) { if (ink[x, y]) { end = x; holes = 0; } else holes++; x++; }
                if (end - start < 2.5 * inter) continue;
                // Thin: the ink over the run is no taller than a line (a beam is a third of a space and more)
                int thick = 0, tall = 0;
                for (int c = start; c <= end; c += Math.Max(1, inter / 3))
                {
                    if (!ink[c, y]) continue;
                    int up = y, down = y;
                    while (up > 0 && ink[c, up - 1]) up--;
                    while (down < ink.Height - 1 && ink[c, down + 1]) down++;
                    tall++;
                    if (down - up + 1 > thin) thick++;
                }
                if (tall == 0 || thick > 0.25 * tall) continue;
                // The hook: a stroke going down from the left end
                int hook = 0;
                for (int c = start; c <= start + line + 2 && hook < inter; c++)
                {
                    int d = y;
                    while (d + 1 < ink.Height && ink[c, d + 1]) d++;
                    hook = Math.Max(hook, d - y);
                }
                if (hook < 0.6 * inter) continue;
                if (!found.Any(f => Math.Abs(f.Left - start) < inter)) found.Add((start, end));
            }
        }
        return found;
    }

    /// <summary>
    /// A change of metre printed right after a bar line inside the system («3/8» after a double bar): the same figures
    /// the header shows, at the same place on every staff. Their bowls and the pockets the staff lines close in them are
    /// no heads and no rests: they go. The places are kept in <see cref="SystemReading.Times"/>.
    /// </summary>
    private static void MidSystemTimes(SystemReading reading, SymbolFinder find, int inter, List<Blob> blobs, List<(double X, double Y)> blacks)
    {
        if (reading.Staves.Count == 0) return;
        for (int i = 0; i < reading.Bars.Count; i++)
        {
            double x = reading.Bars[i], next = i + 1 < reading.Bars.Count ? reading.Bars[i + 1] : double.MaxValue;
            double left = double.MaxValue, right = double.MinValue;
            bool all = true, tooShort = false;
            var alone = new List<(StaffReading Staff, double Left, double Right)>();
            foreach (var sr in reading.Staves)
            {
                if (sr.Staff.Right - x < 3 * inter) { all = false; tooShort = true; break; }
                double from = x + 0.5 * inter, end = find.TimeSignatureEnd(sr.Staff, from);
                // (the metre changes after a double bar: its second stroke stands where the figures were looked for)
                if (end <= from + 0.01 && find.TimeSignatureEnd(sr.Staff, x + 1.2 * inter) is var past && past > x + 1.2 * inter + 0.01) (from, end) = (x + 1.2 * inter, past);
                // (or the sign of common time, «C» and «¢»: its stroke and its two ends pass for rests)
                if (end <= from + 0.01 && find.CommonTimeEnd(sr.Staff, blobs, blacks, from, out char kind) is var common && kind == 'C') end = common;
                if (end <= from + 0.01 || end >= next) { if (Probe != null) Console.Error.WriteLine(FormattableString.Invariant($"  tempo a metà sistema: a x {x:0} il rigo {reading.Staves.IndexOf(sr) + 1} non ne ha (fine {end:0}, prossima stanghetta {next:0})")); all = false; continue; }
                alone.Add((sr, find.TimeLeft, end));
                left = Math.Min(left, find.TimeLeft);
                right = Math.Max(right, end);
            }
            // Figures on some staves only (the organ in 9/8 under a choir in 3/4): no change of metre for the system,
            // but on those staves the hollow «heads» inside the figures are their bowls
            // (a change of metre is printed on every staff: where two staves in three show the figures at one place the
            // others have them too, bolder or a little out of the staff)
            bool most = !tooShort && alone.Count * 3 >= reading.Staves.Count * 2 && right - left <= 3.5 * inter;
            if (!all && !most && reading.Staves.Count > 2)
                foreach (var (sr, l, r) in alone)
                    sr.Heads.RemoveAll(h => h.Void && h.Stem == null && h.X >= l - 0.2 * inter && h.X <= r - 0.3 * inter);
            if (!(all || most) || right - left > 7 * inter) continue;
            if (Probe != null) Console.Error.WriteLine(FormattableString.Invariant($"  tempo a metà sistema da x {left:0} a {right:0}"));
            reading.Times.Add((left, right));
            foreach (var sr in reading.Staves)
            {
                sr.Heads.RemoveAll(h => h.X >= left - 0.2 * inter && h.X <= right);
                sr.Rests.RemoveAll(r => r.X >= left - 0.2 * inter && r.X <= right);
            }
        }
    }

    /// <summary>
    /// One stem, one end, one length: black heads decide which end of a stem carries the heads, and beside them a hole is
    /// never a half note (the gap a head, its stem and a staff line close; the curl of a flag). A half note sits at the
    /// end of its stem, or along it with another half note at the end.
    /// </summary>
    private static void OneEndPerStem(List<Head> heads, int inter, Func<Stem, Stem?> flagStrokeOf, List<Stem> flagStems)
    {
        var drop = new HashSet<Head>();
        foreach (var group in heads.Where(h => h.Stem != null).GroupBy(h => h.Stem!))
        {
            // A head on the wrong side of its stem is the second of a chord, pushed aside by its neighbour a step away;
            // alone there it is something else (the curl of a flag, the next note)
            // (the top head of a tall chord on a short stem is nearer the stem's free end than the end its heads hang
            // from, and so seems to stand on the wrong side: a head well away from both ends, on the side the
            // other heads of its kind on the stem have theirs, is one more of them)
            // (a tall chord on a short stem, p263 b9: its upper heads are nearer the free end and each was given the
            // wrong end by itself. The filled head that hangs right at an end tells the end for the whole stem; the
            // others are along it, on the stem's own side or pushed aside - unless one hangs right at the other end,
            // on either side: the note of another voice whose stem runs into this one, p227 b1, p228 b11)
            if (group.Where(h => !h.Void && !h.Aside).MinBy(h => h.Far) is { } anchor && anchor.Far <= 0.5 * inter)
                foreach (var h in group.Where(h => !h.Void && h != anchor && (h.Aside || h.Up != anchor.Up)))
                {
                    if (h.Far <= 0.7 * inter) continue;
                    h.Up = anchor.Up;
                    h.Far = Math.Abs(h.Y - (anchor.Up ? group.Key.Bottom : group.Key.Top));
                    h.Aside = anchor.Up ? h.X > group.Key.X : h.X < group.Key.X;
                }
            foreach (var h in group.Where(h => h.Aside))
                if (!group.Any(o => !o.Aside && o.Void == h.Void && Math.Abs(o.Step - h.Step) == 1))
                {
                    bool up = h.X < group.Key.X;
                    if (h.Far > 1.5 * inter && group.Any(o => !o.Aside && o.Void == h.Void && o.Up == up))
                    {
                        h.Aside = false;
                        h.Up = up;
                        h.Far = Math.Abs(h.Y - (up ? group.Key.Bottom : group.Key.Top));
                    }
                    else drop.Add(h);
                }
            // The stroke of a flag passes for a stem, and the flag's curl for a half note on it: a stem with only hollow
            // heads, close on the right of a stem that carries black ones and along it, is that flag
            if (group.All(h => h.Void))
            {
                var mine = group.Key;
                bool flag = heads.Any(o => !o.Void && o.Stem is { } s && s != mine && mine.X - s.X > 0 && mine.X - s.X < 1.2 * inter
                    && Math.Min(mine.Bottom, s.Bottom) - Math.Max(mine.Top, s.Top) >= 0.5 * Math.Min(mine.Length, s.Length));
                if (flag) foreach (var h in group) drop.Add(h);
                // (or the curl hangs on the true stem itself, which carries no head at all - the declaimed syllable of
                // a reciting tone is a stem with its flag and nothing else: the «head» is the pocket between the stem
                // and the stroke of its flag, which runs down along the stem on the pocket's other side)
                else if (flagStrokeOf(mine) is { } f && group.All(h => h.X > mine.X && h.X < f.X && h.Y > f.Top && h.Y < f.Bottom))
                {
                    if (Probe is { } why && group.Any(h => Math.Abs(why.X - h.X) < 2 * inter && Math.Abs(why.Y - h.Y) < 2 * inter))
                        Console.Error.WriteLine(FormattableString.Invariant($"  vuota sul gambo x {mine.X:0}: la tasca tra il gambo e il tratto della sua coda"));
                    foreach (var h in group) drop.Add(h);
                    flagStems.Add(mine);
                }
            }
            if (group.All(drop.Contains)) continue;
            int ups = group.Count(h => !h.Void && h.Up && !drop.Contains(h)), downs = group.Count(h => !h.Void && !h.Up && !drop.Contains(h));
            if (ups + downs > 0)
            {
                bool up = ups >= downs;
                foreach (var h in group)
                    if (h.Up != up || h.Void) drop.Add(h);
            }
            else if (!group.Any(h => h.Far <= 0.7 * inter && !drop.Contains(h)))
                foreach (var h in group) drop.Add(h);
            else
            {
                bool up = group.Where(h => !drop.Contains(h)).MinBy(h => h.Far)!.Up;
                foreach (var h in group.Where(h => h.Up != up)) drop.Add(h);
            }
        }
        var blacks = heads.Where(h => !h.Void && !drop.Contains(h)).ToList();
        foreach (var h in heads.Where(h => h.Void && !drop.Contains(h)))
        {
            // The gap between two heads of a chord, closed by their stem and a staff line
            bool above = blacks.Any(b => Math.Abs(b.X - h.X) < 0.7 * inter && h.Y - b.Y > 0 && h.Y - b.Y < 0.8 * inter);
            bool below = blacks.Any(b => Math.Abs(b.X - h.X) < 0.7 * inter && b.Y - h.Y > 0 && b.Y - h.Y < 0.8 * inter);
            if (above && below) drop.Add(h);
            // Two notes a step apart are printed side by side: a hole right over or under a black head, in its very
            // column, with no stem of a note's length, is the gap that head closes with a flag's curl or a stem
            else if ((h.Stem == null || h.Stem.Length < 2.7 * inter) && blacks.Any(b => Math.Abs(b.X - h.X) < 0.45 * inter && Math.Abs(b.Y - h.Y) is var dy && dy > 0.2 * inter && dy < 0.8 * inter)) drop.Add(h);
        }
        heads.RemoveAll(drop.Contains);
    }

    /// <summary>The reading as text: every system, staff and bar with its notes by voice (stems up, stems down, whole notes).</summary>
    public string Describe(bool details = false)
    {
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"angolo {Degrees:+0.00;-0.00} gradi, interlinea {Interline} px, {Seconds:0.0} s, {Systems.Count} sistemi"));
        for (int s = 0; s < Systems.Count; s++)
        {
            var system = Systems[s];
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"sistema {s + 1}: {system.Staves.Count} righi, {system.Bars.Count} stanghette{string.Concat(system.Braces.Select(n => $", graffa {n + 1}-{n + 2}"))}{string.Concat(system.Repeats.OrderBy(r => r.X).Select(r => $", {(r.Forward ? "|:" : ":|")} a x {r.X:0}"))}"));
            for (int n = 0; n < system.Staves.Count; n++)
            {
                var staff = system.Staves[n];
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  rigo {n + 1}, chiave di {Piece.ClefName(staff.Clef)}, armatura {staff.Fifths:+0;-0;0}, pause {string.Join(" ", staff.Rests.OrderBy(r => r.X).Select(r => $"{r.Quarters:0.##}@{system.Bars.Count(b => b < r.X) + 1}"))}{(details ? $", da x {staff.Staff.Left} a {staff.Staff.Right}, note da x {staff.HeaderEnd:0}, interlinea {staff.Staff.Interline((staff.Staff.Left + staff.Staff.Right) / 2.0):0.0}" : "")}{string.Concat(staff.ClefChanges.Select(c => $", chiave di {Piece.ClefName(c.Clef)} da x {c.Left:0}"))}"));
                foreach (var bar in staff.Heads.GroupBy(h => system.Bars.Count(b => b < h.X)).OrderBy(g => g.Key))
                {
                    var voices = bar.GroupBy(h => h.Stem == null ? "intera" : h.Up ? "su" : "giu").OrderByDescending(g => g.Key)
                        .Select(g => g.Key + ": " + string.Join(" ", g.Select(h => string.Create(CultureInfo.InvariantCulture,
                            $"{staff.Name(h)}{(h.Accidental switch { 1 => "#", -1 => "b", 0 => "n", _ => "" })}:{h.Quarters:0.###}"))));
                    text.AppendLine($"    battuta {bar.Key + 1}: " + string.Join(" | ", voices));
                    if (!details) continue;
                    foreach (var h in bar)
                        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"      {staff.Name(h)} x {h.X:0} y {h.Y:0} {(h.Void ? "vuota" : "piena")} gambo {(h.Stem == null ? "-" : $"x {h.Stem.X:0} da {h.Stem.Top} a {h.Stem.Bottom} {(h.Up ? "su" : "giu")} lontana {h.Far:0.0}{(h.Aside ? " di lato" : "")}")} codette {h.Flags} punti {h.Dots}"));
                }
            }
        }
        return text.ToString();
    }

    /// <summary>The page with what was read drawn over it, to check the reading by eye.</summary>
    public SKBitmap Picture()
    {
        var picture = new SKBitmap(Ink.Width, Ink.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = new SKColor[Ink.Bits.Length];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = Ink.Bits[i] ? SKColors.Black : SKColors.White;
        picture.Pixels = pixels;
        using var canvas = new SKCanvas(picture);
        using var green = new SKPaint { Color = new SKColor(0, 160, 0), StrokeWidth = 3, IsAntialias = true };
        using var red = new SKPaint { Color = new SKColor(220, 0, 0), StrokeWidth = 3, Style = SKPaintStyle.Stroke, IsAntialias = true };
        using var blue = new SKPaint { Color = new SKColor(0, 0, 220), StrokeWidth = 3, Style = SKPaintStyle.Stroke, IsAntialias = true };
        using var box = new SKPaint { Color = new SKColor(0, 160, 0), StrokeWidth = 2, Style = SKPaintStyle.Stroke };
        using var staffPaint = new SKPaint { Color = new SKColor(255, 140, 0), StrokeWidth = 1 };
        using var tie = new SKPaint { Color = new SKColor(0, 170, 200), StrokeWidth = 5 };
        using var font = new SKFont { Size = Interline * 0.9f };
        using var ink = new SKPaint { Color = new SKColor(150, 0, 150), IsAntialias = true };
        using var maybe = new SKPaint { Color = new SKColor(255, 120, 0), StrokeWidth = 2, IsAntialias = true };
        foreach (var (x, y, isVoid) in Candidates)
        {
            float r = Interline * (isVoid ? 0.3f : 0.2f);
            canvas.DrawLine((float)x - r, (float)y - r, (float)x + r, (float)y + r, maybe);
            canvas.DrawLine((float)x - r, (float)y + r, (float)x + r, (float)y - r, maybe);
        }
        foreach (var d in DotCandidates) canvas.DrawRect(d.Left - 2, d.Top - 2, d.Width + 4, d.Height + 4, box);
        foreach (var system in Systems)
            foreach (var staff in system.Staves)
            {
                var s = staff.Staff;
                for (int x = s.Left; x < s.Right; x += 4)
                {
                    canvas.DrawPoint(x, s.Lines[0][x], staffPaint);
                    canvas.DrawPoint(x, s.Lines[4][x], staffPaint);
                }
                foreach (double x in system.Bars) canvas.DrawLine((float)x, (float)s.Top(x), (float)x, (float)s.Bottom(x), green);
                foreach (var r in staff.Rests) canvas.DrawRect(r.Blob.Left - 2, r.Blob.Top - 2, r.Blob.Width + 4, r.Blob.Height + 4, box);
                foreach (var h in staff.Heads.Where(h => h.Tied)) canvas.DrawLine((float)h.X, (float)h.Y, (float)h.X + 2.5f * Interline, (float)h.Y, tie);
                foreach (var h in staff.Heads)
                {
                    canvas.DrawCircle((float)h.X, (float)h.Y, Interline * 0.5f, h.Void ? blue : red);
                    string label = string.Create(CultureInfo.InvariantCulture, $"{staff.Name(h)} {h.Quarters:0.##}");
                    float y = h.Stem == null || h.Up ? (float)(s.Bottom(h.X) + (2.2 + h.Step % 2 * 0.9) * Interline) : (float)(s.Top(h.X) - (1.4 + h.Step % 2 * 0.9) * Interline);
                    canvas.DrawText(label, (float)h.X - Interline, y, font, ink);
                }
            }
        return picture;
    }
}
