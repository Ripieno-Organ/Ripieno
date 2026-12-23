namespace Ripieno.Player.Engine.Score.Pdf;

public static partial class PdfScoreReader
{
    // SMuFL code points (https://w3c.github.io/smufl/latest/)
    private static bool IsHead(int c) => c is 0xE0A0 or 0xE0A1 or 0xE0A2 or 0xE0A3 or 0xE0A4;
    private static bool IsRest(int c) => c >= 0xE4E2 && c <= 0xE4E9;
    private static bool IsAccidental(int c) => c >= 0xE260 && c <= 0xE264;
    private static bool IsFlag(int c) => c >= 0xE240 && c <= 0xE24F;
    private static bool IsTimeDigit(int c) => c >= 0xE080 && c <= 0xE089;
    private static bool IsTuplet(int c) => c >= 0xE880 && c <= 0xE889;
    private const int Dot = 0xE1E7;
    private const int Quarter = PdfScore.Divisions;

    private static int AccidentalAlter(int c) => c switch { 0xE260 => -1, 0xE261 => 0, 0xE262 => 1, 0xE263 => 2, 0xE264 => -2, _ => 0 };

    private static StaffGeom? Nearest(IReadOnlyList<StaffGeom> staves, double y, double x = double.NaN) =>
        staves.Where(s => double.IsNaN(x) || (x > s.X0 - 30 && x < s.X1 + 5))
            .OrderBy(s => s.Distance(y)).ThenBy(s => Math.Abs(y - s.Mid)).FirstOrDefault();

    /// <summary>Clefs, key and time signatures of every staff, by x.</summary>
    private static void PlaceSymbols(PageContent c, List<StaffGeom> staves, List<string> warnings)
    {
        foreach (var g in c.Glyphs)
        {
            var st = Nearest(staves, g.Y, g.X);
            if (st == null || st.Distance(g.Y) > 3 * st.Space) continue;
            int half = (int)Math.Round((st.Bottom - g.Y) / (st.Space / 2));
            switch (g.Code)
            {
                case 0xE050: st.Clefs.Add((g.X, 32 - half, "G")); break;          // baseline on the G line
                case 0xE052: st.Clefs.Add((g.X, 25 - half, "G8vb")); break;
                case 0xE053: st.Clefs.Add((g.X, 39 - half, "G8va")); break;
                case 0xE05C: st.Clefs.Add((g.X, 28 - half, "C")); break;          // baseline on the C line
                case 0xE062: st.Clefs.Add((g.X, 24 - half, "F")); break;          // baseline on the F line
                case 0xE064: st.Clefs.Add((g.X, 17 - half, "F8vb")); break;
            }
        }
        foreach (var st in staves) st.Clefs.Sort((a, b) => a.X.CompareTo(b.X));

        // Time signatures: digits over digits, or the common/cut signs
        foreach (var st in staves)
        {
            var digits = c.Glyphs.Where(g => (IsTimeDigit(g.Code) || g.Code is 0xE08A or 0xE08B) && ReferenceEquals(Nearest(staves, g.Y, g.X), st)).OrderBy(g => g.X).ToList();
            var groups = new List<List<Glyph>>();
            foreach (var g in digits)
                if (groups.Count > 0 && g.X - groups[^1].Max(d => d.Right) < st.Space * 0.6) groups[^1].Add(g); else groups.Add([g]);
            foreach (var grp in groups)
            {
                if (grp.Any(g => g.Code == 0xE08A)) { st.Times.Add((grp[0].X, 4, 4)); continue; }
                if (grp.Any(g => g.Code == 0xE08B)) { st.Times.Add((grp[0].X, 2, 2)); continue; }
                string top = string.Concat(grp.Where(g => g.Y < st.Mid).OrderBy(g => g.X).Select(g => (char)('0' + g.Code - 0xE080)));
                string bottom = string.Concat(grp.Where(g => g.Y >= st.Mid).OrderBy(g => g.X).Select(g => (char)('0' + g.Code - 0xE080)));
                if (int.TryParse(top, out int beats) && int.TryParse(bottom, out int type) && beats > 0 && type > 0) st.Times.Add((grp[0].X, beats, type));
            }
        }
    }

    /// <summary>Notes and rests of a system with their lengths; accidentals before a note are its own, the others make the key.</summary>
    private static void BuildEvents(PageContent c, PdfSystem sys, List<StaffGeom> pageStaves, List<string> warnings)
    {
        double sizeOfHeads = c.Glyphs.Where(g => IsHead(g.Code)).Select(g => g.Size).DefaultIfEmpty(20).OrderBy(s => s).ElementAt(c.Glyphs.Count(g => IsHead(g.Code)) / 2);
        bool Mine(Glyph g, out StaffGeom st)
        {
            st = Nearest(sys.Staves, g.Y, g.X)!;
            return st != null && g.X > sys.X0 - 2 && g.X < sys.X1 + 2 && st.Distance(g.Y) < 7 * st.Space
                   && ReferenceEquals(Nearest(pageStaves, g.Y, g.X)?.System, sys);
        }
        var heads = new List<Head>();
        foreach (var g in c.Glyphs.Where(g => IsHead(g.Code)))
        {
            if (!Mine(g, out var st)) continue;
            if (g.Size < sizeOfHeads * 0.8) continue;   // grace and cue notes are not played
            int half = (int)Math.Round((st.Bottom - g.Y) / (st.Space / 2));
            heads.Add(new Head { G = g, Step = st.BottomStepAt(g.X) + half });
        }
        var staffOf = heads.ToDictionary(h => h, h => Nearest(sys.Staves, h.G.Y, h.G.X)!);

        // Stems: vertical lines that are not barlines, a head at one end
        var stems = c.Lines.Where(l => l.Vertical && l.X1 > sys.X0 && l.X1 < sys.X1 && l.Length > 4 && l.Length < 60
                                       && !sys.Staves.Any(s => Math.Abs(l.Top - s.Top) < 0.6 && sys.Staves.Any(b => Math.Abs(l.Bottom - b.Bottom) < 0.6))).ToList();
        var byStem = new Dictionary<Seg, List<Head>>();
        var loose = new List<Head>();
        foreach (var h in heads)
        {
            var st = staffOf[h];
            double tol = st.Space * 0.6;
            var stem = stems.Where(s => (Math.Abs(s.X1 - h.G.Right) < 1.0 || Math.Abs(s.X1 - h.G.X) < 1.0) && h.G.Y > s.Top - tol && h.G.Y < s.Bottom + tol)
                .OrderBy(s => Math.Min(Math.Abs(h.G.Y - s.Top), Math.Abs(h.G.Y - s.Bottom))).FirstOrDefault();
            if (stem == null || h.G.Code is 0xE0A0 or 0xE0A1 or 0xE0A2) { loose.Add(h); continue; }
            if (!byStem.TryGetValue(stem, out var list)) byStem[stem] = list = new();
            list.Add(h);
        }
        var shapes = c.Shapes.Where(s => !s.Curved && s.Right > sys.X0 && s.Left < sys.X1 && s.Right - s.Left > 3).ToList();
        foreach (var (stem, hs) in byStem)
        {
            var st = staffOf[hs[0]];
            bool up = hs.Average(h => h.G.Y) > (stem.Top + stem.Bottom) / 2;
            double far = up ? stem.Top : stem.Bottom;
            double headW = hs.Max(h => h.G.W);
            // The main column of heads stands on the segment; a head on the other side of the stem is a second
            double x = up ? stem.X1 - headW : stem.X1;
            var ev = new Ev { Staff = st, X = x, HasStem = true, StemUp = up, Stem = stem };
            ev.Heads.AddRange(hs.OrderByDescending(h => h.G.Y));
            int code = hs.Max(h => h.G.Code);
            int ticks = code == 0xE0A3 ? 2 * Quarter : Quarter;
            if (code == 0xE0A4)
            {
                int beams = shapes.Count(s => s.SpanAt(stem.X1) is { } span && span.Bottom > stem.Top - 0.4 && span.Top < stem.Bottom + 0.4
                                              && Math.Abs((up ? span.Top : span.Bottom) - far) < st.Space * 3.2 && (span.Bottom - span.Top) < st.Space * 1.2);
                int flags = c.Glyphs.Where(g => IsFlag(g.Code) && Math.Abs(g.X - stem.X1) < 1.5 && Math.Abs(g.Y - far) < st.Space * 1.2)
                    .Select(g => (g.Code - 0xE240) / 2 + 1).DefaultIfEmpty(0).Max();
                ticks >>= Math.Max(beams, flags);
            }
            ev.BaseTicks = Math.Max(ticks, 1);
            sys.Events.Add(ev);
        }
        // Heads without a stem (whole notes, breves): one chord per staff and x
        foreach (var grp in loose.GroupBy(h => staffOf[h]))
        {
            foreach (var h in grp.OrderBy(h => h.G.X))
            {
                var ev = sys.Events.FirstOrDefault(e => !e.HasStem && !e.Rest && ReferenceEquals(e.Staff, grp.Key) && Math.Abs(e.Heads[0].G.X - h.G.X) < h.G.W * 1.2);
                if (ev == null)
                {
                    ev = new Ev { Staff = grp.Key, X = h.G.X, BaseTicks = h.G.Code is 0xE0A0 or 0xE0A1 ? 8 * Quarter : h.G.Code == 0xE0A2 ? 4 * Quarter : h.G.Code == 0xE0A3 ? 2 * Quarter : Quarter };
                    sys.Events.Add(ev);
                }
                ev.Heads.Add(h);
                ev.X = Math.Min(ev.X, h.G.X);
            }
        }
        foreach (var ev in sys.Events) foreach (var h in ev.Heads) h.Owner = ev;

        // Rests
        foreach (var g in c.Glyphs.Where(g => IsRest(g.Code)))
        {
            if (!Mine(g, out var st)) continue;
            if (g.Size < sizeOfHeads * 0.8) continue;
            int ticks = g.Code switch { 0xE4E2 => 8 * Quarter, 0xE4E3 => 4 * Quarter, 0xE4E4 => 2 * Quarter, 0xE4E5 => Quarter, 0xE4E6 => Quarter / 2, 0xE4E7 => Quarter / 4, 0xE4E8 => Quarter / 8, _ => Quarter / 16 };
            sys.Events.Add(new Ev { Staff = st, X = g.X, RestGlyph = g, BaseTicks = ticks });
        }

        // Key signatures first: the accidentals right after a clef, one next to the other (the first note may stand close)
        var keySig = new HashSet<Glyph>();
        foreach (var st in sys.Staves)
            foreach (var clef in st.Clefs.Where(k => k.X > sys.X0 - 2 && k.X < sys.X1))
            {
                var clefGlyph = c.Glyphs.FirstOrDefault(g => Math.Abs(g.X - clef.X) < 0.01 && g.Code is >= 0xE050 and <= 0xE07F);
                double edge = clefGlyph?.Right ?? clef.X + 2 * st.Space;
                foreach (var g in c.Glyphs.Where(g => IsAccidental(g.Code) && g.X > edge - 0.5 && st.Distance(g.Y) < 2 * st.Space && Mine(g, out var gs) && ReferenceEquals(gs, st)).OrderBy(g => g.X))
                {
                    if (g.X - edge > st.Space * 1.6) break;
                    keySig.Add(g);
                    edge = g.Right;
                }
            }

        // Accidentals: before a head (its own) or a key signature
        foreach (var g in c.Glyphs.Where(g => IsAccidental(g.Code)))
        {
            if (keySig.Contains(g)) continue;
            if (!Mine(g, out var st)) continue;
            var head = heads.Where(h => ReferenceEquals(staffOf[h], st) && h.G.X > g.X && h.G.X - g.Right < st.Space * 4 && Math.Abs(h.G.Y - g.Y) < st.Space * 0.3)
                .OrderBy(h => h.G.X - g.Right).FirstOrDefault();
            if (head != null) { head.Written ??= AccidentalAlter(g.Code); continue; }
        }
        foreach (var st in sys.Staves)
        {
            var keyGlyphs = c.Glyphs.Where(g => IsAccidental(g.Code) && Mine(g, out var gs) && ReferenceEquals(gs, st) && st.Distance(g.Y) < 2 * st.Space
                                                && (keySig.Contains(g) || !heads.Any(h => ReferenceEquals(staffOf[h], st) && h.G.X > g.X && h.G.X - g.Right < st.Space * 4 && Math.Abs(h.G.Y - g.Y) < st.Space * 0.3)))
                .OrderBy(g => g.X).ToList();
            var groups = new List<List<Glyph>>();
            foreach (var g in keyGlyphs)
                if (groups.Count > 0 && g.X - groups[^1][^1].Right < st.Space * 1.2) groups[^1].Add(g); else groups.Add([g]);
            foreach (var grp in groups)
            {
                int sharps = grp.Count(g => g.Code == 0xE262), flats = grp.Count(g => g.Code == 0xE260);
                st.Keys.Add((grp[0].X, sharps > 0 ? sharps : -flats));
            }
        }

        // Dots after a note or rest
        foreach (var g in c.Glyphs.Where(g => g.Code == Dot))
        {
            if (!Mine(g, out var st)) continue;
            Ev? best = null;
            double bestGap = double.MaxValue;
            foreach (var ev in sys.Events.Where(e => ReferenceEquals(e.Staff, st)))
            {
                double right = ev.Rest ? ev.RestGlyph!.Right : ev.Heads.Max(h => h.G.Right);
                double gap = g.X - right;
                bool level = ev.Rest ? Math.Abs(g.Y - ev.RestGlyph!.Y) < st.Space * 1.5 : ev.Heads.Any(h => Math.Abs(h.G.Y - g.Y) < st.Space * 0.6);
                if (gap > -0.5 && gap < st.Space * 2.5 && level && gap < bestGap) { best = ev; bestGap = gap; }
            }
            if (best != null) best.DotXs.Add(g.X);
        }
        foreach (var ev in sys.Events)
            if (ev.DotXs.Count > 0)
            {
                // Dots of a chord stand in a column: count the columns
                var cols = ev.DotXs.OrderBy(x => x).Aggregate(new List<double>(), (l, x) => { if (l.Count == 0 || x - l[^1] > 1) l.Add(x); return l; });
                ev.Dots = Math.Min(cols.Count, 3);
            }

        // Tuplets: the number over the group
        foreach (var g in c.Glyphs.Concat(c.TextGlyphs).Where(g => IsTuplet(g.Code)))
        {
            var st = Nearest(sys.Staves, g.Y, g.X);
            if (st == null || st.Distance(g.Y) > 6 * st.Space || g.X < sys.X0 || g.X > sys.X1) continue;
            int n = g.Code - 0xE880;
            if (n < 2) continue;
            var line = sys.Events.Where(e => ReferenceEquals(e.Staff, st)).OrderBy(e => e.X).ToList();
            int bestStart = -1;
            double bestDist = double.MaxValue;
            for (int i = 0; i + n <= line.Count; i++)
            {
                double mid = (line[i].X + line[i + n - 1].X) / 2;
                double d = Math.Abs(mid - g.Cx);
                if (line[i].X - st.Space <= g.Cx && line[i + n - 1].X + 2 * st.Space >= g.Cx && d < bestDist) { bestDist = d; bestStart = i; }
            }
            if (bestStart < 0) { warnings.Add(L.F("Terzina (o gruppo irregolare da {0}) non attribuita a pagina {1}.", n, sys.Page)); continue; }
            int normal = n switch { 2 => 3, 3 => 2, 4 => 3, 5 or 6 or 7 => 4, _ => 8 };
            for (int i = bestStart; i < bestStart + n; i++) { line[i].TupletActual = n; line[i].TupletNormal = normal; }
        }

        // Measures: a barline drawn with nothing before it (a repeat sign after the clef) opens no measure
        foreach (var ev in sys.Events) ev.Measure = sys.MeasureAt(ev.X);
        var full = sys.Events.Select(e => e.Measure).ToHashSet();
        var bars = new List<double>();
        for (int i = 0; i < sys.Bars.Count; i++) if (full.Contains(i)) bars.Add(sys.Bars[i]);
        sys.Bars = bars;
        foreach (var ev in sys.Events) ev.Measure = sys.MeasureAt(ev.X);

        // A whole rest alone in its staff and measure is a whole-measure rest, whatever the time signature
        foreach (var ev in sys.Events.Where(e => e.Rest && e.RestGlyph!.Code == 0xE4E3))
            if (!sys.Events.Any(o => !ReferenceEquals(o, ev) && ReferenceEquals(o.Staff, ev.Staff) && o.Measure == ev.Measure && (!o.Rest || Math.Abs(o.Y - ev.Y) < ev.Staff.Space)))
                ev.WholeRest = true;

        // Ties: a curve from a head to the next head of the same pitch (to the end of the system: on into the next one).
        // A chord has a tie per note, laid out top to bottom like its notes: they are paired in that order.
        var curvesByChord = new Dictionary<Ev, List<(double LX, double LY, double RX, double RY)>>();
        foreach (var shape in c.Shapes.Where(s => s.Curved && s.Right > sys.X0 && s.Left < sys.X1 + 2))
        {
            var left = shape.Points.MinBy(p => p.X);
            var right = shape.Points.MaxBy(p => p.X);
            var st = Nearest(sys.Staves, (left.Y + right.Y) / 2, left.X);
            if (st == null || st.Distance((left.Y + right.Y) / 2) > 4 * st.Space) continue;
            double s = st.Space;
            var chord = sys.Events.Where(e => !e.Rest && ReferenceEquals(e.Staff, st)
                                              && e.Heads.Any(h => h.G.Cx > left.X - 2.2 * s && h.G.Cx < left.X + 0.8 * s)
                                              && left.Y > e.Heads.Min(h => h.G.Y) - 1.6 * s && left.Y < e.Heads.Max(h => h.G.Y) + 1.6 * s)
                .OrderBy(e => e.Heads.Min(h => Math.Abs(h.G.Y - left.Y) + 0.3 * Math.Abs(h.G.Cx - left.X))).FirstOrDefault();
            if (chord == null) continue;
            if (!curvesByChord.TryGetValue(chord, out var list)) curvesByChord[chord] = list = new();
            list.Add((left.X, left.Y, right.X, right.Y));
        }
        foreach (var (chord, curves) in curvesByChord)
        {
            var st = chord.Staff;
            double s = st.Space;
            Head? Target(Head from, (double LX, double LY, double RX, double RY) cv) =>
                heads.Where(h => ReferenceEquals(staffOf[h], st) && h.Step == from.Step && h.G.X > from.G.Right - 0.5 && !h.TieStop
                                 && h.G.Cx > cv.RX - 1.2 * s && h.G.Cx < cv.RX + 2.2 * s)
                    .OrderBy(h => h.G.X).FirstOrDefault();
            bool ToNextSystem(Head from, (double LX, double LY, double RX, double RY) cv) =>
                cv.RX > sys.Bars[^1] - 2.5 * s && !heads.Any(h => ReferenceEquals(staffOf[h], st) && h.Step == from.Step && h.G.X > from.G.Right && h.G.X < cv.RX);
            var ordered = curves.OrderBy(cv => (cv.LY + cv.RY) / 2).ToList();
            var candidates = chord.Heads.Where(h => !h.TieStart && ordered.Any(cv => Target(h, cv) != null || ToNextSystem(h, cv))).OrderBy(h => h.G.Y).ToList();
            var pairs = new List<(Head From, (double LX, double LY, double RX, double RY) Curve)>();
            if (candidates.Count == ordered.Count)
                pairs.AddRange(candidates.Zip(ordered));
            else
            {
                var free = candidates.ToList();
                foreach (var cv in ordered)
                {
                    var h = free.OrderBy(h => Math.Abs(h.G.Y - cv.LY)).FirstOrDefault(h => Math.Abs(h.G.Y - cv.LY) < 1.6 * s);
                    if (h == null) continue;
                    free.Remove(h);
                    pairs.Add((h, cv));
                }
            }
            foreach (var (from, cv) in pairs)
            {
                if (Target(from, cv) is { } to) { from.TieStart = true; to.TieStop = true; to.TiedFrom = from; }
                else if (ToNextSystem(from, cv)) { from.TieStart = true; from.TieToNextSystem = true; }
            }
        }
    }
}