using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>Disegno di un sistema: righi, graffe, chiavi, armature, battute, stanghette.</summary>
public sealed partial class Engraver
{
    static readonly int[] SharpP = { 0, 3, -1, 2, 5, 1, 4 };
    static readonly int[] FlatP = { 4, 1, 5, 2, 6, 3, 7 };
    /// <summary>The tenor clef's sharps: the first one (F) low on the staff, not above it (MuseScore clef.cpp, Gould).</summary>
    static readonly int[] TenorSharpP = { 6, 2, 5, 1, 4, 0, 3 };

    double MeasureWidth(SysLayout sy, int m)
    {
        var mm = metrics[m];
        double w = mm.RepeatW + mm.LeftPad + mm.SegW.Sum() * sy.Stretch + mm.EndW;
        if (m != sy.First) w += mm.KeyChangeW + mm.TimeChangeW;
        w += ClefBeforeBarW(m);   // the next bar's clef change stands before this bar's line
        if (m == sy.Last) w += CourtesyAfterW(m);
        return w;
    }

    void DrawSystem(DrawingContext dc, SysLayout sy)
    {
        int n = sc.Staves.Count;
        var tops = sy.Offsets.Select(off => sy.Y + off).ToArray();
        placedText.Clear();
        double endX = sy.ContentX;
        for (int m = sy.First; m <= sy.Last; m++) endX += MeasureWidth(sy, m);
        sy.EndX = endX - CourtesyAfterW(sy.Last);   // the music ends at the last bar line, the staff runs on under the courtesy key and time

        for (int s = 0; s < n; s++)
            for (int l = 0; l < 5; l++)
                dc.DrawLine(staffPen, new Point(sy.X0, tops[s] + l * sp), new Point(endX, tops[s] + l * sp));
        if (n > 1) dc.DrawLine(thinBar, new Point(sy.X0, tops[0]), new Point(sy.X0, tops[n - 1] + 4 * sp));

        for (int s = 0; s + 1 < n; s++)
        {
            if (!sc.Staves[s].BraceWithNext) continue;
            double h = tops[s + 1] + 4 * sp - tops[s], w = 1.4 * sp;
            using (dc.PushTransform(Matrix.CreateTranslation(sy.X0 - 0.5 * sp - w, tops[s]))) {
            dc.DrawGeometry(Ink, null, Glyphs.Brace(w, h));
            }
        }
        // The choir's voices are joined by a square bracket (their bar lines stay apart); the organ keeps its brace
        for (int s = 0; s < n; s++)
        {
            if (!InChoirBracket(s) || (s > 0 && InChoirBracket(s - 1))) continue;
            int b = s;
            while (b + 1 < n && InChoirBracket(b + 1)) b++;
            DrawBracket(dc, sy.X0, tops[s], tops[b] + 4 * sp);
        }
        if (sy.ShowNames) DrawNames(dc, sy, tops);

        double hx = sy.X0 + 0.6 * sp;
        int key = sc.KeyAt(sy.First);
        // a key changing right at the start of the system: the naturals cancelling the old one come first, as MuseScore
        int prevKey = sy.First > 0 ? sc.KeyAt(sy.First - 1) : key, keyCount = HeaderKeyCount(sy.First);
        for (int s = 0; s < n; s++)
        {
            var clef = sc.ClefAtStart(sy.First, s);
            DrawClef(dc, clef, hx, tops[s], 1.0);
            DrawKey(dc, key, prevKey, sy.X0 + 3.4 * sp, tops[s], clef);
        }
        if (sy.ShowTime)
        {
            double tx = sy.X0 + 3.4 * sp + keyCount * sp + (keyCount != 0 ? 0.6 * sp : 0) + 1.2 * sp;
            var ts = sc.TimeAt(sy.First);
            for (int s = 0; s < n; s++) DrawTime(dc, ts, tx, tops[s]);
        }
        if (sy.First > 0 && n > 0)
            Glyphs.DrawText(dc, Ink, Glyphs.Text(sc.MeasureNumber(sy.First).ToString(), Glyphs.TextFont, 10, italic: true),
                sy.X0, tops[0] - 1.3 * sp, HAlign.Left, VAlign.Bottom);

        double x = sy.ContentX;
        for (int m = sy.First; m <= sy.Last; m++)
        {
            var mm = metrics[m];
            var meas = sc.Measures[m];
            double start = x;
            if (m != sy.First)
            {
                // a clef change was drawn before the bar line, at the end of the bar before
                if (mm.KeyChangeW > 0)
                {
                    for (int s = 0; s < n; s++) DrawKey(dc, meas.KeyFifths ?? 0, sc.KeyAt(m - 1), x + 0.6 * sp, tops[s], sc.ClefAtStart(m, s));
                    x += mm.KeyChangeW;
                }
                if (mm.TimeChangeW > 0)
                {
                    for (int s = 0; s < n; s++) DrawTime(dc, meas.Time!, x + 1.4 * sp, tops[s]);
                    x += mm.TimeChangeW;
                }
            }
            if (meas.RepeatStart) { DrawRepeatStart(dc, x, tops); x += mm.RepeatW; }
            else if (meas.DoubleBefore)
            {
                // «‖» at the start of the bar: the stanza or the refrain begins here
                BarSpans(dc, thinBar, x + 0.2 * sp, tops);
                BarSpans(dc, thinBar, x + 0.55 * sp, tops);
                x += mm.RepeatW;
            }
            double contentX = x;
            x += mm.LeftPad;
            var xs = new double[mm.Ticks.Count];
            for (int i = 0; i < xs.Length; i++) { xs[i] = x; x += mm.SegW[i] * sy.Stretch; }
            // The next bar's clef change is written small before this bar line (Gould, MuseScore); at the end of a
            // system it is the courtesy clef of the next one
            if (ClefBeforeBarW(m) > 0)
            {
                for (int s = 0; s < n; s++)
                    if (sc.ClefChangesAt(m + 1, s)) DrawClef(dc, sc.ClefAtStart(m + 1, s), x + 0.3 * sp, tops[s], 0.75);
                x += ClefBeforeBarW(m);
            }
            x += mm.EndW;
            double end = x;

            for (int s = 0; s < n; s++)
            {
                DrawStaffMeasure(dc, sy, m, s, tops[s], mm, xs, contentX, end);
                res.Slots.Add(new MeasureSlot
                {
                    Page = sy.Page, Measure = m, Staff = s, X0 = start, X1 = end, StaffTop = tops[s],
                    TopDiatonic = StaffDef.TopLine(sc.ClefAtStart(m, s)) + 7 * OttavaAt(m, s, 0),
                    MidTick = meas.Staves[s].MidClef != null ? meas.Staves[s].MidClefTick : int.MaxValue,
                    MidTopDiatonic = StaffDef.TopLine(sc.ClefAt(m, s)) + 7 * OttavaAt(m, s, meas.Staves[s].MidClefTick),
                    Segs = mm.Ticks.Select((t, i) => (t, xs[i])).ToList(),
                });
            }
            var bl = meas.Barline;
            if (m == sc.Measures.Count - 1 && bl == BarlineType.Normal) bl = BarlineType.Final;
            DrawBarline(dc, bl, end, tops);
            if (m == sy.Last && CourtesyAfterW(m) > 0) DrawCourtesyAfter(dc, m, end, tops);

            if (o.Cursor is EventRef c && c.Measure == m && c.Staff < n)
            {
                double cx = XAt(mm, xs, c.Tick);
                // A bar rest chosen: the box and the mark stand on the rest, in the middle of the bar, not at its start
                if (o.SingleSelected is EventRef chosen && chosen.Measure == m && chosen.Staff == c.Staff && chosen.Tick == 0
                    && infos.TryGetValue((m, c.Staff, chosen.Voice, 0), out var rest) && rest.FullRest)
                    cx = rest.X;
                var r = new Rect(cx - 0.5 * sp, tops[c.Staff] - 2.5 * sp, 2.3 * sp, 9 * sp);
                dc.DrawRectangle(CursorBrush, null, r);
                res.CursorRect = (sy.Page, r);
                if (o.CursorDiatonic is int cd)
                {
                    // A small mark, in the colour of the voice, on the line or space where the next note will be written (ledger dashes outside the staff)
                    int pos = TopAt(m, c.Staff, c.Tick) - cd;   // 0 = top line, 8 = bottom line, half spaces
                    double my = tops[c.Staff] + pos * sp / 2;
                    var mark = o.PartBrush?.Invoke(c.Staff, c.Voice) ?? MarkBrush;   // the colour of the voice being written
                    var pen = new Pen(mark, 1.4);
                    if (pos < 0) for (int p = -2; p >= pos; p -= 2) dc.DrawLine(pen, new Point(cx - 0.2 * sp, tops[c.Staff] + p * sp / 2), new Point(cx + 1.6 * sp, tops[c.Staff] + p * sp / 2));
                    if (pos > 8) for (int p = 10; p <= pos; p += 2) dc.DrawLine(pen, new Point(cx - 0.2 * sp, tops[c.Staff] + p * sp / 2), new Point(cx + 1.6 * sp, tops[c.Staff] + p * sp / 2));
                    dc.DrawEllipse(mark, new Pen(Brushes.White, 1), new Point(cx + 0.7 * sp, my), 0.62 * sp, 0.5 * sp);
                }
            }
            measureX[m] = (start, end);
        }
        if (n > 0) DrawEndings(dc, sy, tops[0], measureX);
        if (n > 0) DrawJumps(dc, sy, tops[0], measureX);
        if (n > 0) DrawRehearsals(dc, sy, tops[0], measureX);
        if (n > 0 && sy.First == 0) DrawTempo(dc, sy, tops[0]);
    }

    /// <summary>The courtesy key and time after the last bar line of a system, when the next system starts with a change.</summary>
    void DrawCourtesyAfter(DrawingContext dc, int m, double x, double[] tops)
    {
        var next = metrics[m + 1];
        var meas = sc.Measures[m + 1];
        if (next.KeyChangeW > 0)
        {
            for (int s = 0; s < tops.Length; s++) DrawKey(dc, meas.KeyFifths ?? 0, sc.KeyAt(m), x + 0.6 * sp, tops[s], sc.ClefAtStart(m + 1, s));
            x += next.KeyChangeW;
        }
        if (next.TimeChangeW > 0)
            for (int s = 0; s < tops.Length; s++) DrawTime(dc, meas.Time!, x + 1.4 * sp, tops[s]);
    }

    /// <summary>
    /// The metronome mark over the first staff, at the first note (as MuseScore): a quarter = <see cref="Score.Tempo"/>, which is
    /// what the player plays; in 6/8, 9/8, 12/8 the beat is a dotted quarter, so a dotted quarter = Tempo / 1.5.
    /// </summary>
    void DrawTempo(DrawingContext dc, SysLayout sy, double top0)
    {
        var ts = sc.TimeAt(sy.First);
        bool compound = ts.Symbol == TimeSymbol.Normal && ts.BeatType == 8 && ts.Beats % 3 == 0 && ts.Beats >= 6;
        int bpm = (int)Math.Round(compound ? sc.Tempo / 1.5 : sc.Tempo);
        double minTop = infos.Values.Where(i => i.Ref.Staff == 0 && i.Ref.Measure == sy.First).Select(i => i.Top).DefaultIfEmpty(top0).Min();
        double bottom = Math.Min(top0 - 1.2 * sp, minTop - 0.8 * sp);
        var mm = metrics[sy.First];
        double x = sy.ContentX + mm.RepeatW + mm.LeftPad;
        var note = Glyphs.Draw(dc, Ink, Glyphs.Symbol(0x1D15F), 3.0 * sp, x, bottom, HAlign.Left, VAlign.Bottom);
        double right = note.Right;
        if (compound)
        {
            dc.DrawEllipse(Ink, null, new Point(right + 0.4 * sp, bottom - 0.35 * sp), 0.2 * sp, 0.2 * sp);
            right += 0.6 * sp;
        }
        Glyphs.DrawText(dc, Ink, Glyphs.Text($"= {bpm}", Glyphs.TextFont, 13), right + 0.6 * sp, bottom, HAlign.Left, VAlign.Bottom);
    }

    /// <summary>The square bracket of the choir's staves (MuseScore's: a thick line with a hook curling right at each end).</summary>
    void DrawBracket(DrawingContext dc, double x0, double y1, double y2)
    {
        double right = x0 - 0.45 * sp, left = right - 0.5 * sp;
        dc.DrawRectangle(Ink, null, new Rect(left, y1 - 0.25 * sp, right - left, y2 - y1 + 0.5 * sp));
        foreach (int dir in new[] { -1, 1 })
        {
            double y = dir < 0 ? y1 - 0.25 * sp : y2 + 0.25 * sp;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(left, y), true);
                // outer edge: straight on, then curling away from the staves to the tip; inner edge back to the line
                c.CubicBezierTo(new Point(left + 0.9 * sp, y), new Point(x0 + 0.5 * sp, y + dir * 0.1 * sp), new Point(x0 + 0.9 * sp, y + dir * 0.9 * sp));
                c.CubicBezierTo(new Point(x0 + 0.55 * sp, y + dir * 0.3 * sp), new Point(x0 + 0.1 * sp, y - dir * 0.3 * sp), new Point(right, y - dir * 0.5 * sp));
                c.LineTo(new Point(left, y - dir * 0.5 * sp));
                c.EndFigure(true);
            }
            dc.DrawGeometry(Ink, null, g);
        }
    }

    readonly Dictionary<int, (double Start, double End)> measureX = new();
    readonly List<Rect> placedText = new();

    /// <summary>Parentesi delle volte (1., 2.) sopra il primo rigo.</summary>
    void DrawEndings(DrawingContext dc, SysLayout sy, double top0, Dictionary<int, (double Start, double End)> xs)
    {
        int m = sy.First;
        while (m <= sy.Last)
        {
            if (sc.Measures[m].Ending is not int num) { m++; continue; }
            int a = m;
            while (m + 1 <= sy.Last && sc.Measures[m + 1].Ending == num) m++;
            int b = m;
            bool startsHere = a == 0 || sc.Measures[a - 1].Ending != num;
            bool endsHere = b + 1 >= sc.Measures.Count || sc.Measures[b + 1].Ending != num;
            double minTop = infos.Values.Where(i => i.Ref.Staff == 0 && i.Ref.Measure >= a && i.Ref.Measure <= b).Select(i => i.Top).DefaultIfEmpty(top0).Min();
            double y = Math.Min(top0 - 3.0 * sp, minTop - 1.5 * sp);
            double x1 = xs[a].Start + 0.3 * sp, x2 = xs[b].End - 0.5 * sp;
            var pen = thinBar;
            dc.DrawLine(pen, new Point(x1, y), new Point(x2, y));
            if (startsHere)
            {
                dc.DrawLine(pen, new Point(x1, y), new Point(x1, y + 2 * sp));
                Glyphs.DrawText(dc, Ink, Glyphs.Text($"{num}.", Glyphs.TextFont, 12, bold: true), x1 + 0.5 * sp, y + 0.3 * sp, HAlign.Left, VAlign.Top);
            }
            if (endsHere && sc.Measures[b].Barline == BarlineType.RepeatEnd)
                dc.DrawLine(pen, new Point(x2, y), new Point(x2, y + 2 * sp));
            m++;
        }
    }

    /// <summary>
    /// Segno and coda over the start of their bar, «Fine», «Al Coda», «D.C.»/«D.S. al …» over its end, on the first staff
    /// (as MuseScore: signs at the bar line, words right-aligned to the bar's end, italic).
    /// </summary>
    void DrawJumps(DrawingContext dc, SysLayout sy, double top0, Dictionary<int, (double Start, double End)> xs)
    {
        for (int m = sy.First; m <= sy.Last; m++)
        {
            var meas = sc.Measures[m];
            if (!meas.Segno && !meas.Coda && !meas.Fine && !meas.ToCoda && meas.Jump == JumpType.None) continue;
            double minTop = infos.Values.Where(i => i.Ref.Staff == 0 && i.Ref.Measure == m).Select(i => i.Top).DefaultIfEmpty(top0).Min();
            double y = Math.Min(top0 - 1.0 * sp, minTop - 0.8 * sp);
            if (meas.Ending != null) y = Math.Min(y, top0 - 3.6 * sp);   // over the volta bracket
            var (start, end) = xs[m];
            if (meas.Segno || meas.Coda)
            {
                double x = start + 0.3 * sp;
                if (meas.Segno) x = Glyphs.Draw(dc, Ink, Glyphs.Symbol(0x1D10B), 3.2 * sp, x, y, HAlign.Left, VAlign.Bottom).Right + 0.4 * sp;
                if (meas.Coda) Glyphs.Draw(dc, Ink, Glyphs.Symbol(0x1D10C), 3.2 * sp, x, y, HAlign.Left, VAlign.Bottom);
            }
            var words = new List<string>();
            if (meas.Fine) words.Add("Fine");
            if (meas.ToCoda) words.Add("Al Coda");
            if (meas.Jump != JumpType.None) words.Add(sc.JumpWords(meas.Jump));
            if (words.Count > 0)
                Glyphs.DrawText(dc, Ink, Glyphs.Text(string.Join("   ", words), Glyphs.TextFont, 12, bold: true, italic: true),
                    end - 0.4 * sp, y, HAlign.Right, VAlign.Bottom);
        }
    }

    static double XAt(MMetrics mm, double[] xs, int tick)
    {
        int i = mm.Ticks.BinarySearch(tick);
        if (i < 0) i = Math.Max(0, ~i - 1);
        return xs[Math.Min(i, xs.Length - 1)];
    }

    void DrawNames(DrawingContext dc, SysLayout sy, double[] tops)
    {
        int n = sc.Staves.Count;
        bool anyName = sc.Staves.Any(s => !string.IsNullOrEmpty(s.Name));
        for (int s = 0; s < n; s++)
        {
            double right = sy.X0 - NameGap(s);
            if (!string.IsNullOrEmpty(sc.Staves[s].Name))
                Glyphs.DrawText(dc, Ink, Glyphs.Text(StaffLabel(sc.Staves[s].Name, sy.ShortNames), Glyphs.TextFont, 12), right, tops[s] + 2 * sp, HAlign.Right, VAlign.Center);
        }
        if (!anyName && !string.IsNullOrEmpty(sc.PartName) && n > 0)
        {
            bool braced = sc.Staves[0].BraceWithNext;
            double right = sy.X0 - NameGap(0);
            double cy = braced && n > 1 ? (tops[0] + tops[1] + 4 * sp) / 2 : tops[0] + 2 * sp;
            Glyphs.DrawText(dc, Ink, Glyphs.Text(StaffLabel(sc.PartName, sy.ShortNames), Glyphs.TextFont, 12), right, cy, HAlign.Right, VAlign.Center);
        }
    }

    /// <summary>Chiave; con <paramref name="k"/> &lt; 1 e' la chiave piccola dei cambi a meta' sistema.</summary>
    void DrawClef(DrawingContext dc, ClefType clef, double x, double top, double k)
    {
        switch (clef)
        {
            case ClefType.Bass:
                // i due punti stanno attorno alla 4a linea (Fa): si ancora la chiave a quella linea
                Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.FClef), 3.3 * sp * k, x, top + sp - 1.05 * sp * k, HAlign.Left, VAlign.Top);
                break;
            case ClefType.Alto:
                Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.CClef), 4.0 * sp * k, x, top + 2 * sp, HAlign.Left, VAlign.Center);
                break;
            case ClefType.Tenor:
                Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.CClef), 4.0 * sp * k, x, top + sp, HAlign.Left, VAlign.Center);
                break;
            default:
                // il ricciolo della chiave di violino avvolge la 2a linea (Sol)
                Glyphs.Draw(dc, Ink, Glyphs.Symbol(Glyphs.GClef), 7.0 * sp * k, x, top + 3 * sp - 4.5 * sp * k, HAlign.Left, VAlign.Top);
                // the tenor's clef: a small 8 under the tail, an octave lower
                if (clef == ClefType.Treble8vb)
                    Glyphs.DrawText(dc, Ink, Glyphs.Text("8", Glyphs.TextFont, 1.5 * sp * k), x + 1.1 * sp * k, top + 3 * sp + 2.7 * sp * k, HAlign.Center, VAlign.Center);
                break;
        }
    }

    static int KeyShift(ClefType c) => c switch { ClefType.Bass => 2, ClefType.Alto => 1, ClefType.Tenor => -1, _ => 0 };

    /// <summary>Where the <paramref name="i"/>-th sharp or flat of a key stands, in half spaces down from the top line.</summary>
    static int KeyPos(ClefType clef, bool sharp, int i) =>
        sharp && clef == ClefType.Tenor ? TenorSharpP[i] : (sharp ? SharpP : FlatP)[i] + KeyShift(clef);

    void DrawKey(DrawingContext dc, int fifths, int prev, double x, double top, ClefType clef)
    {
        double cx = x;
        int cancel = CancelCount(prev, fifths);
        if (cancel > 0)
        {
            int from = Math.Sign(prev) != Math.Sign(fifths) ? 0 : Math.Abs(fifths);
            for (int i = from; i < Math.Abs(prev); i++)
            {
                int p = KeyPos(clef, prev > 0, i);
                DrawAccidental(dc, Ink, 0, cx + 0.8 * sp, top + p * sp / 2);
                cx += sp;
            }
        }
        for (int i = 0; i < Math.Abs(fifths); i++)
        {
            int p = KeyPos(clef, fifths > 0, i);
            DrawAccidental(dc, Ink, fifths > 0 ? 1 : -1, cx + 0.8 * sp, top + p * sp / 2);
            cx += sp;
        }
    }

    void DrawTime(DrawingContext dc, TimeSig ts, double cx, double top)
    {
        if (ts.Symbol != TimeSymbol.Normal)
        {
            Glyphs.Draw(dc, Ink, Glyphs.Symbol(ts.Symbol == TimeSymbol.Cut ? Glyphs.Cut : Glyphs.Common), 2.2 * sp, cx, top + 2 * sp, HAlign.Center, VAlign.Center);
            return;
        }
        Glyphs.Draw(dc, Ink, Glyphs.Text(ts.Beats.ToString(), Glyphs.TextFont, 100, bold: true), 1.95 * sp, cx, top + 0.03 * sp, HAlign.Center, VAlign.Top);
        Glyphs.Draw(dc, Ink, Glyphs.Text(ts.BeatType.ToString(), Glyphs.TextFont, 100, bold: true), 1.95 * sp, cx, top + 2.02 * sp, HAlign.Center, VAlign.Top);
    }

    void DrawAccidental(DrawingContext dc, Brush b, int alter, double right, double y, double k = 1.0)
    {
        double s = sp * k;
        switch (alter)
        {
            case 1: Glyphs.Draw(dc, b, Glyphs.Symbol(Glyphs.Sharp), 2.6 * s, right, y, HAlign.Right, VAlign.Center); break;
            case -1: Glyphs.Draw(dc, b, Glyphs.Symbol(Glyphs.Flat), 2.3 * s, right, y + 0.6 * s, HAlign.Right, VAlign.Bottom); break;
            case 2: Glyphs.Draw(dc, b, Glyphs.Symbol(Glyphs.DoubleSharp), 1.0 * s, right, y, HAlign.Right, VAlign.Center); break;
            case -2: Glyphs.Draw(dc, b, Glyphs.Symbol(Glyphs.DoubleFlat), 2.3 * s, right, y + 0.6 * s, HAlign.Right, VAlign.Bottom); break;
            default: Glyphs.Draw(dc, b, Glyphs.Symbol(Glyphs.Natural), 2.6 * s, right, y, HAlign.Right, VAlign.Center); break;
        }
    }

    void BarSpans(DrawingContext dc, Pen pen, double x, double[] tops)
    {
        int n = tops.Length, s = 0;
        while (s < n)
        {
            int start = s;
            while (s + 1 < n && sc.Staves[s].BarlineToNext) s++;
            dc.DrawLine(pen, new Point(x, tops[start]), new Point(x, tops[s] + 4 * sp));
            s++;
        }
    }

    void RepeatDots(DrawingContext dc, double x, double[] tops)
    {
        foreach (var t in tops)
        {
            dc.DrawEllipse(Ink, null, new Point(x, t + 1.5 * sp), 0.22 * sp, 0.22 * sp);
            dc.DrawEllipse(Ink, null, new Point(x, t + 2.5 * sp), 0.22 * sp, 0.22 * sp);
        }
    }

    void DrawBarline(DrawingContext dc, BarlineType type, double x, double[] tops)
    {
        switch (type)
        {
            case BarlineType.Double:
                BarSpans(dc, thinBar, x - 0.5 * sp, tops);
                BarSpans(dc, thinBar, x, tops);
                break;
            case BarlineType.Final:
                BarSpans(dc, thinBar, x - 0.85 * sp, tops);
                BarSpans(dc, thickBar, x - 0.25 * sp, tops);
                break;
            case BarlineType.RepeatEnd:
                RepeatDots(dc, x - 1.5 * sp, tops);
                BarSpans(dc, thinBar, x - 0.85 * sp, tops);
                BarSpans(dc, thickBar, x - 0.25 * sp, tops);
                break;
            default:
                BarSpans(dc, thinBar, x, tops);
                break;
        }
    }

    void DrawRepeatStart(DrawingContext dc, double x, double[] tops)
    {
        BarSpans(dc, thickBar, x + 0.25 * sp, tops);
        BarSpans(dc, thinBar, x + 0.85 * sp, tops);
        RepeatDots(dc, x + 1.4 * sp, tops);
    }
}
