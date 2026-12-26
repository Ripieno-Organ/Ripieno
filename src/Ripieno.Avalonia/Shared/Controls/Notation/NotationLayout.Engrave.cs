using System.Globalization;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Controls.Notation;

/// <summary>Drawing one bar: notes with stems, flags or beams, accidentals, dots, ledger lines, ties, tuplets, rests, bar lines.</summary>
internal sealed partial class NotationLayout
{
    /// <summary>A chord as engraved: stem direction, each head's line and left edge, the stem's x and its free end.</summary>
    private sealed class Engraved
    {
        public bool Up;
        public readonly List<(ScorePitch Pitch, int Pos, double X)> Heads = new();
        public double StemX, Tip, HighY, LowY;
    }

    private static int Flags(string type) => type switch { "eighth" => 1, "16th" => 2, "32nd" => 3, "64th" => 4, _ => 0 };

    private static int RestGlyph(string type) => type switch
    {
        "whole" => MusicFont.RestWhole, "half" => MusicFont.RestWhole + 1, "quarter" => MusicFont.RestWhole + 2,
        "eighth" => MusicFont.RestWhole + 3, "16th" => MusicFont.RestWhole + 4, "32nd" => MusicFont.RestWhole + 5, _ => MusicFont.RestWhole + 6,
    };

    private static int HeadGlyph(string type) => type switch { "whole" => MusicFont.HeadWhole, "half" => MusicFont.HeadHalf, _ => MusicFont.HeadBlack };

    private void Glyph(DrawingContext dc, int codePoint, double x, double y)
    {
        dc.DrawGlyphRun(_ink, _font.Run(codePoint, new Point(x, y), _em, _dip));
        var (above, below) = _font.InkReach(codePoint);
        Inked(y - above * _em, y + below * _em);
    }

    private void Bar(DrawingContext dc, double x, double y0, double y1, double width)
    {
        dc.DrawRectangle(_ink, null, new Rect(x, Math.Min(y0, y1), Math.Max(1, width * _sp), Math.Abs(y1 - y0)));
        Inked(y0, y1);
    }

    private void EngraveBar(DrawingContext dc, int bar, List<Chord> chords)
    {
        foreach (var row in _rows)
        {
            if (row == _chantRow) { EngraveChant(dc, bar, chords); continue; }
            var part = _score.Parts[row.Part];
            var staff = part.Staves[row.Staff];
            int active = staff.Voices.Count(v => v.Bars[bar].Any(e => !e.IsRest));
            for (int v = 0; v < staff.Voices.Count; v++)
            {
                var elements = staff.Voices[v].Bars[bar];
                bool? up = active > 1 ? v % 2 == 0 : null;
                // Voices share the staff: the upper one's rests go up, the lower one's down
                int restShift = active > 1 ? (v % 2 == 0 ? 4 : -4) : 0;
                if (elements.Count == 1 && elements[0].MeasureRest)
                {
                    if (active == 0 && v == 0) MeasureRest(dc, row, bar, elements[0]);
                    continue;
                }

                var engraved = new Engraved?[elements.Count];
                foreach (var group in BeamGroups(elements, bar)) BeamGroup(dc, row, bar, elements, group, up, engraved);
                for (int i = 0; i < elements.Count; i++)
                {
                    var e = elements[i];
                    double x = NoteX(bar, e.Start);
                    if (e.IsRest)
                    {
                        // A third or fourth voice only shows its notes: its rests would sit on the others'. A rest that lasts no
                        // time is the room a short bar's upbeat was moved by (MidiScore): not written in the score, not drawn
                        if ((active <= 1 || v < 2) && Seconds(e.Start + e.Units) - Seconds(e.Start) > 0.001) Rest(dc, row, e, x, RestShift(staff, v, bar, e, row.Bass, restShift));
                        continue;
                    }
                    if (engraved[i] == null)
                    {
                        var g = Heads(row, e, x, up ?? AutoUp(row, [e]));
                        Stem(dc, row, g, Flags(e.Type), e.Type == "whole");
                        engraved[i] = g;
                    }
                    EngraveChord(dc, row, e, x, engraved[i]!, part.Manual, chords);
                    if (e.TieStart) Ties(dc, row, staff.Voices[v], bar, i, engraved[i]!);
                }
                Tuplets(dc, row, bar, elements, engraved);
            }
        }
        BarLines(dc, bar);
        if (bar == 0) TimeSignature(dc);
        Lyrics(dc, bar);
    }

    /// <summary>
    /// The syllables of this bar under their part's first staff, centred on the note, a line per verse; a dash halfway
    /// to the next syllable when the word goes on.
    /// </summary>
    private void Lyrics(DrawingContext dc, int bar)
    {
        int from = bar * _score.BarUnits, to = from + _score.BarUnits;
        var lyrics = _score.Lyrics;
        double headW = _font.Width(MusicFont.HeadBlack, _em);
        for (int i = 0; i < lyrics.Count; i++)
        {
            var l = lyrics[i];
            if (l.Units < from || l.Units >= to) continue;
            var row = _rows.FirstOrDefault(r => r.Part == l.Part && r.Staff == 0);
            if (row == null) continue;
            double baseline = LyricBaseline(row, l.Verse);
            var text = Words(l.Text);
            double centre = NoteX(bar, l.Units) + headW / 2;
            double left = centre - text.Width / 2;
            dc.DrawText(text, new Point(left, baseline - text.Baseline + LyricSize * _sp * 0.8));
            if (l.Held) Extender(dc, i, left + text.Width, baseline + LyricSize * _sp * 0.8, headW);
            if (!l.Hyphen) continue;
            var next = NextSyllable(i);
            if (next == null) continue;
            int nextBar = Math.Min(_score.Bars - 1, next.Units / _score.BarUnits);
            var nextText = Words(next.Text);
            double gapFrom = left + text.Width, gapTo = NoteX(nextBar, next.Units) + headW / 2 - nextText.Width / 2;
            var dash = Words("-");
            if (gapTo - gapFrom > dash.Width)
                dc.DrawText(dash, new Point((gapFrom + gapTo) / 2 - dash.Width / 2, baseline - dash.Baseline + LyricSize * _sp * 0.8));
        }
    }

    /// <summary>
    /// The line under a syllable held over the next notes (melisma, «_» in the Editor partiture), as the Editor's engraver
    /// draws it (Engraver.DrawExtenders): from the syllable to the end of the last note it is held on, before the next
    /// syllable of its line and never across a rest; none after the last syllable of a line. The score is one long line,
    /// so the stroke may run into the next bars.
    /// </summary>
    private void Extender(DrawingContext dc, int index, double from, double y, double headW)
    {
        var l = _score.Lyrics[index];
        var next = NextSyllable(index);
        if (next == null || l.Part >= _score.Parts.Count || _score.Parts[l.Part].Staves.Count == 0) return;
        // the voice of the part's first staff that has a note where the syllable is
        var voice = _score.Parts[l.Part].Staves[0].Voices
            .Select(v => v.Bars.SelectMany(b => b).Where(e => !e.MeasureRest).OrderBy(e => e.Start).ToList())
            .FirstOrDefault(v => v.Any(e => !e.IsRest && e.Start == l.Units));
        if (voice == null) return;
        int last = l.Units;
        foreach (var e in voice.SkipWhile(e => e.Start <= l.Units))
        {
            if (e.Start >= next.Units || e.IsRest) break;
            last = e.Start;
        }
        if (last == l.Units) return;
        int bar = Math.Min(_score.Bars - 1, last / Math.Max(1, _score.BarUnits));
        double to = NoteX(bar, last) + headW;
        from += 0.2 * _sp;
        if (to - from > 0.5 * _sp)
            dc.DrawLine(new Pen(_ink, 0.1 * _sp), new Point(from, y), new Point(to, y));
    }

    private ScoreLyric? NextSyllable(int index)
    {
        var l = _score.Lyrics[index];
        for (int i = index + 1; i < _score.Lyrics.Count; i++)
            if (_score.Lyrics[i].Part == l.Part && _score.Lyrics[i].Verse == l.Verse && _score.Lyrics[i].Units > l.Units) return _score.Lyrics[i];
        return null;
    }

    private FormattedText Words(string text) => Paint.Text(text, RipienoFonts.Ui, LyricSize * _sp, _ink, _dip);

    /// <summary>Stems down when the notes reach further above the middle line than below it.</summary>
    private static bool AutoUp(StaffRow row, IEnumerable<ScoreElement> elements)
    {
        int above = 0, below = 0;
        foreach (var e in elements)
            foreach (var p in e.Pitches)
            {
                int pos = Pos(p, row.Bass);
                above = Math.Max(above, pos - 4);
                below = Math.Max(below, 4 - pos);
            }
        return above <= below;
    }

    /// <summary>
    /// The noteheads of a chord: a second sits on the other side of the stem (to the right with the stem up, to the
    /// left with the stem down), as engravers do.
    /// </summary>
    private Engraved Heads(StaffRow row, ScoreElement e, double x, bool up)
    {
        var g = new Engraved { Up = up };
        double headW = _font.Width(HeadGlyph(e.Type), _em);
        var sorted = e.Pitches.Select(p => (Pitch: p, Pos: Pos(p, row.Bass))).OrderBy(h => up ? h.Pos : -h.Pos).ToList();
        int lastPos = int.MinValue;
        bool lastShifted = false;
        foreach (var (pitch, pos) in sorted)
        {
            bool second = lastPos != int.MinValue && Math.Abs(pos - lastPos) == 1 && !lastShifted;
            g.Heads.Add((pitch, pos, second ? (up ? x + headW - StemWidth * _sp : x - headW + StemWidth * _sp) : x));
            lastPos = pos;
            lastShifted = second;
        }
        g.HighY = g.Heads.Min(h => Y(row, h.Pos));
        g.LowY = g.Heads.Max(h => Y(row, h.Pos));
        g.StemX = up ? x + headW - StemWidth * _sp : x;
        double middle = Y(row, 4);
        g.Tip = up ? Math.Min(g.HighY - StemLength * _sp, middle) : Math.Max(g.LowY + StemLength * _sp, middle);
        return g;
    }

    /// <summary>Stem and flags of a chord not under a beam.</summary>
    private void Stem(DrawingContext dc, StaffRow row, Engraved g, int flags, bool whole)
    {
        if (whole) return;
        double extra = Math.Max(0, flags - 2) * 0.5 * _sp;
        g.Tip += g.Up ? -extra : extra;
        Bar(dc, g.StemX, g.Up ? g.LowY : g.HighY, g.Tip, StemWidth);
        if (flags > 0) Glyph(dc, (g.Up ? MusicFont.Flag8thUp : MusicFont.Flag8thDown) + 2 * (flags - 1), g.StemX, g.Tip);
    }

    /// <summary>Heads, ledger lines, accidentals and dots; the chord is kept for colouring while it sounds.</summary>
    private void EngraveChord(DrawingContext dc, StaffRow row, ScoreElement e, double x, Engraved g, int manual, List<Chord> chords)
    {
        int head = HeadGlyph(e.Type);
        double headW = _font.Width(head, _em);
        var runs = new GlyphRun[g.Heads.Count];
        var centres = new Point[g.Heads.Count];
        for (int i = 0; i < g.Heads.Count; i++)
        {
            var (_, pos, hx) = g.Heads[i];
            for (int l = -2; l >= pos; l -= 2) Ledger(dc, row, l, hx, headW);
            for (int l = 10; l <= pos; l += 2) Ledger(dc, row, l, hx, headW);
            runs[i] = _font.Run(head, new Point(hx, Y(row, pos)), _em, _dip);
            dc.DrawGlyphRun(_ink, runs[i]);
            Inked(Y(row, pos) - _sp / 2, Y(row, pos) + _sp / 2);
            centres[i] = new Point(hx + headW / 2, Y(row, pos));
        }

        // Accidentals from the top down, a new column whenever one would touch the one above
        double left = g.Heads.Min(h => h.X) - 0.25 * _sp;
        var columns = new List<List<int>>();
        foreach (var (pitch, pos, _) in g.Heads.Where(h => h.Pitch.Shown != Accidental.None).OrderByDescending(h => h.Pos))
        {
            int c = columns.FindIndex(col => col.All(p => Math.Abs(p - pos) >= 6));
            if (c < 0) { columns.Add([]); c = columns.Count - 1; }
            columns[c].Add(pos);
            int glyph = pitch.Shown switch { Accidental.Sharp => MusicFont.Sharp, Accidental.Flat => MusicFont.Flat, _ => MusicFont.Natural };
            Glyph(dc, glyph, left - _font.Width(glyph, _em) - c * 1.2 * _sp, Y(row, pos));
        }

        if (e.Dots > 0)
        {
            double right = g.Heads.Max(h => h.X) + headW + 0.35 * _sp;
            foreach (var (_, pos, _) in g.Heads)
                for (int d = 0; d < e.Dots; d++)
                    Glyph(dc, MusicFont.Dot, right + d * 0.5 * _sp, Y(row, pos % 2 == 0 ? pos + 1 : pos));
        }

        chords.Add(new Chord(x, Seconds(e.Start), Seconds(e.Start + e.Units), manual, runs, centres, g.Heads.Select(h => h.Pitch.Midi).ToArray(), _rows.IndexOf(row)));
    }

    private void Ledger(DrawingContext dc, StaffRow row, int pos, double x, double headW)
    {
        double y = Y(row, pos);
        dc.DrawRectangle(_ink, null, new Rect(x - LedgerOverhang * _sp, y - LedgerWidth * _sp / 2, headW + 2 * LedgerOverhang * _sp, Math.Max(1, LedgerWidth * _sp)));
    }

    /// <summary>
    /// How far a rest of voice <paramref name="v"/> moves from the middle line when voices share the staff: past the other
    /// voices' notes sounding while it lasts, above them for the upper voice, below for the lower (3 Dec 2026, user: the
    /// rests of the voices sat on the notes). <paramref name="usual"/> is the shift with nothing in the way.
    /// </summary>
    private static int RestShift(ScoreStaff staff, int v, int bar, ScoreElement rest, bool bass, int usual)
    {
        if (usual == 0) return 0;
        int end = rest.Start + rest.Units, shift = usual;
        for (int o = 0; o < staff.Voices.Count; o++)
        {
            if (o == v || bar >= staff.Voices[o].Bars.Count) continue;
            foreach (var e in staff.Voices[o].Bars[bar])
            {
                if (e.IsRest || e.Start >= end || e.Start + e.Units <= rest.Start) continue;
                foreach (var pitch in e.Pitches)
                {
                    int pos = Pos(pitch, bass) - 4;   // from the middle line, where a rest sits
                    // A rest reaches about three steps either side of its middle; one step of air
                    shift = usual > 0 ? Math.Max(shift, pos + 4) : Math.Min(shift, pos - 4);
                }
            }
        }
        // On a line or in a space alike, but whole steps of two keep it on the staff's grid
        return usual > 0 ? (shift + 1) / 2 * 2 : -((-shift + 1) / 2 * 2);
    }
    private void Rest(DrawingContext dc, StaffRow row, ScoreElement e, double x, int shift)
    {
        int glyph = RestGlyph(e.Type);
        // A whole rest hangs from the fourth line; the others sit on the middle line
        int pos = (e.Type == "whole" ? 6 : 4) + shift;
        Glyph(dc, glyph, x, Y(row, pos));
        for (int d = 0; d < e.Dots; d++) Glyph(dc, MusicFont.Dot, x + _font.Width(glyph, _em) + (0.3 + d * 0.5) * _sp, Y(row, pos + 1));
        // Kept so a touch on the rest can put the note editor's cursor on it
        _restSpots.Add(new RestSpot(new Point(x + _font.Width(glyph, _em) / 2, Y(row, pos)), Seconds(e.Start), _rows.IndexOf(row)));
    }

    private void MeasureRest(DrawingContext dc, StaffRow row, int bar, ScoreElement e)
    {
        double w = _font.Width(MusicFont.RestWhole, _em);
        double from = bar == 0 ? _barX[0] + Lead(0) : _barX[bar];
        Glyph(dc, MusicFont.RestWhole, (from + _barX[bar + 1]) / 2 - w / 2, Y(row, 6));
        _restSpots.Add(new RestSpot(new Point((from + _barX[bar + 1]) / 2, Y(row, 6)), Seconds(e.Start), _rows.IndexOf(row)));
    }

    // ------------------------------------------------------------------ beams

    /// <summary>Runs of two or more flagged notes inside one beat (a dotted quarter in 6/8, 9/8, 12/8), broken by rests.</summary>
    private List<List<int>> BeamGroups(IReadOnlyList<ScoreElement> elements, int bar)
    {
        int beat = _score.BeatUnit == 8 && _score.BeatsPerBar % 3 == 0 ? 3 * _score.Units / 2 : _score.Units;
        var groups = new List<List<int>>();
        var current = new List<int>();
        int currentBeat = -1;
        void Close()
        {
            if (current.Count >= 2) groups.Add(current);
            current = new List<int>();
        }
        for (int i = 0; i < elements.Count; i++)
        {
            var e = elements[i];
            if (e.IsRest || Flags(e.Type) == 0) { Close(); continue; }
            int b = (e.Start - bar * _score.BarUnits) / beat;
            if (current.Count > 0 && b != currentBeat) Close();
            currentBeat = b;
            current.Add(i);
        }
        Close();
        return groups;
    }

    /// <summary>
    /// One beamed group: a common stem direction, the beam through the first and last stems with its slope held to
    /// one space, moved away from the heads until every stem keeps its minimum length; second and further beams
    /// join neighbours that share them, a lone shorter note gets a stub.
    /// </summary>
    private void BeamGroup(DrawingContext dc, StaffRow row, int bar, IReadOnlyList<ScoreElement> elements, List<int> group, bool? forced, Engraved?[] engraved)
    {
        bool up = forced ?? AutoUp(row, group.Select(i => elements[i]));
        var heads = group.Select(i => Heads(row, elements[i], NoteX(bar, elements[i].Start), up)).ToList();
        var flags = group.Select(i => Flags(elements[i].Type)).ToList();
        double xF = heads[0].StemX + StemWidth * _sp / 2, xL = heads[^1].StemX + StemWidth * _sp / 2;
        double slope = 0;
        if (xL > xF)
        {
            double rise = Math.Clamp(heads[^1].Tip - heads[0].Tip, -_sp, _sp);
            slope = rise / (xL - xF);
        }
        double minLength = (2.5 + BeamSpacing * (flags.Max() - 1)) * _sp;
        double a = heads[0].Tip - slope * xF;
        foreach (var g in heads)
        {
            double x = g.StemX + StemWidth * _sp / 2;
            a = up ? Math.Min(a, g.HighY - minLength - slope * x) : Math.Max(a, g.LowY + minLength - slope * x);
        }
        double BeamY(double x) => a + slope * x;

        for (int k = 0; k < heads.Count; k++)
        {
            var g = heads[k];
            g.Tip = BeamY(g.StemX + StemWidth * _sp / 2);
            Bar(dc, g.StemX, up ? g.LowY : g.HighY, g.Tip, StemWidth);
            engraved[group[k]] = g;
        }

        double inward = up ? 1 : -1;
        Beam(dc, heads[0].StemX, heads[^1].StemX + StemWidth * _sp, BeamY, 0, inward);
        for (int level = 2; level <= flags.Max(); level++)
        {
            double offset = (level - 1) * BeamSpacing * _sp;
            for (int k = 0; k < heads.Count; k++)
            {
                if (flags[k] < level) continue;
                bool right = k + 1 < heads.Count && flags[k + 1] >= level, left = k > 0 && flags[k - 1] >= level;
                if (right) Beam(dc, heads[k].StemX, heads[k + 1].StemX + StemWidth * _sp, BeamY, offset, inward);
                else if (!left)
                {
                    double stub = 1.1 * _sp;
                    if (k > 0) Beam(dc, heads[k].StemX - stub, heads[k].StemX + StemWidth * _sp, BeamY, offset, inward);
                    else Beam(dc, heads[k].StemX, heads[k].StemX + stub, BeamY, offset, inward);
                }
            }
        }
    }

    private void Beam(DrawingContext dc, double x0, double x1, Func<double, double> beamY, double offset, double inward)
    {
        double t = BeamThickness * _sp * inward, o = offset * inward;
        var geometry = Paint.Path(true, true, new Point(x0, beamY(x0) + o), new Point(x1, beamY(x1) + o), new Point(x1, beamY(x1) + o + t), new Point(x0, beamY(x0) + o + t));
        dc.DrawGeometry(_ink, null, geometry);
        Inked(beamY(x0) + o, beamY(x1) + o);   // the beam's thickness is towards the heads
    }

    // ------------------------------------------------------------------ ties, tuplets, bar lines, time signature

    /// <summary>
    /// A tie from each head to the same key in the next value of the voice (maybe in the next bar): over the heads
    /// with the stem down, under them with the stem up; in a chord the top note's tie bends up, the bottom one's down.
    /// </summary>
    private void Ties(DrawingContext dc, StaffRow row, ScoreVoice voice, int bar, int index, Engraved g)
    {
        var elements = voice.Bars[bar];
        ScoreElement? next = null;
        int nextBar = bar;
        if (index + 1 < elements.Count) next = elements[index + 1];
        else if (bar + 1 < voice.Bars.Count && voice.Bars[bar + 1].Count > 0) { next = voice.Bars[bar + 1][0]; nextBar = bar + 1; }
        if (next == null || next.IsRest) return;
        double headW = _font.Width(HeadGlyph(elements[index].Type), _em);
        double x1End = NoteX(nextBar, next.Start);
        int top = g.Heads.Max(h => h.Pos), bottom = g.Heads.Min(h => h.Pos);
        foreach (var (pitch, pos, hx) in g.Heads)
        {
            if (!next.Pitches.Any(p => p.Midi == pitch.Midi)) continue;
            bool over = g.Heads.Count > 1 ? (pos == top || (pos != bottom && pos >= 4)) : !g.Up;
            double y = Y(row, pos) + (over ? -0.55 : 0.55) * _sp;
            Tie(dc, hx + headW * 0.85, x1End + headW * 0.15, y, over);
        }
    }

    private void Tie(DrawingContext dc, double x0, double x1, double y, bool over)
    {
        if (x1 <= x0) return;
        double bend = Math.Min(0.9 * _sp, 0.3 * _sp + 0.08 * (x1 - x0)) * (over ? -1 : 1);
        double thick = 0.18 * _sp * (over ? -1 : 1);
        double d = (x1 - x0) / 4;
        var geometry = Paint.Shape(new Point(x0, y), true, true, o =>
        {
            o.CubicTo(new Point(x0 + d, y + bend), new Point(x1 - d, y + bend), new Point(x1, y));
            o.CubicTo(new Point(x1 - d, y + bend + thick), new Point(x0 + d, y + bend + thick), new Point(x0, y));
        });
        dc.DrawGeometry(_ink, null, geometry);
        Inked(y, y + 0.75 * bend + thick);   // the highest point of the curve
    }

    /// <summary>A small 3 over (or under) each triplet, beyond the stems.</summary>
    private void Tuplets(DrawingContext dc, StaffRow row, int bar, IReadOnlyList<ScoreElement> elements, Engraved?[] engraved)
    {
        for (int i = 0; i < elements.Count; i++)
        {
            if (!elements[i].TupletStart) continue;
            int j = i;
            while (j < elements.Count - 1 && !elements[j].TupletStop) j++;
            var span = Enumerable.Range(i, j - i + 1).Select(k => engraved[k]).Where(g => g != null).ToList();
            bool above = span.Count == 0 || span.All(g => g!.Up);
            double y = above
                ? Math.Min(row.Top, span.Count == 0 ? row.Top : span.Min(g => g!.Tip)) - 0.8 * _sp
                : Math.Max(row.Top + StaffHeight * _sp, span.Max(g => g!.Tip)) + 2.2 * _sp;
            double x0 = NoteX(bar, elements[i].Start), x1 = NoteX(bar, elements[j].Start) + _font.Width(MusicFont.HeadBlack, _em);
            double em = _em * 0.8;
            double w = _font.Width(MusicFont.Tuplet3, em);
            dc.DrawGlyphRun(_ink, _font.Run(MusicFont.Tuplet3, new Point((x0 + x1) / 2 - w / 2, y), em, _dip));
            var (up, down) = _font.InkReach(MusicFont.Tuplet3);
            Inked(y - up * em, y + down * em);
            i = j;
        }
    }

    /// <summary>The bar line closing the bar through each part's staves; the last one thin and thick.</summary>
    private void BarLines(DrawingContext dc, int bar)
    {
        if (Unmetred) return;   // a chant: its own bars, drawn with its notes
        double x = _barX[bar + 1];
        bool last = bar == _score.Bars - 1;
        for (int p = 0; p < _score.Parts.Count; p++)
        {
            var rows = _rows.Where(r => r.Part == p && r != _chantRow).ToList();
            if (rows.Count == 0) continue;
            double top = rows[0].Top, bottom = rows[^1].Top + StaffHeight * _sp;
            if (last)
            {
                Bar(dc, x - ThickBarLine * _sp, top, bottom, ThickBarLine);
                Bar(dc, x - (ThickBarLine + 0.5 + BarLineWidth) * _sp, top, bottom, BarLineWidth);
            }
            else if (_score.RepeatEnds.Contains(bar))
            {
                // «:‖» (3 Dec 2026, user: the repeats written in the editor shown in the canto too)
                Bar(dc, x - ThickBarLine * _sp, top, bottom, ThickBarLine);
                Bar(dc, x - (ThickBarLine + 0.5 + BarLineWidth) * _sp, top, bottom, BarLineWidth);
                foreach (var row in rows) RepeatDots(dc, row, x - (ThickBarLine + 1.1 + BarLineWidth) * _sp);
            }
            else Bar(dc, x - BarLineWidth * _sp, top, bottom, BarLineWidth);
            if (_score.RepeatStarts.Contains(bar))
            {
                // «‖:» at the start of this bar
                double at = _barX[bar];
                Bar(dc, at, top, bottom, ThickBarLine);
                Bar(dc, at + (ThickBarLine + 0.5) * _sp, top, bottom, BarLineWidth);
                foreach (var row in rows) RepeatDots(dc, row, at + (ThickBarLine + 1.1 + BarLineWidth) * _sp);
            }
            if (p == 0 && _score.FirstEndings.Where(e => e.From <= bar && bar <= e.To).Select(e => ((int From, int To)?)e).FirstOrDefault() is var (from, to))
            {
                // The «1.» bracket over the bars played only the first time
                double y = rows[0].Top - 2.2 * _sp, x0 = _barX[bar] + (bar == from ? 0.3 * _sp : 0), x1 = x - (bar == to ? 0.6 * _sp : 0);
                dc.DrawRectangle(_ink, null, new Rect(x0, y, Math.Max(1, x1 - x0), Math.Max(1, BarLineWidth * _sp)));
                if (bar == from)
                {
                    dc.DrawRectangle(_ink, null, new Rect(x0, y, Math.Max(1, BarLineWidth * _sp), 1.6 * _sp));
                    dc.DrawText(Words("1."), new Point(x0 + 0.4 * _sp, y + 0.1 * _sp));
                }
                if (bar == to) dc.DrawRectangle(_ink, null, new Rect(x1 - BarLineWidth * _sp, y, Math.Max(1, BarLineWidth * _sp), 1.6 * _sp));
            }
        }
    }

    /// <summary>The two dots of a repeat sign, in the second and third space of the staff.</summary>
    private void RepeatDots(DrawingContext dc, StaffRow row, double cx)
    {
        double r = 0.25 * _sp;
        dc.DrawEllipse(_ink, null, new Point(cx, Y(row, 3)), r, r);
        dc.DrawEllipse(_ink, null, new Point(cx, Y(row, 5)), r, r);
    }

    private void TimeSignature(DrawingContext dc)
    {
        if (Unmetred) return;
        double x = 1.0 * _sp;
        foreach (var row in _rows.Where(r => r != _chantRow))
        {
            Digits(dc, _score.BeatsPerBar, x, Y(row, 6));
            Digits(dc, _score.BeatUnit, x, Y(row, 2));
        }
    }

    private void Digits(DrawingContext dc, int n, double x, double y)
    {
        string text = n.ToString(CultureInfo.InvariantCulture);
        double w = TimeSigWidth(n);
        double at = x + (_timeSigWidth - w) / 2;
        foreach (char c in text)
        {
            int glyph = MusicFont.TimeSig0 + (c - '0');
            Glyph(dc, glyph, at, y);
            at += _font.Width(glyph, _em);
        }
    }
}
