namespace Ripieno.Player.Engine.Score.Pdf;

public static partial class PdfScoreReader
{
    internal sealed class StaffGeom
    {
        public double Top, Space, X0, X1;
        public int Index;                 // on the page, top to bottom
        public PdfSystem? System;
        public double Bottom => Top + 4 * Space;
        public double Mid => Top + 2 * Space;
        /// <summary>Clefs by x: the diatonic step of the bottom line (treble E4 = 30, bass G2 = 18) and the clef's name.</summary>
        public List<(double X, int BottomStep, string Name)> Clefs = new();
        public List<(double X, int Fifths)> Keys = new();
        public List<(double X, int Beats, int BeatType)> Times = new();
        public string Label = "";

        public int BottomStepAt(double x)
        {
            var c = Clefs.LastOrDefault(c => c.X <= x + 0.5);
            return c.Name != null ? c.BottomStep : Clefs.Count > 0 ? Clefs[0].BottomStep : 30;
        }

        /// <summary>Distance of <paramref name="y"/> from the staff (0 inside it).</summary>
        public double Distance(double y) => y < Top ? Top - y : y > Bottom ? y - Bottom : 0;
    }

    internal sealed class PdfSystem
    {
        public int Page;
        public List<StaffGeom> Staves = new();
        public List<double> Bars = new();          // barline x, the system's end included
        public double X0, X1;
        public List<Ev> Events = new();
        public List<(Shape Shape, StaffGeom Staff)> Ties = new();
        public List<LyricRow> Lyrics = new();
        public int FirstMeasure;                   // global index of the first measure
        public List<List<StaffGeom>> Parts = new(); // staves of each instrument, top to bottom

        /// <summary>Local measure index of x, or -1 before the first measure.</summary>
        public int MeasureAt(double x)
        {
            for (int i = 0; i < Bars.Count; i++)
                if (x < Bars[i]) return i;
            return Bars.Count - 1;
        }
    }

    internal sealed class Head
    {
        public required Glyph G;
        public int Step, Alter;
        public int? Written;                      // the accidental drawn before it
        public bool TieStart, TieStop, TieToNextSystem;
        public Head? TiedFrom;
        public PdfNote? Note;
        public Ev Owner = null!;
    }

    internal sealed class Ev
    {
        public required StaffGeom Staff;
        public double X;                           // where MuseScore put its segment
        public List<Head> Heads = new();
        public Glyph? RestGlyph;
        public bool Rest => RestGlyph != null;
        public bool WholeRest;
        public int BaseTicks;                      // before dots and tuplets
        public string Type = "quarter";
        public int Dots;
        public List<double> DotXs = new();
        public int TupletActual, TupletNormal;
        public bool HasStem, StemUp;
        public Seg? Stem;
        public int Measure;                        // local to the system
        public int Onset, Voice = 1;
        public int Duration => (int)Math.Round(BaseTicks * (2 - Math.Pow(0.5, Dots)) * (TupletActual > 0 ? (double)TupletNormal / TupletActual : 1));
        public double Y => Rest ? RestGlyph!.Y : Heads.Average(h => h.G.Y);
        public SortedDictionary<int, (string Syllabic, string Text)> Lyrics = new();
    }

    internal sealed class LyricRow
    {
        public required StaffGeom Staff;
        public double Y;
        public int Verse;
        public bool Numbered;
        public List<(string Text, double X, double Right, bool HyphenAfter)> Syllables = new();
    }

    private static List<PdfSystem> ReadPage(PageContent c, int pageNumber, List<string> warnings, Dictionary<(int, int), bool> carry)
    {
        var staves = FindStaves(c);
        if (staves.Count == 0) return [];
        var systems = GroupSystems(c, staves, pageNumber);
        foreach (var s in systems) FindBarlines(c, s);
        PlaceSymbols(c, staves, warnings);
        foreach (var s in systems) BuildEvents(c, s, staves, warnings);
        ReadLyrics(c, staves, systems, carry);
        ReadLabels(c, systems);
        return systems.Where(s => s.Events.Count > 0).ToList();
    }

    // ------------------------------------------------------------------ staves and systems

    /// <summary>Five horizontal lines, equally spaced and over the same stretch: a staff. MuseScore draws them a measure at a time.</summary>
    internal static List<StaffGeom> FindStaves(PageContent c)
    {
        var rows = c.Lines.Where(l => l.Horizontal && l.Length >= 8)
            .GroupBy(l => Math.Round(l.Y1 * 4) / 4)
            .SelectMany(g => MergeSpans(g.Select(l => (l.Left, l.Right)).ToList()).Select(s => (Y: g.Average(l => l.Y1), s.Left, s.Right)))
            .Where(r => r.Right - r.Left >= 40)
            .OrderBy(r => r.Y).ToList();
        var used = new bool[rows.Count];
        var staves = new List<StaffGeom>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (used[i]) continue;
            var a = rows[i];
            int next = -1;
            for (int j = i + 1; j < rows.Count; j++)
                if (!used[j] && rows[j].Y - a.Y > 2.5 && Overlap(a, rows[j]) > 0.5) { next = j; break; }
            if (next < 0) continue;
            double space = rows[next].Y - a.Y;
            if (space > 14) continue;
            var members = new List<int> { i };
            for (int k = 1; k <= 4; k++)
            {
                // Each line a space below the one before: MuseScore rounds line positions, so the spaces differ by a tenth of a point
                double y = rows[members[^1]].Y + space;
                int m = Enumerable.Range(i + 1, rows.Count - i - 1).FirstOrDefault(j => !used[j] && Math.Abs(rows[j].Y - y) < space * 0.15 && Overlap(a, rows[j]) > 0.5, -1);
                if (m < 0) break;
                members.Add(m);
            }
            if (members.Count == 5) space = (rows[members[4]].Y - a.Y) / 4;
            if (members.Count < 5) continue;
            foreach (int m in members) used[m] = true;
            staves.Add(new StaffGeom
            {
                Top = a.Y, Space = space, X0 = members.Min(m => rows[m].Left), X1 = members.Max(m => rows[m].Right),
            });
        }
        staves = staves.OrderBy(s => s.Top).ThenBy(s => s.X0).ToList();
        for (int i = 0; i < staves.Count; i++) staves[i].Index = i;
        return staves;

        static double Overlap((double Y, double Left, double Right) a, (double Y, double Left, double Right) b)
        {
            double o = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
            return o / Math.Min(a.Right - a.Left, b.Right - b.Left);
        }
    }

    /// <summary>A brace: the SMuFL one, or Leland's taller alternates (U+F400…) used for organ and piano staves.</summary>
    private static bool IsBrace(int code) => code == 0xE000 || code is >= 0xF400 and <= 0xF4FF;

    private static List<(double Left, double Right)> MergeSpans(List<(double Left, double Right)> spans)
    {
        var merged = new List<(double Left, double Right)>();
        foreach (var s in spans.OrderBy(s => s.Left))
        {
            if (merged.Count > 0 && s.Left - merged[^1].Right < 3) merged[^1] = (merged[^1].Left, Math.Max(merged[^1].Right, s.Right));
            else merged.Add(s);
        }
        return merged;
    }

    /// <summary>
    /// Staves joined by a line at their left end (the system's opening barline) or by a brace or bracket are one system;
    /// failing that, staves that start and end at the same x and follow each other closely.
    /// </summary>
    internal static List<PdfSystem> GroupSystems(PageContent c, List<StaffGeom> staves, int page)
    {
        int n = staves.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        void Union(int a, int b) { parent[Find(a)] = Find(b); }
        foreach (var l in c.Lines.Where(l => l.Vertical))
        {
            var touched = staves.Where(s => Math.Abs(l.X1 - s.X0) < 2 && l.Top < s.Bottom + 0.5 && l.Bottom > s.Top - 0.5).ToList();
            for (int i = 1; i < touched.Count; i++) Union(touched[0].Index, touched[i].Index);
        }
        // A barline across two staves anywhere in the measure joins them too (piano/organ staves)
        foreach (var l in c.Lines.Where(l => l.Vertical && l.Length > 10))
        {
            var touched = staves.Where(s => l.X1 > s.X0 - 1 && l.X1 < s.X1 + 1 && l.Top < s.Bottom + 0.5 && l.Bottom > s.Top - 0.5).ToList();
            if (touched.Count > 1 && Math.Abs(l.Top - touched[0].Top) < 0.8 && Math.Abs(l.Bottom - touched[^1].Bottom) < 0.8)
                for (int i = 1; i < touched.Count; i++) Union(touched[0].Index, touched[i].Index);
        }
        // Braces and brackets: a tall glyph just left of the staves
        foreach (var g in c.Glyphs.Where(g => IsBrace(g.Code) || g.Code is 0xE002 or 0xE003 or 0xE004))
        {
            double height = g.Size;   // a brace glyph is scaled to the staves it joins: its baseline is at the bottom
            var touched = staves.Where(s => g.X < s.X0 && s.X0 - g.Right < 20 && s.Bottom <= g.Y + 1 && s.Top >= g.Y - height - 1).ToList();
            for (int i = 1; i < touched.Count; i++) Union(touched[0].Index, touched[i].Index);
        }
        var systems = staves.GroupBy(s => Find(s.Index)).Select(g => new PdfSystem
        {
            Page = page, Staves = g.OrderBy(s => s.Top).ToList(), X0 = g.Min(s => s.X0), X1 = g.Max(s => s.X1),
        }).OrderBy(s => s.Staves[0].Top).ToList();
        foreach (var s in systems)
            foreach (var st in s.Staves) st.System = s;
        // Parts: staves joined by a brace, or by barlines drawn through both (an organ or piano), are one instrument
        foreach (var s in systems)
        {
            var pp = s.Staves.ToDictionary(x => x, x => x);
            StaffGeom Root(StaffGeom x) => ReferenceEquals(pp[x], x) ? x : pp[x] = Root(pp[x]);
            foreach (var g in c.Glyphs.Where(g => IsBrace(g.Code)))
            {
                var touched = s.Staves.Where(st => g.X < st.X0 && st.X0 - g.Right < 20 && st.Bottom <= g.Y + 1 && st.Top >= g.Y - g.Size - 1).ToList();
                for (int i = 1; i < touched.Count; i++) pp[Root(touched[i])] = Root(touched[0]);
            }
            // A brace drawn as a shape (MuseScore does so when it is taller than the font's)
            foreach (var shape in c.Shapes.Where(sh => sh.Curved && sh.Right <= s.X0 + 1 && sh.Right > s.X0 - 20 && sh.Bottom - sh.Top > 30))
            {
                var touched = s.Staves.Where(st => st.Top >= shape.Top - 1.5 && st.Bottom <= shape.Bottom + 1.5).ToList();
                for (int i = 1; i < touched.Count; i++) pp[Root(touched[i])] = Root(touched[0]);
            }
            foreach (var l in c.Lines.Where(l => l.Vertical && l.X1 > s.X0 + 4))
            {
                var touched = s.Staves.Where(st => l.Top < st.Bottom + 0.5 && l.Bottom > st.Top - 0.5).ToList();
                if (touched.Count > 1 && Math.Abs(l.Top - touched[0].Top) < 0.8 && Math.Abs(l.Bottom - touched[^1].Bottom) < 0.8)
                    for (int i = 1; i < touched.Count; i++) pp[Root(touched[i])] = Root(touched[0]);
            }
            s.Parts = s.Staves.GroupBy(Root).Select(g => g.OrderBy(x => x.Top).ToList()).OrderBy(g => g[0].Top).ToList();
        }
        return systems;
    }

    /// <summary>Barlines: vertical lines from the top line of a staff to the bottom line of it (or of a staff below it).</summary>
    internal static void FindBarlines(PageContent c, PdfSystem system)
    {
        var xs = new List<double>();
        foreach (var l in c.Lines.Where(l => l.Vertical && l.X1 > system.X0 + 4 && l.X1 < system.X1 + 2))
        {
            bool fromTop = system.Staves.Any(s => Math.Abs(l.Top - s.Top) < 0.6);
            bool toBottom = system.Staves.Any(s => Math.Abs(l.Bottom - s.Bottom) < 0.6);
            if (fromTop && toBottom) xs.Add(l.X1);
        }
        // Thick and thin lines of a double, final or repeat barline are one barline
        var bars = new List<double>();
        foreach (double x in xs.OrderBy(x => x))
            if (bars.Count == 0 || x - bars[^1] > 6) bars.Add(x); else bars[^1] = x;
        if (bars.Count == 0 || system.X1 - bars[^1] > 6) bars.Add(system.X1);
        system.Bars = bars;
    }
}
