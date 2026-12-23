using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>Note d'abbellimento: piccole, gambo in su, travate fra loro, a sinistra della nota principale.</summary>
public sealed partial class Engraver
{
    const double GraceK = 0.65;

    double GraceHeadW => blackHead.Bounds.Width * GraceK;

    static bool GraceHasAccidental(MMetrics mm, int s, int v, int i, int g) => mm.GraceAcc.Keys.Any(k => k.S == s && k.V == v && k.I == i && k.G == g);

    double GraceGroupWidth(MusicEvent e, MMetrics mm, int s, int v, int i) =>
        0.3 * sp + Enumerable.Range(0, e.Graces.Count).Sum(g => GraceHeadW + 0.55 * sp + (GraceHasAccidental(mm, s, v, i, g) ? 0.8 * sp : 0));

    void DrawGraces(DrawingContext dc, EvInfo info, MMetrics mm, int topD)
    {
        var graces = info.Ev.Graces;
        if (graces.Count == 0) return;
        var (gs, gv, gi) = (info.Ref.Staff, info.Ref.Voice, info.Index);
        double top = info.StaffTop, hw = GraceHeadW, stemW = StemW * 0.8;
        bool mainAcc = mm.Acc.Keys.Any(k => k.S == info.Ref.Staff && k.V == info.Ref.Voice && k.I == info.Index);
        double x = (info.Cx.Length > 0 ? info.Cx.Min() - info.HeadW / 2 : info.X) - 0.3 * sp - (mainAcc ? 1.05 * sp : 0);
        var brush = IsSelected(info.Ref) ? SelBrush : Ink;
        var pen = new Pen(brush, stemW);

        // posizioni da destra a sinistra
        var cx = new double[graces.Count];
        for (int i = graces.Count - 1; i >= 0; i--)
        {
            x -= hw + 0.55 * sp;
            cx[i] = x + hw / 2;
            if (GraceHasAccidental(mm, gs, gv, gi, i)) x -= 0.8 * sp;
        }

        var stemTops = new double[graces.Count];
        for (int i = 0; i < graces.Count; i++)
        {
            var g = graces[i];
            var ps = g.Notes.Select(n => topD - n.Pitch.Diatonic).ToArray();
            if (ps.Length == 0) continue;
            foreach (var p in ps)
            {
                double l = cx[i] - hw / 2 - 0.25 * sp, r = cx[i] + hw / 2 + 0.25 * sp;
                for (int q = -2; q >= p; q -= 2) dc.DrawLine(ledgerPen, new Point(l, top + q * sp / 2), new Point(r, top + q * sp / 2));
                for (int q = 10; q <= p; q += 2) dc.DrawLine(ledgerPen, new Point(l, top + q * sp / 2), new Point(r, top + q * sp / 2));
                using (dc.PushTransform(Matrix.CreateTranslation(cx[i], top + p * sp / 2))) {
                using (dc.PushTransform(Matrix.CreateScale(GraceK, GraceK))) {
                dc.DrawGeometry(brush, null, blackHead);
                }
                }
            }
            for (int n = 0; n < g.Notes.Count; n++)
                if (mm.GraceAcc.TryGetValue((gs, gv, gi, i, n), out int alter))
                    DrawAccidental(dc, brush, alter, cx[i] - hw / 2 - 0.15 * sp, top + (topD - g.Notes[n].Pitch.Diatonic) * sp / 2, GraceK);
            double low = top + ps.Max() * sp / 2;
            stemTops[i] = Math.Min(top + ps.Min() * sp / 2 - 2.5 * sp, top + 2 * sp);
            double sx = cx[i] + hw / 2 - stemW / 2;
            dc.DrawLine(pen, new Point(sx, low - 0.1 * sp), new Point(sx, stemTops[i]));
        }

        int beams = graces.Max(g => Dur.Beams(g.Type));
        double StemX(int i) => cx[i] + hw / 2 - stemW / 2;
        if (graces.Count >= 2 && beams > 0)
        {
            // trave orizzontale sopra la nota piu' alta
            double y = stemTops.Min();
            for (int i = 0; i < graces.Count; i++)
            {
                double low = top + graces[i].Notes.Select(n => topD - n.Pitch.Diatonic).DefaultIfEmpty(4).Max() * sp / 2;
                dc.DrawLine(pen, new Point(StemX(i), low - 0.1 * sp), new Point(StemX(i), y));
            }
            for (int b = 0; b < beams; b++)
            {
                double by = y + b * 0.5 * sp;
                dc.DrawGeometry(brush, null, Glyphs.Polygon(
                    new Point(StemX(0) - stemW / 2, by), new Point(StemX(graces.Count - 1) + stemW / 2, by),
                    new Point(StemX(graces.Count - 1) + stemW / 2, by + 0.32 * sp), new Point(StemX(0) - stemW / 2, by + 0.32 * sp)));
            }
        }
        else if (beams > 0)
        {
            var flag = Glyphs.Flag(sp, true);
            for (int i = 0; i < graces.Count; i++)
                for (int f = 0; f < beams; f++)
                {
                    using (dc.PushTransform(Matrix.CreateTranslation(StemX(i) - stemW / 2, stemTops[i] + f * 0.5 * sp))) {
                    using (dc.PushTransform(Matrix.CreateScale(GraceK, GraceK))) {
                    dc.DrawGeometry(brush, null, flag);
                    }
                    }
                }
        }
        // barretta dell'acciaccatura
        for (int i = 0; i < graces.Count; i++)
            if (graces[i].Slash)
                dc.DrawLine(pen, new Point(StemX(i) - 0.5 * sp, stemTops[i] + 1.4 * sp), new Point(StemX(i) + 0.8 * sp, stemTops[i] + 0.4 * sp));
    }
}
