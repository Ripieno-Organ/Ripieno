using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Controls.Notation;

/// <summary>
/// A Gregorian chant drawn as in the Solesmes books (14 Nov 2026, user: «vedere la partitura trasformata e non in
/// gregoriano non è il massimo … il canto in alto in latino e l'organo sotto normale»): the part named
/// <see cref="GabcScore.ChantPartName"/> gets a staff of four lines with a C or F clef chosen to hold the melody, square
/// notes (Bravura's plainchant glyphs) placed in time like the organ under them, the notes of one syllable joined into
/// a neume, a dot or an episema on a lengthened note, the chant's bars (divisiones) at its breaths; the Latin words stay
/// under it. The organ's staves are drawn as before, so what is sung and what is played line up.
/// </summary>
internal sealed partial class NotationLayout
{
    // SMuFL plainchant code points
    // The square note: SMuFL noteheadSquareBlack, a true square (the plainchant punctum E990 is drawn in a rounder style)
    private const int ChantPunctum = 0xE0B9, ChantCClef = 0xE906, ChantFClef = 0xE902, ChantEpisema = 0xE9D8, ChantAugmentum = 0xE9D9;

    /// <summary>The chant's clef: F or C, on line 1..4 (from the bottom), and the diatonic step (from C0) of the note it names.</summary>
    private readonly record struct ChantClef(bool F, int Line, int Named)
    {
        /// <summary>Half spaces from the bottom line of the four-line staff.</summary>
        public int Pos(ScorePitch p) => 2 * (Line - 1) + (p.Diatonic - Named);
    }

    private StaffRow? _chantRow;
    private ChantClef _chantClef;

    /// <summary>Bravura's plainchant glyphs are small at the staff's em: the square note about one staff space.</summary>
    private double ChantEm => 1.15 * _em;

    /// <summary>The chant's words sit closer to its staff than a hymn's under its stems.</summary>
    private const double ChantLyricGap = 1.4;

    /// <summary>A score with a chant has no metre: no time signature, no regular bar lines, the chant's own bars instead.</summary>
    private bool Unmetred => _chantRow != null;

    /// <summary>The staff of the chant, if the score has one, and the clef that holds its notes best.</summary>
    private void FindChant()
    {
        int part = -1;
        for (int p = 0; p < _score.Parts.Count; p++)
            if (_score.Parts[p].Name == GabcScore.ChantPartName) { part = p; break; }
        if (part < 0) return;
        _chantRow = _rows.FirstOrDefault(r => r.Part == part && r.Staff == 0);
        var pitches = _score.Parts[part].Staves[0].Voices.SelectMany(v => v.Bars).SelectMany(b => b).SelectMany(e => e.Pitches).ToList();
        if (pitches.Count == 0) { _chantClef = new ChantClef(false, 4, 35); return; }
        // The clefs of the chant books in order of use; the octave of the note named so the melody sits on the staff
        (bool F, int Line)[] clefs = [(false, 4), (false, 3), (true, 3), (false, 2), (true, 4), (false, 1), (true, 2)];
        double best = double.MaxValue;
        foreach (var (f, line) in clefs)
            for (int octave = 2; octave <= 6; octave++)
            {
                var clef = new ChantClef(f, line, octave * 7 + (f ? 3 : 0));
                // Outside the staff costs, more the further; the space just above or below is free
                double cost = pitches.Sum(p => { int pos = clef.Pos(p); return pos < -1 ? -1 - pos : pos > 7 ? pos - 7 : 0; }) * 10
                    + Array.IndexOf(clefs, (f, line));
                if (cost < best) { best = cost; _chantClef = clef; }
            }
    }

    /// <summary>y of a chant position: its four lines are the top four of the five a staff row has.</summary>
    private double ChantY(int pos) => Y(_chantRow!, pos + 2);

    /// <summary>The chant's notes and bars in this bar of the score.</summary>
    private void EngraveChant(DrawingContext dc, int bar, List<Chord> chords)
    {
        var row = _chantRow!;
        var part = _score.Parts[row.Part];
        var voice = part.Staves[0].Voices.FirstOrDefault();
        if (voice == null) return;
        var elements = voice.Bars[bar];
        double headW = InkWidth(ChantPunctum);
        for (int i = 0; i < elements.Count; i++)
        {
            var e = elements[i];
            double x = NoteX(bar, e.Start);
            if (e.IsRest)
            {
                if (!e.TieStop) Divisio(dc, x + 0.4 * _sp, e.Units, bar == _score.Bars - 1 && i == elements.Count - 1);
                continue;
            }
            if (e.TieStop) continue;   // a note the score split at its bar line: drawn once, where it starts
            if (!Neumes().TryGetValue(e, out var mark)) continue;
            var pitch = e.Pitches[^1];
            int pos = mark.Pos;
            double nx = mark.X, line = Math.Max(1, 0.13 * _sp);
            double width = mark.Rhombus ? InkWidth(ChantInclinatum) : headW;
            for (int l = -2; l >= pos; l -= 2) ChantLedger(dc, l, nx, width);
            for (int l = 8; l <= pos; l += 2) ChantLedger(dc, l, nx, width);
            if (mark.Flat) Glyph(dc, MusicFont.Flat, nx - _font.Width(MusicFont.Flat, _em) - 0.3 * _sp, ChantY(pos));
            var run = _font.Run(mark.Rhombus ? ChantInclinatum : ChantPunctum, new Point(nx, ChantY(pos)), ChantEm, _dip);
            dc.DrawGlyphRun(_ink, run);

            // The strokes of the neume: the line joining this note to the one before, the stem of a clivis or a virga
            if (mark.JoinFrom is int from)
                dc.DrawRectangle(_ink, null, new Rect(mark.JoinX - line, Math.Min(ChantY(from), ChantY(pos)), line, Math.Abs(ChantY(from) - ChantY(pos))));
            if (mark.StemLeftTo is int down)
                dc.DrawRectangle(_ink, null, new Rect(nx, ChantY(pos), Math.Max(1, 0.16 * _sp), ChantY(down) - ChantY(pos) + 0.9 * _sp));
            if (mark.Virga)
                dc.DrawRectangle(_ink, null, new Rect(nx + headW - line, ChantY(pos), line, 2.2 * _sp));

            // A lengthened note: a dot (punctum mora) when it ends the phrase alone, else the horizontal episema
            int whole = e.Units + (e.TieStart ? Following(bar, i)?.Units ?? 0 : 0);
            if (whole >= _score.Units)
            {
                var before = Previous(bar, i);
                var after = Next(bar, i);
                bool alone = before is not { } p || p.IsRest || !SameSyllable(p, e) || p.Units < _score.Units;
                if ((after == null || after.IsRest) && alone)
                    dc.DrawGlyphRun(_ink, _font.Run(MusicFont.Dot, new Point(nx + width + 0.35 * _sp, ChantY(pos % 2 == 0 ? pos + 1 : pos)), 1.3 * _em, _dip));
                else
                    dc.DrawRectangle(_ink, null, new Rect(nx, ChantY(pos) - (pos % 2 == 0 ? 1.0 : 0.85) * _sp, width, Math.Max(1, 0.16 * _sp)));
            }
            chords.Add(new Chord(nx, Seconds(e.Start), Seconds(e.Start + whole), part.Manual, [run],
                [new Point(nx + width / 2, ChantY(pos))], [pitch.Midi], _rows.IndexOf(row)));
        }
    }

    private const int ChantInclinatum = 0xE0DB;   // noteheadDiamondBlack: the rhombus of a climacus

    /// <summary>
    /// How a note of the chant is drawn inside its neume: where (x), on which line or space, as a square or a rhombus,
    /// the stroke joining it to the note before (at <see cref="JoinX"/>), the stem of a clivis (down on its left to the
    /// next note) or of a virga (on its right), and a flat before it.
    /// </summary>
    private sealed record NeumeMark(double X, int Pos, bool Rhombus, int? JoinFrom, double JoinX, int? StemLeftTo, bool Virga, bool Flat);

    private Dictionary<ScoreElement, NeumeMark>? _neumes;

    /// <summary>
    /// The neumes of the chant, as the Solesmes books draw them (14 Nov 2026, user: «parti dai neumi come nei libri»): the
    /// notes of a syllable are one figure, drawn close together from where the syllable starts. Two notes rising are a
    /// pes (podatus), the upper one right above the lower; two falling a clivis, the first with its stem down on the
    /// left; a rise then a fall a torculus, side by side; three or more falling from a high note a climacus, a virga then
    /// rhombi stepping down. Joined notes share a thin vertical stroke. A B flat gets its flat before it at the start of
    /// a word (it holds to the end of the word, as in chant).
    /// </summary>
    private Dictionary<ScoreElement, NeumeMark> Neumes()
    {
        if (_neumes != null) return _neumes;
        _neumes = new Dictionary<ScoreElement, NeumeMark>(ReferenceEqualityComparer.Instance);
        var voice = _score.Parts[_chantRow!.Part].Staves[0].Voices[0];
        var all = new List<(ScoreElement E, int Bar)>();
        for (int b = 0; b < voice.Bars.Count; b++)
            foreach (var e in voice.Bars[b])
                if (!e.TieStop) all.Add((e, b));
        double headW = InkWidth(ChantPunctum), rhombW = InkWidth(ChantInclinatum);
        bool flatSaid = false;
        for (int i = 0; i < all.Count;)
        {
            if (all[i].E.IsRest) { flatSaid = false; i++; continue; }
            // One syllable's notes
            int end = i + 1;
            while (end < all.Count && !all[end].E.IsRest && SameSyllable(all[end - 1].E, all[end].E)) end++;
            var group = all.GetRange(i, end - i);
            if (_score.Lyrics.Any(l => l.Part == _chantRow.Part && l.Verse == 0 && l.Units == group[0].E.Start && !Continues(l))) flatSaid = false;
            var pos = group.Select(g => _chantClef.Pos(g.E.Pitches[^1])).ToArray();
            double x = NoteX(group[0].Bar, group[0].E.Start);
            for (int k = 0; k < group.Count; k++)
            {
                var pitch = group[k].E.Pitches[^1];
                bool flat = pitch.Alter < 0 && !flatSaid;
                if (pitch.Alter < 0) flatSaid = true;
                if (k == 0)
                {
                    // A climacus: three or more falling from the first note; a clivis: the first falls once and stops
                    bool climacus = group.Count >= 3 && pos[1] < pos[0] && pos[2] < pos[1];
                    bool clivis = !climacus && group.Count >= 2 && pos[1] < pos[0] && (group.Count == 2 || pos[2] >= pos[1]);
                    _neumes[group[0].E] = new NeumeMark(x, pos[0], false, null, 0, clivis ? pos[1] : null, climacus, flat);
                    continue;
                }
                var prev = _neumes[group[k - 1].E];
                bool rise = pos[k] > pos[k - 1], fall = pos[k] < pos[k - 1];
                bool inClimacus = group.Count >= 3 && pos[1] < pos[0] && pos[2] < pos[1] && Enumerable.Range(1, k).All(j => pos[j] < pos[j - 1]);
                if (inClimacus)
                {
                    // Rhombi stepping down to the right, without strokes
                    double rx = prev.X + (k == 1 ? headW + 0.1 * _sp : 0.8 * rhombW);
                    _neumes[group[k].E] = new NeumeMark(rx, pos[k], true, null, 0, null, false, flat);
                    continue;
                }
                // A pes: a rise not followed by a fall (that would be a torculus), drawn right above the note before
                bool pes = rise && !(k + 1 < group.Count && pos[k + 1] < pos[k]) && !prev.Rhombus && prev.X == XOfStackBase(prev);
                if (pes)
                {
                    _neumes[group[k].E] = new NeumeMark(prev.X, pos[k], false, pos[k - 1], prev.X + headW, null, false, flat);
                    continue;
                }
                // Side by side: joined when the pitch changes, a little apart when it repeats
                double nx = prev.X + (rise || fall ? headW - 0.13 * _sp : headW + 0.35 * _sp);
                _neumes[group[k].E] = new NeumeMark(nx, pos[k], false, rise || fall ? pos[k - 1] : null, nx + 0.13 * _sp, null, false, flat);
            }
            i = end;
        }
        return _neumes;
    }

    /// <summary>A note is a base a pes can stand on unless it already is the top of one (two stacked are the limit).</summary>
    private double XOfStackBase(NeumeMark mark) =>
        _neumes!.Values.Any(m => m != mark && m.X == mark.X && m.Pos < mark.Pos && m.JoinFrom == null) ? double.NaN : mark.X;

    /// <summary>Width of a chant glyph as drawn (its ink), not its advance: the strokes of a neume must meet its edges.</summary>
    private double InkWidth(int codePoint) => _font.InkWidth(codePoint, ChantEm, _dip);

    /// <summary>The syllable is not the last of its word (a dash follows it).</summary>
    private static bool Continues(ScoreLyric l) => l.Hyphen;

    /// <summary>The chant's bar at a breath: a half line for a short one, the whole height for a long one, two at the end.</summary>
    private void Divisio(DrawingContext dc, double x, int units, bool last)
    {
        double w = BarLineWidth;
        if (last)
        {
            Bar(dc, x, ChantY(0), ChantY(6), w);
            Bar(dc, x + 0.5 * _sp, ChantY(0), ChantY(6), ThickBarLine);
        }
        else if (units >= _score.Units) Bar(dc, x, ChantY(0), ChantY(6), w);
        else Bar(dc, x, ChantY(1), ChantY(5), w);
        // At the long breaths the organ's staves get a bar line too, as in the accompaniment books
        if (units < _score.Units && !last) return;
        foreach (var row in _rows.Where(r => r != _chantRow))
        {
            Bar(dc, x, row.Top, row.Top + StaffHeight * _sp, w);
            if (last) Bar(dc, x + 0.5 * _sp, row.Top, row.Top + StaffHeight * _sp, ThickBarLine);
        }
    }

    private void ChantLedger(DrawingContext dc, int pos, double x, double headW)
    {
        double y = ChantY(pos);
        dc.DrawRectangle(_ink, null, new Rect(x - 0.3 * _sp, y - LedgerWidth * _sp / 2, headW + 0.6 * _sp, Math.Max(1, LedgerWidth * _sp)));
    }

    /// <summary>The element before element <paramref name="i"/> of the chant's voice, across bar lines; null at the start.</summary>
    private ScoreElement? Previous(int bar, int i)
    {
        var voice = _score.Parts[_chantRow!.Part].Staves[0].Voices[0];
        for (int b = bar, k = i - 1; b >= 0; b--, k = b >= 0 ? voice.Bars[b].Count - 1 : 0)
            for (; k >= 0; k--)
                if (!voice.Bars[b][k].TieStop) return voice.Bars[b][k];
        return null;
    }

    /// <summary>The element after element <paramref name="i"/>, a tied rest of the same note skipped; null at the end.</summary>
    private ScoreElement? Next(int bar, int i)
    {
        var voice = _score.Parts[_chantRow!.Part].Staves[0].Voices[0];
        for (int b = bar, k = i + 1; b < voice.Bars.Count; b++, k = 0)
            for (; k < voice.Bars[b].Count; k++)
                if (!voice.Bars[b][k].TieStop) return voice.Bars[b][k];
        return null;
    }

    /// <summary>The piece tied after element <paramref name="i"/> (a note split at a bar line).</summary>
    private ScoreElement? Following(int bar, int i)
    {
        var voice = _score.Parts[_chantRow!.Part].Staves[0].Voices[0];
        if (i + 1 < voice.Bars[bar].Count) return voice.Bars[bar][i + 1];
        return bar + 1 < voice.Bars.Count && voice.Bars[bar + 1].Count > 0 ? voice.Bars[bar + 1][0] : null;
    }

    /// <summary>No syllable of the chant starts after <paramref name="a"/> and at or before <paramref name="b"/>.</summary>
    private bool SameSyllable(ScoreElement a, ScoreElement b)
    {
        int part = _chantRow!.Part;
        return !_score.Lyrics.Any(l => l.Part == part && l.Verse == 0 && l.Units > a.Start && l.Units <= b.Start);
    }

    /// <summary>The chant's clef at the start of its staff in the header.</summary>
    private void ChantHeaderClef(DrawingContext dc, double x)
    {
        dc.DrawGlyphRun(_ink, _font.Run(_chantClef.F ? ChantFClef : ChantCClef, new Point(x, ChantY(2 * (_chantClef.Line - 1))), 1.6 * _em, _dip));
    }
}
