using System.Globalization;
using System.Runtime.CompilerServices;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Controls.Notation;

/// <summary>
/// A score engraved once on one endless line of staves, for the view that scrolls it under a fixed "now" line. Every
/// bar is a frozen drawing in content coordinates (x from the start of bar one), the clefs and key signature a fixed
/// header on the left, and a time map turns the playing position in seconds into the x of the music sounding, so a
/// frame only shifts drawings already made and colours the noteheads sounding.
/// </summary>
internal sealed partial class NotationLayout
{
    /// <summary>A bar's drawing and the horizontal span it covers (ties may reach into the next bar).</summary>
    public readonly record struct BarDrawing(double Left, double Right, DrawingGroup Drawing);

    /// <summary>A chord: where it is, when it sounds, and its noteheads to draw again in colour while it does.</summary>
    public sealed record Chord(double X, double Start, double End, int Colour, GlyphRun[] Heads, Point[] Centres, int[] Midis, int Row);

    /// <summary>A rest drawn on the score: its centre, when it starts, its staff row.</summary>
    public readonly record struct RestSpot(Point Centre, double Start, int Row);

    private readonly List<RestSpot> _restSpots = [];

    /// <summary>The rests drawn, in the order they were engraved.</summary>
    public IReadOnlyList<RestSpot> Rests => _restSpots;

    /// <summary>The row of a part's staff (0 = its first), -1 when there is none.</summary>
    public int RowOf(int part, int staff) => _rows.FindIndex(r => r.Part == part && r.Staff == staff);

    /// <summary>The part and the staff (0 = the part's first) a row draws: the other way of <see cref="RowOf"/>.</summary>
    public (int Part, int Staff)? PlaceOfRow(int row) => row >= 0 && row < _rows.Count ? (_rows[row].Part, _rows[row].Staff) : null;

    private sealed record StaffRow(int Part, int Staff, double Top, bool Bass);

    // Engraving sizes in staff spaces (Bravura's engraving defaults where it has them)
    private const double StaffLine = 0.13, StemWidth = 0.12, LedgerWidth = 0.16, BarLineWidth = 0.16, ThickBarLine = 0.5;
    private const double StemLength = 3.5, BeamThickness = 0.5, BeamSpacing = 0.75, LedgerOverhang = 0.4;
    private const double GrandStaffGap = 4.2, PartGap = 4.8, StaffHeight = 4, StaffAir = 1.0, MaxStaffGap = 11;
    private const double MinSpace = 3, MaxSpace = 16;
    // The words start below where the down stems of the notes under the staff usually end
    private const double LyricLine = 1.8, LyricGap = 4.2, LyricSize = 1.45;

    private readonly ScoreModel _score;
    private readonly MidiSong _song;
    private readonly MusicFont _font;
    private readonly Brush _ink;
    private readonly double _dip;
    private readonly double _sp, _em, _perQuarter, _timeSigWidth;
    private readonly List<StaffRow> _rows = new();
    private readonly double[] _barX, _baseBarX;
    private readonly int[] _onsets;
    private readonly double[] _extra;
    private readonly double[] _mapSeconds, _mapX;
    private readonly int[] _lyricLines;
    private readonly double[] _lyricGap;

    public double HeaderWidth { get; }
    public DrawingGroup Header { get; }
    public DrawingGroup Lines { get; }
    public IReadOnlyList<BarDrawing> Bars { get; }

    /// <summary>The chords sorted by <see cref="Chord.X"/>.</summary>
    public IReadOnlyList<Chord> Chords { get; }

    /// <summary>Where each bar starts on the long line, and the end of the last one (the rows of a still sheet are cut there: <see cref="ScoreRows"/>).</summary>
    public IReadOnlyList<double> BarXs => _barX;

    /// <summary>One staff space in pixels.</summary>
    public double Space => _sp;

    /// <summary>The height of the whole score in staff spaces: times a readable space it is the height the score wants.</summary>
    public double SpacesTall { get; }

    /// <param name="rowWidth">Width of a page of a sheet that stands still: its rows are filled to the right edge (<see cref="Justify"/>); 0 = one long line.</param>
    /// <param name="topRoom">Room kept free above the music for what the view draws over it (the clock of the stand), in the units of <paramref name="height"/>.</param>
    /// <param name="margins">Room above and below the staves: <see cref="Engrave"/> finds what the score needs.</param>
    private NotationLayout(ScoreModel score, MidiSong song, MusicFont font, double width, double height, double pixelsPerDip, Brush ink, Brush paper, double topRoom, double rowWidth, SheetMargins margins)
    {
        _score = score;
        _song = song;
        _font = font;
        _ink = ink;
        _dip = pixelsPerDip;

        // Staff space from the height: every staff and gap must fit, and the lines of words under a part's first staff
        _lyricLines = new int[score.Parts.Count];
        foreach (var l in score.Lyrics) _lyricLines[l.Part] = Math.Max(_lyricLines[l.Part], l.Verse + 1);
        _lyricGap = new double[score.Parts.Count];
        for (int p = 0; p < score.Parts.Count; p++) _lyricGap[p] = LyricGapFor(p);
        double spaces = margins.Top + margins.Bottom;
        for (int p = 0; p < score.Parts.Count; p++)
            spaces += score.Parts[p].Staves.Count * StaffHeight + Enumerable.Range(1, Math.Max(0, score.Parts[p].Staves.Count - 1)).Sum(s => StaffGap(score.Parts[p].Staves[s - 1], score.Parts[p].Staves[s])) + GapBefore(p) + LyricSpace(p);
        SpacesTall = spaces;
        double room = Math.Max(0, height - topRoom);
        _sp = Math.Clamp(room / spaces, MinSpace, MaxSpace);
        _em = 4 * _sp;
        double y = height - room + Math.Max(0, (room - spaces * _sp) / 2) + margins.Top * _sp;
        for (int p = 0; p < score.Parts.Count; p++)
        {
            y += GapBefore(p) * _sp;
            for (int s = 0; s < score.Parts[p].Staves.Count; s++)
            {
                if (s > 0) y += StaffGap(score.Parts[p].Staves[s - 1], score.Parts[p].Staves[s]) * _sp;
                _rows.Add(new StaffRow(p, s, y, score.Parts[p].Staves[s].Bass));
                y += StaffHeight * _sp;
                if (s == 0) y += LyricSpace(p) * _sp;
            }
        }
        _musicBottom = y;
        FindChant();

        // Width of a quarter from the short notes: the tenth shortest note gets room for its head and a gap
        var lengths = Elements().Where(e => !e.IsRest).Select(e => e.Units / (double)score.Units).Order().ToList();
        double shortest = lengths.Count == 0 ? 1 : Math.Max(0.125, lengths[lengths.Count / 10]);
        _perQuarter = Math.Clamp(2.6 * _sp / shortest, 5 * _sp, 14 * _sp);
        // ...but a bar never wider than 45% of the view, so what comes next is always in sight
        double barQuarters = score.BarUnits / (double)score.Units;
        // (a chant is one bar as long as the piece: no such limit, and no time signature to make room for)
        if (!Unmetred) _perQuarter = Math.Max(3 * _sp, Math.Min(_perQuarter, 0.45 * width / barQuarters));
        _timeSigWidth = Unmetred ? 0 : Math.Max(TimeSigWidth(score.BeatsPerBar), TimeSigWidth(score.BeatUnit));

        _baseBarX = new double[score.Bars + 1];
        for (int b = 0; b < score.Bars; b++)
            _baseBarX[b + 1] = _baseBarX[b] + Lead(b) + score.BarUnits * _perQuarter / score.Units + (score.RepeatEnds.Contains(b) ? 1.9 : 0.6) * _sp;
        (_onsets, _extra) = LyricRoom();
        _barX = new double[score.Bars + 1];
        for (int b = 0; b <= score.Bars; b++) _barX[b] = _baseBarX[b] + Extra(b * score.BarUnits);
        HeaderWidth = (1.6 + 0.8 + 0.8 + 1.2 + Math.Abs(score.Fifths) * 1.05) * _sp + _font.Width(MusicFont.GClef, _em);
        if (rowWidth > 0 && Justify(RowRoom(rowWidth)))
            for (int b = 0; b <= score.Bars; b++) _barX[b] = _baseBarX[b] + Extra(b * score.BarUnits);

        Header = MakeHeader(height, paper);
        Lines = MakeLines(width);
        var chords = new List<Chord>();
        var bars = new List<BarDrawing>(score.Bars);
        for (int b = 0; b < score.Bars; b++)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open()) EngraveBar(dc, b, chords);
            Paint.Freeze(group);
            bars.Add(Paint.Bounds(group) is not { } bounds ? new BarDrawing(_barX[b], _barX[b + 1], group) : new BarDrawing(Math.Min(bounds.Left, _barX[b]), Math.Max(bounds.Right, _barX[b + 1]), group));
        }
        Bars = bars;
        chords.Sort((a, b) => a.X.CompareTo(b.X));
        Chords = chords;
        (_mapSeconds, _mapX) = TimeMap();
    }

    // What a score needs above and below, once known: another size of the window or of its rows starts from there
    private static readonly ConditionalWeakTable<ScoreModel, StrongBox<SheetMargins>> s_margins = new();

    private readonly double _musicBottom;                                   // below the last staff and its words
    private double _inkTop = double.MaxValue, _inkBottom = double.MinValue; // the outermost ink of the bars, as they are drawn

    /// <summary>
    /// The score engraved for a view (the parameters are the constructor's): with the usual margins, and once more with
    /// wider ones when something was drawn past the top or the bottom, where the view cuts it.
    /// </summary>
    public static NotationLayout Engrave(ScoreModel score, MidiSong song, MusicFont font, double width, double height, double pixelsPerDip, Brush ink, Brush paper, double topRoom = 0, double rowWidth = 0)
    {
        var known = s_margins.GetValue(score, _ => new StrongBox<SheetMargins>(SheetMargins.Usual));
        for (int again = 0; ; again++)
        {
            var layout = new NotationLayout(score, song, font, width, height, pixelsPerDip, ink, paper, topRoom, rowWidth, known.Value);
            if (layout._rows.Count == 0 || again == 2) return layout;
            var needed = known.Value.For(layout._inkTop, layout._inkBottom, layout._rows[0].Top, layout._musicBottom, height, layout._sp);
            if (needed == known.Value) return layout;
            known.Value = needed;
        }
    }

    /// <summary>Ink drawn between two heights: kept to know whether the margins are enough.</summary>
    private void Inked(double y0, double y1)
    {
        _inkTop = Math.Min(_inkTop, Math.Min(y0, y1));
        _inkBottom = Math.Max(_inkBottom, Math.Max(y0, y1));
    }

    /// <summary>Part <paramref name="later"/> is a further staff of the same written part as <paramref name="part"/> («Organo (rigo 2)» of «Organo»).</summary>
    private bool IsLaterStaff(int later, int part)
    {
        string name = _score.Parts[part].Name;
        int cut = name.LastIndexOf(" (rigo ", StringComparison.Ordinal);
        if (cut > 0) name = name[..cut];
        return name.Length > 0 && _score.Parts[later].Name.StartsWith(name + " (rigo ", StringComparison.Ordinal);
    }

    /// <summary>The room above part <paramref name="p"/>: a further staff of the part above is as close as a grand staff's.</summary>
    /// Between other parts at least <see cref="PartGap"/>, more when their notes need it (6 Dec 2026, user, Bach's chorales on a
    /// staff per hand: «stacca un po le righe … è tutto appiccicato», the alto under the treble ran into the tenor over the bass).
    private double GapBefore(int p)
    {
        if (p == 0) return 0;
        double measured = _score.Parts[p - 1].Staves.Count > 0 && _score.Parts[p].Staves.Count > 0
            ? StaffGap(_score.Parts[p - 1].Staves[^1], _score.Parts[p].Staves[0]) : 0;
        return IsLaterStaff(p, p - 1) ? measured : Math.Max(PartGap, measured);
    }

    /// <summary>
    /// The room between two staves played by the hands (a grand staff, or a written part's two staves): what the notes and
    /// stems of the upper one reach below it, what the lower one's reach above it, and a little air; at least the usual gap,
    /// at most <see cref="MaxStaffGap"/> so a hymn still fits the screen (3 Dec 2026, user: the stems of the upper staff ran
    /// into the notes of the lower one).
    /// </summary>
    private static double StaffGap(ScoreStaff above, ScoreStaff below)
    {
        static double Reach(ScoreStaff staff, bool down)
        {
            double most = 0;
            int voices = staff.Voices.Count(v => v.Bars.Any(b => b.Any(e => !e.IsRest)));
            for (int v = 0; v < staff.Voices.Count; v++)
            {
                // With two voices the upper one's stems go up, the lower one's down; one voice: towards the middle, so only the head counts
                bool stemThisWay = voices > 1 && (v % 2 == 1) == down;
                foreach (var bar in staff.Voices[v].Bars)
                    foreach (var e in bar)
                        if (!e.IsRest)
                            foreach (var pitch in e.Pitches)
                            {
                                int pos = Pos(pitch, staff.Bass);   // 0 = bottom line, 8 = top line
                                double beyond = down ? -pos / 2.0 : (pos - 8) / 2.0;
                                most = Math.Max(most, beyond + (stemThisWay ? StemLength : 0.6));
                            }
            }
            return most;
        }
        return Math.Clamp(Reach(above, down: true) + Reach(below, down: false) + StaffAir, GrandStaffGap, MaxStaffGap);
    }

    private double LyricSpace(int p) => _lyricLines[p] == 0 ? 0 : LyricGapOf(p) + _lyricLines[p] * LyricLine;

    /// <summary>Gap between a staff and its words (staff spaces below its top + height).</summary>
    private double LyricGapOf(int p) => _lyricGap[p];

    /// <summary>Baseline of the words of stanza <paramref name="verse"/> under <paramref name="row"/>.</summary>
    private double LyricBaseline(StaffRow row, int verse) => row.Top + (StaffHeight + LyricGapOf(row.Part) + verse * LyricLine) * _sp;

    /// <summary>
    /// Closer under a Gregorian chant, which has no stems; otherwise below the lowest note of the part's first staff with
    /// a down stem, so a low note never sits on a syllable (the «e» of «Te Deum» bar 14, 29 Nov 2026).
    /// </summary>
    private double LyricGapFor(int p)
    {
        var part = _score.Parts[p];
        if (part.Name == GabcScore.ChantPartName) return ChantLyricGap;
        if (part.Staves.Count == 0) return LyricGap;
        var staff = part.Staves[0];
        int lowest = int.MaxValue;
        foreach (var e in staff.Voices.SelectMany(v => v.Bars).SelectMany(b => b))
            foreach (var pitch in e.Pitches) lowest = Math.Min(lowest, Pos(pitch, staff.Bass));
        if (lowest == int.MaxValue) return LyricGap;
        // Space below the bottom line reached by the stem tip; 0.7 = the clearance the default gap keeps for a note on it
        double reach = StemLength - lowest / 2.0;
        return Math.Max(LyricGap, reach + 0.7);
    }

    private IEnumerable<ScoreElement> Elements() =>
        _score.Parts.SelectMany(p => p.Staves).SelectMany(s => s.Voices).SelectMany(v => v.Bars).SelectMany(b => b);

    /// <summary>Room before the first note of a bar: after the bar line, and after the time signature in bar one.</summary>
    private double Lead(int bar) => (bar == 0 ? _timeSigWidth + 1.2 * _sp : 0) + (_score.RepeatStarts.Contains(bar) ? 3.0 : 1.6) * _sp;

    /// <summary>x of a point of the score (grid units from bar one) inside bar <paramref name="bar"/>.</summary>
    private double NoteX(int bar, int units) =>
        _baseBarX[bar] + Lead(bar) + (units - bar * _score.BarUnits) * _perQuarter / _score.Units + Extra(units);

    /// <summary>x of a point of the score by duration alone, before any room is made for the words.</summary>
    private double BaseX(int units)
    {
        int bar = Math.Clamp(units / Math.Max(1, _score.BarUnits), 0, Math.Max(0, _score.Bars - 1));
        if (units >= _score.Bars * _score.BarUnits) return _baseBarX[_score.Bars];
        return _baseBarX[bar] + Lead(bar) + (units - bar * _score.BarUnits) * _perQuarter / _score.Units;
    }

    /// <summary>
    /// Room for the words (6 Nov 2026, the user: "le parole sono appiccicate"): notes are spaced by duration, so two wide
    /// syllables on close quavers ran into each other. Every pair of syllables following one another in a verse gets at
    /// least their half widths plus a gap (room for the dash when the word goes on); what is missing is spread over the
    /// stretch between the two notes. Returns the onsets and the extra x accumulated up to each of them.
    /// </summary>
    private (int[] Onsets, double[] Extra) LyricRoom()
    {
        var points = new SortedSet<int>();
        for (int b = 0; b <= _score.Bars; b++) points.Add(b * _score.BarUnits);
        foreach (var e in Elements()) points.Add(e.Start);
        foreach (var l in _score.Lyrics) points.Add(l.Units);
        int[] onsets = points.ToArray();
        var segment = new double[Math.Max(0, onsets.Length - 1)];
        if (_score.Lyrics.Count > 1 && segment.Length > 0)
        {
            double dashGap = Words("-").Width + 0.9 * _sp, wordGap = 0.7 * _sp;
            var lyrics = _score.Lyrics;
            for (int i = 0; i < lyrics.Count; i++)
            {
                var next = NextSyllable(i);
                if (next == null) continue;
                var l = lyrics[i];
                int a = Array.BinarySearch(onsets, l.Units), z = Array.BinarySearch(onsets, next.Units);
                if (a < 0 || z <= a) continue;
                double need = Words(l.Text).Width / 2 + Words(next.Text).Width / 2 + (l.Hyphen ? dashGap : wordGap);
                double have = BaseX(next.Units) - BaseX(l.Units);
                for (int k = a; k < z; k++) have += segment[k];
                if (have >= need) continue;
                double add = (need - have) / (z - a);
                for (int k = a; k < z; k++) segment[k] += add;
            }
        }
        var extra = new double[onsets.Length];
        for (int k = 1; k < onsets.Length; k++) extra[k] = extra[k - 1] + segment[k - 1];
        return (onsets, extra);
    }

    /// <summary>Width the bars of a row have on a page <paramref name="pageWidth"/> wide: what is left by the clefs and a margin.</summary>
    public double RowRoom(double pageWidth) => pageWidth - HeaderWidth - 2 * _sp;

    /// <summary>
    /// The rows of a sheet that stands still end at the right edge, as on a printed page (19 Dec 2026: they were ragged):
    /// the room a row has left is spread over its notes in proportion, as more of the extra x the words already get, so
    /// every note, word, beam and tie follows. Which rows, and how much each lacks, is <see cref="ScoreRows.Slack"/>'s to
    /// say (the owner of the rows). True when something moved.
    /// </summary>
    private bool Justify(double room)
    {
        if (room <= 0 || _onsets.Length == 0) return false;
        var add = new double[_onsets.Length];
        double added = 0;
        int k = 0, units = _score.BarUnits;
        foreach (var (a, b, missing) in ScoreRows.Slack(_barX, room))
        {
            double from = BaseX(a * units) + Extra(a * units), span = BaseX(b * units) + Extra(b * units) - from;
            for (; k < _onsets.Length && _onsets[k] <= b * units; k++)
                add[k] = added + missing * Math.Clamp((BaseX(_onsets[k]) + _extra[k] - from) / span, 0, 1);
            added += missing;
        }
        if (added <= 0) return false;
        for (; k < _onsets.Length; k++) add[k] = added;
        for (int i = 0; i < add.Length; i++) _extra[i] += add[i];
        return true;
    }

    /// <summary>Extra x for the words before <paramref name="units"/>, growing steadily between two onsets.</summary>
    private double Extra(int units)
    {
        var o = _onsets;
        if (o.Length == 0 || units <= o[0]) return 0;
        if (units >= o[^1]) return _extra[^1];
        int k = Array.BinarySearch(o, units);
        if (k >= 0) return _extra[k];
        k = ~k; // o[k-1] < units < o[k]
        return _extra[k - 1] + (_extra[k] - _extra[k - 1]) * (units - o[k - 1]) / (double)(o[k] - o[k - 1]);
    }

    private double Seconds(int units) => MidiScore.SecondsAt(_song, _score, units);

    /// <summary>y of a line or space: <paramref name="pos"/> in half spaces from the bottom line.</summary>
    private double Y(StaffRow row, int pos) => row.Top + StaffHeight * _sp - pos * _sp / 2;

    /// <summary>Half spaces from the bottom line: E4 in treble clef, G2 in bass clef.</summary>
    private static int Pos(ScorePitch p, bool bass) => p.Diatonic - (bass ? 18 : 30);

    private double TimeSigWidth(int n) =>
        n.ToString(CultureInfo.InvariantCulture).Sum(c => _font.Width(MusicFont.TimeSig0 + (c - '0'), _em));

    // ------------------------------------------------------------------ time map

    /// <summary>
    /// Points (seconds, x) at every attack and bar start, in order: between two of them the x moves at a steady pace,
    /// so the music glides under the now line and a note reaches it exactly when it sounds.
    /// </summary>
    private (double[] Seconds, double[] X) TimeMap()
    {
        var starts = new SortedSet<int>();
        for (int b = 0; b < _score.Bars; b++) starts.Add(b * _score.BarUnits);
        foreach (var e in Elements()) starts.Add(e.Start);
        var seconds = new List<double>(starts.Count + 1);
        var x = new List<double>(starts.Count + 1);
        foreach (int u in starts)
        {
            int bar = Math.Min(_score.Bars - 1, u / _score.BarUnits);
            seconds.Add(Seconds(u));
            x.Add(NoteX(bar, u));
        }
        seconds.Add(Seconds(_score.Bars * _score.BarUnits));
        x.Add(_barX[_score.Bars]);
        return (seconds.ToArray(), x.ToArray());
    }

    /// <summary>x of the music sounding at <paramref name="seconds"/> (no allocation: called every frame).</summary>
    public double XAt(double seconds)
    {
        var s = _mapSeconds;
        if (seconds <= s[0]) return _mapX[0] - (s[0] - seconds) * _perQuarter;
        if (seconds >= s[^1]) return _mapX[^1];
        int lo = 0, hi = s.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >>> 1;
            if (s[mid] <= seconds) lo = mid; else hi = mid;
        }
        double span = s[hi] - s[lo];
        return span <= 0 ? _mapX[hi] : _mapX[lo] + (_mapX[hi] - _mapX[lo]) * (seconds - s[lo]) / span;
    }

    /// <summary>
    /// The seconds of the music at <paramref name="x"/>, the opposite of <see cref="XAt"/> (the note editor turns a touch into a
    /// place in time). Between two attacks the time runs steadily, as the x does.
    /// </summary>
    public double SecondsAtX(double x)
    {
        var xs = _mapX;
        if (x <= xs[0]) return _mapSeconds[0];
        if (x >= xs[^1]) return _mapSeconds[^1];
        int lo = 0, hi = xs.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >>> 1;
            if (xs[mid] <= x) lo = mid; else hi = mid;
        }
        double span = xs[hi] - xs[lo];
        return span <= 0 ? _mapSeconds[lo] : _mapSeconds[lo] + (_mapSeconds[hi] - _mapSeconds[lo]) * (x - xs[lo]) / span;
    }

    /// <summary>
    /// The staff a point at height <paramref name="y"/> belongs to (the one whose middle is nearest, within about four and a half
    /// spaces) and the written note there: letter 0-6 from C, and octave. The line or space is taken, whatever the key says.
    /// </summary>
    public (int Row, int Step, int Octave)? NoteAtY(double y)
    {
        int best = -1;
        double bestDistance = 4.5 * _sp;
        for (int i = 0; i < _rows.Count; i++)
        {
            double d = Math.Abs(y - (_rows[i].Top + StaffHeight * _sp / 2));
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        if (best < 0) return null;
        var row = _rows[best];
        int pos = (int)Math.Round((Y(row, 0) - y) / (_sp / 2));
        int diatonic = pos + (row.Bass ? 18 : 30);
        if (diatonic < 7) return null;
        return (best, diatonic % 7, diatonic / 7);
    }

    /// <summary>
    /// The syllable drawn at a point of the score (x in score coordinates): when its note sounds and its verse (0 = stanza 1).
    /// Only for a touch, so measuring the words here is fine.
    /// </summary>
    public (double Seconds, int Verse)? LyricAt(Point at)
    {
        double headW = _font.Width(MusicFont.HeadBlack, _em);
        foreach (var l in _score.Lyrics)
        {
            var row = _rows.FirstOrDefault(r => r.Part == l.Part && r.Staff == 0);
            if (row == null) continue;
            double baseline = LyricBaseline(row, l.Verse);
            if (at.Y < baseline - 0.2 * _sp || at.Y > baseline + LyricLine * _sp) continue;
            int bar = Math.Min(_score.Bars - 1, l.Units / _score.BarUnits);
            double half = Math.Max(Words(l.Text).Width, 1.5 * _sp) / 2;
            if (Math.Abs(at.X - (NoteX(bar, l.Units) + headW / 2)) <= half) return (Seconds(l.Units), l.Verse);
        }
        return null;
    }

    /// <summary>
    /// The box round the syllable of one stanza (<paramref name="verse"/>, 0 = stanza 1) sung at <paramref name="seconds"/>, in
    /// score coordinates: the syllable being fixed is framed on the score (10 Nov 2026, user: «se no non si capisce cosa si sta
    /// modificando»). Only that stanza's, and an empty frame under the note when the stanza has no syllable there, so the place
    /// that is being written shows too. Measures words: call it when the pick changes, not on every frame.
    /// </summary>
    public List<Rect> LyricBoxes(double seconds, int verse)
    {
        double headW = _font.Width(MusicFont.HeadBlack, _em);
        double? centre = null;
        double half = 0.9 * _sp;
        int part = -1;
        foreach (var l in _score.Lyrics)
        {
            if (part < 0) part = l.Part;
            if (Math.Abs(Seconds(l.Units) - seconds) > 0.004) continue;
            if (centre != null && l.Verse != verse) continue;   // another stanza's syllable only says where the note is
            int bar = Math.Min(_score.Bars - 1, l.Units / _score.BarUnits);
            centre = NoteX(bar, l.Units) + headW / 2;
            part = l.Part;
            if (l.Verse != verse) continue;
            half = Math.Max(Words(l.Text).Width, 1.5 * _sp) / 2 + 0.3 * _sp;
            break;
        }
        // No stanza has a syllable on this note: the frame goes under the note itself
        if (centre == null)
            foreach (var c in Chords)
                if (Math.Abs(c.Start - seconds) <= 0.004 && c.Centres.Length > 0) { centre = c.Centres[0].X; break; }
        var row = _rows.FirstOrDefault(r => r.Part == part && r.Staff == 0) ?? _rows.FirstOrDefault();
        if (centre == null || row == null) return [];
        double baseline = LyricBaseline(row, verse);
        return [new Rect(centre.Value - half, baseline - 0.1 * _sp, 2 * half, LyricLine * _sp)];
    }

    /// <summary>Index of the first chord at or after <paramref name="x"/>.</summary>
    public int FirstChord(double x)
    {
        int lo = 0, hi = Chords.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (Chords[mid].X < x) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    // ------------------------------------------------------------------ fixed parts

    private DrawingGroup MakeLines(double width)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
            foreach (var row in _rows)
                for (int line = row == _chantRow ? 1 : 0; line < 5; line++)
                    dc.DrawRectangle(_ink, null, new Rect(0,Y(row, 2 * line) - StaffLine * _sp / 2, width, Math.Max(1, StaffLine * _sp)));
        Paint.Freeze(group);
        return group;
    }

    /// <summary>Paper, staff lines, brace and system line, clefs, key signatures and the name of each part.</summary>
    private DrawingGroup MakeHeader(double height, Brush paper)
    {
        int[] sharps = [8, 5, 9, 6, 3, 7, 4], flats = [4, 7, 3, 6, 2, 5, 1];
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(paper, null, new Rect(0, 0, HeaderWidth, height));
            foreach (var row in _rows)
                for (int line = row == _chantRow ? 1 : 0; line < 5; line++)
                    dc.DrawRectangle(_ink, null, new Rect(1.6 * _sp, Y(row, 2 * line) - StaffLine * _sp / 2, HeaderWidth - 1.6 * _sp, Math.Max(1, StaffLine * _sp)));
            if (_rows.Count > 0)
            {
                double top = _rows[0].Top, bottom = _rows[^1].Top + StaffHeight * _sp;
                dc.DrawRectangle(_ink, null, new Rect(1.6 * _sp, top, Math.Max(1, BarLineWidth * _sp), bottom - top));
            }

            double clefX = 2.4 * _sp;
            double keyX = clefX + _font.Width(MusicFont.GClef, _em) + 0.8 * _sp;
            foreach (var row in _rows)
            {
                if (row == _chantRow) { ChantHeaderClef(dc, clefX); continue; }
                dc.DrawGlyphRun(_ink, _font.Run(row.Bass ? MusicFont.FClef : MusicFont.GClef, new Point(clefX, Y(row, row.Bass ? 6 : 2)), _em, _dip));
                int shift = row.Bass ? -2 : 0;
                for (int i = 0; i < Math.Min(7, Math.Abs(_score.Fifths)); i++)
                {
                    int pos = (_score.Fifths > 0 ? sharps[i] : flats[i]) + shift;
                    dc.DrawGlyphRun(_ink, _font.Run(_score.Fifths > 0 ? MusicFont.Sharp : MusicFont.Flat, new Point(keyX + i * 1.05 * _sp, Y(row, pos)), _em, _dip));
                }
            }

            // A brace before each manual on two staves, the name above each part
            for (int p = 0; p < _score.Parts.Count; p++)
            {
                var rows = _rows.Where(r => r.Part == p).ToList();
                if (rows.Count == 0) continue;
                // A part's following staves read as their own tracks («Organo (rigo 2)») are in its brace, as on the page
                int last = p;
                while (last + 1 < _score.Parts.Count && IsLaterStaff(last + 1, p)) last++;
                var braced = _rows.Where(r => r.Part >= p && r.Part <= last).ToList();
                if (braced.Count > 1 && !(p > 0 && IsLaterStaff(p, p - 1)))
                {
                    double top = braced[0].Top, bottom = braced[^1].Top + StaffHeight * _sp;
                    var stretch = Paint.Transform(dc, 1, (bottom - top) / (StaffHeight * _sp), 0.2 * _sp, bottom);
                    dc.DrawGlyphRun(_ink, _font.Run(MusicFont.Brace, new Point(0, 0), _em, _dip));
                    Paint.Unclip(dc, stretch);
                }
                if (_score.Parts[p].Name == GabcScore.ChantPartName) continue;   // the square notes say it
                // The second staff of a part read as its own track («Accordi (rigo 2)») is not named again
                if (p > 0 && IsLaterStaff(p, p - 1)) continue;
                var name = Paint.Text(Ripieno.ScoreWriter.Model.Score.ShownName(_score.Parts[p].Name), RipienoFonts.Ui, Math.Max(9, 1.15 * _sp), _ink, _dip, weight: 600);
                name.MaxTextWidth = Math.Max(10, HeaderWidth - 2.6 * _sp);
                name.MaxLineCount = 1;
                name.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(name, new Point(2.4 * _sp, rows[0].Top - 3.1 * _sp));
            }
        }
        Paint.Freeze(group);
        return group;
    }
}
