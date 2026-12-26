using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>Disegno di note, pause, gambi, code, travature, terzine.</summary>
public sealed partial class Engraver
{
    sealed class EvInfo
    {
        public EventRef Ref;
        public int Index;
        public MusicEvent Ev = null!;
        public SysLayout Sys = null!;
        public double X, HeadW, StemX, StemEnd, StaffTop, Top, Bottom, MeasureContentX;
        public bool StemUp, Beamed, Two, FullRest;
        public int TopD;
        public int[] P = Array.Empty<int>();
        public double[] Y = Array.Empty<double>();
        public double[] Cx = Array.Empty<double>();
        public bool HasStem => !Ev.IsRest && Ev.Type != DurationType.Whole;
        public double CenterX => Cx.Length > 0 ? Cx.Average() : X + HeadW / 2;
        /// <summary>Put a head to the right because another voice has a note a second below it (stems apart).</summary>
        public bool SecondShift;
        /// <summary>The left edge of the leftmost head of this moment of the staff (all voices): the accidentals stand left of it.</summary>
        public double AccLeft;
        public Dictionary<(int V, int I, int N), int> AccCol = new();
    }

    sealed class BeamGroup
    {
        public List<EvInfo> Items = new();
        public double B, Slope, X1;
        public double YAt(double x) => B + Slope * (x - X1);
    }

    void DrawStaffMeasure(DrawingContext dc, SysLayout sy, int m, int s, double top, MMetrics mm, double[] xs, double contentX, double endX)
    {
        var sm = sc.Measures[m].Staves[s];
        bool two = sm.HasOtherVoices;
        var ts = sc.TimeAt(m);
        if (sm.MidClef is ClefType mid && sm.MidClefTick < mm.Len)
        {
            double cx = XAt(mm, xs, sm.MidClefTick);
            bool acc = mm.Acc.Keys.Any(k => k.S == s && VoiceOps.Starts(sm.Voice(k.V)).ElementAtOrDefault(k.I) == sm.MidClefTick);
            DrawClef(dc, mid, cx - 2.4 * sp - (acc ? 1.05 * sp : 0), top, 0.75);
        }
        var upRight = two ? SecondsBetweenVoices(sm) : [];
        var accCol = AccidentalColumns(sm, s, m, mm, two);
        for (int v = 0; v < (two ? StaffMeasure.VoiceCount : 1); v++)
        {
            var evs = sm.Voice(v);
            if (evs.Count == 0) continue;
            var starts = VoiceOps.Starts(evs);
            var list = new List<EvInfo>();
            for (int i = 0; i < evs.Count; i++)
            {
                var e = evs[i];
                var info = new EvInfo
                {
                    Ref = new EventRef(m, s, v, starts[i]), Index = i, Ev = e, Sys = sy, StaffTop = top, Two = two,
                    X = XAt(mm, xs, starts[i]), MeasureContentX = contentX,
                    HeadW = (e.Type == DurationType.Whole ? wholeHead : blackHead).Bounds.Width,
                };
                if (e.IsRest && (e.IsMeasureRest || (evs.Count == 1 && e.Ticks == mm.Len)))
                {
                    info.X = (contentX + endX) / 2 - 0.6 * sp;
                    info.FullRest = true;
                }
                int topD = TopAt(m, s, starts[i]);
                info.TopD = topD;
                info.P = e.Notes.Select(nt => topD - nt.Pitch.Diatonic).ToArray();
                info.Y = info.P.Select(p => top + p * sp / 2).ToArray();
                if (info.P.Length > 0)
                    info.StemUp = two ? StaffMeasure.StemsUp(v) : (info.P.Max() - 4) > (4 - info.P.Min());
                if (upRight.Contains((v, starts[i]))) { info.X += info.HeadW; info.SecondShift = true; }
                info.AccLeft = XAt(mm, xs, starts[i]) + accCol.Left.GetValueOrDefault(starts[i], 0);
                info.AccCol = accCol.Col;
                infos[(m, s, v, i)] = info;
                list.Add(info);
            }
            var groups = BeamGroups(evs, starts, sc.MeterOf(m), list);
            foreach (var g in groups)
            {
                bool up = two ? StaffMeasure.StemsUp(v) : g.Items.SelectMany(i => i.P).Max() - 4 > 4 - g.Items.SelectMany(i => i.P).Min();
                foreach (var it in g.Items) { it.StemUp = up; it.Beamed = true; }
            }
            if (v > 0) SideBySide(list, m, s, v);
            foreach (var info in list) LayoutNotes(info);
            foreach (var g in groups) BeamLine(g, top);
            foreach (var info in list) DrawEvent(dc, info, mm);
            foreach (var g in groups) DrawBeams(dc, g);
            DrawTuplets(dc, evs, list, groups);
            // segni e testi per ultimi, cosi' evitano travi e numeri delle terzine
            foreach (var info in list.Where(i => !(i.Ev.IsRest && i.Ev.Invisible))) DrawMarks(dc, info, list);
            foreach (var info in list) DrawLyrics(dc, info);
        }
    }

    /// <summary>
    /// Notes beamed by beat (5 Dec 2026 audit, as MuseScore's groups): in 4/4 a half bar of eighths only is one group of four,
    /// in 2/2 a half note's worth of eighths but sixteenths by quarter, in 6/8 by dotted quarter; a pickup bar counts its beats
    /// from where it sits in a full bar.
    /// </summary>
    List<BeamGroup> BeamGroups(List<MusicEvent> evs, List<int> starts, Meter meter, List<EvInfo> list)
    {
        var ts = meter.Time;
        int unit = ts.BeatType == 8 && ts.Beats % 3 == 0 ? 720 : ts.BeatType == 2 ? 960 : 1920 / ts.BeatType;
        int Span(int i) => evs[i].Ticks;
        bool Short(int i) => Dur.Beams(evs[i].Type) >= 2 || evs[i].Tuplet != null;
        int UnitAt(int i)
        {
            int pos = starts[i] + meter.Offset;
            if (ts.BeatType == 2 && Enumerable.Range(0, evs.Count).Any(j => (starts[j] + meter.Offset) / 960 == pos / 960 && Short(j))) return 480;
            if (ts.Beats == 4 && ts.BeatType == 4)
            {
                // a half bar made of eighths only (no rests, no shorter values) is beamed as one group of four
                var half = Enumerable.Range(0, evs.Count).Where(j => (starts[j] + meter.Offset) / 960 == pos / 960).ToList();
                if (half.Sum(Span) == 960 && half.All(j => !evs[j].IsRest && evs[j].Type == DurationType.Eighth && evs[j].Dots == 0 && evs[j].Tuplet == null))
                    return 960;
            }
            return unit;
        }
        var res = new List<BeamGroup>();
        BeamGroup? cur = null;
        int curBeat = -1;
        for (int i = 0; i < evs.Count; i++)
        {
            var e = evs[i];
            bool beamable = !e.IsRest && Dur.Beams(e.Type) > 0 && e.FixedTicks == null;
            int u = UnitAt(i);
            int beat = (starts[i] + meter.Offset) / u * 1000 + u / 10;
            if (beamable && cur != null && beat == curBeat) { cur.Items.Add(list[i]); continue; }
            if (cur is { Items.Count: >= 2 }) res.Add(cur);
            cur = beamable ? new BeamGroup { Items = { list[i] } } : null;
            curBeat = beat;
        }
        if (cur is { Items.Count: >= 2 }) res.Add(cur);
        return res;
    }

    /// <summary>
    /// Two voices with notes at the same moment whose heads would touch (the same line or space, or a second apart) have the
    /// lower voice's note put beside the other, not on it (1 Dec 2026, user: a quarter on an eighth must not overlap). The
    /// same note of the same value in both voices stays one head.
    /// </summary>
    /// <summary>
    /// Moments where a stem-up voice has a note a second above a note of a stem-down voice: the stem-up note goes to the
    /// right, so the two stems stand apart (5 Dec 2026 audit, Gould and MuseScore). Unisons are left to <see cref="SideBySide"/>.
    /// </summary>
    HashSet<(int V, int Tick)> SecondsBetweenVoices(StaffMeasure sm)
    {
        var res = new HashSet<(int, int)>();
        var notes = new List<(int V, int Tick, int[] D)>();
        for (int v = 0; v < StaffMeasure.VoiceCount; v++)
        {
            var evs = sm.Voice(v);
            var starts = VoiceOps.Starts(evs);
            for (int i = 0; i < evs.Count; i++)
                if (!evs[i].IsRest) notes.Add((v, starts[i], evs[i].Notes.Select(n => n.Pitch.Diatonic).ToArray()));
        }
        foreach (var up in notes.Where(n => StaffMeasure.StemsUp(n.V)))
            foreach (var down in notes.Where(n => !StaffMeasure.StemsUp(n.V) && n.Tick == up.Tick))
                if (up.D.Any(a => down.D.Contains(a - 1)) && !up.D.Any(a => down.D.Contains(a)))
                    res.Add((up.V, up.Tick));
        return res;
    }

    /// <summary>
    /// The columns of the accidentals of every voice at each moment of a bar's staff, packed together left of the leftmost
    /// head (5 Dec 2026 audit: a soprano F♯ and a contralto C♯ shared one column and covered each other).
    /// </summary>
    (Dictionary<int, double> Left, Dictionary<(int V, int I, int N), int> Col) AccidentalColumns(StaffMeasure sm, int s, int m, MMetrics mm, bool two)
    {
        var left = new Dictionary<int, double>();
        var col = new Dictionary<(int, int, int), int>();
        var byTick = new Dictionary<int, List<(int V, int I, int N, int P)>>();
        double hw = blackHead.Bounds.Width;
        for (int v = 0; v < (two ? StaffMeasure.VoiceCount : 1); v++)
        {
            var evs = sm.Voice(v);
            var starts = VoiceOps.Starts(evs);
            for (int i = 0; i < evs.Count; i++)
            {
                var e = evs[i];
                int topD = TopAt(m, s, starts[i]);
                var ds = e.Notes.Select(n => n.Pitch.Diatonic).OrderBy(d => d).ToList();
                bool seconds = ds.Zip(ds.Skip(1)).Any(z => z.Second - z.First == 1);
                var ps = e.Notes.Select(n => topD - n.Pitch.Diatonic).ToArray();
                bool down = two ? !StaffMeasure.StemsUp(v) : ps.Length > 0 && (ps.Max() - 4) <= (4 - ps.Min());
                // a chord with a second and the stem down has heads to the left of the stem
                if (!e.IsRest && seconds && down) left[starts[i]] = Math.Min(left.GetValueOrDefault(starts[i], double.MaxValue), -hw);
                else if (!e.IsRest) left[starts[i]] = Math.Min(left.GetValueOrDefault(starts[i], double.MaxValue), 0);
                for (int n = 0; n < e.Notes.Count; n++)
                    if (mm.Acc.ContainsKey((s, v, i, n)))
                    {
                        if (!byTick.TryGetValue(starts[i], out var l)) byTick[starts[i]] = l = new();
                        l.Add((v, i, n, ps[n]));
                    }
            }
        }
        foreach (var (tick, accs) in byTick)
        {
            var cols = new List<List<int>>();
            foreach (var a in accs.OrderBy(a => a.P))
            {
                int c = 0;
                while (c < cols.Count && cols[c].Any(q => Math.Abs(q - a.P) < 6)) c++;
                if (c == cols.Count) cols.Add(new List<int>());
                cols[c].Add(a.P);
                col[(a.V, a.I, a.N)] = c;
            }
        }
        return (left, col);
    }

    void SideBySide(List<EvInfo> list, int m, int s, int v)
    {
        var prior = infos.Where(kv => kv.Key.M == m && kv.Key.S == s && kv.Key.V < v && !kv.Value.Ev.IsRest).Select(kv => kv.Value).ToList();
        if (prior.Count == 0) return;
        foreach (var info in list)
        {
            if (info.Ev.IsRest) continue;
            foreach (var other in prior.Where(o => o.Ref.Tick == info.Ref.Tick))
            {
                bool same = other.Ev.Type == info.Ev.Type && other.Ev.Dots == info.Ev.Dots && other.P.Length == info.P.Length && other.P.OrderBy(p => p).SequenceEqual(info.P.OrderBy(p => p));
                if (same || info.SecondShift || other.SecondShift) continue;
                bool touch = other.P.Any(p1 => info.P.Any(p2 => Math.Abs(p1 - p2) <= 1));
                if (!touch) continue;
                info.X = Math.Max(info.X, other.X + other.HeadW);
                break;
            }
        }
    }

    void LayoutNotes(EvInfo info)
    {
        double top = info.StaffTop, hw = info.HeadW, mid = top + 2 * sp;
        if (info.Ev.IsRest) return;
        int n = info.P.Length;
        var order = Enumerable.Range(0, n).OrderBy(k => info.StemUp ? -info.P[k] : info.P[k]).ToList();
        var disp = new bool[n];
        int? prevP = null;
        bool prevDisp = false;
        foreach (var k in order)
        {
            if (prevP is int pp && Math.Abs(info.P[k] - pp) == 1 && !prevDisp) disp[k] = true;
            prevP = info.P[k]; prevDisp = disp[k];
        }
        double cx = info.X + hw / 2;
        info.Cx = Enumerable.Range(0, n).Select(k => !disp[k] ? cx : info.StemUp ? cx + hw - StemW : cx - hw + StemW).ToArray();
        info.StemX = info.StemUp ? info.X + hw - StemW / 2 : info.X + StemW / 2;
        int beams = Dur.Beams(info.Ev.Type);
        double extra = !info.Beamed && beams > 1 ? (beams - 1) * 0.75 * sp : 0;
        if (info.StemUp)
        {
            info.StemEnd = Math.Min(info.Y.Min() - 3.5 * sp, mid) - extra;
        }
        else
        {
            info.StemEnd = Math.Max(info.Y.Max() + 3.5 * sp, mid) + extra;
        }
        UpdateBounds(info);
    }

    void UpdateBounds(EvInfo info)
    {
        if (info.Ev.IsRest) return;
        info.Top = info.Y.Min() - 0.5 * sp;
        info.Bottom = info.Y.Max() + 0.5 * sp;
        if (info.HasStem)
        {
            if (info.StemUp) info.Top = Math.Min(info.Top, info.StemEnd);
            else info.Bottom = Math.Max(info.Bottom, info.StemEnd);
        }
    }

    void BeamLine(BeamGroup g, double top)
    {
        var a = g.Items[0];
        var z = g.Items[^1];
        bool up = a.StemUp;
        double mid = top + 2 * sp;
        int maxBeams = g.Items.Max(i => Dur.Beams(i.Ev.Type));
        double minLen = 3.0 * sp + (maxBeams - 1) * 0.75 * sp;
        double x1 = a.StemX, x2 = z.StemX;
        double Ideal(EvInfo i) => up ? i.Y.Min() - 3.5 * sp : i.Y.Max() + 3.5 * sp;
        double dy = Ideal(z) - Ideal(a);
        double limit = Math.Min(1.0 * sp, Math.Max(0, x2 - x1) * 0.2);
        dy = Math.Clamp(dy, -limit, limit);
        if (g.Items.Count >= 3)
        {
            var inner = g.Items.Skip(1).Take(g.Items.Count - 2).ToList();
            if (up && inner.Min(i => i.Y.Min()) < Math.Min(a.Y.Min(), z.Y.Min())) dy = 0;
            if (!up && inner.Max(i => i.Y.Max()) > Math.Max(a.Y.Max(), z.Y.Max())) dy = 0;
        }
        double slope = x2 > x1 ? dy / (x2 - x1) : 0;
        double b = up ? double.MaxValue : double.MinValue;
        foreach (var i in g.Items)
        {
            double off = slope * (i.StemX - x1);
            if (up) b = Math.Min(b, Math.Min(i.Y.Min() - minLen, mid) - off);
            else b = Math.Max(b, Math.Max(i.Y.Max() + minLen, mid) - off);
        }
        g.B = b; g.Slope = slope; g.X1 = x1;
        foreach (var i in g.Items) { i.StemEnd = g.YAt(i.StemX); UpdateBounds(i); }
    }

    bool IsSelected(EventRef r) => o.Selection?.Contains(r) == true;

    /// <summary>The colour of the part (staff and voice) in the editor; black when the page gives none (printing, export).</summary>
    Brush PartInk(EventRef r) => o.PartBrush?.Invoke(r.Staff, r.Voice) is Brush b ? b : Ink;

    Brush NoteBrush(EvInfo info, int k)
    {
        if (!IsSelected(info.Ref)) return PartInk(info.Ref);
        if (o.SingleSelected == info.Ref && o.SelectedNote >= 0) return o.SelectedNote == k ? SelBrush : PartInk(info.Ref);
        return SelBrush;
    }

    /// <summary>How far a ledger line goes past the head, on each side.</summary>
    double LedgerReach => 0.35 * sp;

    /// <summary>A note at this place (0 = top line, 8 = bottom line) has ledger lines.</summary>
    static bool OffStaff(int p) => p <= -2 || p >= 10;

    void DrawEvent(DrawingContext dc, EvInfo info, MMetrics mm)
    {
        var e = info.Ev;
        double top = info.StaffTop, hw = info.HeadW;
        var brush = IsSelected(info.Ref) ? SelBrush : PartInk(info.Ref);
        if (e.IsRest && e.Invisible)
        {
            info.Top = info.Bottom = top + 2 * sp;
            if (o.ShowInvisible) DrawRest(dc, info, IsSelected(info.Ref) ? SelBrush : GhostBrush);
            info.Top = info.Bottom = top + 2 * sp;
            return;
        }
        if (e.IsRest) { DrawRest(dc, info, brush); return; }

        for (int k = 0; k < info.P.Length; k++)
        {
            int p = info.P[k];
            double l = info.Cx[k] - hw / 2 - LedgerReach, r = info.Cx[k] + hw / 2 + LedgerReach;
            for (int q = -2; q >= p; q -= 2) dc.DrawLine(ledgerPen, new Point(l, top + q * sp / 2), new Point(r, top + q * sp / 2));
            for (int q = 10; q <= p; q += 2) dc.DrawLine(ledgerPen, new Point(l, top + q * sp / 2), new Point(r, top + q * sp / 2));
        }

        DrawGraces(dc, info, mm, info.TopD);
        var head = e.Type switch { DurationType.Whole => wholeHead, DurationType.Half => halfHead, _ => blackHead };
        for (int k = 0; k < info.P.Length; k++)
        {
            using (dc.PushTransform(Matrix.CreateTranslation(info.Cx[k], info.Y[k]))) {
            dc.DrawGeometry(NoteBrush(info, k), null, head);
            }
            res.Hits.Add(new HitItem
            {
                Page = info.Sys.Page, Ref = info.Ref, NoteIndex = k,
                Rect = new Rect(info.Cx[k] - hw / 2 - 0.1 * sp, info.Y[k] - 0.55 * sp, hw + 0.2 * sp, 1.1 * sp),
            });
        }

        // the accidentals of every voice at this moment share columns, left of the leftmost head of the moment
        double left = info.AccLeft, clear = info.P.Any(OffStaff) ? LedgerReach + 0.2 * sp : 0.2 * sp;   // never on the ledger line of its note
        for (int k = 0; k < info.P.Length; k++)
        {
            if (!mm.Acc.TryGetValue((info.Ref.Staff, info.Ref.Voice, info.Index, k), out int alter)) continue;
            int c = info.AccCol.GetValueOrDefault((info.Ref.Voice, info.Index, k));
            DrawAccidental(dc, NoteBrush(info, k), alter, Math.Min(left, info.Cx.Min() - hw / 2) - clear - c * 1.05 * sp, info.Y[k]);
        }

        if (e.Dots > 0)
        {
            double dx = info.Cx.Max() + hw / 2 + 0.4 * sp;
            // one dot per note: two notes a second apart would put theirs in the same space, so the lower one goes a space down
            var used = new HashSet<int>();
            foreach (var p in info.P.Distinct().OrderBy(p => p))
            {
                int dp = ((p % 2) + 2) % 2 == 0 ? (info.Two && !StaffMeasure.StemsUp(info.Ref.Voice) ? p + 1 : p - 1) : p;
                while (!used.Add(dp)) dp += 2;
                for (int d = 0; d < e.Dots; d++)
                    dc.DrawEllipse(brush, null, new Point(dx + d * 0.5 * sp, top + dp * sp / 2), 0.2 * sp, 0.2 * sp);
            }
        }

        if (info.HasStem)
        {
            double from = info.StemUp ? info.Y.Max() - 0.15 * sp : info.Y.Min() + 0.15 * sp;
            dc.DrawLine(IsSelected(info.Ref) ? new Pen(SelBrush, StemW) : stemPen, new Point(info.StemX, from), new Point(info.StemX, info.StemEnd));
            int beams = Dur.Beams(e.Type);
            if (!info.Beamed && beams > 0)
            {
                var flag = Glyphs.Flag(sp, info.StemUp);
                for (int f = 0; f < beams; f++)
                {
                    double fy = info.StemEnd + (info.StemUp ? f * 0.75 * sp : -f * 0.75 * sp);
                    using (dc.PushTransform(Matrix.CreateTranslation(info.StemX - StemW / 2, fy))) {
                    dc.DrawGeometry(brush, null, flag);
                    }
                }
            }
        }
    }

    void DrawRest(DrawingContext dc, EvInfo info, Brush brush)
    {
        var e = info.Ev;
        double top = info.StaffTop, x = info.X;
        double voff = info.Two ? (StaffMeasure.StemsUp(info.Ref.Voice) ? -2 * sp : 2 * sp) : 0;
        Rect r;
        bool full = info.FullRest;
        var type = full ? DurationType.Whole : e.Type;
        switch (type)
        {
            case DurationType.Whole:
                r = new Rect(x, top + sp + voff, 1.2 * sp, 0.5 * sp);
                dc.DrawRectangle(brush, null, r);
                break;
            case DurationType.Half:
                r = new Rect(x, top + 1.5 * sp + voff, 1.2 * sp, 0.5 * sp);
                dc.DrawRectangle(brush, null, r);
                break;
            case DurationType.Quarter:
                r = Glyphs.Draw(dc, brush, Glyphs.Symbol(Glyphs.RestQuarter), 2.8 * sp, x, top + 2 * sp + voff, HAlign.Left, VAlign.Center);
                break;
            case DurationType.Eighth:
                r = Glyphs.Draw(dc, brush, Glyphs.Symbol(Glyphs.RestEighth), 1.9 * sp, x, top + 2 * sp + voff, HAlign.Left, VAlign.Center);
                break;
            case DurationType.Sixteenth:
                r = Glyphs.Draw(dc, brush, Glyphs.Symbol(Glyphs.RestSixteenth), 2.8 * sp, x, top + 2.4 * sp + voff, HAlign.Left, VAlign.Center);
                break;
            default:
                r = Glyphs.Draw(dc, brush, Glyphs.Symbol(Glyphs.RestThirtySecond), 3.6 * sp, x, top + 2.4 * sp + voff, HAlign.Left, VAlign.Center);
                break;
        }
        if (!full)
            for (int d = 0; d < e.Dots; d++)
                dc.DrawEllipse(brush, null, new Point(r.Right + 0.4 * sp + d * 0.5 * sp, top + 1.5 * sp + voff), 0.2 * sp, 0.2 * sp);
        info.Top = r.Top; info.Bottom = r.Bottom;
        var hit = r.Inflate(0.3 * sp);
        res.Hits.Add(new HitItem { Page = info.Sys.Page, Ref = info.Ref, NoteIndex = -1, Rect = hit });
    }

    void DrawArticulations(DrawingContext dc, EvInfo info)
    {
        var e = info.Ev;
        if (e.IsRest || (!e.Staccato && !e.Accent)) return;
        // lato della testa, salvo con due voci (lato del gambo)
        bool above = info.Two ? StaffMeasure.StemsUp(info.Ref.Voice) : !info.StemUp || !info.HasStem;
        double cx = info.X + info.HeadW / 2;
        double y;
        if (info.Two) y = above ? Math.Min(info.Top, info.Y.Min() - 0.5 * sp) - 0.6 * sp : Math.Max(info.Bottom, info.Y.Max() + 0.5 * sp) + 0.6 * sp;
        else y = above ? info.Y.Min() - 1.0 * sp : info.Y.Max() + 1.0 * sp;
        var brush = IsSelected(info.Ref) ? SelBrush : PartInk(info.Ref);
        if (e.Staccato)
        {
            // il punto non deve cadere su una linea del rigo
            double rel = (y - info.StaffTop) / (sp / 2);
            int p = (int)Math.Round(rel);
            if (p >= 0 && p <= 8 && p % 2 == 0) p += above ? -1 : 1;
            if (p >= -1 && p <= 9) y = info.StaffTop + p * sp / 2;
            dc.DrawEllipse(brush, null, new Point(cx, y), 0.2 * sp, 0.2 * sp);
            y += above ? -0.9 * sp : 0.9 * sp;
        }
        if (e.Accent)
        {
            double w = 0.75 * sp, h = 0.35 * sp;
            var pen = new Pen(brush, 0.16 * sp);
            dc.DrawLine(pen, new Point(cx - w, y - h), new Point(cx + w, y));
            dc.DrawLine(pen, new Point(cx + w, y), new Point(cx - w, y + h));
            y += above ? -1.0 * sp : 1.0 * sp;
        }
        if (above) info.Top = Math.Min(info.Top, y);
        else info.Bottom = Math.Max(info.Bottom, y);
    }

    /// <summary>Corona, trillo, testo sopra e dinamica sotto; <paramref name="neighbors"/> sono le note che il testo non deve coprire.</summary>
    void DrawMarks(DrawingContext dc, EvInfo info, IReadOnlyList<EvInfo> neighbors)
    {
        DrawArticulations(dc, info);
        DrawFingeringAndPedal(dc, info);
        var e = info.Ev;
        double top = info.StaffTop, cx = info.CenterX;
        double aboveY = Math.Min(top - 0.8 * sp, info.Top - 0.5 * sp);
        // the lower voice of two (stems down) has its fermata and trill under the staff, the fermata upside down (Gould)
        bool below = info.Two && !StaffMeasure.StemsUp(info.Ref.Voice);
        double belowY = Math.Max(top + 4.8 * sp, info.Bottom + 0.5 * sp);
        if (below && e.Fermata)
        {
            var r = Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.FermataBelow), 1.5 * sp, cx, belowY, HAlign.Center, VAlign.Top);
            belowY = r.Bottom + 0.3 * sp;
        }
        if (below && e.Trill)
        {
            var r = Glyphs.DrawText(dc, Ink, Glyphs.Text("tr", Glyphs.TextFont, 14, bold: true, italic: true), cx, belowY, HAlign.Center, VAlign.Top);
            belowY = r.Bottom + 0.3 * sp;
        }
        if (below) info.Bottom = Math.Max(info.Bottom, belowY - 0.5 * sp);
        if (e.Breath && !e.IsRest)
        {
            // the comma just over the top line, after the note (as MuseScore: the head is on its left, so a high note does not
            // lift it); clear of a fermata over the same note (5 Dec 2026: they were drawn one on the other)
            double bx = info.X + info.HeadW + 0.9 * sp + (info.Ev.Dots > 0 ? 0.6 * sp : 0) + (e.Fermata && !below ? 1.2 * sp : 0);
            Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.BreathMark), 1.4 * sp, bx, top - 0.3 * sp, HAlign.Center, VAlign.Bottom);
        }
        if (e.Fermata && !below)
        {
            var r = Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.FermataAbove), 1.5 * sp, cx, aboveY, HAlign.Center, VAlign.Bottom);
            aboveY = r.Top - 0.3 * sp;
        }
        if (e.Trill && !below)
        {
            var r = Glyphs.DrawText(dc, Ink, Glyphs.Text("tr", Glyphs.TextFont, 14, bold: true, italic: true), cx, aboveY, HAlign.Center, VAlign.Bottom);
            aboveY = r.Top - 0.3 * sp;
        }
        if (e.Text != null)
        {
            // i testi che si sovrapporrebbero ad altri gia' scritti sullo stesso sistema vengono alzati
            var g = Glyphs.Text(e.Text, Glyphs.TextFont, 12, italic: true);
            // su una pausa di battuta intera il testo parte dall'inizio della battuta; mai oltre il margine destro
            double tx = info.FullRest ? info.MeasureContentX + 0.3 * sp : info.X;
            tx = Math.Max(info.Sys.X0, Math.Min(tx, info.Sys.EndX - g.Bounds.Width));
            double textBottom = aboveY;
            foreach (var nb in neighbors)
                if (nb.CenterX + nb.HeadW / 2 >= tx && nb.CenterX - nb.HeadW / 2 <= tx + g.Bounds.Width)
                    textBottom = Math.Min(textBottom, nb.Top - 0.4 * sp);
            var r = new Rect(tx, textBottom - g.Bounds.Height, g.Bounds.Width, g.Bounds.Height);
            for (int guard = 0; guard < 6 && placedText.Any(p => p.Intersects(r)); guard++)
                r = r.WithY(placedText.Where(p => p.Intersects(r)).Min(p => p.Top) - r.Height - 0.3 * sp);
            placedText.Add(new Rect(r.X - 0.3 * sp, r.Y, r.Width + 0.6 * sp, r.Height));
            Glyphs.DrawText(dc, Ink, g, r.X, r.Bottom, HAlign.Left, VAlign.Bottom);
            aboveY = Math.Min(aboveY, r.Top);
        }
        // le parentesi delle volte devono stare sopra a corone, trilli e testi
        info.Top = Math.Min(info.Top, aboveY);
        if (e.Dynamic != null)
        {
            double y = Math.Max(top + 5.2 * sp, info.Bottom + 0.6 * sp);
            Glyphs.DrawText(dc, Ink, Glyphs.Text(e.Dynamic, Glyphs.TextFont, 15, bold: true, italic: true), cx, y, HAlign.Center, VAlign.Top);
        }
    }

    void DrawBeams(DrawingContext dc, BeamGroup g)
    {
        bool up = g.Items[0].StemUp;
        double t = 0.5 * sp * (up ? 1 : -1), gap = 0.75 * sp * (up ? 1 : -1);
        var brush = g.Items.All(i => IsSelected(i.Ref)) ? SelBrush : PartInk(g.Items[0].Ref);
        void Bar(double xa, double xb, double off)
        {
            double ya = g.YAt(xa) + off, yb = g.YAt(xb) + off;
            dc.DrawGeometry(brush, null, Glyphs.Polygon(new Point(xa, ya), new Point(xb, yb), new Point(xb, yb + t), new Point(xa, ya + t)));
        }
        Bar(g.Items[0].StemX - StemW / 2, g.Items[^1].StemX + StemW / 2, 0);
        int maxBeams = g.Items.Max(i => Dur.Beams(i.Ev.Type));
        int n = g.Items.Count;
        for (int k = 1; k < maxBeams; k++)
        {
            int i = 0;
            while (i < n)
            {
                if (Dur.Beams(g.Items[i].Ev.Type) <= k) { i++; continue; }
                int j = i;
                while (j + 1 < n && Dur.Beams(g.Items[j + 1].Ev.Type) > k) j++;
                if (j > i) Bar(g.Items[i].StemX - StemW / 2, g.Items[j].StemX + StemW / 2, k * gap);
                else
                {
                    double xs = g.Items[i].StemX;
                    if (i == 0) Bar(xs - StemW / 2, xs + 1.1 * sp, k * gap);
                    else Bar(xs - 1.1 * sp, xs + StemW / 2, k * gap);
                }
                i = j + 1;
            }
        }
    }

    void DrawTuplets(DrawingContext dc, List<MusicEvent> evs, List<EvInfo> list, List<BeamGroup> groups)
    {
        foreach (var (first, last, _, _) in VoiceOps.TupletGroups(evs))
        {
            var items = list.GetRange(first, last - first + 1);
            var notes = items.Where(i => !i.Ev.IsRest).ToList();
            bool up = notes.Count > 0 ? notes[0].StemUp : !(items[0].Two && !StaffMeasure.StemsUp(items[0].Ref.Voice));
            bool beamed = groups.Any(g => items.All(i => g.Items.Contains(i)));
            double xa = items[0].X, xb = items[^1].X + items[^1].HeadW, cx = (xa + xb) / 2;
            double y = up
                ? items.Min(i => i.HasStem && i.StemUp ? i.StemEnd : i.Top) - 1.1 * sp
                : items.Max(i => i.HasStem && !i.StemUp ? i.StemEnd : i.Bottom) + 1.1 * sp;
            var num = Glyphs.Text(evs[first].Tuplet!.Actual.ToString(), Glyphs.TextFont, 100, bold: true, italic: true);
            var nr = Glyphs.Draw(dc, Ink, num, 1.3 * sp, cx, y, HAlign.Center, VAlign.Center);
            foreach (var it in items)
            {
                if (up) it.Top = Math.Min(it.Top, nr.Top - 0.2 * sp);
                else it.Bottom = Math.Max(it.Bottom, nr.Bottom + 0.2 * sp);
            }
            if (beamed) continue;
            double hook = up ? 0.6 * sp : -0.6 * sp;
            var pen = thinBar;
            dc.DrawLine(pen, new Point(xa, y + hook), new Point(xa, y));
            dc.DrawLine(pen, new Point(xa, y), new Point(cx - 0.9 * sp, y));
            dc.DrawLine(pen, new Point(cx + 0.9 * sp, y), new Point(xb, y));
            dc.DrawLine(pen, new Point(xb, y), new Point(xb, y + hook));
        }
    }
}
