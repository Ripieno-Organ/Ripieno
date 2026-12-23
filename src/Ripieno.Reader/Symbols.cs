namespace Ripieno.Reader;

/// <summary>A note's stem: its column and its two ends.</summary>
internal sealed record Stem(double X, int Top, int Bottom)
{
    public int Length => Bottom - Top + 1;
}

/// <summary>A note head found on the page, with what was read around it.</summary>
internal sealed class Head
{
    public double X, Y;
    /// <summary>A hollow head (half or whole note).</summary>
    public bool Void;
    public Staff Staff = null!;
    /// <summary>Half-interline steps above the staff's bottom line.</summary>
    public int Step;
    /// <summary>The clef printed before this head inside its bar, when it is not the one the bar begins in ('\0' = the bar's).</summary>
    public char Clef;
    public Stem? Stem;
    /// <summary>How far the head is from the end of its stem.</summary>
    public double Far;
    /// <summary>The head is on the side of the stem where the heads of a chord do not stand.</summary>
    public bool Aside;
    /// <summary>The stem goes up from the head.</summary>
    public bool Up;
    /// <summary>Flags or beams at the free end of the stem: 1 = eighth, 2 = sixteenth.</summary>
    public int Flags;
    public int Dots;
    /// <summary>The sign written before the head: +1 sharp, -1 flat, 0 natural; null when none.</summary>
    public int? Accidental;
    /// <summary>An arc joins this head to the next one of the same pitch in its voice: the two are one sound.</summary>
    public bool Tied;
    /// <summary>What the note sounds: its own sign, one earlier in the bar on its line, or the key signature.</summary>
    public int Alter;

    /// <summary>The length the page writes, in quarters (before the bar is checked).</summary>
    public double Quarters
    {
        get
        {
            // (a filled head without a stem is the short note of a psalm tone: there the hollow one and the block are the long ones)
            double value = Stem == null ? (Void ? 4 : 1) : Void ? 2 : Flags switch { 0 => 1, 1 => 0.5, 2 => 0.25, _ => 0.125 };
            return Dots switch { 0 => value, 1 => value * 1.5, _ => value * 1.75 };
        }
    }
}

/// <summary>The marks of the music found on the page, before they are put together into bars and voices.</summary>
internal sealed class SymbolFinder(Ink ink, Ink clean, int line, int inter)
{
    private readonly float[] _thick = clean.Thickness();
    public List<Stem> Stems { get; } = [];
    /// <summary>Where the time signature found last begins (set by <see cref="CommonTimeEnd"/> and <see cref="TimeSignatureEnd"/>).</summary>
    public double TimeLeft;

    /// <summary>Vertical strokes at least 1.9 interlines long (the lower voice of two on a staff has short stems) and no wider than a stem. The stroke of a flag beside its stem is not one.</summary>
    public void FindStems(List<Sign> signs, List<Staff> staves)
    {
        var tall = new Ink(clean.Width, clean.Height);
        var mended = new Ink(clean.Width, clean.Height);
        var runs = new List<(int Start, int Length)>();
        for (int x = 0; x < clean.Width; x++)
        {
            clean.ColumnRuns(x, 0, clean.Height - 1, runs);
            foreach (var (start, length) in runs)
                if (length >= 1.9 * inter)
                    for (int y = start; y < start + length; y++) tall.Bits[y * clean.Width + x] = true;
            // A stem worn through in a place or two (mostly beside a staff line): pieces of the column one above the
            // other, each too short for a stem and no shorter than a speck, a pixel or two of white between them,
            // together as long as a stem (kept apart: what is found so is a stem only where no whole stroke stands)
            for (int i = 0; i < runs.Count; i++)
            {
                int j = i;
                while (j + 1 < runs.Count && runs[j + 1].Start - (runs[j].Start + runs[j].Length) <= 0.2 * inter) j++;
                int from = runs[i].Start, to = runs[j].Start + runs[j].Length;
                bool worn = j > i && to - from >= 1.9 * inter && to - from <= 4.5 * inter;
                for (int k = i; k <= j && worn; k++) worn = runs[k].Length < 1.9 * inter && runs[k].Length >= 0.4 * inter;
                if (worn)
                    for (int y = from; y < to; y++) mended.Bits[y * clean.Width + x] = true;
                i = j;
            }
        }
        if (PageReading.Probe is { } probe)
            foreach (var b in tall.Blobs().Where(b => Math.Abs(probe.X - b.X) < 2 * inter && probe.Y > b.Top - 2 * inter && probe.Y < b.Bottom + 2 * inter))
                Console.Error.WriteLine(FormattableString.Invariant($"  tratto alto x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} largo {b.Width}"));
        var pieces = tall.Blobs();
        // (two heads a third apart that touch are a lump of columns as tall as a short stem; where its rounded side is a
        // point short of that, a column or two at its very edge stand apart as a narrow piece: no taller than the lump
        // and right against it, that is the lump's own side, not a stem - a stem goes on beyond its heads)
        var lumps = pieces.Where(b => b.Width > 0.45 * inter).ToList();
        bool Side(Blob b) => b.Width <= 2 && b.Height < 2.9 * inter && lumps.Any(l => b.Top >= l.Top - 0.2 * inter && b.Bottom <= l.Bottom + 0.2 * inter
            && (b.Left - l.Right is >= 1 and <= 2 || l.Left - b.Right is >= 1 and <= 2));
        var found = pieces.Where(b => b.Width <= 0.45 * inter && !Side(b)).Select(b => new Stem((b.Left + b.Right) / 2.0, b.Top, b.Bottom)).ToList();
        foreach (var b in mended.Blobs().Where(b => b.Width <= 0.3 * inter && b.Height >= 2.6 * inter))
        {
            // (thin as a worn stem is, and away from every whole stroke: beside one it is the edge of a head, of a flag)
            if (pieces.Any(o => o.Left <= b.Right + 0.8 * inter && o.Right >= b.Left - 0.8 * inter && o.Top <= b.Bottom && o.Bottom >= b.Top)) continue;
            // (and thin along most of its length, as printed: the squiggle of a quarter rest, the hooks of a sixteenth
            // rest are thick where their pieces stand one above the other)
            int middle = (b.Left + b.Right) / 2, thin = 0;
            for (int y = b.Top; y <= b.Bottom; y++)
            {
                int l = middle, r = middle;
                while (l > 0 && clean[l - 1, y]) l--;
                while (r < clean.Width - 1 && clean[r + 1, y]) r++;
                if (clean[middle, y] && r - l + 1 <= 0.3 * inter) thin++;
            }
            if (thin < 0.6 * b.Height) continue;
            if (PageReading.Probe is { } at && Math.Abs(at.X - b.X) < 2 * inter && at.Y > b.Top - 2 * inter && at.Y < b.Bottom + 2 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  gambo consumato a pezzi x {b.Left}..{b.Right} y {b.Top}..{b.Bottom}"));
            found.Add(new Stem((b.Left + b.Right) / 2.0, b.Top, b.Bottom));
        }
        // Two bold heads a third apart on one stem make columns of ink as tall as a short stem: the piece is then a
        // stem with a lump at one end, too wide to be a stem. The stem is the narrow band of columns that are by far
        // the longest of the piece
        foreach (var b in pieces.Where(b => b.Width > 0.45 * inter && b.Width <= 1.6 * inter && b.Height >= 2.9 * inter))
        {
            var length = new int[b.Width];
            var top = new int[b.Width];
            for (int x = b.Left; x <= b.Right; x++)
            {
                tall.ColumnRuns(x, b.Top, b.Bottom, runs);
                foreach (var (start, n) in runs)
                    if (n > length[x - b.Left]) { length[x - b.Left] = n; top[x - b.Left] = start; }
            }
            int longest = length.Max(), first = Array.FindIndex(length, n => n >= longest - 0.5 * inter), last = Array.FindLastIndex(length, n => n >= longest - 0.5 * inter);
            if (PageReading.Probe is { } near && Math.Abs(near.X - b.X) < 2 * inter && near.Y > b.Top - 2 * inter && near.Y < b.Bottom + 2 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  gambo nel grumo? x {b.Left}..{b.Right}: colonne {string.Join(" ", length)} piu lunghe {first}..{last}"));
            if (last - first + 1 > 0.45 * inter)
            {
                // (two voices in one column, their heads a third apart and touching: the stem of the upper one goes up
                // at the right edge of the lump, the stem of the lower one down at its left edge - two narrow bands of
                // long columns at the two sides, the heads between them)
                int leftEnd = first, rightStart = last;
                while (leftEnd + 1 < length.Length && length[leftEnd + 1] >= longest - 0.5 * inter) leftEnd++;
                while (rightStart - 1 >= 0 && length[rightStart - 1] >= longest - 0.5 * inter) rightStart--;
                if (leftEnd >= rightStart || leftEnd - first + 1 > 0.45 * inter || last - rightStart + 1 > 0.45 * inter || rightStart - leftEnd < 0.6 * inter) continue;
                int shorter = Math.Min(length[first..(leftEnd + 1)].Max(), length[rightStart..(last + 1)].Max());
                bool between = true;
                for (int k = 0; k < length.Length && between; k++)
                    between = (k >= first - 1 && k <= leftEnd + 1) || (k >= rightStart - 1 && k <= last + 1) || length[k] <= shorter - 0.6 * inter;
                if (!between) continue;
                int l = (first + leftEnd) / 2, r = (rightStart + last) / 2;
                // (one goes up and the other down: they overlap only where the heads are)
                if (Math.Min(top[l] + length[l], top[r] + length[r]) - Math.Max(top[l], top[r]) > 1.5 * inter)
                {
                    // (p251 b1, two flagged eighths of two voices in one column: the upper stem is a piece of its own
                    // right beside the lump, the band at the lump's right edge is the heads' side against it and the
                    // flag under them; the lower voice's stem is the band at the left edge, that goes on below the other)
                    bool beside = pieces.Any(o => o.Width <= 0.45 * inter && o.Left - b.Right is >= 1 && o.Left - b.Right <= 0.4 * inter
                        && o.Bottom >= top[r] && o.Bottom <= top[r] + 1.5 * inter && o.Top < top[r] - inter);
                    if (beside && top[l] + length[l] >= top[r] + length[r] + inter && top[l] >= top[r] + inter)
                        found.Add(new Stem(b.Left + (first + leftEnd) / 2.0, top[l], top[l] + length[l] - 1));
                    continue;
                }
                found.Add(new Stem(b.Left + (first + leftEnd) / 2.0, top[l], top[l] + length[l] - 1));
                found.Add(new Stem(b.Left + (rightStart + last) / 2.0, top[r], top[r] + length[r] - 1));
                continue;
            }
            bool lump = true;
            // (the column on either side of the band is the stem's own blurred edge, a little shorter than its middle)
            for (int k = 0; k < length.Length && lump; k++) lump = (k >= first - 1 && k <= last + 1) || length[k] <= longest - 0.6 * inter;
            if (!lump) continue;
            int middle = (first + last) / 2;
            found.Add(new Stem(b.Left + (first + last) / 2.0, top[middle], top[middle] + length[middle] - 1));
        }
        found = found.OrderByDescending(s => s.Length).ToList();
        foreach (var s in found)
        {
            // The upright strokes of a sharp or of a natural are as long as a short stem
            if (signs.Any(g => s.X >= g.Blob.Left - 1 && s.X <= g.Blob.Right + 1 && s.Top >= g.Blob.Top - 2 && s.Bottom <= g.Blob.Bottom + 2)) continue;
            // (the stroke of a flag hangs from the tip of its stem and ends before the head: one as long as a stem that
            // goes on past the other end of the stem is the stem of the next note, printed close)
            var beside = Stems.FirstOrDefault(r => s.X - r.X > 0 && s.X - r.X < 1.2 * inter
                && Math.Min(s.Bottom, r.Bottom) - Math.Max(s.Top, r.Top) >= 0.5 * s.Length
                && (s.Length < 2.9 * inter || r.Length > 4.5 * inter || (s.Top >= r.Top - 0.6 * inter && s.Bottom <= r.Bottom + 0.6 * inter)));
            if (beside != null) FlagStrokes.Add(s);
            if (beside == null) Stems.Add(s);
            // (beside a bar line it may be the stem of the first note of the bar: kept apart for a head that has no other)
            // (the bar line of one staff alone is as tall as the staff, and ends on its outer lines)
            // (the stem of a chord of three notes is longer than a single note's, and still shorter than the staff is tall
            // with the space to the next one: the bar line it stands beside is then one that joins the staves)
            else if (s.Length < (beside.Length > 9 * inter ? 7 : 4.5) * inter && (beside.Length > 6 * inter || staves.Any(t => beside.X >= t.Left && beside.X <= t.Right
                && Math.Abs(beside.Top - t.Top(beside.X)) <= 0.3 * t.Interline(beside.X) && Math.Abs(beside.Bottom - t.Bottom(beside.X)) <= 0.3 * t.Interline(beside.X)))) Slips.Add(s);
        }
    }

    /// <summary>Every stroke put aside as the stroke of a flag: as tall as a short stem, close on the right of a stem and along it.</summary>
    public List<Stem> FlagStrokes = [];

    /// <summary>
    /// The stroke of the flag that hangs from <paramref name="stem"/>, if it has one: close on its right and along it,
    /// and shorter than the stem at one end (the two sides of a pile of whole notes or of a breve are as tall as each
    /// other and end together).
    /// </summary>
    public Stem? FlagStrokeOf(Stem stem) => FlagStrokes.FirstOrDefault(f => f.X > stem.X && f.X - stem.X < 1.2 * inter
        && Math.Min(stem.Bottom, f.Bottom) - Math.Max(stem.Top, f.Top) >= 0.5 * f.Length
        && Math.Max(Math.Abs(stem.Top - f.Top), Math.Abs(stem.Bottom - f.Bottom)) >= 0.35 * inter);

    /// <summary>Strokes put aside as the stroke of a flag though the stroke on their left is a bar line, not a stem.</summary>
    public List<Stem> Slips = [];

    /// <summary>
    /// The stem of the first note after a bar line, for a head no stem was found for: a stroke put aside beside the
    /// bar line that has the head at its very end, on the side a stem has it. It is a stem from then on.
    /// </summary>
    /// <param name="within">How near its end the head must be (nearer than to the end of the stem it has, when it has one).</param>
    public (Stem Stem, bool Up, double Far)? SlipOf(double x, double y, double within = double.MaxValue)
    {
        foreach (var s in Slips)
        {
            if (Math.Abs(Math.Abs(x - s.X) - 0.55 * inter) > 0.3 * inter) continue;
            bool up = x < s.X;
            double far = Math.Abs(y - (up ? s.Bottom : s.Top));
            // (on the long stem of a chord every head along it is its own, not only the one at its end)
            bool along = s.Length >= 4.5 * inter && y > s.Top - 0.5 * inter && y < s.Bottom + 0.5 * inter && within == double.MaxValue;
            if ((far > 0.5 * inter && !along) || far >= within) continue;
            Slips.Remove(s);
            Stems.Add(s);
            return (s, up, far);
        }
        return null;
    }

    /// <summary>
    /// The stem of a filled head printed twice: a paste-up strip laid a little aside of the page repeats the stem and a
    /// piece of the head right beside them, so two strokes stand side by side as long as each other, both ends together,
    /// and the second was put aside as the stroke of a flag (a flag's stroke ends before the head; this one reaches it).
    /// A head at its very end, on the side a stem has it, hangs on the stem the two strokes are: on the first, which
    /// holds its beam where the strip cut the copy off it (p250 b4).
    /// </summary>
    public (Stem Stem, bool Up, double Far)? TwinOf(double x, double y)
    {
        foreach (var f in FlagStrokes)
        {
            if (Math.Abs(Math.Abs(x - f.X) - 0.55 * inter) > 0.3 * inter || f.Length < 2.5 * inter) continue;
            bool up = x < f.X;
            double far = Math.Abs(y - (up ? f.Bottom : f.Top));
            if (far > 0.4 * inter) continue;
            if (Stems.FirstOrDefault(r => f.X - r.X > 0 && f.X - r.X < 1.2 * inter && Math.Abs(r.Top - f.Top) <= 0.2 * inter && Math.Abs(r.Bottom - f.Bottom) <= 0.2 * inter) is { } first)
                return (first, up, far);
        }
        return null;
    }

    private readonly List<(double X, double Y)> _specks = [];

    /// <summary>
    /// Filled heads worn thin: a head on a staff line from which a tie sets out loses, with the line, most of what
    /// was as thick as a head, and only a speck of core is left. Such a speck is a head when it stands at the very
    /// end of a stem, on the side a stem has its head, and that stem has no other head there.
    /// </summary>
    /// <param name="blacks">The heads already found, filled and hollow (the ring of a hollow head leaves specks too).</param>
    public List<(double X, double Y)> WornHeads(List<(double X, double Y)> blacks)
    {
        var worn = new List<(double X, double Y)>();
        // How much of the middle of a head there is ink, as printed (the staff line through it too)
        double Full(double x, double y)
        {
            int n = 0, all = 0;
            for (int yy = (int)(y - 0.3 * inter); yy <= (int)(y + 0.3 * inter); yy++)
                for (int xx = (int)(x - 0.45 * inter); xx <= (int)(x + 0.45 * inter); xx++, all++)
                    if (xx >= 0 && yy >= 0 && xx < ink.Width && yy < ink.Height && ink.Bits[yy * ink.Width + xx]) n++;
            return (double)n / all;
        }
        foreach (var (x, y) in _specks)
        {
            bool Why(string reason)
            {
                if (PageReading.Probe is { } p && Math.Abs(p.X - x) < 1.5 * inter && Math.Abs(p.Y - y) < 1.5 * inter)
                    Console.Error.WriteLine(FormattableString.Invariant($"  testa consumata? x {x:0} y {y:0}: {reason}"));
                return true;
            }
            if (blacks.Concat(worn).Any(k => Math.Abs(k.X - x) < 1.1 * inter && Math.Abs(k.Y - y) < 0.9 * inter) && Why("accanto a una testa")) continue;
            if (StemOf(x, y) is not { Far: var far, Stem: var stem, Up: var up } || far > 0.5 * inter) { Why("non in fondo a un gambo"); continue; }
            // (where a beam meets the end of a stem the ink leaves such a speck too, and goes on sideways)
            if (new[] { -0.2, 0, 0.2 }.Min(d => Across(x, y + d * inter)) > 1.6 * inter && Why("una trave")) continue;
            // (the stroke of a flat has its bowl at its end as a stem has its head, and is shorter than any stem; a
            // bar line or the edge of the page is longer)
            if ((stem.Length < 2.5 * inter || stem.Length > 6 * inter) && Why("non un gambo")) continue;
            double end = up ? stem.Bottom : stem.Top;
            if (blacks.Concat(worn).Any(k => Math.Abs(k.X - stem.X) < 1.1 * inter && Math.Abs(k.Y - end) < 0.9 * inter) && Why("il gambo ha la sua testa")) continue;
            // (a stem has its heads at one end: with a head at the other end, on the side a stem has it there, this end
            // is the free one, and the speck the thick place where a bold beam or a flag meets it)
            double free = up ? stem.Top : stem.Bottom;
            if (blacks.Any(k => Math.Abs(k.Y - free) < 0.6 * inter && k.X > stem.X == up && Math.Abs(Math.Abs(k.X - stem.X) - 0.55 * inter) <= 0.45 * inter) && Why("il gambo ha la testa all'altro capo")) continue;
            Why("presa");
            if (Environment.GetEnvironmentVariable("RIPIENO_CONSUMATE") == "1") Console.Error.WriteLine(FormattableString.Invariant($"CONSUMATA {x:0} {y:0} gambo {stem.X:0} {stem.Top:0}..{stem.Bottom:0} lontana {far:0.0} piena {Full(x, y):0.00}"));
            worn.Add((x, y));
        }
        return worn;
    }

    /// <summary>The staff nearest to a place of the page, among those that hold its column; null when none does.</summary>
    private static Staff? Near(List<Staff> staves, double x, double y) =>
        staves.Where(s => x >= s.Left && x <= s.Right).MinBy(s => Math.Max(0, Math.Max(s.Top(x) - y, y - s.Bottom(x))));

    /// <summary>
    /// Filled heads: what stays when everything thinner than a head is worn away. Heads of a chord that touch (a third
    /// apart on one stem) stay as one tall piece, cut into as many heads as its height holds.
    /// </summary>
    /// <param name="staves">The staves of the page: a head is as large as the staff it stands on.</param>
    public List<(double X, double Y)> BlackHeads(List<Staff> staves)
    {
        var core = new Ink(clean.Width, clean.Height);
        float radius = 0.34f * inter;
        for (int i = 0; i < _thick.Length; i++) core.Bits[i] = _thick[i] >= radius;
        var labels = new int[core.Bits.Length];
        var heads = new List<(double X, double Y)>();
        foreach (var b in core.Blobs(labels: labels))
        {
            if (PageReading.Probe is { } pb && Math.Abs(pb.X - b.X) < 1.5 * inter && Math.Abs(pb.Y - b.Y) < 1.5 * inter) Console.Error.WriteLine(FormattableString.Invariant($"  nocciolo x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} area {b.Area} (soglia {0.06 * inter * inter:0})"));
            if (b.Width > 1.2 * inter || b.Height > 3.4 * inter) continue;   // a beam, a clef, a bold letter
            // (on a staff smaller than most of the page - the organ under the choir - a head is smaller and what is left
            // of it is less: the speck is measured by the staff it stands on)
            // (and on a larger one - the choir over the organ - a head is larger and leaves more: a core that would do
            // for the small staff is there the thick place where a bold beam meets a stem)
            double local = Near(staves, b.X, b.Y)?.Interline(b.X) ?? inter;
            if (b.Area < 0.06 * local * local)   // a speck where two heads touch, not the core of a head
            {
                if (b.Area >= 0.03 * local * local) _specks.Add((b.X, b.Y));
                continue;
            }
            if (b.Height <= 0.9 * inter) { heads.Add((b.X, b.Y)); continue; }
            // Row by row, how thick the ink is at its thickest and where: a head is where that swells
            var widest = new float[b.Height];
            var at = new double[b.Height];
            for (int y = b.Top; y <= b.Bottom; y++)
                for (int x = b.Left; x <= b.Right; x++)
                    if (labels[y * core.Width + x] == b.Label && _thick[y * core.Width + x] > widest[y - b.Top])
                    {
                        widest[y - b.Top] = _thick[y * core.Width + x];
                        at[y - b.Top] = x;
                    }
            int reach = (int)(0.35 * inter);
            var peaks = new List<(double X, double Y)>();
            for (int y = 0; y < b.Height; y++)
            {
                bool peak = true;
                for (int d = 1; d <= reach && peak; d++)
                    peak = (y - d < 0 || widest[y - d] <= widest[y]) && (y + d >= b.Height || widest[y + d] < widest[y]);
                // Where two heads touch the ink swells a little too: a head is nearly as thick as the thickest of them
                if (peak && widest[y] >= 0.85f * widest.Max()) peaks.Add((at[y], b.Top + y));
            }
            // Two heads one over the other that touch are a third apart, an interline of their staff: where they run
            // together the thickest place of each is drawn towards the other, and on a small print that is enough to
            // name one of them a step off. They are put back an interline apart, about the middle of the two
            if (peaks.Count == 2 && Math.Abs(peaks[0].X - peaks[1].X) < 0.3 * inter && Near(staves, b.X, b.Y)?.Interline(b.X) is { } third
                && peaks[1].Y - peaks[0].Y is var apart && apart > 0.55 * third && apart < 0.95 * third)
            {
                double middle = (peaks[0].Y + peaks[1].Y) / 2;
                peaks = [(peaks[0].X, middle - third / 2), (peaks[1].X, middle + third / 2)];
            }
            heads.AddRange(peaks);
        }
        // One head worn into two cores is still one head
        var single = new List<(double X, double Y)>();
        foreach (var h in heads.OrderBy(h => h.X))
            if (!single.Any(s => Math.Abs(h.X - s.X) < 0.45 * inter && Math.Abs(h.Y - s.Y) < 0.3 * inter)) single.Add(h);
        // Where a beam meets a stem the ink is as thick as a head, but it goes on sideways much further than a head
        single.RemoveAll(h => new[] { -0.2, 0, 0.2 }.Min(d => Across(h.X, h.Y + d * inter)) > 2.6 * inter);
        return single;
    }

    /// <summary>How far the ink goes on sideways through a place: a beam goes on much further than a head.</summary>
    private int Across(double x, double y)
    {
        int row = (int)Math.Round(y), left = (int)Math.Round(x), right = left;
        if (!clean[left, row]) return 0;
        while (clean[left - 1, row]) left--;
        while (clean[right + 1, row]) right++;
        return right - left + 1;
    }

    /// <summary>
    /// Hollow heads: a hole as wide as a head that, filled in, makes a piece as thick as a head. The gap under a flag is
    /// too thin for that; the box a tie closes between two staff lines is too square.
    /// </summary>
    /// <param name="staves">The staves of the page: a head is as large as the staff it stands on.</param>
    public List<(double X, double Y)> VoidHeads(List<(double X, double Y)> blacks, List<Staff> staves)
    {
        int w = ink.Width, h = ink.Height;
        var labels = new int[ink.Bits.Length];
        var mask = new Ink(w, h);
        // The thin ring of a hollow head is often worn through where it meets the stem: the holes are looked for in the
        // ink as it is and in the ink grown a little (which closes the ring), and those are then given back their size
        int grow = Math.Max(1, (int)Math.Round(0.11 * inter));
        var closed = ink.Grown(grow);
        var shrunk = new Ink(w, h);
        void Mark(Ink target, Blob b)
        {
            for (int y = b.Top; y <= b.Bottom; y++)
                for (int x = b.Left; x <= b.Right; x++)
                    if (labels[y * w + x] == b.Label) target.Bits[y * w + x] = true;
        }
        // (on a staff larger than most of the page - the choir over the organ - a head is larger, and so is its hole:
        // measured by the staff it stands on)
        bool Inside(Blob b, double tall = 0.9)
        {
            if (b.Width > 2 * inter || b.Height > 1.4 * inter || b.Left <= 0 || b.Top <= 0 || b.Right >= w - 1 || b.Bottom >= h - 1) return false;
            double local = Math.Max(inter, Near(staves, b.X, b.Y)?.Interline(b.X) ?? inter);
            return b.Width <= 1.3 * local && b.Height <= tall * local;
        }
        foreach (var b in closed.Blobs(background: true, labels))
            if (Inside(b)) Mark(shrunk, b);
        var regrown = shrunk.Grown(grow);
        for (int i = 0; i < regrown.Bits.Length; i++) regrown.Bits[i] &= !ink.Bits[i];
        // (the hole of a bold half note over a ledger line, closed by it, is a point taller: a thin slanted window that
        // the grown ink fills, so nothing of it was found that way - p058)
        bool Slit(Blob b)
        {
            if (Inside(b) || !Inside(b, 0.95) || b.Area > 0.5 * b.Width * b.Height) return false;
            for (int y = b.Top; y <= b.Bottom; y++)
                for (int x = b.Left; x <= b.Right; x++)
                    if (labels[y * w + x] == b.Label && regrown.Bits[y * w + x]) return false;
            return true;
        }
        foreach (var (source, background) in new[] { (ink, true), (regrown, false) })
            foreach (var b in source.Blobs(background, labels))
                if ((Inside(b) || (background && Slit(b))) && b.Width >= 0.4 * inter && b.Height >= 0.1 * inter && b.Area <= 0.88 * b.Width * b.Height) Mark(mask, b);
        // The staff line through a head on a line lies between its two holes: it belongs to the filled head. «strict»
        // bridges only where the ink between is a line running on sideways (a staff or ledger line): two whole notes a
        // third apart touch, and bridged where they meet the two heads are one hole too tall for a head
        var solid = clean;
        var strict = new Ink(w, h);
        for (int x = 0; x < w; x++)
        {
            int last = int.MinValue;
            for (int y = 0; y < h; y++)
            {
                if (!mask.Bits[y * w + x]) continue;
                if (y - last > 1 && y - last <= line + 4)
                {
                    bool allInk = true, aLine = false;
                    for (int g = last + 1; g < y && allInk; g++) allInk = ink.Bits[g * w + x];
                    for (int g = last + 1; g < y && allInk && !aLine; g++) aLine = RowRun(x, g) >= 1.5 * inter;
                    if (allInk && aLine) for (int g = last + 1; g < y; g++) strict.Bits[g * w + x] = true;
                }
                strict.Bits[y * w + x] = true;
                last = y;
            }
        }
        // Every hole is weighed by itself: the pocket between a head and the stem of the note beside it is a hole too,
        // and filled together with the head's own it would make one piece too wide for a head
        float radius = 0.36f * inter;
        int reach = Math.Max(1, (int)(0.2 * inter)), margin = inter, rim = line + 3, cut = Math.Max(2, (int)Math.Round(0.25 * inter));
        var strictLabels = new int[strict.Bits.Length];
        var strictHoles = strict.Blobs(labels: strictLabels);
        var found = new List<(double X, double Y, int Area)>();
        var maskLabels = new int[mask.Bits.Length];
        List<Blob>? maskHoles = null, pieces = null;
        // Filled in, is the hole a piece as thick and as large as a head?
        // (alone = the ink above and below the head left out: where two heads touch, the ink where they meet made each
        // of them too tall for a head)
        double thickY = 0;   // the middle of what Head last found as thick as a head
        int thickPoints = 0;   // and how many points of it there are
        bool Head(Blob hole, int[] labels, bool printed, bool alone = false, bool swollen = false)
        {
            // (swollen: the hole a point larger all around - what closing a worn ring took from its corners)
            bool Beside(int x, int y)
            {
                for (int yy = Math.Max(0, y - 1); yy <= Math.Min(h - 1, y + 1); yy++)
                    for (int xx = Math.Max(0, x - 1); xx <= Math.Min(w - 1, x + 1); xx++)
                        if (labels[yy * w + xx] == hole.Label) return true;
                return false;
            }
            int x0 = Math.Max(0, hole.Left - margin), y0 = Math.Max(0, hole.Top - margin);
            int x1 = Math.Min(w - 1, hole.Right + margin), y1 = Math.Min(h - 1, hole.Bottom + margin);
            var local = new Ink(x1 - x0 + 1, y1 - y0 + 1);
            int cutTop = alone ? hole.Top - cut : int.MinValue, cutBottom = alone ? hole.Bottom + cut : int.MaxValue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    local.Bits[(y - y0) * local.Width + x - x0] = y >= cutTop && y <= cutBottom && (solid.Bits[y * w + x] || labels[y * w + x] == hole.Label || (swollen && Beside(x, y))
                        || (printed && ink.Bits[y * w + x] && x >= hole.Left - rim && x <= hole.Right + rim && y >= hole.Top - rim && y <= hole.Bottom + rim));
            var thick = local.Thickness();
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1, n = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (thick[(y - y0) * local.Width + x - x0] < radius) continue;
                    bool near = false;
                    for (int yy = Math.Max(hole.Top, y - reach); yy <= Math.Min(hole.Bottom, y + reach) && !near; yy++)
                        for (int xx = Math.Max(hole.Left, x - reach); xx <= Math.Min(hole.Right, x + reach) && !near; xx++)
                            near = labels[yy * w + xx] == hole.Label;
                    if (!near) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    n++;
                }
            // (a bold whole note is up to 2.2 interlines wide, and what is as thick as a head of it 1.5)
            if (PageReading.Probe is { } pr && Math.Abs(pr.X - hole.X) < 1.5 * inter && Math.Abs(pr.Y - hole.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"    spessa {(printed ? "stampata" : alone ? "sola" : "tolte le linee")}: x {left}..{right} y {top}..{bottom} punti {n}"));
            thickY = (top + bottom) / 2.0;
            thickPoints = n;
            return n > 0 && right - left + 1 <= 1.6 * inter && bottom - top + 1 <= 0.9 * inter;
        }
        // From the hole outwards the piece of a whole note only gets lower, to its rounded ends. A filled head worn
        // through in its middle, with its dot touching it, gets lower at the neck between them and taller again
        bool Oval(Blob b, Blob hole)
        {
            int Tall(int x)
            {
                int n = 0;
                for (int y = b.Top; y <= b.Bottom; y++) if (clean.Bits[y * w + x]) n++;
                return n;
            }
            foreach (int step in new[] { 1, -1 })
            {
                int lowest = int.MaxValue;
                for (int x = step > 0 ? hole.Right + 1 : hole.Left - 1; x >= b.Left && x <= b.Right; x += step)
                {
                    int tall = Tall(x);
                    if (tall >= lowest + 0.25 * inter) return false;
                    lowest = Math.Min(lowest, tall);
                }
            }
            return true;
        }
        // A head on a staff line has a window over the line and one under it. Where the line is printed thick (a screen
        // capture) or the other head of a chord closes one of them, a single thin window is left, and its middle lies
        // in the space beside the line: the head stands on the line the window begins at, when the window ends well
        // before the next line (a head in a space fills its space, ring and all)
        double OnLine(Blob hole)
        {
            // (only where the lines are thick for the staff, a fifth of the interline and more, and the head has a stem:
            // the slanted window of a bold whole note in a space is as thin)
            if (line < 0.2 * inter || StemOf(hole.X, hole.Y) == null) return hole.Y;
            if (hole.Height > 0.5 * inter || Near(staves, hole.X, hole.Y) is not { } staff) return hole.Y;
            double si = staff.Interline(hole.X), top = staff.Top(hole.X), half = line / 2.0;
            double over = top + Math.Round((hole.Top - half - 1 - top) / si) * si, under = top + Math.Round((hole.Bottom + half + 1 - top) / si) * si;
            double result = hole.Y;
            double slack = Math.Max(1.5, 0.25 * si);
            if (hole.Top - (over + half) is var below && below >= -1 && below <= slack && over + si - half - hole.Bottom >= 0.2 * si) result = over;
            else if (under - half - hole.Bottom is var above && above >= -1 && above <= slack && hole.Top - (under - si + half) >= 0.2 * si) result = under;
            if (PageReading.Probe is { } pr && Math.Abs(pr.X - hole.X) < 1.5 * inter && Math.Abs(pr.Y - hole.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  finestra sola? buco y {hole.Top}..{hole.Bottom}, linea sopra {over:0.0}, sotto {under:0.0}, spessore {line}: testa a {result:0.0}"));
            return result;
        }
        // Is the hole open in the ink as printed (found only in the ink grown to close it)? Then the paper inside it
        // is one piece with the paper around the sign
        int[]? paperLabels = null;
        List<Blob>? paper = null;
        bool Open(Blob hole)
        {
            if (paper == null) { paperLabels = new int[ink.Bits.Length]; paper = ink.Blobs(background: true, paperLabels); }
            bool open = false;
            int walls = 0, gaps = 0;
            for (int y = hole.Top; y <= hole.Bottom; y++)
                for (int x = hole.Left; x <= hole.Right; x++)
                {
                    if (strictLabels[y * w + x] != hole.Label || ink.Bits[y * w + x]) continue;
                    open |= paper[paperLabels![y * w + x] - 1] is var sheet && (sheet.Width > 3 * inter || sheet.Height > 3 * inter);
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int at = (y + dy) * w + x + dx;
                        if (strictLabels[at] == hole.Label) continue;
                        if (ink.Bits[at]) walls++; else gaps++;
                    }
                }
            if (PageReading.Probe is { } pr && Math.Abs(pr.X - hole.X) < 1.5 * inter && Math.Abs(pr.Y - hole.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  buco aperto? x {hole.Left}..{hole.Right} y {hole.Top}..{hole.Bottom}: aperto {open}, bordo di inchiostro {walls}, di carta {gaps}"));
            return open && gaps <= 0.2 * (walls + gaps);
        }
        // The ring of a head is one piece of ink (with the staff or ledger lines it touches): how much of the ink around
        // the hole belongs to its largest piece
        int[]? inkLabels = null;
        double OnePiece(Blob hole)
        {
            if (inkLabels == null) { inkLabels = new int[ink.Bits.Length]; ink.Blobs(labels: inkLabels); }
            var walls = new Dictionary<int, int>();
            int all = 0;
            for (int y = Math.Max(1, hole.Top); y <= Math.Min(h - 2, hole.Bottom); y++)
                for (int x = Math.Max(1, hole.Left); x <= Math.Min(w - 2, hole.Right); x++)
                {
                    if (strictLabels[y * w + x] != hole.Label) continue;
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int at = (y + dy) * w + x + dx;
                        if (strictLabels[at] == hole.Label || !ink.Bits[at]) continue;
                        walls[inkLabels[at]] = walls.GetValueOrDefault(inkLabels[at]) + 1;
                        all++;
                    }
                }
            double share = all == 0 ? 0 : (double)walls.Values.Max() / all;
            if (PageReading.Probe is { } pr && Math.Abs(pr.X - hole.X) < 1.5 * inter && Math.Abs(pr.Y - hole.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  bordo del buco x {hole.Left}..{hole.Right} y {hole.Top}..{hole.Bottom}: {walls.Count} pezzi, il maggiore {share:0.00}"));
            return share;
        }
        // A small half note printed thin on a staff line: its two windows, one over the line and one under it, are one
        // hole no larger than a head with the line through its middle (the pocket a tie closes lies on one side of a line)
        bool Astride(Blob hole)
        {
            if (hole.Width > 1.1 * inter || hole.Height > 0.8 * inter || Near(staves, hole.X, hole.Y) is not { } staff) return false;
            double si = staff.Interline(hole.X), top = staff.Top(hole.X);
            double on = top + Math.Round((hole.Y - top) / si) * si;
            return on - hole.Top >= 0.2 * inter && hole.Bottom - on >= 0.2 * inter && Math.Round((hole.Y - top) / si) is >= 0 and <= 4;
        }
        foreach (var hole in strictHoles)
        {
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - hole.X) < 1.5 * inter && Math.Abs(probe.Y - hole.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant(
                    $"  buco riempito x {hole.Left}..{hole.Right} y {hole.Top}..{hole.Bottom}: testa {Head(hole, strictLabels, false)}, stampata {Head(hole, strictLabels, true)}"));
            var places = new List<(double X, double Y, int Area)>();
            // A head in a space touches the lines above and below it, and taking the lines out wears its thin ring away
            // there: then the ink right around the hole counts as it was printed. The pockets a staff line closes (under
            // a tie, between a head and its dot) pass that way too, so such a head must hang at the end of a stem
            // (the end of a slur closes a pocket over a thin head on a line, and the hole is the two together: the head
            // is where the ink is as thick as a head, when that hangs at the end of a stem and the hole's middle does not)
            if (Head(hole, strictLabels, false) && Math.Abs(thickY - hole.Y) > 0.35 * inter && hole.Height > 1.3 * inter
                && !(StemOf(hole.X, hole.Y) is { Far: var off } && off <= 0.7 * inter) && StemOf(hole.X, thickY) is { Far: var on } && on <= 0.7 * inter)
                places.Add((hole.X, thickY, hole.Area));
            // (the end of a tie on a head in a space: the pocket between the tie, the stem and the line over the head is
            // one hole with the head's own window, and its middle lies a space too high, away from the end of the stem:
            // the head is the window that hangs right there, p187 - the pocket between a sharp and its head is 0.45 away, p264)
            else if (Head(hole, strictLabels, false) && hole.Height > 1.3 * inter && !(StemOf(hole.X, hole.Y) is { Far: var away } && away <= 0.7 * inter)
                && (maskHoles ??= mask.Blobs(labels: maskLabels)).Where(m => m.Left >= hole.Left && m.Right <= hole.Right && m.Top >= hole.Top && m.Bottom <= hole.Bottom
                    && m.Width >= 0.55 * inter && m.Height >= 0.2 * inter && m.Height < hole.Height && StemOf(m.X, m.Y) is { Far: var end } && end <= 0.3 * inter).ToList() is { Count: 1 } windows)
                places.Add((windows[0].X, windows[0].Y, windows[0].Area));
            // (the window of a whole note is no taller than its head: a hole more than a head and a half tall, with no
            // stem beside it, is the pockets that the ends of ties and the staff lines close beside a chord - a speck
            // of thick ink in it is not a head)
            else if (hole.Height > 1.6 * Math.Max(inter, Near(staves, hole.X, hole.Y)?.Interline(hole.X) ?? inter) && StemOf(hole.X, hole.Y) == null
                && Head(hole, strictLabels, false) && thickPoints < 0.15 * inter * inter)
            {
                if (PageReading.Probe is { } pk && Math.Abs(pk.X - hole.X) < 1.5 * inter && Math.Abs(pk.Y - hole.Y) < 1.5 * inter)
                    Console.Error.WriteLine("  buco alto senza gambo, con un granello di inchiostro spesso: tasche, non una testa");
            }
            // (not weighed alone when the hole is narrower than the window of a head and taller: the gap between the stroke
            // of a flat and the bracket after it «(b)» is cut to the height of a head that way, p223)
            // (a head that is one only as printed hangs at the end of a stem: half a space off the end of a stroke shorter
            // than any stem, it is the pocket a tie closes beside the upright of an accidental, p113)
            else if (Head(hole, strictLabels, false) || (!(hole.Width < 0.8 * inter && hole.Height > 1.1 * inter) && Head(hole, strictLabels, false, alone: true))
                || (Head(hole, strictLabels, true) && StemOf(hole.X, hole.Y) is { Far: var far, Stem: var hung } && far <= 0.7 * inter && (far <= 0.5 * inter || hung.Length >= 2.7 * inter)))
                places.Add((hole.X, OnLine(hole), hole.Area));
            // A bold whole note on a line, one of its two windows closed by ink: the line taken out leaves two halves
            // too thin for a head and one hole only, so the line is not given back. The piece around the hole is then
            // weighed: as wide and tall as a whole note, mostly ink, the hole in its middle
            else if (StemOf(hole.X, hole.Y) == null
                && (pieces ??= clean.Blobs()).Any(b => b.Left < hole.Left && b.Right > hole.Right && b.Top <= hole.Top && b.Bottom >= hole.Bottom
                    && b.Width >= 1.6 * inter && b.Width <= 2.2 * inter && b.Height >= 0.9 * inter && b.Height <= 1.35 * inter
                    && b.Area >= 0.6 * b.Width * b.Height && Math.Abs((b.Left + b.Right) / 2.0 - hole.X) < 0.3 * inter && Oval(b, hole)))
                places.Add((hole.X, hole.Y, hole.Area));
            // Two bold whole notes or breves a third apart, one on the other, whose holes run into each other: one hole
            // as tall as two heads, narrow at its waist - a head in each half
            else if (hole.Height > 0.95 * inter && hole.Height <= 2.1 * inter && hole.Width <= 1.3 * inter)
            {
                var wide = new int[hole.Height];
                for (int y = hole.Top; y <= hole.Bottom; y++)
                    for (int x = hole.Left; x <= hole.Right; x++)
                        if (strictLabels[y * w + x] == hole.Label) wide[y - hole.Top]++;
                int third = hole.Height / 3;
                int upper = wide.Take(third).Max(), lower = wide.Skip(hole.Height - third).Max(), waist = wide.Skip(third).Take(hole.Height - 2 * third).Min();
                if (Math.Min(upper, lower) >= 0.3 * inter && waist <= 0.6 * Math.Min(upper, lower))
                {
                    places.Add((hole.X, hole.Top + hole.Height / 4.0, hole.Area / 2));
                    places.Add((hole.X, hole.Bottom - hole.Height / 4.0, hole.Area / 2));
                }
            }
            // (three of them, a chord of thirds that ends a piece: one hole as tall as three heads, made of three
            // panes a head wide with the two staff lines between them, through which they run together)
            else if (hole.Height > 2.1 * inter && hole.Height <= 3.2 * inter && hole.Width <= 1.3 * inter)
            {
                // Row by row, how wide the hole is and whether the row is paper (a window) or ink (a staff line bridged)
                var wide = new int[hole.Height];
                var paperRow = new bool[hole.Height];
                for (int y = hole.Top; y <= hole.Bottom; y++)
                {
                    int white = 0;
                    for (int x = hole.Left; x <= hole.Right; x++)
                        if (strictLabels[y * w + x] == hole.Label) { wide[y - hole.Top]++; if (!ink.Bits[y * w + x]) white++; }
                    paperRow[y - hole.Top] = white > 0.5 * wide[y - hole.Top];
                }
                var panes = new List<(int From, int To)>();
                for (int r = 0; r < hole.Height; r++)
                    if (paperRow[r] && (r == 0 || !paperRow[r - 1])) panes.Add((r, r));
                    else if (paperRow[r]) panes[^1] = (panes[^1].From, r);
                if (PageReading.Probe is { } p3 && Math.Abs(p3.X - hole.X) < 1.5 * inter && Math.Abs(p3.Y - hole.Y) < 1.5 * inter)
                    Console.Error.WriteLine($"  tre teste una sull'altra? larghezze riga per riga {string.Join(" ", wide)}, finestre {string.Join(" ", panes.Select(v => $"{v.From}-{v.To}"))}");
                if (panes.Count == 3 && panes.All(v => v.To - v.From + 1 is var tall && tall >= 0.4 * inter && tall <= inter && wide[v.From..(v.To + 1)].Max() is var widest && widest >= 0.4 * inter
                        // (the window of a note is smaller than the space it stands in: the pockets between two letters that name the
                        // voices and the bracket after them are as wide as a head)
                        && widest <= 0.8 * inter)
                    && panes[1].From - panes[0].To <= line + 4 && panes[2].From - panes[1].To <= line + 4
                    // (each between two sides as thick as the rim of a bold note: the spaces between the two strokes
                    // of a double bar line are such a column of windows too, between thin lines)
                    && panes.All(v =>
                    {
                        int y = hole.Top + (v.From + v.To) / 2, l = hole.Left, r = hole.Right, left = 0, right = 0;
                        while (l <= hole.Right && strictLabels[y * w + l] != hole.Label) l++;
                        while (r >= hole.Left && strictLabels[y * w + r] != hole.Label) r--;
                        if (l > r) return false;
                        while (l - 1 - left >= 0 && ink.Bits[y * w + l - 1 - left]) left++;
                        while (r + 1 + right < w && ink.Bits[y * w + r + 1 + right]) right++;
                        return left >= 0.25 * inter && right >= 0.25 * inter;
                    }))
                    foreach (var v in panes) places.Add((hole.X, hole.Top + (v.From + v.To) / 2.0, hole.Area / 3));
            }
            // The window of a head joined, through the staff line over it, to the pocket beside the head above (two half
            // notes a third apart on two stems): the window by itself is a head when it hangs at the end of a stem
            if (places.Count == 0)
            {
                maskHoles ??= mask.Blobs(labels: maskLabels);
                foreach (var part in maskHoles.Where(m => m.Left >= hole.Left && m.Right <= hole.Right && m.Top >= hole.Top && m.Bottom <= hole.Bottom
                    && m.Width >= 0.7 * inter && m.Height >= 0.3 * inter && (m.Width < hole.Width || m.Height < hole.Height)))
                    if ((Head(part, maskLabels, false) || Head(part, maskLabels, false, alone: true)) && StemOf(part.X, part.Y) is { Far: var end } && end <= 0.7 * inter
                        // (the head above or below it, a third away, is there: without it this is the window of a sharp)
                        // (a head by the same weighing that names it one: touching this one, it is too tall until the
                        // ink where they meet is left out; or a fourth away, the head right under the staff whose window
                        // the bottom line joins to the pocket under the head above)
                        && strictHoles.Any(o => o != hole && Math.Abs(o.X - part.X) < 0.6 * inter && Math.Abs(o.Y - part.Y) is var apart && apart > 0.6 * inter
                            && apart < (Near(staves, part.X, part.Y) is { } beyond && (part.Y > beyond.Bottom(part.X) || part.Y < beyond.Top(part.X)) ? 1.7 : 1.3) * inter
                            && (Head(o, strictLabels, false) || Head(o, strictLabels, false, alone: true))))
                        places.Add((part.X, part.Y, part.Area));
            }
            // A half note on a line right under another a third above, the two touching: the window over the line is
            // closed by the head above, the one under it is a slit too thin to be weighed. It is a head when it hangs at
            // the end of a stem and the other head is there; the head stands on the line just over the slit
            if (places.Count == 0 && hole.Width >= 0.55 * inter && hole.Width <= 1.1 * inter && hole.Height >= 0.2 * inter && hole.Height <= 0.5 * inter
                && StemOf(hole.X, hole.Y) is { Far: var close } && close <= 0.7 * inter
                && strictHoles.Any(o => o != hole && Math.Abs(o.X - hole.X) < 0.9 * inter && hole.Y - o.Y is var apart && apart > 0.6 * inter && apart < 1.5 * inter
                    && Head(o, strictLabels, false)))
                places.Add((hole.X, hole.Top - 1 - line / 2.0, hole.Area));
            // A half note on a line that touches the filled head of the other voice, a second from it: through the staff
            // line beside them one of its two small windows is joined to the pocket between the two heads, and the hole
            // is too wide for a head. The two windows by themselves - one right over a staff line, one right under it,
            // one above the other, together no wider than a head - are a head when they hang at the end of a stem (p256)
            if (places.Count == 0 && hole.Width > 1.3 * inter)
            {
                maskHoles ??= mask.Blobs(labels: maskLabels);
                var windows = maskHoles.Where(m => m.Left >= hole.Left && m.Right <= hole.Right && m.Top >= hole.Top && m.Bottom <= hole.Bottom
                    && m.Width >= 0.4 * inter && m.Width <= 1.1 * inter && m.Height >= 0.2 * inter && m.Height <= 0.5 * inter).ToList();
                foreach (var over in windows)
                    foreach (var under in windows)
                    {
                        if (under.Top <= over.Bottom || under.Top - over.Bottom > line + 4) continue;
                        if (Math.Min(over.Right, under.Right) - Math.Max(over.Left, under.Left) + 1 < 0.3 * inter) continue;
                        int left = Math.Min(over.Left, under.Left), right = Math.Max(over.Right, under.Right);
                        if (right - left + 1 > 1.3 * inter) continue;
                        double px = (left + right) / 2.0, py = (over.Bottom + under.Top) / 2.0;
                        if (Near(staves, px, py) is not { } staff) continue;
                        double astride = (py - staff.Top(px)) / staff.Interline(px);
                        if (Math.Round(astride) is < 0 or > 4 || Math.Abs(astride - Math.Round(astride)) > 0.2) continue;
                        if (!(StemOf(px, py) is { Far: var end } && end <= 0.7 * inter)) continue;
                        if (PageReading.Probe is { } pw && Math.Abs(pw.X - px) < 1.5 * inter && Math.Abs(pw.Y - py) < 1.5 * inter)
                            Console.Error.WriteLine(FormattableString.Invariant($"  due finestre a cavallo di una linea, x {left}..{right} y {over.Top}..{under.Bottom}, in fondo a un gambo: una testa"));
                        places.Add((px, py, over.Area + under.Area));
                    }
            }
            // A half note whose thin ring is worn through: closed by growing the ink, its hole comes back without its
            // corners and the piece is a hair too thin for a head. A point larger it is one, at the end of a stem (p086)
            // (worn through = open in the ink as printed: the pocket a tie closes over a staff line is a closed hole)
            if (places.Count == 0 && StemOf(hole.X, hole.Y) is { Far: var worn } && worn <= 0.7 * inter && (Open(hole) || Astride(hole)) && Head(hole, strictLabels, false, swollen: true))
                places.Add((hole.X, OnLine(hole), hole.Area));
            foreach (var (cx, cy, area) in places)
            {
                // A hollow head and a filled one at the same height stand a head apart at least
                // (the thick side of a bold whole note, with the end of a slur on it, passes for a filled head: one with
                // no stem beside a hole that is a head by itself is that side)
                bool whole = Head(hole, strictLabels, false);
                // The window of a whole note is wider than tall, or slanted and low: a narrow upright one with no stem
                // is the bowl of an italic letter («marcato», p157)
                if (hole.Width <= 0.5 * inter && hole.Height >= 0.75 * inter && places.Count == 1
                    && !(StemOf(cx, cy) is { Far: var stemmed } && stemmed <= 0.7 * inter))
                {
                    if (PageReading.Probe is { } pl && Math.Abs(pl.X - hole.X) < 1.5 * inter && Math.Abs(pl.Y - hole.Y) < 1.5 * inter)
                        Console.Error.WriteLine("  buco stretto e alto senza gambo: una lettera");
                    continue;
                }
                // A whole note is one piece of ink: a hole with no stem that two or three pieces wall in is the gap
                // between them (a breath mark, a «+» and an «f» printed close over the staff, p248)
                if (places.Count == 1 && !(StemOf(cx, cy) is { Far: var hung } && hung <= 0.7 * inter) && OnePiece(hole) < 0.7) continue;
                if (blacks.Any(k => Math.Abs(cx - k.X) < 0.9 * inter && Math.Abs(cy - k.Y) < 0.4 * inter
                    && !(whole && !(StemOf(k.X, k.Y) is { Far: var end } && end <= 0.7 * inter)))) continue;
                // Two heads a second apart stand side by side, their middles a head apart and more; a third apart they
                // share a column. A hole neither in the column of a filled head on its stem nor a head away from it, and
                // less than a third higher or lower, is the pocket between that head and a mark beside it (a tenuto dash
                // over two close heads, the bracket of a courtesy accidental, p126; its own flag coming down beside the
                // top head of a chord, p218) - a head being as large as its own staff
                double roomy = Math.Max(inter, Near(staves, cx, cy)?.Interline(cx) ?? inter);
                if (blacks.Any(k => Math.Abs(cx - k.X) > 0.3 * roomy && Math.Abs(cx - k.X) < 0.9 * roomy && Math.Abs(cy - k.Y) < 0.75 * roomy
                    // (at the end of its stem or along it, as the upper heads of a chord are)
                    && StemOf(k.X, k.Y) is { Far: var along } && along < 10 * inter))
                {
                    if (PageReading.Probe is { } pk && Math.Abs(pk.X - hole.X) < 1.5 * inter && Math.Abs(pk.Y - hole.Y) < 1.5 * inter)
                        Console.Error.WriteLine("  buco a ridosso di una testa piena col suo gambo: una tasca");
                    continue;
                }
                found.Add((cx, cy, area));
            }
        }
        // Two hollow heads at one height cannot overlap: the one at the end of a stem, on its right side, is the head
        // (the pocket between a sharp and the head it touches is larger than the slit of the head), else the larger
        var heads = new List<(double X, double Y)>();
        foreach (var f in found.OrderBy(f => StemOf(f.X, f.Y) is { Far: var far } && far <= 0.7 * inter ? 0 : 1).ThenByDescending(f => f.Area))
            if (!heads.Any(k => Math.Abs(f.X - k.X) < 0.9 * inter && Math.Abs(f.Y - k.Y) < 0.4 * inter)) heads.Add((f.X, f.Y));
        return heads;
    }

    /// <summary>How long the run of ink through (x, y) is along the row, in pixels.</summary>
    private int RowRun(int x, int y)
    {
        int w = ink.Width, left = x, right = x;
        while (left > 0 && ink.Bits[y * w + left - 1]) left--;
        while (right + 1 < w && ink.Bits[y * w + right + 1]) right++;
        return right - left + 1;
    }

    /// <summary>
    /// The figure of a tuplet, «3» of a triplet, «2» of a duplet or «4» of a quadruplet: a piece of ink a space and a
    /// half tall, with the two halves of its bracket beside it (a thin line that ends just before the figure and one
    /// that begins just after it) or with a beam right over or under it. A stanza number or the 3 of a year has
    /// neither. The 3 is open on the left at the middle of each of its two bowls and closed on the right; the 2 has
    /// its bowl on the right above and comes down to the left (its foot often lies on a staff line and is lost with
    /// it); the 4 has ink only on the right at its top, a bar right across its middle and only its stem under it.
    /// A 2 or a 4 printed between the notes of a voice, on the staff, has a slur right over or under it instead.
    /// </summary>
    /// <param name="arcs">The arcs of the page (<see cref="Arcs"/>).</param>
    /// <param name="bare">The pieces shaped like a figure with neither bracket nor beam: one of them standing over or under a sure one, on another staff, is the same tuplet said again.</param>
    public List<(Blob Blob, int Figure)> TupletFigures(List<Blob> blobs, List<Blob> arcs, out List<(Blob Blob, int Figure)> bare)
    {
        var found = new List<(Blob Blob, int Figure)>();
        bare = [];
        int thin = Math.Max(line + 2, (int)(0.3 * inter));
        // A figure printed on the staff was cut by the lines taken out of it into pieces one above the other, a line
        // apart: they are put together again
        var parts = blobs.Where(p => p.Width >= 0.3 * inter && p.Width <= 1.5 * inter && p.Height >= 0.3 * inter && p.Height <= 2.1 * inter).OrderBy(p => p.Top).ToList();
        var mended = new List<Blob>();
        foreach (var first in parts)
        {
            var whole = first;
            for (int more = 0; more < 2; more++)
            {
                // (a stub of each piece may be left on the line: the pieces can overlap by as much)
                var under = parts.FirstOrDefault(p => Math.Abs(p.Top - whole.Bottom) <= line + 4 && p.Top > whole.Top + 0.3 * inter && p.Bottom > whole.Bottom + 0.3 * inter
                    && p.Left <= whole.Right && p.Right >= whole.Left && Math.Max(p.Right, whole.Right) - Math.Min(p.Left, whole.Left) + 1 <= 1.5 * inter
                    && Enumerable.Range(Math.Min(p.Top, whole.Bottom) - 1, Math.Abs(p.Top - whole.Bottom) + 3).Any(y => LineRow(Math.Min(p.Left, whole.Left), Math.Max(p.Right, whole.Right), y)));
                if (under.Area == 0) break;
                whole = new Blob(Math.Min(whole.Left, under.Left), whole.Top, Math.Max(whole.Right, under.Right), under.Bottom, whole.Area + under.Area,
                    (Math.Min(whole.Left, under.Left) + Math.Max(whole.Right, under.Right)) / 2.0, (whole.Top + under.Bottom) / 2.0, 0);
                // (the top of a figure that begins on a line went with the line)
                if (LineRow(whole.Left, whole.Right, whole.Top - 1)) whole = whole with { Top = whole.Top - line };
                mended.Add(whole);
            }
        }
        // A row of a staff line: its ink runs on beyond the piece on both sides
        bool LineRow(int left, int right, int y) => LongestRun(y, left - 3, right + 3) == right - left + 7;
        foreach (var (b, cut) in blobs.Select(p => (p, false)).Concat(mended.Select(p => (p, true))))
        {
            int w = b.Width, h = b.Height;
            // (a 2 that lost its foot to a staff line is a little narrower for its height than a 3; an italic 3 may be
            // as wide as it is tall, its top stroke leaning out over the bowls, p183 b2: told below)
            if (h < 1.0 * inter || h > 2.1 * inter || w < 0.85 * inter || w > 1.5 * inter || w > 1.0 * h || w < 0.55 * h || b.Area > 0.6 * w * h) continue;
            // Where the ink begins and ends on the rows of a band of the figure, as parts of its width
            (double Left, double Right) Band(double from, double to)
            {
                int left = w, right = -1;
                for (int y = b.Top + (int)(from * h); y <= b.Top + (int)(to * h) && y <= b.Bottom; y++)
                    for (int x = b.Left; x <= b.Right; x++)
                        if (clean[x, y]) { left = Math.Min(left, x - b.Left); right = Math.Max(right, x - b.Left); }
                return ((double)left / w, (right + 1.0) / w);
            }
            var (upper, middle, lower, bottom) = (Band(0.2, 0.34), Band(0.42, 0.58), Band(0.66, 0.8), Band(0.9, 1));
            // A slur: an arc no longer than a few notes that passes right over or under the figure
            bool Slur() => arcs.Any(a => a.Left < b.Left && a.Right > b.Right && a.Width <= 10 * inter
                && (b.Top - a.Bottom is var over && over >= -0.3 * inter && over <= inter || a.Top - b.Bottom is var below && below >= -0.3 * inter && below <= inter));
            var top = Band(0, 0.12);
            // The figure stands by itself: a letter of the words, a figure of the metronome or of a stanza number has
            // others of its size beside it on its row (notes, stems and beams are larger pieces)
            bool Alone() => !blobs.Any(o => o != b && o.Height >= 0.5 * inter && o.Height <= 2.1 * inter && o.Width >= 0.4 * inter && o.Width <= 2 * inter
                && o.Right > b.Left - 1.2 * inter && o.Left < b.Right + 1.2 * inter && (o.Right < b.Left || o.Left > b.Right)
                && Math.Min(o.Bottom, b.Bottom) - Math.Max(o.Top, b.Top) >= 0.5 * Math.Min(o.Height, h));
            // How far right the ink goes on the row of the lower half where it goes least: the stroke of a 2 comes down
            // to the left there, the lower bowl of a 3 stays on the right all the way
            double reach = Enumerable.Range(0, h).Where(k => k >= 0.55 * h && k <= 0.9 * h).Select(k => Band((double)k / h, (double)k / h).Right).Where(r => r > 0).DefaultIfEmpty(1).Min();
            int figure = top.Left >= 0.35 && upper.Left >= 0.15 && middle.Left <= 0.12 && middle.Right >= 0.88 && lower.Left >= 0.2 && lower.Right <= 0.8 && Alone() ? 4
                : top.Left >= 0.1 && upper.Left <= 0.35 && upper.Right >= 0.9 && middle.Left >= 0.15 && lower.Left <= 0.2 && reach <= 0.56 && Alone() ? 2
                : upper.Left >= 0.18 && middle.Left >= 0.1 && middle.Left <= 0.7 && bottom.Left <= 0.3 && upper.Right >= 0.8 && lower.Right >= 0.75 ? 3 : 0;
            if (figure != 3 && w > 0.95 * h) figure = 0;
            if (PageReading.Probe is { } pr && Math.Abs(pr.X - b.X) < 3 * inter && Math.Abs(pr.Y - b.Y) < 8 * inter) Console.Error.WriteLine(FormattableString.Invariant($"  tre? x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} cima {top.Left:0.00}-{top.Right:0.00} alto {upper.Left:0.00}-{upper.Right:0.00} mezzo {middle.Left:0.00}-{middle.Right:0.00} basso {lower.Left:0.00}-{lower.Right:0.00} fondo {bottom.Left:0.00}-{bottom.Right:0.00} fin dove {reach:0.00} cifra {figure} staffe {Half(-1)} {Half(1)} trave {Beam()} arco {Slur()}"));
            if (figure == 0 || (cut && figure == 3) || found.Concat(bare).Any(f => Math.Abs(f.Blob.X - b.X) < inter && Math.Abs(f.Blob.Y - b.Y) < 1.5 * inter)) continue;
            // Half a bracket on this side: a thin run of ink, 1.2 interlines long or more, that stops short of the figure
            bool Half(int side)
            {
                for (int y = b.Top - inter / 3; y <= b.Bottom + inter / 3; y++)
                {
                    int x = side < 0 ? b.Left - 1 : b.Right + 1, gap = 0;
                    while (gap <= 1.2 * inter && !ink[x, y]) { x += side; gap++; }
                    if (gap > 1.2 * inter || gap < 2) continue;
                    int run = 0, tall = 0;
                    for (; ink[x, y] && run <= 8 * inter; x += side, run++)
                    {
                        int up = y, down = y;
                        while (ink[x, up - 1] && y - up <= thin) up--;
                        while (ink[x, down + 1] && down - y <= thin) down++;
                        if (down - up + 1 > thin) tall++;
                    }
                    if (run >= 1.2 * inter && run <= 8 * inter && tall <= 0.25 * run) return true;
                }
                return false;
            }
            // A beam: thick ink running sideways right over or under the figure
            bool Beam()
            {
                int cx = (b.Left + b.Right) / 2;
                foreach (int side in new[] { -1, 1 })
                {
                    int y = side < 0 ? b.Top - 1 : b.Bottom + 1, gap = 0;
                    while (gap <= 1.3 * inter && !clean[cx, y]) { y += side; gap++; }
                    if (gap > 1.3 * inter) continue;
                    int thick = 0;
                    for (int yy = y; clean[cx, yy] && thick <= inter; yy += side) thick++;
                    if (thick >= 0.3 * inter && thick <= inter && LongestRun(y + side * (thick / 2), cx - inter, cx + inter) >= 2 * inter) return true;
                }
                return false;
            }
            if ((Half(-1) && Half(1)) || Beam() || (figure != 3 && Slur())) found.Add((b, figure)); else bare.Add((b, figure));
        }
        return found;
    }

    /// <summary>The longest run of ink on a row between two columns, in pixels.</summary>
    private int LongestRun(int row, int from, int to)
    {
        int longest = 0, run = 0;
        for (int x = from; x <= to; x++)
        {
            run = ink[x, row] ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }

    /// <summary>A note beyond the staff stands on, or hangs from, short lines of its own: without them it is not a note.</summary>
    public bool HasLedger(double x, double y, Staff staff)
    {
        double top = staff.Top(x), bottom = staff.Bottom(x), space = staff.Interline(x);
        if (y >= top - 0.75 * space && y <= bottom + 0.75 * space) return true;
        double edge = y < top ? top : bottom;
        int side = y < top ? -1 : 1;
        for (double ly = edge + side * space; Math.Abs(ly - edge) <= Math.Abs(y - edge) + 0.15 * space; ly += side * space)
        {
            // Engravers shift a ledger line a little where heads crowd: looked for a third of a space either way
            int longest = 0, best = 0, slack = (int)Math.Ceiling(0.35 * space);
            for (int row = (int)Math.Round(ly) - slack; row <= (int)Math.Round(ly) + slack; row++)
            {
                int run = LongestRun(row, (int)(x - 0.9 * space), (int)(x + 0.9 * space));
                if (run > longest) { longest = run; best = row; }
            }
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - x) < 1.5 * inter && Math.Abs(probe.Y - y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  taglio? testa x {x:0} y {y:0}, rigo da {top:0} a {bottom:0} interlinea {space:0.0}: alla riga {ly:0} il tratto più lungo è {longest} (ne servono {1.1 * space:0})"));
            if (longest < 1.1 * space) return false;
            // A beam passing there is no ledger line: thick at both its ends, where a head of the chord does not reach
            // (not asked of the line the head itself lies on: a bold head reaches that far)
            if (Math.Abs(ly - y) > 0.75 * space && Thick(x - 0.8 * space) && Thick(x + 0.8 * space)) return false;
            bool Thick(double cx)
            {
                int c = (int)Math.Round(cx);
                if (c < 0 || c >= ink.Width || !ink[c, best]) return false;
                var (up, down) = ink.RunThrough(c, best);
                int tall = down - up + 1;
                return tall > 0.45 * space;
            }
        }
        return true;
    }

    /// <summary>
    /// Whether the ledger line nearest to a head beyond the staff sticks out of the head on both sides, thin as a line
    /// is. Asked of a whole note, which has no stem to tell it from the bowl of a letter: the «p» of a dynamic printed
    /// right over the staff has a bowl as large as a head and ink where the line would be, but beside it there is its
    /// thick slanted stroke on one side and nothing on the other.
    /// </summary>
    public bool LedgerSticksOut(double x, double y, Staff staff)
    {
        double top = staff.Top(x), bottom = staff.Bottom(x), space = staff.Interline(x);
        if (y >= top - 0.75 * space && y <= bottom + 0.75 * space) return true;
        double edge = y < top ? top : bottom;
        int side = y < top ? -1 : 1, lines = Math.Max(1, (int)((Math.Abs(y - edge) + 0.3 * space) / space));
        double ly = edge + side * lines * space;
        // (on any row where the line may be: the rim of the head itself is as long a run of ink as the line under it)
        int slack = (int)Math.Ceiling(0.35 * space);
        for (int row = (int)Math.Round(ly) - slack; row <= (int)Math.Round(ly) + slack; row++)
            if (LongestRun(row, (int)(x - 0.9 * space), (int)(x + 0.9 * space)) >= 1.1 * space && Thin(-1, row) && Thin(1, row)) return true;
        return false;
        bool Thin(int direction, int row)
        {
            for (int c = (int)(x + direction * 0.9 * space); Math.Abs(c - x) <= 1.4 * space; c += direction)
            {
                if (c < 0 || c >= ink.Width || !ink[c, row]) continue;
                var (up, down) = ink.RunThrough(c, row);
                if (down - up + 1 <= 0.45 * space) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// The step of a head beyond the staff, told from its own ledger line: engravers space ledger lines wider than
    /// the staff and print heads taller than a space, so a head sitting on its line measures half a step further out
    /// than it is. The head either has the outermost line through its middle or stands on it. Null when no thin line
    /// is found there, or when the answer is more than a step from the measured one.
    /// </summary>
    public int? LedgerStep(double x, double y, Staff staff)
    {
        double top = staff.Top(x), bottom = staff.Bottom(x), space = staff.Interline(x);
        if (y >= top - 0.75 * space && y <= bottom + 0.75 * space) return null;
        bool above = y < top;
        int side = above ? -1 : 1;
        double edge = above ? top : bottom;
        // Rows from just beyond the staff to a little past the head's middle: the lines of higher notes of a chord stay out
        int from = (int)Math.Round(edge + side * 0.5 * space), to = (int)Math.Round(y + side * 0.3 * space);
        int first = -1, last = -1;
        for (int row = to; row != from - side; row -= side)
        {
            if (LongestRun(row, (int)(x - 1.2 * space), (int)(x + 1.2 * space)) >= 1.5 * space) { if (first < 0) first = row; last = row; }
            else if (first >= 0) break;
        }
        if (first < 0 || Math.Abs(last - first) + 1 > Math.Max(line + 3, 0.35 * space)) return null;
        double at = (first + last) / 2.0;
        int n = (int)Math.Round(Math.Abs(at - edge) / space);
        if (n < 1) return null;
        double beyond = (y - at) * side;
        if (beyond < -0.28 * space) return null;
        int steps = 2 * n + (beyond > 0.28 * space ? 1 : 0);
        int step = above ? 8 + steps : -steps;
        return Math.Abs(step - staff.Step(x, y)) <= 1 ? step : null;
    }

    /// <summary>
    /// True when an upright stroke taller than a head stands at this place: a hollow shape with no stem of its own that
    /// has one is a figure (the 4 of a time signature) or a letter, not a whole note.
    /// </summary>
    public bool HasUpright(double x, double y, out bool barely)
    {
        barely = false;
        bool found = false;
        var runs = new List<(int Start, int Length)>();
        for (int xx = (int)(x - 0.9 * inter); xx <= (int)(x + 0.9 * inter); xx++)
        {
            if ((uint)xx >= (uint)clean.Width) continue;
            clean.ColumnRuns(xx, (int)(y - 1.6 * inter), (int)(y + 1.6 * inter), runs);
            // (a whole note that touches the one a third away, or its ledger line and the staff line beside it, makes
            // a column barely that long which begins and ends within the head's own height: no stroke, but the caller
            // is told - p012 b23 and the last chords of the psalm tones)
            foreach (var r in runs)
                if (r.Length >= 1.3 * inter)
                {
                    if (r.Length <= 1.5 * inter && r.Start >= y - 0.8 * inter && r.Start + r.Length <= y + 0.8 * inter) barely = true;
                    else found = true;
                }
        }
        if (found) barely = false;
        return found;
    }

    /// <summary>
    /// True when the place stands in the middle between the two walls of a breve «|o|»: an upright stroke on either side,
    /// an interline away, both as short as each other and with the head at their middle. No letter and no figure has two
    /// such strokes round its hole, and no stem is that short on both sides of a head.
    /// </summary>
    public bool BetweenWalls(double x, double y)
    {
        var runs = new List<(int Start, int Length)>();
        (int Start, int Length, int X)? Wall(int side)
        {
            for (int xx = (int)(x + side * 0.6 * inter); Math.Abs(xx - x) <= 1.3 * inter; xx += side)
            {
                if ((uint)xx >= (uint)clean.Width) break;
                clean.ColumnRuns(xx, (int)(y - 1.6 * inter), (int)(y + 1.6 * inter), runs);
                foreach (var r in runs)
                    if (r.Length >= 1.2 * inter && r.Length <= 2.4 * inter && Math.Abs(r.Start + r.Length / 2.0 - y) < 0.35 * inter) return (r.Start, r.Length, xx);
            }
            return null;
        }
        // (the head stands in the very middle: the loop of a letter between two uprights of a word does not, «mf» p121)
        return Wall(-1) is { } left && Wall(1) is { } right && Math.Abs(left.Start - right.Start) <= 0.25 * inter
            && Math.Abs((x - left.X) - (right.X - x)) <= 0.3 * inter
            && Math.Abs(left.Start + left.Length - right.Start - right.Length) <= 0.25 * inter;
    }

    /// <summary>The stem a head hangs on: beside it, with the head at one of its ends or along it.</summary>
    public (Stem Stem, bool Up, double Far)? StemOf(double x, double y)
    {
        (Stem, bool, double)? best = null;
        foreach (var s in Stems)
        {
            if (Math.Abs(Math.Abs(x - s.X) - 0.55 * inter) > 0.45 * inter) continue;
            if (y < s.Top - 0.6 * inter || y > s.Bottom + 0.6 * inter) continue;
            bool up = Math.Abs(y - s.Bottom) < Math.Abs(y - s.Top);
            double far = Math.Abs(y - (up ? s.Bottom : s.Top));
            // A stem that goes up stands on the right of its head, one that goes down on its left: the other way
            // round it is another note's stem, or the head is the second of a chord pushed aside (judged later)
            if (up != x < s.X) far += 10 * inter;
            if (best == null || far < best.Value.Item3) best = (s, up, far);
        }
        return best;
    }

    /// <summary>
    /// The second stem of a head that two voices share (a unison): one stem goes up on its right, the other down on its
    /// left, both from the head itself. <paramref name="loose"/>: the stroke may begin as far as the head's outline (for a
    /// stroke that is the stem of no other head).
    /// </summary>
    public Stem? OtherStemOf(double x, double y, Stem first, bool firstUp, bool loose = false)
    {
        foreach (var s in Stems)
        {
            if (s == first || Math.Abs(Math.Abs(x - s.X) - 0.55 * inter) > 0.45 * inter) continue;
            bool up = !firstUp;
            if (up != x < s.X) continue;
            // (the stroke begins where it leaves the head's outline: up to half a head beyond its middle, on the head's side)
            double off = up ? s.Bottom - y : y - s.Top;
            if (off > -0.3 * inter && off < (loose ? 0.56 : 0.42) * inter) return s;
        }
        return null;
    }

    /// <summary>
    /// The stem of a filled head beyond the staff that the words printed there cut short: a thin upright stroke at
    /// the head's side (up on its right, down on its left), 1.3 interlines long or more, too short to be found as a stem.
    /// </summary>
    public (Stem Stem, bool Up, double Far)? ShortStemOf(double x, double y)
    {
        var runs = new List<(int Start, int Length)>();
        foreach (int side in new[] { 1, -1 })
            for (int dx = (int)(0.3 * inter); dx <= 0.8 * inter; dx++)
            {
                int xx = (int)Math.Round(x) + side * dx, thin = (int)(0.35 * inter), middle = (int)(y - side * 0.9 * inter);
                if (xx - thin < 0 || xx + thin >= clean.Width || middle < 0 || middle >= clean.Height) continue;
                if (clean[xx - thin, middle] || clean[xx + thin, middle]) continue;
                clean.ColumnRuns(xx, (int)(y - 2.2 * inter), (int)(y + 2.2 * inter), runs);
                foreach (var (start, length) in runs)
                {
                    int end = start + length - 1;
                    bool up = side > 0;
                    if (up ? end >= y - 0.5 * inter && end <= y + 0.6 * inter && start <= y - 1.3 * inter
                           : start <= y + 0.5 * inter && start >= y - 0.6 * inter && end >= y + 1.3 * inter)
                        return (new Stem(xx, start, end), up, 0);
                }
            }
        return null;
    }

    /// <summary>
    /// Flags or beams at the free end of a stem: the strokes a short vertical line beside the stem's end crosses, on the
    /// right (flags, beams going on) or, with none there, on the left (the last note of a beamed group).
    /// </summary>
    public int Flags(Stem stem, bool up, double headY)
    {
        int end = up ? stem.Top : stem.Bottom, dir = up ? 1 : -1;
        int flags = Flags(stem, up, headY, end);
        if (flags > 0) return flags;
        // A worn stem broken just under its flag: the stroke found ends at the break, and the flag hangs from the piece
        // beyond it. After a white gap of less than half an interline the stem's own column goes on for most of an interline: the
        // tip is there (a stem up may go on a pixel to its right, bent into its flag: then after a gap of a third of an
        // interline at most, p193 b15)
        foreach (int side in new[] { 0, 1 })
        {
            int x = (int)Math.Round(stem.X) + side, gap = 1;
            double widest = (side == 0 ? 0.7 : 0.3) * inter;
            while (gap <= widest && end - dir * gap > 0 && end - dir * gap < clean.Height - 1 && !clean[x, end - dir * gap]) gap++;
            if (gap == 1 || gap > widest || side != 0 && !up) continue;
            int more = 0;
            while (end - dir * (gap + more) > 0 && end - dir * (gap + more) < clean.Height - 1 && clean[x, end - dir * (gap + more)] && more <= 2.5 * inter) more++;
            // A middle note of a beamed group whose stem stops a little short of the beam (p233): beyond the gap lies a
            // stroke as thick as a beam, and it passes over the stem going on to both sides, to the stems of its neighbours
            // that hang from it on the same side as this one (a beam of the other voice passing over a quarter's stem has
            // its stems on the far side, p055)
            int near = end - dir * gap;
            bool Neighbour(int way) => Stems.Any(o => o != stem && way * (o.X - stem.X) > 0.5 * inter && way * (o.X - stem.X) < 5 * inter
                && (up ? o.Top >= near - 1.3 * inter && o.Top <= near + 0.3 * inter && o.Bottom >= near + 1.5 * inter
                       : o.Bottom <= near + 1.3 * inter && o.Bottom >= near - 0.3 * inter && o.Top <= near - 1.5 * inter));
            if (side == 0 && more >= 0.3 * inter && more <= inter && Neighbour(-1) && Neighbour(1))
            {
                int beamed = Flags(stem, up, headY, near, both: true);
                if (PageReading.Probe is { } close && Math.Abs(close.X - stem.X) < 2 * inter && Math.Abs(close.Y - end) < 3 * inter)
                    Console.Error.WriteLine(FormattableString.Invariant($"  gambo x {stem.X:0} corto a y {end}: trave oltre {gap - 1} bianchi, alta {more}, code {beamed}"));
                if (beamed > 0) return beamed;
            }
            if (gap > 0.5 * inter || more < 0.8 * inter || more > 2.5 * inter) continue;
            flags = Flags(stem, up, headY, end - dir * (gap + more - 1));
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - stem.X) < 2 * inter && Math.Abs(probe.Y - end) < 3 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  gambo x {stem.X:0} interrotto a y {end}: va avanti per {more} px dopo {gap - 1} bianchi, code {flags}"));
            break;
        }
        return flags;
    }

    private int Flags(Stem stem, bool up, double headY, int end, bool both = false)
    {
        int dir = up ? 1 : -1;
        int reach = (int)Math.Min(2.4 * inter, Math.Abs(headY - end) - 0.9 * inter);
        if (reach < 0.4 * inter) return 0;
        int Count(double dx)
        {
            int x = (int)Math.Round(stem.X + dx), strokes = 0, run = 0;
            // From the tip towards the head: a flag hangs from the tip, a syllable that touches it lies beyond it
            // (a slanting beam is higher beside the stem than at it, and a beam lying on a staff line leaves the stem
            // shorter than it is: the count begins a little beyond the tip)
            // What begins beyond the tip must go on sideways as a beam does: a letter, the end of a slur do not
            // The beams of one note are equally thick and stacked at one distance: after two of them, a stroke much
            // thinner and more than twice as far away is no third beam (a staff line swollen with ink between two
            // close stems, p126)
            int thick = int.MaxValue, lastEnd = 0, lastGap = int.MaxValue;
            bool Beam(int start, int length)
            {
                if (strokes >= 2 && length <= 0.6 * thick && start - lastEnd > 2 * lastGap) return false;
                if (strokes >= 1) lastGap = start - lastEnd;
                lastEnd = start + length;
                thick = Math.Min(thick, length);
                return true;
            }
            for (int i = -(int)(0.6 * inter); i <= reach; i++)
            {
                int y = end + dir * i;
                bool on = clean[x, y];
                if (on) { run++; continue; }
                int middle = y - dir * (run / 2 + 1);
                if (run >= 0.33 * inter && Joined(x, middle) && (i - run >= 0 || GoesOn(x, middle, Math.Sign(dx))) && Beam(i - run, run)) strokes++;
                run = 0;
            }
            if (run >= 0.33 * inter && Joined(x, end + dir * (reach - run / 2)) && Beam(reach + 1 - run, run)) strokes++;
            return strokes;
        }
        // A flag or a beam is one piece with its stem: a slur passing over the tip, a syllable beside it are not
        bool Joined(int x, int y)
        {
            int from = (int)Math.Round(stem.X), step = x > from ? 1 : -1;
            for (int xx = from + step * (int)(0.2 * inter); xx != x; xx += step) if (!clean[xx, y] && !clean[xx, y - 1] && !clean[xx, y + 1]) return false;
            return true;
        }
        // Ink for an interline and a half more, on a slant no steeper than a beam's
        // (or less, when it ends at the next stem: two eighths printed close have a beam shorter than that)
        bool GoesOn(int x, int y, int step)
        {
            for (int k = 1; k <= 1.5 * inter; k++)
            {
                int xx = x + step * k, found = int.MinValue;
                for (int d = 0; d <= 2 && found == int.MinValue; d++)
                    if (clean[xx, y + d]) found = y + d;
                    else if (clean[xx, y - d]) found = y - d;
                if (found == int.MinValue)
                    return k >= 0.8 * inter && Stems.Any(o => o != stem && Math.Abs(o.X - (xx - step)) <= 0.25 * inter && o.Top <= y + 2 && o.Bottom >= y - 2);
                y = found;
            }
            return true;
        }
        int right = Math.Max(Count(0.4 * inter), Count(0.55 * inter)), left = Math.Max(Count(-0.4 * inter), Count(-0.55 * inter));
        // (a beam that only passes over the stem goes on to both sides)
        if (both) return Math.Min(right, left);
        // (a sixteenth after a dotted eighth inside a group: one beam goes on to the right, its own stub is on the left)
        return Math.Max(right, left);
    }

    /// <summary>The dots right after a head (each makes the note half as long again).</summary>
    public int Dots(Head head, List<Blob> small)
    {
        Blob? first = null;
        foreach (var b in small.OrderBy(b => b.X))
        {
            double dx = b.X - head.X, dy = b.Y - head.Y;
            // (how high the dot stands is weighed in the spaces of the head's own staff: an organ staff larger than the
            // voices' has its dots as much further from the middle of their heads)
            double tall = Math.Max(inter, head.Staff.Interline(head.X));
            // (the dot of a note on a line stands in the space above it - below it for the lower voice, stem down)
            bool below = head.Stem != null && !head.Up && dy > 0 && dy < 0.75 * tall;
            // (a dot that keeps a stub of a staff line is taller than wide, and its middle is off by up to half the stub)
            double stub = Math.Max(0, b.Height - b.Width) / 2.0;
            // (beyond the staff no line says where the space is: the dot of a note on a ledger line is printed a little higher)
            bool ledger = (head.Step <= -2 || head.Step >= 10) && head.Step % 2 == 0 && dy < 0 && dy > -0.9 * tall;
            bool high = Math.Abs(dy + 0.15 * tall) >= 0.55 * tall + stub && !below && !ledger;
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - b.X) < 2.5 * inter && Math.Abs(probe.Y - b.Y) < 1.5 * inter && dx > -inter && dx < 4 * inter && Math.Abs(dy) < 2 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  punto x {b.X:0} y {b.Y:0} e testa x {head.X:0} y {head.Y:0}: a destra {dx / inter:0.00} interlinee, sotto {dy / inter:0.00}: {(high ? "non alla sua altezza" : dx <= 0.7 * inter ? "troppo vicino (dentro la testa)" : first == null ? dx < 1.9 * inter ? "è il suo punto" : "troppo lontano" : "dopo il primo punto")}"));
            if (high || dx <= 0.7 * inter) continue;
            if (first == null)
            {
                if (dx < 1.9 * inter) first = b;
            }
            // The second dot stands beside the first, at its height: a dot above or below it belongs to the next head
            // of the chord, a second away
            else if (b.X - first.Value.X > 0.4 * inter && dx < 2.6 * inter && Math.Abs(b.Y - first.Value.Y) < 0.3 * inter) return 2;
        }
        return first == null ? 0 : 1;
    }

    /// <summary>
    /// The arcs of the page (ties and slurs), whole or in the pieces the staff lines cut them into: thin strokes wider
    /// than tall that are not straight (a ledger line, a dash, a beam are).
    /// </summary>
    public List<Blob> Arcs()
    {
        // Only what is thin from top to bottom: stems, bar lines (an arc runs across them), heads and beams fall away
        var thin = new Ink(clean.Width, clean.Height);
        var runs = new List<(int Start, int Length)>();
        for (int x = 0; x < clean.Width; x++)
        {
            clean.ColumnRuns(x, 0, clean.Height - 1, runs);
            foreach (var (start, length) in runs)
                if (length <= 0.5 * inter)   // (the short ties of a modern print are that thick in the middle)
                    for (int y = start; y < start + length; y++) thin.Bits[y * clean.Width + x] = true;
        }
        // An arc that crosses a staff line, or runs along it, lost what it had on the line when the lines were taken
        // out, and fell into pieces too straight to be arcs: the line is put back right above and below thin ink
        for (int x = 0; x < clean.Width; x++)
        {
            ink.ColumnRuns(x, 0, clean.Height - 1, runs);
            foreach (var (start, length) in runs)
            {
                int y = start;
                while (y < start + length)
                {
                    if (clean[x, y]) { y++; continue; }
                    int end = y;
                    while (end < start + length && !clean[x, end]) end++;
                    // (y..end-1: ink that is only staff line)
                    if (end - y <= line + 3 && (thin[x, y - 1] || thin[x, end]))
                        for (int k = y; k < end; k++) thin.Bits[k * clean.Width + x] = true;
                    y = end;
                }
            }
        }
        // ...and where it meets a line at a shallow angle a column or two of it went with the line: ink between two
        // pieces of thin ink a few pixels apart on one row joins them again
        var joined = thin.Copy();
        for (int y = 0; y < clean.Height; y++)
            for (int x = 3; x < clean.Width - 3; x++)
                if (!thin[x, y] && ink[x, y] && (thin[x - 1, y] || thin[x - 2, y] || thin[x - 3, y]) && (thin[x + 1, y] || thin[x + 2, y] || thin[x + 3, y]))
                    joined.Bits[y * clean.Width + x] = true;
        // (a short tie is a plump crescent that fills more of its frame than a long one; a dash fills all of it)
        return joined.Blobs().Where(b => b.Width >= 0.8 * inter && b.Height >= 0.3 * inter && b.Height <= 2.2 * inter && b.Height <= 0.6 * b.Width
            && b.Area <= (b.Width < 4 * inter ? 0.72 : 0.55) * b.Width * b.Height).ToList();
    }

    /// <summary>
    /// Round specks the size of an augmentation dot. A dot that touches a staff line keeps a stub of it when the lines
    /// are taken away: it may be taller than wide by about a line's thickness, never wider than tall.
    /// </summary>
    public List<Blob> SmallDots()
    {
        var dots = new List<Blob>();
        foreach (var b in clean.Blobs())
        {
            // (the large dot of a bold print fills its space and keeps a stub of BOTH lines, or a long one of the line
            // it leans on: nearly an interline tall, but then as wide as a dot is - a thinner upright piece is a stroke)
            bool stubs = b.Width >= 0.45 * inter;
            string? no = b.Width < 0.18 * inter || b.Height < 0.18 * inter ? "troppo piccolo"
                : b.Width > 0.7 * inter ? "troppo largo" : b.Height > (stubs ? 0.95 : 0.8) * inter ? "troppo alto"
                // (the stub of a staff line is thinner than the dot: the box it makes taller is not full, the dot's own square is)
                : b.Area < 0.6 * b.Width * b.Height && !(b.Height > b.Width && b.Area >= 0.75 * b.Width * b.Width) ? "non pieno"
                // (a dot is round: half as wide again as it is tall, it is a speck of dirt or the tip of a slur - the three such
                // «dots» of a whole book of 4000 were)
                : b.Width - b.Height > 0.2 * inter || 2 * b.Width >= 3 * b.Height ? "più largo che alto"
                : b.Height - b.Width > (stubs ? 0.45 : 0.35) * inter ? "più alto che largo" : null;
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - b.X) < 2.5 * inter && Math.Abs(probe.Y - b.Y) < 1.5 * inter && b.Width <= 1.5 * inter && b.Height <= 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  punto? pezzo x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} largo {b.Width} alto {b.Height} area {b.Area} (interlinea {inter}): {no ?? "può essere un punto"}"));
            if (no == null) dots.Add(b);
        }
        return dots;
    }

    /// <summary>
    /// Dots joined to the tie that leaves from them (p233: the tie of a dotted note starts at its dot's lower right): a
    /// piece too wide for a dot whose left end is a round knob of a dot's size and the rest a thin arc going on to the
    /// right. Only the knob is kept, with the box of the whole piece; it is weighed only for a head that has no dot.
    /// </summary>
    public List<(Blob Knob, Blob Piece)> TiedDots()
    {
        var found = new List<(Blob, Blob)>();
        int r = Math.Max(1, (int)Math.Round(0.15 * inter));
        foreach (var b in clean.Blobs())
        {
            if (b.Width <= 0.7 * inter || b.Height > 2.5 * inter || b.Width > 12 * inter) continue;
            // The core: where a square a third of an interline wide fits in the ink. A dot has one, a tie is thinner
            // (the knob must hold ALL of the piece's core: a long tie thick in its middle is left alone)
            int left = int.MaxValue, right = int.MinValue, top = int.MaxValue, bottom = int.MinValue;
            for (int y = b.Top + r; y <= b.Bottom - r; y++)
                for (int x = b.Left + r; x <= b.Right - r; x++)
                {
                    bool full = true;
                    for (int dy = -r; dy <= r && full; dy++) for (int dx = -r; dx <= r && full; dx++) full = clean[x + dx, y + dy];
                    if (!full) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                }
            string? no;
            if (right < left) no = "nessun nocciolo";
            else
            {
                // the knob is the core grown back by the square, at the left end of the piece; the arc goes on to the right
                left -= r; right += r; top -= r; bottom += r;
                int w = right - left + 1, h = bottom - top + 1;
                no = left - b.Left > 0.15 * inter ? "nocciolo non all'estremo sinistro"
                    : w < 0.3 * inter || w > 0.75 * inter || h < 0.3 * inter || h > 0.75 * inter ? "nocciolo non grande come un punto"
                    : Math.Abs(w - h) > 0.25 * inter ? "nocciolo non tondo"
                    : b.Right - right < 0.2 * inter ? "nessun arco a destra" : null;
            }
            if (PageReading.Probe is { } probe && Math.Abs(probe.X - b.Left) < 2 * inter && Math.Abs(probe.Y - b.Y) < 1.5 * inter)
                Console.Error.WriteLine(FormattableString.Invariant($"  punto con legatura? pezzo x {b.Left}..{b.Right} y {b.Top}..{b.Bottom}, nocciolo x {left}..{right} y {top}..{bottom}: {no ?? "sì"}"));
            if (no != null) continue;
            found.Add((new Blob(left, top, right, bottom, (right - left + 1) * (bottom - top + 1), (left + right) / 2.0, (top + bottom) / 2.0, b.Label), b));
        }
        return found;
    }

    /// <summary>
    /// Thin vertical strokes from the top line of a staff to its bottom line that do not go on past it (a stem does),
    /// unless they go all the way to the staff above or below: the bar lines of a braced system run through its staves.
    /// Width tells a thin bar line from the thick one that ends a piece.
    /// </summary>
    public List<(double X, int Width)> BarLines(Staff staff, Staff? over, Staff? under)
    {
        var bars = new List<(double X, int Width)>();
        int start = -1;
        bool solid = false;
        for (int x = Math.Max(0, staff.Left - inter); x <= Math.Min(ink.Width - 1, staff.Right + inter) + 1; x++)
        {
            bool inside = x <= staff.Right + inter && x < ink.Width, full = inside && Full(x), bar = full || (inside && Dashed(x));
            if (bar && start < 0) { start = x; solid = false; }
            if (bar) solid |= full;
            if (!bar && start >= 0)
            {
                // (the dashes of a dashed line are thin: the dots of a dotted chord, one over the other, are wider)
                if (solid || x - start <= 0.3 * inter) bars.Add(((start + x - 1) / 2.0, x - start));
                start = -1;
            }
        }
        return bars;

        bool Full(int x)
        {
            int top = (int)Math.Round(staff.Top(x)), bottom = (int)Math.Round(staff.Bottom(x));
            for (int y = top; y <= bottom; y++) if (!ink[x, y]) return false;
            bool above = true, below = true;
            for (int y = (int)(top - 0.7 * inter); y <= (int)(top - 0.2 * inter); y++) above &= ink[x, y];
            for (int y = (int)(bottom + 0.2 * inter); y <= (int)(bottom + 0.7 * inter); y++) below &= ink[x, y];
            if (above && (over == null || !Through(x, (int)Math.Round(over.Bottom(x)), top))) return false;
            if (below && (under == null || !Through(x, bottom, (int)Math.Round(under.Top(x))))) return false;
            return true;
        }

        // A bar line drawn in dashes (between the sections of a piece): short runs of ink one under the other from the
        // top line to the bottom one - four more than the five staff lines, none longer than a dash, and together
        // half of the column. It stands alone: nothing taller than a dash for half an interline on either side
        // (the figures of a time signature, a natural before its head have such columns too)
        bool Dashed(int x)
        {
            var (runs, total) = Dashes(x);
            int top = (int)Math.Round(staff.Top(x)), bottom = (int)Math.Round(staff.Bottom(x));
            if (runs < 9 || total < 0.5 * (bottom - top)) return false;
            for (int d = 1; d <= 0.6 * inter; d++) if (Dashes(x - d).Runs < 0 || Dashes(x + d).Runs < 0) return false;
            return true;
        }

        // The runs of ink in a column of the staff and how much ink they are; -1 when one is longer than a dash or the
        // ink goes on above or below the staff
        (int Runs, int Total) Dashes(int x)
        {
            int top = (int)Math.Round(staff.Top(x)), bottom = (int)Math.Round(staff.Bottom(x));
            if (ink[x, top - 2 * line - 1] || ink[x, bottom + 2 * line + 1]) return (-1, 0);
            int runs = 0, run = 0, total = 0;
            for (int y = top - line; y <= bottom + line + 1; y++)
            {
                if (y <= bottom + line && ink[x, y]) { run++; continue; }
                if (run > 0.7 * inter) return (-1, 0);
                if (run > 0) { runs++; total += run; }
                run = 0;
            }
            return (runs, total);
        }

        // Ink all the way from one row to another, following the stroke as it leans (the page is never quite upright,
        // and between two staves a line is long enough to drift by more than its width); a break of a row or two is wear
        bool Through(int x, int from, int to)
        {
            int at = x, gap = 0;
            for (int y = from; y <= to; y++)
            {
                if (ink[at, y]) { gap = 0; continue; }
                if (ink[at - 1, y]) { at--; gap = 0; }
                else if (ink[at + 1, y]) { at++; gap = 0; }
                else if (++gap > 2) return false;
                if (Math.Abs(at - x) > inter) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// The short strokes across the top line of a staff that divide a chant without metre where a bar line would stand:
    /// a thin upright stroke about an interline long, centred on the line, with white on both sides of it.
    /// </summary>
    public List<double> Ticks(Staff staff)
    {
        var ticks = new List<double>();
        int start = -1;
        for (int x = staff.Left + 3 * inter; x <= staff.Right - inter + 1; x++)
        {
            bool on = x <= staff.Right - inter && Tick(x);
            if (on && start < 0) start = x;
            if (!on && start >= 0)
            {
                if (x - start <= 0.4 * inter) ticks.Add((start + x - 1) / 2.0);
                start = -1;
            }
        }
        return ticks;

        bool Tick(int x)
        {
            int line0 = (int)Math.Round(staff.Top(x));
            var (top, bottom) = ink.RunThrough(x, line0);
            if (top < 0) return false;
            int length = bottom - top + 1;
            if (length < 0.8 * inter || length > 1.7 * inter || Math.Abs((top + bottom) / 2.0 - line0) > 0.4 * inter) return false;
            // (the ragged edge of a stem is a short run too: beside a tick there is no longer one)
            for (int d = -3; d <= 3; d++)
            {
                var (t, b) = ink.RunThrough(x + d, (int)Math.Round(staff.Top(x + d)));
                if (t >= 0 && b - t + 1 > 1.7 * inter) return false;
            }
            // nothing beside it above or below the line: a head, a beam, a letter are wider than a stroke
            int side = (int)(0.5 * inter), up = line0 - (int)(0.4 * inter), down = line0 + (int)(0.4 * inter);
            return !ink[x - side, up] && !ink[x + side, up] && !ink[x - side, down] && !ink[x + side, down];
        }
    }

    /// <summary>Treble or bass: the treble clef reaches above and below its staff, the bass clef stays inside it.</summary>
    public char Clef(Staff staff, List<Blob> dots)
    {
        // (a C clef first: its bulbs reach as far as the dots of a bass clef stand)
        if (CClefs(staff, staff.Left + 0.3 * inter, staff.Left + 4 * inter).FirstOrDefault() is { Clef: not '\0' } c) return c.Clef;
        // The bass clef has its two dots in the two top spaces, right after it
        int upper = 0, lower = 0;
        foreach (var d in dots)
        {
            if (d.X < staff.Left + 1.5 * inter || d.X > staff.Left + 5.5 * inter) continue;
            double step = staff.Step(d.X, d.Y);
            if (Math.Abs(step - 7) < 0.6) upper++;
            if (Math.Abs(step - 5) < 0.6) lower++;
        }
        if (upper > 0 && lower > 0) return 'F';
        double a = staff.Left + 0.8 * inter, b = staff.Left + 4.2 * inter, x = staff.Left + 2 * inter;
        int below = clean.Count(a, staff.Bottom(x) + 0.5 * inter, b, staff.Bottom(x) + 2.2 * inter);
        int above = clean.Count(a, staff.Top(x) - 2.2 * inter, b, staff.Top(x) - 0.5 * inter);
        return below > 0.3 * inter * inter && above > 0.3 * inter * inter ? 'G' : 'F';
    }

    /// <summary>
    /// A small figure 8 hangs under the treble clef: the tenor's clef, sung an octave lower than written (6 Dec 2026,
    /// «Pastori della montagna»: the tenor was read an octave high). The figure is a piece of ink of its own right
    /// under the clef's tail, less than a staff space tall, taller than wide, with its two bowls open and its waist closed.
    /// </summary>
    public bool OctaveLower(Staff staff, List<Blob> blobs)
    {
        foreach (var b in blobs)
        {
            if (b.X < staff.Left + 0.8 * inter || b.X > staff.Left + 4.2 * inter) continue;
            double bottom = staff.Bottom(b.X);
            if (b.Top < bottom + 0.9 * inter || b.Bottom > bottom + 3.2 * inter) continue;
            if (b.Height < 0.6 * inter || b.Height > 1.4 * inter || b.Width < 0.35 * inter || b.Width > 1.0 * inter || b.Height <= b.Width) continue;
            // (a clef's tail ends above it, close)
            if (clean.Count(b.Left, bottom + 0.3 * inter, b.Right, b.Top - 1) == 0) continue;
            bool Open(int y)
            {
                // ink, a gap, ink again along the row
                int state = 0;
                for (int x = b.Left; x <= b.Right; x++)
                {
                    bool on = clean[x, y];
                    if (state == 0 && on) state = 1;
                    else if (state == 1 && !on) state = 2;
                    else if (state == 2 && on) return true;
                }
                return false;
            }
            bool Any(int from, int to, bool open) => Enumerable.Range(from, Math.Max(1, to - from + 1)).Any(y => Open(y) == open);
            int third = b.Height / 3;
            if (Any(b.Top + 1, b.Top + third, true) && Any(b.Bottom - third, b.Bottom - 1, true) && Any(b.Top + third, b.Bottom - third, false)) return true;
        }
        return false;
    }

    /// <summary>
    /// The clefs printed further on in a staff, after its own: from there to the end of the line the notes are named by
    /// them. A treble clef is one piece of ink that reaches from the top line (or above it) to below the bottom line
    /// (the figures of a time signature stay inside the staff), a figure wide, with no filled head in it and no stem as
    /// tall as itself; a bass clef has its two dots in the two top spaces right after a curl that hangs from the top
    /// line. Such a clef is often printed smaller than the one that begins the staff.
    /// </summary>
    public List<(double Left, double Right, char Clef)> ClefChanges(Staff staff, List<Blob> blobs, List<(double X, double Y)> blacks, List<Blob> dots, double from, char first)
    {
        var found = new List<(double Left, double Right, char Clef)>();
        bool Stemmed(Blob b, double size, double length) => Stems.Any(s => s.X >= b.Left - 2 && s.X <= b.Right + 2 && s.Top >= b.Top - size && s.Bottom <= b.Bottom + size && s.Length >= length);
        foreach (var b in blobs)
        {
            if (b.Left < from + inter || b.Right > staff.Right) continue;
            double size = staff.Interline(b.X), width = b.Width / size, height = b.Height / size;
            if (width < 1.3 || width > 3.2 || height < 3.8 || height > 8) continue;
            if (staff.Step(b.X, b.Top) < 6.5 || staff.Step(b.X, b.Bottom) > -0.8 || staff.Step(b.X, b.Top) > 13) continue;
            if (blacks.Any(k => k.X >= b.Left && k.X <= b.Right && k.Y >= b.Top && k.Y <= b.Bottom) || Stemmed(b, size, 0.75 * b.Height)) continue;
            // (a chord of hollow notes is as tall, but it ends in the tip of its
            // stem, above or below: the clef ends in a loop above and in a curl below)
            if (Extent(b.Top, b.Top + 0.5 * size) < 0.35 * size || Extent(b.Bottom - 0.5 * size, b.Bottom) < 0.5 * size) continue;
            int Extent(double top, double bottom)
            {
                int first = int.MaxValue, last = int.MinValue;
                for (int y = (int)top; y <= (int)bottom; y++)
                    for (int x = b.Left; x <= b.Right; x++)
                        if (clean[x, y]) { first = Math.Min(first, x); last = Math.Max(last, x); }
                return last - first + 1;
            }
            found.Add((b.Left, b.Right, 'G'));
        }
        foreach (var high in dots)
        {
            if (high.X < from + 2 * inter || high.X > staff.Right || Math.Abs(staff.Step(high.X, high.Y) - 7) > 0.6) continue;
            if (!dots.Any(d => Math.Abs(d.X - high.X) < 0.4 * inter && Math.Abs(staff.Step(d.X, d.Y) - 5) < 0.6)) continue;
            double size = staff.Interline(high.X);
            foreach (var b in blobs)
            {
                if (b.Right < high.X - 1.4 * size || b.Right > high.X || b.Left < from + inter) continue;
                double width = b.Width / size, height = b.Height / size;
                if (width < 1.1 || width > 3 || height < 2.2 || height > 4) continue;
                if (Math.Abs(staff.Step(b.X, b.Top) - 8) > 1 || staff.Step(b.X, b.Bottom) < 0.5 || staff.Step(b.X, b.Bottom) > 3.6 || Stemmed(b, size, 2.5 * size)) continue;
                found.Add((b.Left, high.X + 0.5 * size, 'F'));
                break;
            }
        }
        foreach (var c in CClefs(staff, from + inter, staff.Right - 2 * inter))
            if (!found.Any(f => f.Left <= c.Left && f.Right >= c.Left)) found.Add(c);
        found = found.OrderBy(c => c.Left).ToList();
        // The small bass clef that ends a passage in a C clef may be printed with no dots, or with specks for dots (p251
        // b1): looked for only where a C clef holds. A hook that hangs from the top line down to the second line or so,
        // its ink on the right at mid height and its tip at the bottom left (a quarter rest ends in a hook in its middle)
        foreach (var b in blobs.OrderBy(b => b.Left))
        {
            if (b.Left < from + inter || b.Right > staff.Right) continue;
            char holds = found.LastOrDefault(c => c.Right < b.Left) is { Right: > 0 } before ? before.Clef : first;
            if (holds is not ('A' or 'T') || found.Any(c => c.Left <= b.Right && c.Right >= b.Left)) continue;
            double size = staff.Interline(b.X), width = b.Width / size, height = b.Height / size;
            if (width < 1.1 || width > 3 || height < 2.2 || height > 4) continue;
            if (Math.Abs(staff.Step(b.X, b.Top) - 8) > 1.2 || staff.Step(b.X, b.Bottom) < 0.5 || staff.Step(b.X, b.Bottom) > 3.6 || Stemmed(b, size, 2.5 * size)) continue;
            int middle = (b.Top + b.Bottom) / 2, half = (b.Left + b.Right) / 2;
            bool tipLeft = clean.Count(half + 1, b.Bottom - 0.4 * size, b.Right, b.Bottom) == 0 && clean.Count(b.Left, b.Bottom - 0.4 * size, half, b.Bottom) > 0;
            bool backRight = clean.Count(half, middle - 0.3 * size, b.Right, middle + 0.3 * size) > 2 * clean.Count(b.Left, middle - 0.3 * size, half - 1, middle + 0.3 * size);
            if (!tipLeft || !backRight) continue;
            found.Add((b.Left, b.Right + 0.5 * size, 'F'));
            found = found.OrderBy(c => c.Left).ToList();
        }
        return found;
    }

    /// <summary>
    /// The C clefs between two columns of a staff: two upright strokes side by side as tall as each other, 2.4 spaces or
    /// more (printed small it does not span the staff), the first a third of a space thick or more and the second thin,
    /// and right of them two bulbs one over the other, each filling a third of its box or more (the dots of a repeat sign
    /// are smaller; no stem is that thick). The line its middle stands on names it: the middle line 'A' (alto), the
    /// fourth 'T' (tenor); elsewhere '\0', the notes are not named by it but nothing inside it is a note (p250 b6).
    /// </summary>
    private List<(double Left, double Right, char Clef)> CClefs(Staff staff, double from, double to)
    {
        var found = new List<(double Left, double Right, char Clef)>();
        var runs = new List<(int Start, int Length)>();
        (int Top, int Bottom) Tallest(int x)
        {
            clean.ColumnRuns(x, (int)(staff.Top(x) - 0.8 * inter), (int)(staff.Bottom(x) + 0.8 * inter), runs);
            if (runs.Count == 0) return (0, -1);
            var (start, length) = runs.MaxBy(r => r.Length);
            return (start, start + length - 1);
        }
        for (int x = (int)from; x < to; x++)
        {
            double size = staff.Interline(x);
            var (top, bottom) = Tallest(x);
            if (bottom - top + 1 < 2.4 * size || bottom - top + 1 > 4.8 * size) continue;
            bool Along(int c) => Tallest(c) is var t && Math.Abs(t.Top - top) <= 0.5 * size && Math.Abs(t.Bottom - bottom) <= 0.5 * size && t.Bottom - t.Top + 1 >= 2.4 * size;
            int thick = x;
            while (thick + 1 < staff.Right && Along(thick + 1)) thick++;
            if (thick - x + 1 < 0.3 * size || thick - x + 1 > 0.7 * size) { x = thick; continue; }
            int gap = thick + 1;
            while (gap < thick + 0.4 * size && !Along(gap)) gap++;
            int thin = gap;
            while (thin + 1 < staff.Right && Along(thin + 1)) thin++;
            if (gap == thick + 1 || !Along(gap) || thin - gap + 1 > 0.3 * size) { x = thick; continue; }
            double middle = (top + bottom) / 2.0;
            bool Bulb(double y0, double y1) => clean.Count(thin + 1, y0, thin + 1.3 * size, y1) >= 0.3 * (1.3 * size) * (y1 - y0);
            if (!Bulb(top, middle - 0.2 * size) || !Bulb(middle + 0.2 * size, bottom)) { x = thick; continue; }
            double step = staff.Step(x, middle);
            found.Add((x, thin + 1.3 * size, Math.Abs(step - 4) < 0.7 ? 'A' : Math.Abs(step - 6) < 0.7 ? 'T' : '\0'));
            x = (int)(thin + 1.3 * size);
        }
        return found;
    }

    /// <summary>
    /// The sign of common time (a C, with or without its stroke) right after the clef and the key: ink inside the staff,
    /// centred on its middle line, wider than a rest and with no note head in it. Taking the staff lines out cuts it
    /// into pieces. Returns where it ends, or <paramref name="from"/> when there is none.
    /// </summary>
    /// <param name="kind">What was found: 'C' common time, 'F' two figures one above the other, '1' the lone «1» of a psalm tone (its stroke stands in the middle, a C has its back on the left: no metre), ' ' nothing.</param>
    public double CommonTimeEnd(Staff staff, List<Blob> blobs, List<(double X, double Y)> blacks, double from, out char kind)
    {
        kind = ' ';
        double x = from, top = staff.Top(x) - 0.6 * inter, bottom = staff.Bottom(x) + 0.6 * inter;
        var pieces = blobs.Where(b => b.Left >= from - 0.3 * inter && b.Right <= from + 3.5 * inter && b.Top >= top && b.Bottom <= bottom && b.Height >= 0.8 * inter)
            .OrderBy(b => b.Left).ToList();
        if (pieces.Count == 0) return from;
        int left = pieces[0].Left, right = pieces[0].Right, high = pieces[0].Top, low = pieces[0].Bottom;
        foreach (var b in pieces.Skip(1))
        {
            if (b.Left - right > 0.5 * inter) break;
            right = Math.Max(right, b.Right); high = Math.Min(high, b.Top); low = Math.Max(low, b.Bottom);
        }
        double width = (right - left + 1.0) / inter, height = (low - high + 1.0) / inter, step = staff.Step((left + right) / 2.0, (high + low) / 2.0);
        if (Math.Abs(step - 4) > 0.7) return from;
        // Two figures one above the other fill the staff (the lines cut them into pieces too); no stem is that short
        if (width >= 1.2 && width <= 2.6 && height >= 3.4 && height <= 4.6
            && !Stems.Any(s => s.X >= left && s.X <= right && s.Top >= high - inter && s.Bottom <= low + inter && s.Length >= 2.3 * inter))
        {
            kind = 'F';
            TimeLeft = left;
            return right + 0.3 * inter;
        }
        if (width < 1.3 || width > 2.2 || height < 1.9 || height > 3.6) return from;   // (the stroke of «¢» stands out over and under the C)
        if (blacks.Any(k => k.X >= left && k.X <= right && k.Y >= high && k.Y <= low)) return from;
        double middle = (high + low) / 2.0;
        double third = (right - left) / 3.0;
        // A C is open on its right at mid height; two whole notes a third apart, as wide and as tall, are closed there
        // (in small print the two ends of the C all but meet there: then its back tells it, one narrow piece of ink as
        // tall as the whole sign - the left sides of two whole notes are two pieces, each a space tall)
        bool back = pieces[0].Height >= 1.9 * inter && pieces[0].Height >= low - high - 0.2 * inter && pieces[0].Width >= 0.5 * inter && pieces[0].Width <= 0.8 * inter;
        if (!back && clean.Count(right - third, middle - 0.3 * inter, right, middle + 0.3 * inter) > 0.5 * clean.Count(left, middle - 0.3 * inter, left + third, middle + 0.3 * inter)) return from;
        TimeLeft = left;
        kind = clean.Count(left + third, middle - 0.3 * inter, right - third, middle + 0.3 * inter)
            > 1.5 * clean.Count(left, middle - 0.3 * inter, left + third, middle + 0.3 * inter) ? '1' : 'C';
        return right + 0.3 * inter;
    }

    /// <summary>
    /// The end of a time signature printed right after <paramref name="from"/> (the clef and the key), whatever its
    /// figures are («3-2» over «4» too): ink that stays inside the staff, has no stem, and fills all four spaces of it
    /// over the width of a figure or more - figures stand one above the other, each two spaces high. Notes do not look
    /// like that: a head fills one space and its stem is a thin stroke. Returns <paramref name="from"/> when there is none.
    /// </summary>
    public double TimeSignatureEnd(Staff staff, double from)
    {
        int start = (int)(from - 0.3 * inter), stop = (int)Math.Min(staff.Right, from + 9 * inter);
        int need = Math.Max(2, (int)(0.25 * inter)), gap = (int)(0.4 * inter);
        var spaces = new List<bool[]>();   // column by column, which of the four spaces hold ink
        var beyond = new List<bool>();
        for (int x = start; x <= stop; x++)
        {
            var held = new bool[4];
            for (int k = 0; k < 4; k++)
            {
                int top = (int)Math.Round(staff.Y(k, x)) + line, bottom = (int)Math.Round(staff.Y(k + 1, x)) - line, n = 0;
                for (int y = top; y <= bottom; y++) if (clean[x, y]) n++;
                held[k] = n >= need;
            }
            int outside = 0;
            for (int y = (int)(staff.Top(x) - 1.2 * inter); y <= (int)(staff.Top(x) - 0.5 * inter); y++) if (clean[x, y]) outside++;
            for (int y = (int)(staff.Bottom(x) + 0.5 * inter); y <= (int)(staff.Bottom(x) + 1.2 * inter); y++) if (clean[x, y]) outside++;
            spaces.Add(held);
            beyond.Add(outside >= need);
        }
        int first = -1, last = -1;
        for (int i = 0; i <= spaces.Count; i++)
        {
            bool on = i < spaces.Count && spaces[i].Any(h => h);
            if (on) { if (first < 0) first = i; last = i; continue; }
            if (first < 0 || (i < spaces.Count && i - last <= gap)) continue;
            int width = last - first + 1;
            if (PageReading.Probe != null) Console.Error.WriteLine($"  tempo? primo inchiostro da x {start + first} a {start + last}, note da {from:0}");
            if (first > 2.5 * inter) return from;   // only right after the key
            if (width >= 0.9 * inter && width <= 6.5 * inter)
            {
                var run = Enumerable.Range(first, width).ToList();
                bool every = Enumerable.Range(0, 4).All(k => run.Count(c => spaces[c][k]) >= 0.12 * width);
                bool both = run.Count(c => spaces[c][0] || spaces[c][1]) >= 0.25 * width && run.Count(c => spaces[c][2] || spaces[c][3]) >= 0.25 * width;
                bool inside = run.Count(c => beyond[c]) <= 0.1 * width;
                int left = start + first, right = start + last;
                bool stemmed = Stems.Any(t => t.X >= left - 0.3 * inter && t.X <= right + 0.3 * inter && t.Length >= 2.3 * inter
                    && t.Bottom >= staff.Top(t.X) - inter && t.Top <= staff.Bottom(t.X) + inter);
                if (PageReading.Probe != null) Console.Error.WriteLine($"  tempo? da x {left} a {right}: quattro spazi {every}, sopra e sotto {both}, dentro il rigo {inside}, gambi {stemmed}, spazi pieni {string.Join(" ", Enumerable.Range(0, 4).Select(k => (100 * run.Count(c => spaces[c][k]) / width).ToString(System.Globalization.CultureInfo.InvariantCulture)))} %");
                // (bold figures of a modern print: the upright of the 4 under the bowls of the 3 is as tall as a stem, but
                // every space holds ink over much of the width - a note on its stem fills one space, the stem is a hair)
                bool wide = Enumerable.Range(0, 4).All(k => run.Count(c => spaces[c][k]) >= 0.4 * width);
                // (the sign that begins a repeat, «|:» right after the clef, fills the four spaces too: its bar lines
                // are strokes from the top line to the bottom one, no wider than a thick bar line all the way - two bold
                // figures that touch make a column as tall, through bowls much wider than that)
                var strokes = new List<(int Start, int Length)>();
                bool barred = run.Any(c =>
                {
                    int x = start + c;
                    clean.ColumnRuns(x, (int)staff.Top(x), (int)staff.Bottom(x), strokes);
                    return strokes.Any(s => s.Length >= 0.9 * (staff.Bottom(x) - staff.Top(x))
                        && Enumerable.Range(s.Start, s.Length).Count(y => Across(x, y) <= 0.6 * inter) >= 0.8 * s.Length);
                });
                if (PageReading.Probe != null && barred) Console.Error.WriteLine("  tempo? un tratto da cima a fondo del rigo: una stanghetta");
                if (every && both && inside && (!stemmed || wide) && !barred)
                {
                    TimeLeft = left;
                    return right + 0.3 * inter;
                }
            }
            return from;   // the first thing after the key is not a time signature: there is none
        }
        return from;
    }

    /// <summary>
    /// Whether a brace joins two staves at their left end (a keyboard): a stroke left of the system, from the top of the
    /// upper staff to the bottom of the lower one, bent as a brace is. A bracket (a choir) is straight.
    /// </summary>
    public bool Braced(Staff upper, Staff lower, int left)
    {
        int y0 = (int)Math.Round(upper.Top(left)), y1 = (int)Math.Round(lower.Bottom(left)), rows = y1 - y0 + 1, seen = 0;
        if (rows < 6 * inter) return false;
        var edge = new int[rows];
        for (int y = y0; y <= y1; y++)
        {
            // The ink nearest to the system on this row (further left there may be the name of the part)
            int x = left - (int)(0.25 * inter), stop = left - (int)(2.5 * inter);
            while (x > stop && !ink[x, y]) x--;
            int right = x;
            while (x > stop && ink[x, y]) x--;
            edge[y - y0] = right > stop ? (x + 1 + right) / 2 : -1;
            if (right > stop) seen++;
        }
        if (seen < 0.85 * rows) return false;
        // Where the stroke stands, a little above and below a height of the brace
        double At(double share)
        {
            var near = Enumerable.Range((int)((share - 0.03) * rows), Math.Max(1, (int)(0.06 * rows))).Where(r => r >= 0 && r < rows && edge[r] >= 0).ToList();
            return near.Count == 0 ? left : near.Average(r => edge[r]);
        }
        // The point in the middle leans to the left of the two bellies beside it (old prints curl the ends as they like)
        return Math.Min(At(0.38), At(0.62)) - At(0.5) >= 0.15 * inter;
    }

    /// <summary>
    /// The lower figure of a time signature printed between two columns, told by its loops: an 8 has two, a 4 one, a 2
    /// none. (With the length of the bars it says the upper figure too: bars of three quarters under an 8 are 6/8.)
    /// Taking the staff lines out eats what a figure has on them, so the two lines the figure stands between are put
    /// back over its width, and the one through its middle where the figure crosses it. 0 when the ink there is not two
    /// figures one above the other (a single «1», a sign that does not reach the outer lines).
    /// </summary>
    public int BeatType(Staff staff, double left, double right)
    {
        int x0 = Math.Max(2, (int)left), x1 = Math.Min(ink.Width - 3, (int)right);
        if (x1 - x0 < 0.5 * inter) return 0;
        double xm = (x0 + x1) / 2.0, need = 0.05 * inter * inter;
        if (clean.Count(x0, staff.Top(xm) + line, x1, staff.Top(xm) + 0.6 * inter) < need
            || clean.Count(x0, staff.Bottom(xm) - 0.6 * inter, x1, staff.Bottom(xm) - line) < need) return 0;
        int top = (int)Math.Round(staff.Y(2, xm)) - line - 3, bottom = (int)Math.Round(staff.Bottom(xm)) + line + 3;
        // The columns the lower figure holds
        int fl = int.MaxValue, fr = -1;
        for (int x = x0; x <= x1; x++)
            for (int y = (int)Math.Round(staff.Y(2, x)) + line + 1; y < (int)Math.Round(staff.Bottom(x)) - line; y++)
                if (clean[x, y]) { fl = Math.Min(fl, x); fr = Math.Max(fr, x); }
        if (fr < 0) return 0;
        var local = new Ink(x1 - x0 + 5, bottom - top + 1);
        for (int x = x0; x <= x1; x++)
        {
            double middle = staff.Y(2, x), third = staff.Y(3, x), last = staff.Bottom(x);
            for (int y = top + 2; y <= bottom - 2; y++)
            {
                bool on = clean[x, y] && y > middle;
                // (the lines as thick as the figure's own arcs lying on them: the top of an 8 is in the middle line)
                bool edge = x >= fl && x <= fr && ((y - middle >= -line / 2.0 - 1 && y - middle <= line + 2) || (last - y >= -line / 2.0 - 1 && last - y <= line + 2));
                if (!on && !edge && ink[x, y] && Math.Abs(y - third) <= line + 1)
                {
                    bool over = false, under = false;
                    for (int d = 1; d <= 2 * line + 2; d++) { over |= clean[x, y - d]; under |= clean[x, y + d]; }
                    on = over && under;
                }
                local.Bits[(y - top) * local.Width + x - x0 + 2] = on || edge;
            }
        }
        if (PageReading.Probe != null)
            for (int y = 0; y < local.Height; y++)
                Console.Error.WriteLine("  tempo " + string.Concat(Enumerable.Range(0, local.Width).Select(x => local.Bits[y * local.Width + x] ? '#' : '.')));
        int loops = local.Blobs(background: true).Count(b => b.Left > 0 && b.Top > 0 && b.Right < local.Width - 1 && b.Bottom < local.Height - 1
            && b.Width >= 0.2 * inter && b.Height >= 0.3 * inter && b.Area >= Math.Max(6, 0.02 * inter * inter));   // (lower than that: the hollow under the foot of a 2)
        if (loops > 0) return loops >= 2 ? 8 : 4;
        // No loop: a 2, or a 4 drawn open at the top (modern prints). The 4 stands on an upright nearly as tall as
        // itself, right of its middle; the strokes of a 2 are bent, and what it has upright is its bowl, high up, or
        // its foot, on the left
        for (int x = fl + (int)(0.4 * (fr - fl)); x <= fr; x++)
        {
            int run = 0, end = (int)Math.Round(staff.Bottom(x)) - line;
            for (int y = end - 1; y > staff.Y(2, x) + line && (clean[x, y] || end - y <= 0.2 * inter); y--)
                if (clean[x, y]) run++;
            if (run >= 1.1 * inter) return 4;
        }
        return 2;
    }

    /// <summary>
    /// Where the notes may begin: after the clef, and after the time signature when there is one - two figures one
    /// above the other, each half the staff high (their loops would pass for whole notes).
    /// </summary>
    public double HeaderEnd(Staff staff, List<Blob> blobs)
    {
        double end = staff.Left + 4.5 * inter, x = staff.Left + 2 * inter;
        double top = staff.Top(x) - 0.5 * inter, bottom = staff.Bottom(x) + 0.5 * inter;
        var halves = blobs.Where(b => b.Left >= staff.Left && b.Right <= staff.Left + 14 * inter && b.Top >= top && b.Bottom <= bottom
            && b.Height >= 1.5 * inter && b.Height <= 2.5 * inter && b.Width >= 0.7 * inter && b.Width <= 2.2 * inter).ToList();
        foreach (var whole in blobs.Where(b => b.Left >= staff.Left + 2.5 * inter && b.Right <= staff.Left + 14 * inter && b.Top >= top && b.Bottom <= bottom
                     && b.Height >= 3.4 * inter && b.Width >= 0.7 * inter && b.Width <= 2.4 * inter
                     && !Stems.Any(t => t.X >= b.Left && t.X <= b.Right && t.Top >= b.Top - inter && t.Bottom <= b.Bottom + inter)))   // a note with its stem is as tall
            end = Math.Max(end, whole.Right + 0.3 * inter);
        foreach (var a in halves)
            foreach (var b in halves)
                if (b.Top >= a.Bottom - 0.4 * inter && Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > 0.5 * inter)
                    end = Math.Max(end, Math.Max(a.Right, b.Right) + 0.3 * inter);
        return end;
    }
}
