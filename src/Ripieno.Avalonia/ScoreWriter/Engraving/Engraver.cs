using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

using RenderOptions = Ripieno.ScoreWriter.Engraving.RenderOptions;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>Impaginazione: larghezze delle battute, sistemi, pagine. Il disegno e' negli altri file partial.</summary>
public sealed partial class Engraver
{
    sealed class MMetrics
    {
        public int Len;
        public List<int> Ticks = new();
        public double[] SegW = Array.Empty<double>();
        public double LeftPad, KeyChangeW, TimeChangeW, ClefChangeW, RepeatW, EndW;
        public double ChangesW => ClefChangeW + KeyChangeW + TimeChangeW;
        public Dictionary<(int S, int V, int I, int N), int> Acc = new();
        /// <summary>The accidentals of grace notes (staff, voice, event, grace, note): in the same count as the bar's notes.</summary>
        public Dictionary<(int S, int V, int I, int G, int N), int> GraceAcc = new();
        public double Natural => LeftPad + SegW.Sum() + RepeatW + EndW;
    }

    sealed class SysLayout
    {
        public int First, Last, Page;
        public double Indent, HeaderW, Y, Height, Stretch = 1;
        public bool ShowTime, ShowNames;
        /// <summary>The staff names written short («S.», «M.D.»): every system after the first.</summary>
        public bool ShortNames;
        public double[] Offsets = Array.Empty<double>();
        /// <summary>Per ogni rigo: distanza dalla linea superiore alla prima riga di testo cantato.</summary>
        public double[] LyricOffset = Array.Empty<double>();
        public double X0, ContentX, EndX;
    }

    readonly Score sc;
    readonly RenderOptions o;
    readonly double sp;
    readonly RenderResult res;
    readonly List<MMetrics> metrics = new();
    readonly Dictionary<(int M, int S, int V, int I), EvInfo> infos = new();

    static readonly Brush Ink = Brushes.Black;
    static readonly Brush SelBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x00));   // orange: no part has it
    static readonly Brush GhostBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
    static readonly Brush MarkBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x1C));
    static readonly Brush CursorBrush = new ImmutableSolidColorBrush(Color.FromArgb(0x80, 0x3C, 0x8C, 0xFF));
    readonly Pen staffPen, ledgerPen, stemPen, thinBar, thickBar;
    readonly Geometry blackHead, halfHead, wholeHead;


    Engraver(Score score, RenderOptions options)
    {
        sc = score; o = options; sp = options.Sp * Math.Clamp(score.StaffScale, 0.5, 1.5);
        res = new RenderResult { PageWidth = o.PageWidth, PageHeight = o.PageHeight, Sp = sp };
        staffPen = new Pen(Ink, 0.11 * sp);
        ledgerPen = new Pen(Ink, 0.16 * sp);
        stemPen = new Pen(Ink, StemW);
        thinBar = new Pen(Ink, 0.16 * sp);
        thickBar = new Pen(Ink, 0.5 * sp);
        blackHead = Glyphs.BlackHead(sp);
        halfHead = Glyphs.HalfHead(sp);
        wholeHead = Glyphs.WholeHead(sp);
    }

    double StemW => 0.12 * sp;

    public static RenderResult Render(Score score, RenderOptions options) => new Engraver(score, options).Run();

    RenderResult Run()
    {
        for (int m = 0; m < sc.Measures.Count; m++) metrics.Add(Measure(m));
        var systems = BreakSystems();
        allSystems = systems;
        foreach (var sy in systems) VerticalLayout(sy);
        Paginate(systems);
        int pages = systems.Count == 0 ? 1 : systems[^1].Page + 1;
        for (int p = 0; p < pages; p++)
        {
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                if (p == 0)
                {
                    DrawTitle(dc);
                    if (!string.IsNullOrWhiteSpace(sc.Rights))
                        Glyphs.DrawText(dc, Ink, Glyphs.Text(sc.Rights, Glyphs.TextFont, 9, italic: true), o.PageWidth / 2, o.PageHeight - o.MarginBottom / 2, HAlign.Center, VAlign.Center);
                }
                else Glyphs.DrawText(dc, Ink, Glyphs.Text((p + 1).ToString(), Glyphs.TextFont, 11), o.PageWidth / 2, o.PageHeight - o.MarginBottom / 2, HAlign.Center, VAlign.Center);
                foreach (var sy in systems.Where(s => s.Page == p)) DrawSystem(dc, sy);
            }
            res.Pages.Add(g);
        }
        DrawCurves();
        DrawSpans();
        DrawHyphens();
        return res;
    }

    // ---------- larghezze ----------

    double Space(int ticks) => sp * Math.Max(2.0, 1.2 + 0.9 * Math.Log2(ticks / 60.0));

    MMetrics Measure(int m)
    {
        var mm = new MMetrics { Len = sc.LengthOf(m) };
        var meas = sc.Measures[m];
        var set = new SortedSet<int>();
        var accCols = new Dictionary<int, int>();
        var accPs = new Dictionary<(int S, int T), List<int>>();
        var accLedger = new Dictionary<int, double>();   // an accidental beside a ledger line stands further left
        var breaths = new HashSet<int>();
        var dots = new Dictionary<int, int>();
        var seconds = new HashSet<int>();
        var graceW = new Dictionary<int, double>();
        for (int s = 0; s < sc.Staves.Count; s++)
        {
            ComputeAccidentals(m, s, mm);
            var sm = meas.Staves[s];
            for (int v = 0; v < StaffMeasure.VoiceCount; v++)
            {
                var evs = sm.Voice(v);
                var starts = VoiceOps.Starts(evs);
                for (int i = 0; i < evs.Count; i++)
                {
                    int t = starts[i];
                    if (t >= mm.Len) continue;
                    set.Add(t);
                    var e = evs[i];
                    // the accidentals of all voices at a moment share columns (packed as DrawEvent packs them)
                    int topD = TopAt(m, s, t);
                    for (int n = 0; n < e.Notes.Count; n++)
                        if (mm.Acc.ContainsKey((s, v, i, n)))
                        {
                            if (!accPs.TryGetValue((s, t), out var ps)) accPs[(s, t)] = ps = new();
                            ps.Add(topD - e.Notes[n].Pitch.Diatonic);
                            if (OffStaff(topD - e.Notes[n].Pitch.Diatonic)) accLedger[t] = LedgerReach;
                        }
                    if (e.Dots > 0) dots[t] = Math.Max(dots.GetValueOrDefault(t), e.Dots);
                    if (e.Breath) breaths.Add(t);
                    if (e.Graces.Count > 0) graceW[t] = Math.Max(graceW.GetValueOrDefault(t), GraceGroupWidth(e, mm, s, v, i));
                    var ds = e.Notes.Select(n => n.Pitch.Diatonic).OrderBy(d => d).ToList();
                    for (int j = 1; j < ds.Count; j++) if (ds[j] - ds[j - 1] == 1) seconds.Add(t);
                }
            }
        }
        foreach (var ((_, t), ps) in accPs)
        {
            var cols = new List<List<int>>();
            foreach (int p in ps.OrderBy(p => p))
            {
                int col = 0;
                while (col < cols.Count && cols[col].Any(q => Math.Abs(q - p) < 6)) col++;
                if (col == cols.Count) cols.Add(new List<int>());
                cols[col].Add(p);
            }
            accCols[t] = Math.Max(accCols.GetValueOrDefault(t), cols.Count);
        }
        var midClefTicks = meas.Staves.Where(sm => sm.MidClef != null && sm.MidClefTick < mm.Len).Select(sm => sm.MidClefTick).ToHashSet();
        set.UnionWith(midClefTicks);
        if (o.Cursor is EventRef c && c.Measure == m && c.Tick < mm.Len) set.Add(c.Tick);
        if (set.Count == 0) set.Add(0);
        mm.Ticks = set.ToList();
        mm.SegW = new double[mm.Ticks.Count];
        for (int i = 0; i < mm.Ticks.Count; i++)
        {
            int next = i + 1 < mm.Ticks.Count ? mm.Ticks[i + 1] : mm.Len;
            double w = Space(Math.Max(1, next - mm.Ticks[i]));
            if (i + 1 < mm.Ticks.Count) w += accCols.GetValueOrDefault(mm.Ticks[i + 1]) * 1.05 * sp + accLedger.GetValueOrDefault(mm.Ticks[i + 1]);
            w += dots.GetValueOrDefault(mm.Ticks[i]) * 0.55 * sp;
            if (seconds.Contains(mm.Ticks[i])) w += 1.0 * sp;
            if (breaths.Contains(mm.Ticks[i])) w += 2.2 * sp;   // room for the comma (moved on when a fermata stands over the note)
            mm.SegW[i] = w;
        }
        // The words need their room too (3 Dec 2026, user: «vi‿il» and «tuo‿a» written over each other): two syllables
        // next to each other stand apart by half of each plus a gap, the last one keeps clear of the bar line
        var half = new double[mm.Ticks.Count];
        for (int s = 0; s < sc.Staves.Count; s++)
            for (int v = 0; v < StaffMeasure.VoiceCount; v++)
            {
                var evs = meas.Staves[s].Voice(v);
                var starts = VoiceOps.Starts(evs);
                for (int i = 0; i < evs.Count; i++)
                {
                    if (evs[i].IsRest || evs[i].Lyrics.Count == 0 || mm.Ticks.IndexOf(starts[i]) is not (>= 0 and var at)) continue;
                    foreach (var syl in evs[i].Lyrics.Where(l => !string.IsNullOrWhiteSpace(l)))
                    {
                        bool hyphen = syl.EndsWith('-');
                        double w = Glyphs.Text(hyphen ? syl[..^1] : syl, Glyphs.TextFont, LyricSize).Bounds.Width;
                        half[at] = Math.Max(half[at], w / 2 + (hyphen ? 0.35 * sp : 0));
                    }
                }
            }
        for (int i = 0; i < mm.Ticks.Count; i++)
        {
            if (half[i] == 0) continue;
            int j = i + 1;
            while (j < mm.Ticks.Count && half[j] == 0) j++;
            double need = j < mm.Ticks.Count ? half[i] + half[j] + 0.45 * sp : half[i] + 0.3 * sp;
            double have = 0;
            for (int q = i; q < Math.Min(j, mm.Ticks.Count); q++) have += mm.SegW[q];
            if (have < need) mm.SegW[Math.Min(j, mm.Ticks.Count) - 1] += need - have;
        }
        mm.LeftPad = 1.1 * sp + accCols.GetValueOrDefault(mm.Ticks[0]) * 1.05 * sp + accLedger.GetValueOrDefault(mm.Ticks[0]);
        if (half[0] > 0) mm.LeftPad = Math.Max(mm.LeftPad, half[0] + 0.3 * sp);   // the first syllable keeps clear of the bar line too
        // chiavi a meta' battuta e abbellimenti occupano spazio prima della nota
        foreach (var (t, w) in midClefTicks.Select(t => (t, 2.6 * sp)).Concat(graceW.Select(kv => (kv.Key, kv.Value))))
        {
            int i = mm.Ticks.IndexOf(t);
            if (i > 0) mm.SegW[i - 1] += w;
            else mm.LeftPad += w;
        }
        if (m > 0 && meas.KeyFifths is int k && k != sc.KeyAt(m - 1))
            mm.KeyChangeW = (Math.Abs(k) + CancelCount(sc.KeyAt(m - 1), k)) * 1.0 * sp + 1.0 * sp;
        if (m > 0 && meas.Time != null) mm.TimeChangeW = 2.8 * sp;
        if (Enumerable.Range(0, sc.Staves.Count).Any(s => sc.ClefChangesAt(m, s))) mm.ClefChangeW = 2.6 * sp;
        if (meas.RepeatStart) mm.RepeatW = 1.6 * sp;
        else if (meas.DoubleBefore) mm.RepeatW = 1.0 * sp;
        mm.EndW = meas.Barline switch { BarlineType.Final or BarlineType.RepeatEnd => 1.0 * sp, BarlineType.Double => 0.5 * sp, _ => 0 };
        if (m == sc.Measures.Count - 1 && meas.Barline == BarlineType.Normal) mm.EndW = 1.0 * sp;
        return mm;
    }

    bool IsTiedIn(int m, int s, int v, int idx, int midi)
    {
        MusicEvent? prev = null;
        if (idx > 0) prev = sc.Measures[m].Staves[s].Voice(v)[idx - 1];
        else if (m > 0)
        {
            var pv = sc.Measures[m - 1].Staves[s].Voice(v);
            if (pv.Count == 0 && v > 0) pv = sc.Measures[m - 1].Staves[s].V1;
            if (pv.Count > 0) prev = pv[^1];
        }
        return prev != null && prev.Notes.Any(n => n.Tie && n.Pitch.Midi == midi);
    }

    /// <summary>
    /// The accidentals to print in a bar of a staff, all voices together. A note tied in from the bar before prints none
    /// and does not change the count: a later note of that name restates its sharp or flat (5 Dec 2026 audit, as Gould and
    /// MuseScore). Grace notes take part in the count before their main note.
    /// </summary>
    void ComputeAccidentals(int m, int s, MMetrics mm)
    {
        var acc = mm.Acc;
        int key = sc.KeyAt(m);
        var sm = sc.Measures[m].Staves[s];
        var items = new List<(int Start, int V, int I)>();
        for (int v = 0; v < StaffMeasure.VoiceCount; v++)
        {
            var starts = VoiceOps.Starts(sm.Voice(v));
            for (int i = 0; i < starts.Count; i++) items.Add((starts[i], v, i));
        }
        var state = new Dictionary<int, int>();
        foreach (var (start, v, i) in items.OrderBy(x => x.Start).ThenBy(x => x.V))
        {
            var e = sm.Voice(v)[i];
            for (int g = 0; g < e.Graces.Count; g++)
                for (int n = 0; n < e.Graces[g].Notes.Count; n++)
                {
                    var p = e.Graces[g].Notes[n].Pitch;
                    int cur = state.TryGetValue(p.Diatonic, out var a) ? a : Pitch.KeyAlter(key, p.Step);
                    if (p.Alter != cur) mm.GraceAcc[(s, v, i, g, n)] = p.Alter;
                    state[p.Diatonic] = p.Alter;
                }
            for (int n = 0; n < e.Notes.Count; n++)
            {
                var p = e.Notes[n].Pitch;
                int cur = state.TryGetValue(p.Diatonic, out var a) ? a : Pitch.KeyAlter(key, p.Step);
                if (IsTiedIn(m, s, v, i, p.Midi)) continue;
                if (p.Alter != cur) acc[(s, v, i, n)] = p.Alter;
                state[p.Diatonic] = p.Alter;
            }
        }
    }

    static int CancelCount(int prev, int next)
    {
        if (prev == 0) return 0;
        if (Math.Sign(prev) != Math.Sign(next)) return Math.Abs(prev);
        return Math.Max(0, Math.Abs(prev) - Math.Abs(next));
    }

    // ---------- sistemi ----------

    double ContentWidth => o.PageWidth - o.MarginLeft - o.MarginRight;

    /// <summary>The room left of the system for the staff names, written in full on the first system and short after it.</summary>
    double NamesIndent(bool shortNames)
    {
        double w = 0;
        for (int s = 0; s < sc.Staves.Count; s++)
            if (!string.IsNullOrEmpty(sc.Staves[s].Name))
                w = Math.Max(w, Glyphs.Text(StaffLabel(sc.Staves[s].Name, shortNames), Glyphs.TextFont, 12).Bounds.Width + NameGap(s));
        if (w == 0 && !string.IsNullOrEmpty(sc.PartName) && sc.Staves.Count > 0)
            w = Glyphs.Text(StaffLabel(sc.PartName, shortNames), Glyphs.TextFont, 12).Bounds.Width + NameGap(0);
        return w == 0 ? 0 : w + 0.2 * sp;
    }

    /// <summary>From the system's left line to the right end of a staff's name: past the brace or the choir's bracket.</summary>
    double NameGap(int s)
    {
        bool braced = sc.Staves[s].BraceWithNext || (s > 0 && sc.Staves[s - 1].BraceWithNext);
        return (braced ? 2.4 : InChoirBracket(s) ? 1.8 : 1.0) * sp;
    }

    static readonly Dictionary<string, string> ShortStaffNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [Score.Soprano] = "S.", [Score.Alto] = L.Pick("C.", "A."), [Score.Tenor] = "T.", [Score.Bass] = "B.",
        [Score.SopranoAlto] = L.Pick("S. C.", "S. A."), [Score.TenorBass] = "T. B.",
    };

    /// <summary>A staff's name as written: in full, or short on the systems after the first (as MuseScore's short names).</summary>
    static string StaffLabel(string name, bool shortName)
    {
        if (!shortName) return Score.ShownName(name);
        if (ShortStaffNames.TryGetValue(name.Trim(), out var abbr)) return abbr;
        string n = Score.ShownName(name).Trim();
        return n.Length > 5 && !n.Contains('.') ? n[..3] + "." : n;   // «Organo» -> «Org.»; «Canto», «M.D.», «Ped.» stay
    }

    /// <summary>A choir voice (Soprano … Tenore e Basso): not the single sung line «Canto».</summary>
    bool IsChoir(int s) => sc.IsSung(s) && !string.Equals(sc.Staves[s].Name.Trim(), Score.Voice, StringComparison.OrdinalIgnoreCase);

    /// <summary>A choir staff next to another choir staff: the voices of the choir are joined by a square bracket.</summary>
    bool InChoirBracket(int s) => IsChoir(s) && ((s > 0 && IsChoir(s - 1)) || (s + 1 < sc.Staves.Count && IsChoir(s + 1)));

    /// <summary>The accidentals of the key at the start of a system: the naturals cancelling the old key when it changes there, then the new key.</summary>
    int HeaderKeyCount(int m)
    {
        int k = sc.KeyAt(m);
        return Math.Abs(k) + (m > 0 ? CancelCount(sc.KeyAt(m - 1), k) : 0);
    }

    double HeaderWidth(int m, bool showTime)
    {
        int k = HeaderKeyCount(m);
        double w = 3.4 * sp + k * 1.0 * sp + (k != 0 ? 0.6 * sp : 0);
        if (showTime) w += 2.8 * sp;
        return w;
    }

    /// <summary>The clef change of the bar after <paramref name="m"/>, written small before <paramref name="m"/>'s bar line.</summary>
    double ClefBeforeBarW(int m) => m + 1 < sc.Measures.Count ? metrics[m + 1].ClefChangeW : 0;

    /// <summary>
    /// The courtesy key and time after the last bar line of a system when the next system starts with a change (Gould,
    /// MuseScore); the courtesy clef goes before the bar line (<see cref="ClefBeforeBarW"/>).
    /// </summary>
    double CourtesyAfterW(int m) => m + 1 < sc.Measures.Count ? metrics[m + 1].KeyChangeW + metrics[m + 1].TimeChangeW : 0;

    /// <summary>Everything a bar needs more when it ends a system: the courtesy clef, key and time.</summary>
    double CourtesyW(int m) => ClefBeforeBarW(m) + CourtesyAfterW(m);

    List<SysLayout> BreakSystems()
    {
        var list = new List<SysLayout>();
        int m = 0;
        double firstIndent = NamesIndent(false), laterIndent = NamesIndent(true);
        while (m < sc.Measures.Count)
        {
            var sy = new SysLayout { First = m, Indent = list.Count == 0 ? firstIndent : laterIndent, ShowNames = list.Count == 0 || laterIndent > 0, ShortNames = list.Count > 0 };
            sy.ShowTime = m == 0 || sc.Measures[m].Time != null;
            sy.HeaderW = HeaderWidth(m, sy.ShowTime);
            double avail = ContentWidth - sy.Indent - sy.HeaderW, used = 0;
            // The bars up to a line break written in the score stay on one line when a little squeezing is enough (3 Dec
            // 2026: the words' room pushed the last bar of a line alone onto a line of its own)
            int breakAt = sy.First;
            while (breakAt < sc.Measures.Count - 1 && !sc.Measures[breakAt].SystemBreak) breakAt++;
            double groupW = 0, groupSeg = 0;
            for (int g = sy.First; g <= breakAt; g++) { groupW += metrics[g].Natural + (g != sy.First ? metrics[g].ChangesW : 0); groupSeg += metrics[g].SegW.Sum(); }
            groupW += CourtesyW(breakAt);
            bool squeeze = sc.Measures[breakAt].SystemBreak && groupW > avail && groupW - avail <= 0.15 * groupSeg;
            while (m < sc.Measures.Count)
            {
                double w = metrics[m].Natural + (m != sy.First ? metrics[m].ChangesW : 0);
                if (m > sy.First && used + w + CourtesyW(m) > avail && !(squeeze && m <= breakAt)) break;
                used += w; m++;
                if (sc.Measures[m - 1].SystemBreak) break;
            }
            sy.Last = m - 1;
            used += CourtesyW(sy.Last);
            double segSum = 0;
            for (int i = sy.First; i <= sy.Last; i++) segSum += metrics[i].SegW.Sum();
            bool last = m >= sc.Measures.Count;
            double extra = avail - used;
            // The last line, and a short line ended by a break written in the score, are not spread over the whole width
            if ((last || sc.Measures[sy.Last].SystemBreak) && used < avail * 0.65) extra = 0;
            sy.Stretch = segSum > 0 ? Math.Max(0.5, 1 + extra / segSum) : 1;
            list.Add(sy);
        }
        return list;
    }

    void VerticalLayout(SysLayout sy)
    {
        int n = sc.Staves.Count;
        var above = new double[n];
        var below = new double[n];
        // how far the notes with their stems (and the words) really go, over and under each staff
        var reachUp = new double[n];
        var reachDown = new double[n];
        sy.LyricOffset = new double[n];
        for (int s = 0; s < n; s++)
        {
            int minP = 0, maxP = 8, verses = 0;
            bool text = false, dyn = false;
            double lowest = 4 * sp; // punto piu' basso disegnato (teste e gambi in giu'), dalla linea superiore
            for (int m = sy.First; m <= sy.Last; m++)
            {
                var sm = sc.Measures[m].Staves[s];
                bool two = sm.HasOtherVoices;
                for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                {
                    var evs = sm.Voice(v);
                    var starts = VoiceOps.Starts(evs);
                    for (int i = 0; i < evs.Count; i++)
                    {
                        var e = evs[i];
                        int top = TopAt(m, s, starts[i]);
                        foreach (var nt in e.Notes)
                        {
                            int p = top - nt.Pitch.Diatonic;
                            minP = Math.Min(minP, p); maxP = Math.Max(maxP, p);
                        }
                        if (e.Notes.Count > 0)
                        {
                            var ps = e.Notes.Select(nt => top - nt.Pitch.Diatonic).ToList();
                            bool stemDown = two ? !StaffMeasure.StemsUp(v) : (ps.Max() - 4) <= (4 - ps.Min());
                            double bottom = ps.Max() * sp / 2 + (stemDown && e.Type != DurationType.Whole ? 3.5 * sp : 0.6 * sp);
                            lowest = Math.Max(lowest, bottom);
                            reachUp[s] = Math.Max(reachUp[s], (!stemDown && e.Type != DurationType.Whole ? 3.5 * sp : 0.6 * sp) - ps.Min() * sp / 2);
                        }
                        text |= e.Text != null || e.Fermata || e.Trill || e.Ottava > 0 || e.Fingering != null || e.Pedal is PedalMark.RightToe or PedalMark.RightHeel;
                        dyn |= e.Dynamic != null || e.Wedge != WedgeType.None || e.WedgeStop || e.Ottava < 0 || e.Pedal is PedalMark.LeftToe or PedalMark.LeftHeel;
                        if (!e.IsRest) verses = Math.Max(verses, e.Lyrics.Count);
                    }
                }
            }
            above[s] = Math.Max(2.0 * sp, -minP * sp / 2 + 1.3 * sp) + (text ? 1.8 * sp : 0);
            below[s] = Math.Max(2.0 * sp, (maxP - 8) * sp / 2 + 1.3 * sp) + (dyn ? 2.4 * sp : 0);
            // il testo va sotto a teste, gambi e dinamiche
            sy.LyricOffset[s] = Math.Max(4 * sp + below[s] - 0.4 * sp, lowest + 0.8 * sp + (dyn ? 2.4 * sp : 0));
            if (verses > 0) below[s] = Math.Max(below[s], sy.LyricOffset[s] - 4 * sp) + verses * LyricLine + 0.6 * sp;
            reachDown[s] = verses > 0 ? below[s] : lowest - 4 * sp;
        }
        if (n > 0) above[0] += 1.0 * sp;
        if (n > 0 && sy.First == 0) above[0] += 2.4 * sp;   // the metronome mark over the first system
        if (n > 0 && Enumerable.Range(sy.First, sy.Last - sy.First + 1).Any(m => sc.Measures[m].Rehearsal != null)) above[0] += 2.6 * sp;
        if (n > 0 && Enumerable.Range(sy.First, sy.Last - sy.First + 1).Any(m => sc.Measures[m].Ending != null)) above[0] += 2.5 * sp;
        sy.Offsets = new double[n];
        double y = n > 0 ? above[0] : 0;
        for (int s = 0; s < n; s++)
        {
            sy.Offsets[s] = y;
            // (24 Dec 2026: alto stems down and tenor stems up ran into each other between the two staves of the organ)
            if (s + 1 < n) y += 4 * sp + Math.Max(5.5 * sp, Math.Max(below[s] + above[s + 1], reachDown[s] + reachUp[s + 1] + 0.6 * sp));
        }
        sy.Height = n > 0 ? y + 4 * sp + below[n - 1] : 4 * sp;
    }

    double TitleHeight()
    {
        double h = 0;
        if (!string.IsNullOrWhiteSpace(sc.Title)) h += 40;
        if (!string.IsNullOrWhiteSpace(sc.Subtitle)) h += 22;
        if (!string.IsNullOrWhiteSpace(sc.Composer)) h += 20;
        h += NoteLines().Length * NoteLineHeight + (NoteLines().Length > 0 ? 8 : 0);
        return h > 0 ? h + 14 : 0;
    }

    const double NoteLineHeight = 15;

    string[] NoteLines() => string.IsNullOrWhiteSpace(sc.Notes)
        ? Array.Empty<string>()
        : sc.Notes.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToArray();

    void Paginate(List<SysLayout> systems)
    {
        double bottom = o.PageHeight - o.MarginBottom;
        int page = 0;
        double y = o.MarginTop + TitleHeight();
        bool any = false;
        foreach (var sy in systems)
        {
            if (any && y + sy.Height > bottom) { page++; y = o.MarginTop; any = false; }
            sy.Page = page; sy.Y = y; any = true;
            y += sy.Height + 1.5 * sp;
        }
        // distribuisce lo spazio verticale avanzato sulle pagine piene
        foreach (var grp in systems.GroupBy(s => s.Page))
        {
            var ps = grp.ToList();
            if (ps.Count < 2 || grp.Key == systems[^1].Page) continue;
            double free = bottom - (ps[^1].Y + ps[^1].Height);
            double add = Math.Min(free / (ps.Count - 1), 3 * sp);
            for (int i = 1; i < ps.Count; i++) ps[i].Y += add * i;
        }
        foreach (var sy in systems)
        {
            sy.X0 = o.MarginLeft + sy.Indent;
            sy.ContentX = sy.X0 + sy.HeaderW;
            sy.EndX = o.PageWidth - o.MarginRight;
        }
    }

    void DrawTitle(DrawingContext dc)
    {
        double y = o.MarginTop, cx = o.PageWidth / 2;
        if (!string.IsNullOrWhiteSpace(sc.Title))
        {
            Glyphs.DrawText(dc, Ink, Glyphs.Text(sc.Title, Glyphs.TextFont, 26), cx, y, HAlign.Center, VAlign.Top);
            y += 40;
        }
        if (!string.IsNullOrWhiteSpace(sc.Subtitle))
        {
            Glyphs.DrawText(dc, Ink, Glyphs.Text(sc.Subtitle, Glyphs.TextFont, 15), cx, y, HAlign.Center, VAlign.Top);
            y += 22;
        }
        if (!string.IsNullOrWhiteSpace(sc.Composer))
        {
            Glyphs.DrawText(dc, Ink, Glyphs.Text(sc.Composer, Glyphs.TextFont, 13), o.PageWidth - o.MarginRight, y, HAlign.Right, VAlign.Top);
            y += 20;
        }
        var lines = NoteLines();
        if (lines.Length == 0) return;
        y += 4;
        foreach (var line in lines)
        {
            // "Titolo: testo" -> titolo in grassetto, il resto normale
            // disegnati dall'origine della riga (non dai bordi): grassetto e normale restano sulla stessa linea di base
            int colon = line.IndexOf(':');
            double x = o.MarginLeft;
            void At(Geometry g, double gx) { using (dc.PushTransform(Matrix.CreateTranslation(gx, y))) { dc.DrawGeometry(Ink, null, g); } }
            if (colon > 0 && colon < 30)
            {
                var head = Glyphs.Text(line[..(colon + 1)], Glyphs.TextFont, 11, bold: true);
                At(head, x);
                At(Glyphs.Text(line[(colon + 1)..].Trim(), Glyphs.TextFont, 11), x + head.Bounds.Right + 4);
            }
            else At(Glyphs.Text(line, Glyphs.TextFont, 11), x);
            y += NoteLineHeight;
        }
    }
}
