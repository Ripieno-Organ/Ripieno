using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>Legature di valore e di portamento: disegnate dopo tutte le pagine perche' possono andare a capo.</summary>
public sealed partial class Engraver
{
    void DrawCurves()
    {
        foreach (var (key, info) in infos)
        {
            if (info.Ev.IsRest) continue;
            for (int k = 0; k < info.Ev.Notes.Count; k++)
            {
                if (!info.Ev.Notes[k].Tie) continue;
                if (NextInfo(key) is not EvInfo t) continue;
                int midi = info.Ev.Notes[k].Pitch.Midi;
                int kk = t.Ev.Notes.FindIndex(n => n.Pitch.Midi == midi);
                if (kk >= 0) Tie(info, k, t, kk);
            }
            if (info.Ev.SlurStart)
            {
                var cur = key;
                for (int guard = 0; guard < 128; guard++)
                {
                    if (NextKey(cur) is not { } nk) break;
                    cur = nk;
                    if (infos[cur].Ev.SlurStop) { Slur(info, infos[cur], key, cur); break; }
                }
            }
        }
    }

    (int M, int S, int V, int I)? NextKey((int M, int S, int V, int I) k)
    {
        if (infos.ContainsKey((k.M, k.S, k.V, k.I + 1))) return (k.M, k.S, k.V, k.I + 1);
        if (infos.ContainsKey((k.M + 1, k.S, k.V, 0))) return (k.M + 1, k.S, k.V, 0);
        if (k.V == 1 && infos.ContainsKey((k.M + 1, k.S, 0, 0))) return (k.M + 1, k.S, 0, 0);
        return null;
    }

    EvInfo? NextInfo((int M, int S, int V, int I) k) => NextKey(k) is { } nk ? infos[nk] : null;

    void Arc(int page, Point a, Point b, double h, bool up, double thick)
    {
        if (b.X - a.X < 0.5 * sp) b = new Point(a.X + 0.5 * sp, b.Y);
        using var dc = res.Pages[page].Append();
        dc.DrawGeometry(Ink, null, Glyphs.Arc(a, b, h, up, thick));
    }

    void Tie(EvInfo a, int k, EvInfo b, int kk)
    {
        int n = a.P.Length;
        bool up;
        if (a.Two) up = StaffMeasure.StemsUp(a.Ref.Voice);
        else if (n == 1) up = !a.StemUp;
        else up = a.P.Count(p => p > a.P[k]) >= n / 2.0;
        double off = up ? -0.5 * sp : 0.5 * sp;
        var p1 = new Point(a.Cx[k] + a.HeadW / 2 + 0.12 * sp, a.Y[k] + off);
        var p2 = new Point(b.Cx[kk] - b.HeadW / 2 - 0.12 * sp, b.Y[kk] + off);
        double Height(double dx) => Math.Clamp(dx * 0.12, 0.35 * sp, 0.9 * sp);
        if (a.Sys == b.Sys)
        {
            Arc(a.Sys.Page, p1, p2, Height(p2.X - p1.X), up, 0.15 * sp);
            return;
        }
        var e1 = new Point(a.Sys.EndX - 0.3 * sp, p1.Y);
        Arc(a.Sys.Page, p1, e1, Height(e1.X - p1.X), up, 0.15 * sp);
        var s2 = new Point(b.Sys.ContentX - 0.6 * sp, p2.Y);
        Arc(b.Sys.Page, s2, p2, Height(p2.X - s2.X), up, 0.15 * sp);
    }

    void Slur(EvInfo a, EvInfo b, (int M, int S, int V, int I) ka, (int M, int S, int V, int I) kb)
    {
        var span = new List<EvInfo> { a };
        for (var k = ka; k != kb && NextKey(k) is { } nk; k = nk) span.Add(infos[nk]);
        var notes = span.Where(i => !i.Ev.IsRest).ToList();
        bool up;
        if (a.Two) up = StaffMeasure.StemsUp(a.Ref.Voice);
        else up = !notes.All(i => i.StemUp);

        double EndY(EvInfo i) => up
            ? (i.HasStem && i.StemUp ? i.StemEnd - 0.4 * sp : (i.Ev.IsRest ? i.Top : i.Y.Min()) - 0.9 * sp)
            : (i.HasStem && !i.StemUp ? i.StemEnd + 0.4 * sp : (i.Ev.IsRest ? i.Bottom : i.Y.Max()) + 0.9 * sp);
        double Extreme(EvInfo i) => up ? i.Top : i.Bottom;

        void Segment(int page, Point p1, Point p2, IEnumerable<EvInfo> inner)
        {
            double dx = p2.X - p1.X;
            double h = Math.Clamp(dx * 0.1, 0.8 * sp, 2.5 * sp);
            foreach (var i in inner)
            {
                double t = dx > 0 ? (i.CenterX - p1.X) / dx : 0.5;
                if (t <= 0.05 || t >= 0.95) continue;
                double baseY = p1.Y + (p2.Y - p1.Y) * t, f = 4 * t * (1 - t);
                double need = up ? (baseY - (Extreme(i) - 0.6 * sp)) / f : ((Extreme(i) + 0.6 * sp) - baseY) / f;
                h = Math.Max(h, Math.Min(need, 5 * sp));
            }
            Arc(page, p1, p2, h, up, 0.2 * sp);
        }

        var q1 = new Point(a.CenterX, EndY(a));
        var q2 = new Point(b.CenterX, EndY(b));
        if (a.Sys == b.Sys)
        {
            Segment(a.Sys.Page, q1, q2, span.Skip(1).SkipLast(1));
            return;
        }
        Segment(a.Sys.Page, q1, new Point(a.Sys.EndX - 0.3 * sp, q1.Y), span.Where(i => i.Sys == a.Sys).Skip(1));
        Segment(b.Sys.Page, new Point(b.Sys.ContentX - 0.6 * sp, q2.Y), q2, span.Where(i => i.Sys == b.Sys).SkipLast(1));
    }
}
