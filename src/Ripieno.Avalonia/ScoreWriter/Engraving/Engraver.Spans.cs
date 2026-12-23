using Avalonia;
using Avalonia.Media;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>
/// The marks from MuseScore added on 4 Dec 2026: hairpins under the staff and octave lines over it (drawn after the pages,
/// as they may run on to the next line), rehearsal marks in a box, fingering, the organ pedal's toe and heel.
/// </summary>
public sealed partial class Engraver
{
    List<SysLayout> allSystems = new();
    Dictionary<int, List<(int M0, int T0, int M1, int T1, int Dir)>>? ottavas;

    /// <summary>
    /// The octave lines of a staff, from the first note to the end of the last (all voices). The notes keep the pitch that
    /// sounds; under an 8va they are drawn an octave lower, under an 8vb higher.
    /// </summary>
    int OttavaAt(int m, int s, int tick)
    {
        ottavas ??= FindOttavas();
        if (!ottavas.TryGetValue(s, out var spans)) return 0;
        foreach (var (m0, t0, m1, t1, dir) in spans)
            if ((m > m0 || (m == m0 && tick >= t0)) && (m < m1 || (m == m1 && tick < t1))) return dir;
        return 0;
    }

    /// <summary>The diatonic step on the top line of staff <paramref name="s"/> at a moment, with the octave line taken in.</summary>
    int TopAt(int m, int s, int tick) => StaffDef.TopLine(sc.ClefAtTick(m, s, tick)) + 7 * OttavaAt(m, s, tick);

    Dictionary<int, List<(int, int, int, int, int)>> FindOttavas()
    {
        var res = new Dictionary<int, List<(int, int, int, int, int)>>();
        for (int s = 0; s < sc.Staves.Count; s++)
            for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                for (int m = 0; m < sc.Measures.Count; m++)
                {
                    var evs = sc.Measures[m].Staves[s].Voice(v);
                    var starts = VoiceOps.Starts(evs);
                    for (int i = 0; i < evs.Count; i++)
                    {
                        if (evs[i].Ottava == 0) continue;
                        var (em, et) = SpanEnd(m, s, v, i, e => e.OttavaStop, includeSelf: true);
                        if (!res.TryGetValue(s, out var list)) res[s] = list = new();
                        list.Add((m, starts[i], em, et, Math.Sign(evs[i].Ottava)));
                    }
                }
        return res;
    }

    /// <summary>Where a span starting at event i ends: the end of the first event (from it or after it) that stops it, or the end of the piece.</summary>
    (int M, int Tick) SpanEnd(int m, int s, int v, int i, Func<MusicEvent, bool> stops, bool includeSelf)
    {
        int lastM = m, lastEnd = 0;
        for (int mm = m; mm < sc.Measures.Count; mm++)
        {
            var evs = sc.Measures[mm].Staves[s].Voice(v);
            var starts = VoiceOps.Starts(evs);
            for (int k = mm == m ? (includeSelf ? i : i + 1) : 0; k < evs.Count; k++)
            {
                lastM = mm; lastEnd = starts[k] + evs[k].Ticks;
                if (stops(evs[k])) return (mm, lastEnd);
            }
        }
        return (lastM, lastEnd);
    }

    /// <summary>The key of the event that ends a span starting at <paramref name="k"/> (from it on), null = none.</summary>
    (int M, int S, int V, int I)? SpanEndKey((int M, int S, int V, int I) k, Func<MusicEvent, bool> stops, bool includeSelf)
    {
        var cur = k;
        if (includeSelf && stops(infos[cur].Ev)) return cur;
        for (int guard = 0; guard < 2048; guard++)
        {
            if (NextKey(cur) is not { } nk) return cur == k ? null : cur;   // runs to the end of the voice
            cur = nk;
            if (stops(infos[cur].Ev)) return cur;
        }
        return cur;
    }

    double StaffTopIn(SysLayout sy, int s) => sy.Y + sy.Offsets[s];

    void DrawSpans()
    {
        foreach (var (key, info) in infos)
        {
            if (info.Ev.Wedge != WedgeType.None && SpanEndKey(key, e => e.WedgeStop, includeSelf: false) is { } wk)
                Hairpin(info, infos[wk], info.Ev.Wedge == WedgeType.Crescendo);
            if (info.Ev.Ottava != 0 && SpanEndKey(key, e => e.OttavaStop, includeSelf: true) is { } ok)
                OctaveLine(info, infos[ok], info.Ev.Ottava > 0);
        }
    }

    /// <summary>The systems a span from <paramref name="a"/> to <paramref name="b"/> crosses, each with the x where it starts and ends there.</summary>
    List<(SysLayout Sys, double X1, double X2, bool First, bool Last)> Segments(EvInfo a, double ax, EvInfo b, double bx)
    {
        var list = new List<(SysLayout, double, double, bool, bool)>();
        int ia = allSystems.IndexOf(a.Sys), ib = allSystems.IndexOf(b.Sys);
        if (ia < 0 || ib < ia) return list;
        for (int i = ia; i <= ib; i++)
        {
            var sy = allSystems[i];
            double x1 = i == ia ? ax : sy.ContentX - 0.4 * sp, x2 = i == ib ? bx : sy.EndX - 0.3 * sp;
            if (x2 - x1 < sp) x2 = x1 + sp;
            list.Add((sy, x1, x2, i == ia, i == ib));
        }
        return list;
    }

    void Hairpin(EvInfo a, EvInfo b, bool crescendo)
    {
        int s = a.Ref.Staff;
        double ax = a.CenterX + (a.Ev.Dynamic != null ? 1.8 * sp : -0.2 * sp);
        double bx = b.Ev.Dynamic != null && b != a ? b.CenterX - 1.8 * sp : b.X + b.HeadW + 0.4 * sp;
        var segs = Segments(a, ax, b, bx);
        double total = segs.Sum(x => x.X2 - x.X1), done = 0, h = 0.6 * sp;
        var pen = new Pen(Ink, 0.12 * sp);
        foreach (var (sy, x1, x2, _, _) in segs)
        {
            double top = StaffTopIn(sy, s);
            double low = infos.Values.Where(i => i.Sys == sy && i.Ref.Staff == s && i.CenterX >= x1 - sp && i.CenterX <= x2 + sp).Select(i => i.Bottom).DefaultIfEmpty(top + 4 * sp).Max();
            double y = Math.Max(top + 6.2 * sp, low + 1.3 * sp);
            double u1 = total > 0 ? done / total : 0, u2 = total > 0 ? (done + x2 - x1) / total : 1;
            done += x2 - x1;
            double o1 = h * (crescendo ? u1 : 1 - u1), o2 = h * (crescendo ? u2 : 1 - u2);
            using var dc = res.Pages[sy.Page].Append();
            dc.DrawLine(pen, new Point(x1, y - o1), new Point(x2, y - o2));
            dc.DrawLine(pen, new Point(x1, y + o1), new Point(x2, y + o2));
        }
    }

    void OctaveLine(EvInfo a, EvInfo b, bool up)
    {
        int s = a.Ref.Staff;
        double ax = a.X - 0.2 * sp, bx = b.X + b.HeadW + 0.3 * sp;
        var pen = new Pen(Ink, 0.12 * sp) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
        var hookPen = new Pen(Ink, 0.12 * sp);
        foreach (var (sy, x1, x2, first, last) in Segments(a, ax, b, bx))
        {
            double top = StaffTopIn(sy, s);
            var near = infos.Values.Where(i => i.Sys == sy && i.Ref.Staff == s && i.CenterX >= x1 - sp && i.CenterX <= x2 + sp).ToList();
            double y = up
                ? Math.Min(top - 2.2 * sp, near.Select(i => i.Top).DefaultIfEmpty(top).Min() - 1.2 * sp)
                : Math.Max(top + 6.2 * sp, near.Select(i => i.Bottom).DefaultIfEmpty(top + 4 * sp).Max() + 1.2 * sp);
            using var dc = res.Pages[sy.Page].Append();
            var label = Glyphs.Text(first ? (up ? "8va" : "8vb") : "(8)", Glyphs.TextFont, 12, bold: true, italic: true);
            var r = Glyphs.DrawText(dc, Ink, label, x1, y, HAlign.Left, VAlign.Center);
            if (r.Right + 0.4 * sp < x2) dc.DrawLine(pen, new Point(r.Right + 0.4 * sp, y), new Point(x2, y));
            if (last) dc.DrawLine(hookPen, new Point(x2, y), new Point(x2, y + (up ? 0.9 : -0.9) * sp));
        }
    }

    /// <summary>The rehearsal marks of a system, boxed over the start of their bar on the first staff.</summary>
    void DrawRehearsals(DrawingContext dc, SysLayout sy, double top0, Dictionary<int, (double Start, double End)> xs)
    {
        for (int m = sy.First; m <= sy.Last; m++)
        {
            if (sc.Measures[m].Rehearsal is not string mark) continue;
            double minTop = infos.Values.Where(i => i.Ref.Staff == 0 && i.Ref.Measure == m).Select(i => i.Top).DefaultIfEmpty(top0).Min();
            double y = Math.Min(top0 - 2.6 * sp, minTop - 1.0 * sp);
            if (sc.Measures[m].Ending != null || sc.Measures[m].Segno || sc.Measures[m].Coda) y = Math.Min(y, top0 - 4.4 * sp);
            var g = Glyphs.Text(mark, Glyphs.TextFont, 14, bold: true);
            double x = xs[m].Start + 0.2 * sp, pad = 0.35 * sp;
            var r = Glyphs.DrawText(dc, Ink, g, x + pad, y - pad, HAlign.Left, VAlign.Bottom);
            dc.DrawRectangle(null, new Pen(Ink, 0.14 * sp), new Rect(r.X - pad, r.Y - pad, r.Width + 2 * pad, r.Height + 2 * pad));
        }
    }

    /// <summary>The fingering over the notes (a chord's numbers stacked from the bottom note up) and the pedal's toe or heel.</summary>
    void DrawFingeringAndPedal(DrawingContext dc, EvInfo info)
    {
        var e = info.Ev;
        if (e.IsRest) return;
        double cx = info.CenterX, top = info.StaffTop;
        if (!string.IsNullOrWhiteSpace(e.Fingering))
        {
            double y = Math.Min(info.Top, info.Y.Min()) - 0.4 * sp;
            if (info.HasStem && info.StemUp) y = Math.Min(y, info.StemEnd - 0.3 * sp);
            foreach (var f in e.Fingering.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var r = Glyphs.DrawText(dc, Ink, Glyphs.Text(f, Glyphs.TextFont, 10, bold: true), cx, y, HAlign.Center, VAlign.Bottom);
                y = r.Top - 0.05 * sp;
            }
            info.Top = Math.Min(info.Top, y);
        }
        if (e.Pedal != PedalMark.None)
        {
            bool right = e.Pedal is PedalMark.RightToe or PedalMark.RightHeel, toe = e.Pedal is PedalMark.RightToe or PedalMark.LeftToe;
            var pen = new Pen(Ink, 0.16 * sp);
            double w = 0.55 * sp, h = 0.9 * sp;
            double y = right ? Math.Min(top - 0.6 * sp, info.Top - 0.4 * sp) - h : Math.Max(top + 4.6 * sp, info.Bottom + 0.4 * sp);
            if (toe)
            {
                // ∧: the toe
                dc.DrawLine(pen, new Point(cx - w, y + h), new Point(cx, y));
                dc.DrawLine(pen, new Point(cx, y), new Point(cx + w, y + h));
            }
            else
            {
                // ∪: the heel
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(cx - w, y), false);
                    c.CubicBezierTo(new Point(cx - w, y + 1.3 * h), new Point(cx + w, y + 1.3 * h), new Point(cx + w, y));
                    c.EndFigure(false);
                }
                dc.DrawGeometry(null, pen, g);
            }
            if (right) info.Top = Math.Min(info.Top, y);
            else info.Bottom = Math.Max(info.Bottom, y + h);
        }
    }
}
