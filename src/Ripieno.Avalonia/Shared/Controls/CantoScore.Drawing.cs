using System.Globalization;
using Ripieno.Player.Controls.Notation;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// The whole hymn as real notation in the canto editor, the sections painted on it (6 Nov 2026, the user: colour the
/// score itself instead of a strip of tiles, and win the height for the music). Every beat gets the translucent colour
/// of the section it belongs to, a chip with the section's name marks where each one starts, the bars chosen are
/// framed, the bars a scan left in doubt get a red frame and a «?». Touching a bar raises <see cref="BarTapped"/>;
/// dragging, the mouse wheel, <see cref="ScrollBars"/> and the <see cref="CantoOverview"/> move the score sideways.
/// While a bar is being listened to, a line follows the music and the score keeps it in sight.
/// Drawn only when something changes; the frame hook only compares the playing tick.
/// This file is the score's state, drawing and touch, ONE source for both programs: CantoScore.cs is the WPF element
/// around it, src/Ripieno.Avalonia/Controls/CantoScore.Avalonia.cs the Avalonia one (each gives Dip, ViewWidth, Post,
/// Redraw and the mouse).
/// </summary>
public sealed partial class CantoScore
{
    private const double DragThreshold = 10;     // pixels a press may move and still be a touch on a bar
    private const double FollowPause = 4;        // seconds the score stops following the music after a drag

    private readonly OrganSession _session;
    private readonly Brush _paper = Paint.Solid(Color.FromRgb(0xF4, 0xEC, 0xDB));
    private readonly Brush _ink = Paint.Solid(Color.FromRgb(0x2A, 0x24, 0x20));
    private readonly Brush _muted = Paint.Solid(Color.FromArgb(150, 0x2A, 0x24, 0x20));
    private readonly Brush _headerEdge = Paint.Solid(Color.FromArgb(40, 0x2A, 0x24, 0x20));
    private readonly Brush _blank = Paint.Solid(Color.FromArgb(40, 0x80, 0x78, 0x70));
    private readonly Brush _chipInk = Paint.Solid(Color.FromRgb(0xFF, 0xFB, 0xF2));
    // The selection is azure (6 Nov 2026, user: the yellow looked like a stanza)
    private readonly Brush _selectedFill = Paint.Solid(Color.FromArgb(46, 0x2F, 0x86, 0xE0));
    private readonly Pen _selected = Paint.Stroke(Color.FromRgb(0x1F, 0x6F, 0xD0), 3);
    private readonly Pen _doubt = Paint.Stroke(Color.FromRgb(0xD8, 0x3A, 0x2A), 2.5);
    private readonly Brush _doubtInk = Paint.Solid(Color.FromRgb(0xD8, 0x3A, 0x2A));
    private readonly Pen _playhead = Paint.Stroke(Color.FromRgb(0xC8, 0x6E, 0x00), 2.5);
    private readonly Pen _barEdge = Paint.Stroke(Color.FromArgb(70, 0x2A, 0x24, 0x20), 1);
    private readonly Brush[] _tints, _chips;
    private readonly Pen[] _startLines;   // where a section starts inside a bar (an upbeat), in its colour

    private MidiSong? _song;
    private BarMap? _bars;
    private Canto? _canto;
    private ScoreModel? _model;
    private bool _modelTried;
    private NotationLayout? _layout;
    private Size _layoutSize;
    private double _layoutDip;
    private double[] _barX = [];           // content x of the start of every bar (1-based), plus one past the last
    private FormattedText?[] _numbers = [];
    private readonly Dictionary<string, FormattedText> _labels = new();
    private double _offset;                // content x shown at the left edge of the music
    private Point _press;
    private double _pressOffset;
    private bool _pressing, _dragging;
    private DateTime _draggedAt = DateTime.MinValue;
    private long _playingTick = -1;
    private (double Seconds, int Midi)? _picked;
    private double _restoreBar;            // the bar at the left edge before the score was shown again (an edit): the view stays there
    private readonly Pen _pickRing = Paint.Stroke(Color.FromRgb(0xE0, 0x6A, 0x00), 2.5);

    public CantoScore(OrganSession session)
    {
        _session = session;
        _tints = BarStrip.KindColours.Select(c => (Brush)Paint.Solid(Color.FromArgb(70, c.R, c.G, c.B))).ToArray();
        var chips = BarStrip.KindColours.Select(c => Color.FromArgb(230, (byte)(c.R * 0.8), (byte)(c.G * 0.8), (byte)(c.B * 0.8))).ToArray();
        _chips = chips.Select(c => (Brush)Paint.Solid(c)).ToArray();
        _startLines = chips.Select(c => Paint.Stroke(c, 3)).ToArray();
        Attach();
    }

    /// <summary>A bar (1-based) was touched.</summary>
    public event Action<int>? BarTapped;

    /// <summary>The part of the hymn in sight changed (scrolled, resized, or the sections changed).</summary>
    public event Action? ViewChanged;

    /// <summary>A note head was touched while <see cref="EditNotes"/> is on: when it sounds (seconds) and its MIDI pitch.</summary>
    public event Action<double, int>? NoteTapped;

    /// <summary>A syllable was touched while <see cref="EditNotes"/> is on: when its note sounds (seconds) and its verse (0 = stanza 1).</summary>
    public event Action<double, int>? LyricTapped;

    /// <summary>Touching a note picks it for editing (8 Nov 2026); a touch that finds no note still chooses the bar.</summary>
    public bool EditNotes { get; set; }

    /// <summary>Touching a syllable opens it for editing also without «Note» on (9 Nov 2026, user: words edited from the score).</summary>
    public bool EditWords { get; set; }

    /// <summary>
    /// A touch on an empty place of a staff while a length is chosen (<see cref="AddNotes"/>): when, the written note, and the
    /// note of the same staff nearest to it (-1 when the staff has none), which says which voice of the file the touch is in.
    /// </summary>
    public event Action<PlaceTap>? PlaceTapped;

    /// <summary>A length is chosen in the note editor: a touch on an empty place of a staff puts a note there.</summary>
    public bool AddNotes { get; set; }

    /// <summary>The note picked, drawn with a ring: (seconds, MIDI pitch), null = none.</summary>
    public void Pick(double? seconds, int midi)
    {
        _picked = seconds == null ? null : (seconds.Value, midi);
        Redraw();
    }

    private double? _cursor;

    /// <summary>The note editor's cursor (when in the song), drawn as a line just before that place; null = none.</summary>
    private int _cursorPart, _cursorStaff;

    public void CursorAt(double? seconds, int part, int staff)
    {
        if (_cursor == seconds && _cursorPart == part && _cursorStaff == staff) return;
        _cursor = seconds;
        _cursorPart = part;
        _cursorStaff = staff;
        Redraw();
    }

    /// <summary>The syllable being fixed: the one of stanza <paramref name="verse"/> (0 = the first) sung at <paramref name="seconds"/> is framed on the score; null = none.</summary>
    public void PickWords(double? seconds, int verse = 0)
    {
        _wordsAt = seconds;
        _wordsVerse = verse;
        _wordFrames = null;
        Redraw();
    }

    private double? _wordsAt;
    private int _wordsVerse;
    private List<Rect>? _wordFrames;          // measured once per pick and layout, not on every frame
    private object? _wordFramesLayout;
    private readonly Pen _wordPen = Paint.Stroke(Color.FromRgb(0xE0, 0x6A, 0x00), 2);
    private readonly Brush _wordFill = Paint.Solid(Color.FromArgb(50, 0xE0, 0x6A, 0x00));

    /// <summary>Bars (1-based) a scan reading left in doubt.</summary>
    public IReadOnlySet<int> Doubtful { get; set; } = new HashSet<int>();

    /// <summary>The bars chosen, inclusive, 0 = none.</summary>
    public (int From, int To) Selection { get; private set; }

    /// <summary>The player of the hymn playing now and its speed, null when nothing plays; asked every frame.</summary>
    public Func<(MidiSongPlayer Player, double Speed)?>? PlayingNow { get; set; }

    /// <summary>The tick of the editor's song at a position of the player (CantoEditing.TickAt), -1 when outside.</summary>
    public Func<MidiSongPlayer, double, long>? TickAt { get; set; }

    // The position drawn glides between the player's steps (owner: PlayGlide, the same as the «Partitura» view)
    private readonly PlayGlide _glide = new();

    public BarMap? Bars => _bars;
    public Canto? Canto => _canto;

    public void Show(MidiSong song, BarMap bars, Canto canto)
    {
        _restoreBar = _layout != null ? BarAtX(_offset) : 0;
        _song = song;
        _bars = bars;
        _canto = canto;
        _model = null;
        _modelTried = false;
        _layout = null;
        _numbers = new FormattedText?[bars.Count + 1];
        Redraw();
    }

    /// <summary>The canto changed (sections marked): only the colours are drawn again.</summary>
    public void Refresh()
    {
        Redraw();
        ViewChanged?.Invoke();
    }

    public void Select(int from, int to)
    {
        Selection = (Math.Min(from, to), Math.Max(from, to));
        Redraw();
        ViewChanged?.Invoke();
    }

    /// <summary>The bars in sight, as fractional bar positions (1 = start of bar one).</summary>
    public (double From, double To) VisibleBars
    {
        get
        {
            if (_layout == null || _barX.Length < 2) return (1, 1);
            double music = MusicWidth;
            return (BarAtX(_offset), BarAtX(_offset + music));
        }
    }

    /// <summary>Moves the score by whole bars: positive to the right (later music).</summary>
    public void ScrollBars(int bars)
    {
        if (_layout == null || _barX.Length < 2) return;
        int first = (int)Math.Floor(BarAtX(_offset) + 1e-6);
        // From a bar cut in half, "back" first shows that bar whole
        double startOfFirst = _barX[Math.Clamp(first, 1, _barX.Length - 1) - 1];
        int target = bars < 0 && _offset - startOfFirst > 1 ? first + bars + 1 : first + bars;
        target = Math.Clamp(target, 1, _barX.Length - 1);
        _draggedAt = DateTime.UtcNow;
        SetOffset(_barX[target - 1] - Space);
    }

    /// <summary>Puts a (fractional) bar in the middle of the view: the overview below the score calls it.</summary>
    public void CenterOn(double bar)
    {
        if (_layout == null || _barX.Length < 2) return;
        _draggedAt = DateTime.UtcNow;
        SetOffset(XAtBar(bar) - MusicWidth / 2);
    }

    /// <summary>Brings a bar into sight if it is not, a little in from the left edge.</summary>
    public void Reveal(int bar)
    {
        if (_layout == null || _barX.Length < 2) return;
        bar = Math.Clamp(bar, 1, _barX.Length - 1);
        double left = _barX[bar - 1], right = _barX[bar];
        if (left >= _offset && right <= _offset + MusicWidth) return;
        SetOffset(left - 2 * Space);
    }

    /// <summary>Brings the moment <paramref name="seconds"/> into sight if it is not (walking syllable by syllable).</summary>
    /// <summary>When the music at the left edge of the view sounds (where the listening stopped); null = no score drawn.</summary>
    public double? SecondsInView => _layout == null ? null : _layout.SecondsAtX(_offset + 2 * Space);

    public void ShowSeconds(double seconds)
    {
        if (_layout == null) return;
        double x = _layout.XAt(seconds);
        if (x >= _offset + 2 * Space && x <= _offset + MusicWidth - 4 * Space) return;
        _draggedAt = DateTime.UtcNow;
        SetOffset(x - MusicWidth / 3);
    }

    // ------------------------------------------------------------------ geometry

    private double Space => _layout?.Space ?? 8;
    private double MusicLeft => (_layout?.HeaderWidth ?? 0) + Space;
    private double MusicWidth => Math.Max(10, ViewWidth - MusicLeft);
    private double ContentWidth => _barX.Length == 0 ? 0 : _barX[^1] + Space;

    private double XAtTick(long tick) => _layout!.XAt(_song!.SecondsAt(tick));

    private double XAtBar(double bar)
    {
        int b = Math.Clamp((int)Math.Floor(bar), 1, _barX.Length - 1);
        double f = Math.Clamp(bar - b, 0, 1);
        return _barX[b - 1] + (_barX[b] - _barX[b - 1]) * f;
    }

    private double BarAtX(double x)
    {
        if (_barX.Length < 2) return 1;
        if (x <= _barX[0]) return 1;
        for (int b = 1; b < _barX.Length; b++)
            if (x < _barX[b]) return b + (x - _barX[b - 1]) / Math.Max(1e-6, _barX[b] - _barX[b - 1]);
        return _barX.Length;
    }

    private int BarAtScreen(double screenX)
    {
        double x = screenX - MusicLeft + _offset;
        for (int b = 1; b < _barX.Length; b++)
            if (x >= _barX[b - 1] && x < _barX[b]) return b;
        return 0;
    }

    private void SetOffset(double offset)
    {
        double max = Math.Max(0, ContentWidth - MusicWidth);
        offset = Math.Clamp(offset, 0, max);
        if (Math.Abs(offset - _offset) < 0.001) return;   // a slow glide moves by hundredths of a pixel a frame
        _offset = offset;
        Redraw();
        ViewChanged?.Invoke();
    }

    // ------------------------------------------------------------------ layout

    /// <summary>Staff space (pixels) below which the notes get hard to read.</summary>
    private const double ReadableSpace = 7.5;

    /// <summary>The height the score wants to stay readable (0 until it is first laid out).</summary>
    public double NeededHeight { get; private set; }

    /// <summary>Raised when <see cref="NeededHeight"/> changes.</summary>
    public event Action? NeededHeightChanged;

    private bool EnsureLayout(double w, double h)
    {
        if (_song == null || _bars == null) return false;
        var font = MusicFont.Shared;
        if (font == null) return false;
        if (!_modelTried)
        {
            _modelTried = true;
            try
            {
                var organ = _session.Organ;
                var names = organ?.Manuals.Select(m => m.Name).ToList() ?? [];
                int? pedal = organ != null && organ.Odf.HasPedals && organ.Manuals.Count > 0 ? 0 : null;
                _model = MidiScore.Build(_song, _session.SongManualOf, names, pedal);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                AudioLoadLog.AppendError("partitura del canto", ex);
                _model = null;
            }
        }
        if (_model == null || _model.Parts.Count == 0) return false;
        double dip = Dip;
        if (_layout != null && _layoutSize == new Size(w, h) && _layoutDip == dip) return true;
        // Keep the same bar at the left edge across a resize
        double keep = _layout != null ? BarAtX(_offset) : _restoreBar > 0 ? _restoreBar : 1;
        _restoreBar = 0;
        _layout = NotationLayout.Engrave(_model, _song, font, w, h, dip, _ink, _paper);
        _layoutSize = new Size(w, h);
        // 14 Nov 2026, user (four voices cut at the bottom): the height at which the staves are still readable; the canto
        // editor keeps at least this much and its page scrolls when the screen is shorter
        double need = Math.Ceiling(_layout.SpacesTall * ReadableSpace);
        if (Math.Abs(need - NeededHeight) > 1)
        {
            NeededHeight = need;
            Post(() => NeededHeightChanged?.Invoke());
        }
        _layoutDip = dip;
        _barX = new double[_bars.Count + 1];
        for (int b = 1; b <= _bars.Count + 1; b++) _barX[b - 1] = XAtTick(_bars.TickAt(b));
        _offset = Math.Clamp(XAtBar(keep), 0, Math.Max(0, ContentWidth - MusicWidth));
        Post(() => ViewChanged?.Invoke());
        return true;
    }

    // ------------------------------------------------------------------ drawing

    /// <summary>A frame of the screen at <paramref name="now"/> seconds: the music playing kept in sight, drawn again when it moved.</summary>
    private void Frame(double now)
    {
        double dt = double.IsNaN(_lastFrame) ? 0 : Math.Clamp(now - _lastFrame, 0, 0.1);
        _lastFrame = now;
        long tick = -1;
        if (PlayingNow?.Invoke() is { } playing && TickAt != null)
            tick = TickAt(playing.Player, _glide.Follow(now, dt, playing.Player.Position, playing.Speed, playing.Player.Song));
        if (tick == _playingTick) return;
        _playingTick = tick;
        // Keep the music playing in sight, unless the organist has just moved the score by hand. The score slides under the
        // music instead of turning the page at once (13 Nov 2026, user: it moved in jerks): it leans towards the place that
        // puts the playing point a third in, at the even pace of NotationLayout.GlideXAt; only music out of sight is jumped to
        if (tick >= 0 && _layout != null && !_pressing && (DateTime.UtcNow - _draggedAt).TotalSeconds > FollowPause)
        {
            double x = XAtTick(tick), target = _layout.GlideXAt(_song!.SecondsAt(tick)) - MusicWidth * 0.3;
            if (x < _offset || x > _offset + MusicWidth) SetOffset(target);
            else SetOffset(_offset + (target - _offset) * (1 - Math.Exp(-dt * 4)));
        }
        Redraw();
    }

    private double _lastFrame = double.NaN;

    /// <summary>Everything the score shows, in a <paramref name="w"/> x <paramref name="h"/> area.</summary>
    private void Render(DrawingContext dc, double w, double h)
    {
        if (w < 40 || h < 40) return;
        dc.DrawRectangle(_paper, null, new Rect(0, 0, w, h));
        if (!EnsureLayout(w, h))
        {
            if (_song != null) dc.DrawText(Text(L.T("La partitura non si può disegnare (manca il carattere musicale o il file non ha note)."), 15, _ink), new Point(20, h / 2 - 10));
            return;
        }
        var layout = _layout!;
        var bars = _bars!;
        double sp = layout.Space, left = MusicLeft;
        double shift = left - _offset;

        Paint.Replay(dc, layout.Lines);
        var clip = Paint.Clip(dc, new Rect(layout.HeaderWidth, 0, w - layout.HeaderWidth, h));
        var slide = Paint.Transform(dc, 1, 1, shift, 0);
        double from = _offset - 4 * sp, to = _offset + MusicWidth + 4 * sp;

        // 1. The section colours, beat by beat, under the music
        int firstBar = Math.Max(1, (int)Math.Floor(BarAtX(from))), lastBar = Math.Min(bars.Count, (int)Math.Ceiling(BarAtX(to)));
        for (int b = firstBar; b <= lastBar; b++)
        {
            long start = bars.TickAt(b), end = bars.TickAt(b + 1);
            long beat = Math.Max(1, bars.BeatLength(start));
            for (long t = start; t < end; t += beat)
            {
                var s = CantoEdit.SectionAt(_canto!, bars, t);
                double x0 = XAtTick(t), x1 = XAtTick(Math.Min(end, t + beat));
                dc.DrawRectangle(s == null ? _blank : _tints[(int)s.Kind], null, new Rect(x0, 0, Math.Max(0.5, x1 - x0 + 0.5), h));
            }
            if (b >= Selection.From && b <= Selection.To && Selection.From > 0)
                dc.DrawRectangle(_selectedFill, null, new Rect(_barX[b - 1], 0, _barX[b] - _barX[b - 1], h));
        }

        // 2. The music
        foreach (var bar in layout.Bars)
            if (bar.Right >= from && bar.Left <= to) Paint.Replay(dc, bar.Drawing);

        // 3. Bar numbers, frames of the bars chosen and of the doubtful ones
        double numberSize = Math.Clamp(sp * 1.5, 11, 15);
        for (int b = firstBar; b <= lastBar; b++)
        {
            double x0 = _barX[b - 1], x1 = _barX[b];
            var number = _numbers[b] ??= Text(b.ToString(CultureInfo.InvariantCulture), numberSize, _muted);
            dc.DrawText(number, new Point(x0 + 3, h - number.Height - 2));
            if (Doubtful.Contains(b))
            {
                dc.DrawRectangle(null, _doubt, new Rect(x0 + 2, 2, x1 - x0 - 4, h - 4));
                var mark = Label("?", 18, _doubtInk);
                dc.DrawText(mark, new Point(x1 - mark.Width - 6, h - mark.Height - 2));
            }
        }
        if (Selection.From > 0 && Selection.From <= bars.Count)
        {
            double x0 = _barX[Selection.From - 1], x1 = _barX[Math.Min(bars.Count, Selection.To)];
            dc.DrawRectangle(null, _selected, new Rect(x0 + 1.5, 1.5, x1 - x0 - 3, h - 3));
        }

        // 4. A chip with the name where each section starts
        if (_canto != null)
            foreach (var s in _canto.Sections)
            {
                var (a, _) = CantoEdit.Span(s, bars);
                double x = XAtTick(a);
                if (x < from - 200 || x > to) continue;
                // A start inside the bar gets a line of its own, over the selection frame: the colour alone hides under it
                if (s.FromBeat > 1) dc.DrawLine(_startLines[(int)s.Kind], new Point(x, 0), new Point(x, h));
                var label = Label(L.Numbered(s.Name), 13, _chipInk);
                var chip = new Rect(x + 2, 3, label.Width + 14, label.Height + 4);
                Paint.Rounded(dc, _chips[(int)s.Kind], null, chip, 5, 5);
                dc.DrawText(label, new Point(chip.X + 7, chip.Y + 2));
            }

        // 4b. A ring round the note picked for editing
        if (_picked is { } pick)
        {
            int i = layout.FirstChord(layout.XAt(pick.Seconds) - 2 * sp);
            for (; i < layout.Chords.Count && layout.Chords[i].X < to; i++)
            {
                var c = layout.Chords[i];
                if (Math.Abs(c.Start - pick.Seconds) > 0.004) continue;
                int head = Array.IndexOf(c.Midis, pick.Midi);
                if (head >= 0) dc.DrawEllipse(null, _pickRing, c.Centres[head], 1.15 * sp, 1.15 * sp);
            }
        }
        // 4c. The cursor of the note editor: where a key of the MIDI keyboard writes the next note
        if (_cursor is { } cursor)
        {
            double x = layout.XAt(cursor) - 0.8 * sp;
            if (x >= from - 10 && x <= to) dc.DrawLine(_pickRing, new Point(x, 0), new Point(x, h));
            // A rest under the cursor gets the ring a note gets: it is the thing chosen
            if (_picked == null)
            {
                int row = layout.RowOf(_cursorPart, _cursorStaff);
                foreach (var r in layout.Rests)
                    if (Math.Abs(r.Start - cursor) < 0.004 && (row < 0 || r.Row == row))
                        dc.DrawEllipse(null, _pickRing, r.Centre, 1.4 * sp, 1.4 * sp);
            }
        }
        if (_wordsAt is { } words)
        {
            if (_wordFrames == null || !ReferenceEquals(_wordFramesLayout, layout)) { _wordFrames = layout.LyricBoxes(words, _wordsVerse); _wordFramesLayout = layout; }
            foreach (var r in _wordFrames) Paint.Rounded(dc, _wordFill, _wordPen, r, 4, 4);
        }

        // 5. Where the music playing is
        if (_playingTick >= 0)
        {
            double x = XAtTick(_playingTick);
            dc.DrawLine(_playhead, new Point(x, 0), new Point(x, h));
        }
        Paint.Unclip(dc, slide);
        Paint.Unclip(dc, clip);

        dc.DrawRectangle(_paper, null, new Rect(0, 0, layout.HeaderWidth, h));
        Paint.Replay(dc, layout.Header);
        dc.DrawRectangle(_headerEdge, null, new Rect(layout.HeaderWidth, 0, 3, h));
    }

    // ------------------------------------------------------------------ touch and mouse

    /// <summary>A finger or the mouse went down at <paramref name="at"/>: a touch on a bar or a drag, told apart on the way.</summary>
    private void Press(Point at)
    {
        _press = at;
        _pressOffset = _offset;
        _pressing = true;
        _dragging = false;
    }

    /// <summary>The finger moved: true while it drags the score (the shell shows the sideways cursor).</summary>
    private bool Drag(Point at)
    {
        if (!_pressing) return false;
        double dx = at.X - _press.X;
        if (!_dragging && Math.Abs(dx) < DragThreshold) return false;
        _dragging = true;
        _draggedAt = DateTime.UtcNow;
        SetOffset(_pressOffset - dx);   // the music follows the finger
        return true;
    }

    /// <summary>The finger lifted: a drag ends, a touch picks a syllable, a note, a place or a bar. True when it was used.</summary>
    private bool Release(Point where)
    {
        if (!_pressing) return false;
        _pressing = false;
        if (_dragging) { _dragging = false; return true; }
        if ((EditNotes || EditWords) && _layout != null && where.X >= _layout.HeaderWidth
            && _layout.LyricAt(new Point(where.X - MusicLeft + _offset, where.Y)) is { } lyric)
        {
            LyricTapped?.Invoke(lyric.Seconds, lyric.Verse);
            return true;
        }
        // A rest touched: the cursor goes on its start, as a note (24 Nov 2026, the user: «non me la seleziona come la nota»).
        // Of a note head and a rest both within reach the nearer wins (19 Dec 2026: a rest beside a note of the other
        // voice was never picked, the head always won), and the rest says its own staff: no note near it is needed.
        double headGap = double.MaxValue, restGap = double.MaxValue;
        var head = EditNotes ? HeadAt(where, out headGap) : null;
        var rest = EditNotes ? RestAt(where, out restGap) : null;
        if (rest is { } r && restGap < headGap && _layout?.PlaceOfRow(r.Row) is { } staff)
        {
            var near = PlaceAt(where) ?? new PlaceTap(r.Start, 0, 4, 0, -1);
            PlaceTapped?.Invoke(near with { Seconds = r.Start, OnRest = true, RestPart = staff.Part, RestStaff = staff.Staff + 1 });
            return true;
        }
        if (head is { } h)
        {
            NoteTapped?.Invoke(h.Seconds, h.Midi);
            return true;
        }
        // Any touch on a staff while editing notes: with a length chosen it writes a note, else it puts the cursor there
        if (EditNotes && PlaceAt(where) is { } place)
        {
            PlaceTapped?.Invoke(place);
            return true;
        }
        int bar = BarAtScreen(where.X);
        if (bar <= 0) return false;
        BarTapped?.Invoke(bar);
        return true;
    }

    /// <summary>The rest drawn nearest to a point of the control, if one is within about a staff space and a half.</summary>
    private NotationLayout.RestSpot? RestAt(Point screen, out double distance)
    {
        distance = double.MaxValue;
        if (_layout == null || screen.X < _layout.HeaderWidth) return null;
        var p = new Point(screen.X - MusicLeft + _offset, screen.Y);
        // Never less than a fingertip: on a score drawn small a staff space is a few pixels
        double reach = Math.Max(1.6 * _layout.Space, 12);
        NotationLayout.RestSpot? found = null;
        foreach (var r in _layout.Rests)
        {
            double dx = r.Centre.X - p.X, dy = r.Centre.Y - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (Math.Abs(dx) < reach && Math.Abs(dy) < 2 * reach && d < distance) { distance = d; found = r; }
        }
        return found;
    }

    private PlaceTap? PlaceAt(Point screen)
    {
        if (_layout == null || screen.X < _layout.HeaderWidth) return null;
        double x = screen.X - MusicLeft + _offset;
        if (_layout.NoteAtY(screen.Y) is not { } at) return null;
        // The staff's nearest note in time, and of its heads the nearest in height
        double anchorSeconds = 0;
        int anchorMidi = -1;
        double best = double.MaxValue;
        foreach (var c in _layout.Chords)
        {
            if (c.Row != at.Row) continue;
            double d = Math.Abs(c.X - x);
            if (d >= best) continue;
            best = d;
            int head = 0;
            for (int h = 1; h < c.Centres.Length; h++)
                if (Math.Abs(c.Centres[h].Y - screen.Y) < Math.Abs(c.Centres[head].Y - screen.Y)) head = h;
            anchorSeconds = c.Start;
            anchorMidi = c.Midis[head];
        }
        return new PlaceTap(_layout.SecondsAtX(x), at.Step, at.Octave, anchorSeconds, anchorMidi);
    }

    /// <summary>The note head nearest to a point of the control, if one is within about a staff space and a half.</summary>
    private (double Seconds, int Midi)? HeadAt(Point screen, out double distance)
    {
        distance = double.MaxValue;
        if (_layout == null || screen.X < _layout.HeaderWidth) return null;
        double sp = _layout.Space;
        var at = new Point(screen.X - MusicLeft + _offset, screen.Y);
        (double Seconds, int Midi)? best = null;
        double bestDistance = 1.5 * sp;
        for (int i = _layout.FirstChord(at.X - 4 * sp); i < _layout.Chords.Count && _layout.Chords[i].X < at.X + 4 * sp; i++)
        {
            var c = _layout.Chords[i];
            for (int h = 0; h < c.Centres.Length; h++)
            {
                double d = Math.Sqrt(Math.Pow(c.Centres[h].X - at.X, 2) + Math.Pow(c.Centres[h].Y - at.Y, 2));
                if (d < bestDistance) { bestDistance = d; best = (c.Start, c.Midis[h]); }
            }
        }
        if (best != null) distance = bestDistance;
        return best;
    }

    /// <summary>The press was taken away (another window, a box over the page): nothing is chosen.</summary>
    private void Lost() => _pressing = _dragging = false;

    /// <summary>The mouse wheel: the score moves sideways.</summary>
    private void Wheel(double delta)
    {
        _draggedAt = DateTime.UtcNow;
        SetOffset(_offset - delta * 0.6);
    }

    // ------------------------------------------------------------------ helpers

    private FormattedText Label(string text, double size, Brush brush)
    {
        string key = text + "|" + size.ToString(CultureInfo.InvariantCulture) + "|" + brush.GetHashCode().ToString(CultureInfo.InvariantCulture);
        if (!_labels.TryGetValue(key, out var t)) _labels[key] = t = Text(text, size, brush, 600);
        return t;
    }

    private FormattedText Text(string text, double size, Brush brush, int weight = 400) => Paint.Text(text, RipienoFonts.Ui, size, brush, Dip, weight: weight);
}

/// <summary>
/// A thin strip under the canto score with every bar of the hymn in its section colours and a frame round the bars in
/// sight (6 Nov 2026): the whole hymn at a glance, and the scroll bar of the score: touching or dragging along it brings
/// that part of the hymn into view.
/// </summary>
public sealed partial class CantoOverview
{
    private readonly CantoScore _score;
    private readonly Brush[] _fills;
    private readonly Brush _empty = Paint.Solid(Color.FromRgb(0x2A, 0x26, 0x22));
    private readonly Brush _ink = Paint.Solid(Color.FromRgb(0xF4, 0xEC, 0xDB));
    private readonly Brush _doubtInk = Paint.Solid(Color.FromRgb(0xFF, 0x8A, 0x76));
    private readonly Brush _shade = Paint.Solid(Color.FromArgb(120, 0x10, 0x0E, 0x0C));
    private readonly Pen _view = Paint.Stroke(Color.FromRgb(0xFF, 0xF4, 0xD6), 2.5);
    private readonly Pen _selected = Paint.Stroke(Color.FromRgb(0x5A, 0xB0, 0xFF), 2.5);
    private readonly Pen _gap = Paint.Stroke(Color.FromRgb(0x16, 0x14, 0x12), 1);

    private readonly Dictionary<int, FormattedText> _texts = new();
    private double _textDip;

    public CantoOverview(CantoScore score)
    {
        _score = score;
        _fills = BarStrip.KindColours.Select(c => (Brush)Paint.Solid(Color.FromArgb(200, c.R, c.G, c.B))).ToArray();
        Attach();
        score.ViewChanged += Redraw;
    }

    /// <summary>The tip shown over the strip.</summary>
    private static string Tip => L.T("Tutto il canto: tocca o trascina per spostare la partitura");

    private void Render(DrawingContext dc, double w, double h, double dip)
    {
        var bars = _score.Bars;
        var canto = _score.Canto;
        if (bars == null || canto == null || bars.Count == 0 || w < 20) return;
        double cell = w / bars.Count;
        var (selFrom, selTo) = _score.Selection;
        for (int b = 1; b <= bars.Count; b++)
        {
            double x = (b - 1) * cell;
            long start = bars.TickAt(b), end = bars.TickAt(b + 1);
            long beat = Math.Max(1, bars.BeatLength(start));
            int beats = (int)Math.Max(1, Math.Round((end - start) / (double)beat));
            for (int k = 0; k < beats; k++)
            {
                var s = CantoEdit.SectionAt(canto, bars, start + k * beat);
                dc.DrawRectangle(s == null ? _empty : _fills[(int)s.Kind], null, new Rect(x + cell * k / beats, 0, cell / beats + 0.5, h));
            }
            dc.DrawRectangle(null, _gap, new Rect(x, 0, cell, h));
            bool doubt = _score.Doubtful.Contains(b);
            if (cell >= 18 || doubt)
            {
                // Kept: the strip is drawn again at every frame while the score follows the music, and must not allocate
                if (dip != _textDip) { _texts.Clear(); _textDip = dip; }
                int key = doubt ? -b : b;
                if (!_texts.TryGetValue(key, out var t))
                    _texts[key] = t = Paint.Text(doubt ? "?" : b.ToString(CultureInfo.InvariantCulture), RipienoFonts.Ui, 12, doubt ? _doubtInk : _ink, dip);
                if (t.Width < cell - 2) dc.DrawText(t, new Point(x + (cell - t.Width) / 2, (h - t.Height) / 2));
            }
        }
        if (selFrom > 0) dc.DrawRectangle(null, _selected, new Rect((selFrom - 1) * cell + 1, 1, (selTo - selFrom + 1) * cell - 2, h - 2));
        // The bars in sight: the rest is shaded, a frame round what the score shows
        var (from, to) = _score.VisibleBars;
        double v0 = (from - 1) * cell, v1 = Math.Min(w, (to - 1) * cell);
        dc.DrawRectangle(_shade, null, new Rect(0, 0, Math.Max(0, v0), h));
        dc.DrawRectangle(_shade, null, new Rect(v1, 0, Math.Max(0, w - v1), h));
        Paint.Rounded(dc, null, _view, new Rect(v0 + 1, 1, Math.Max(4, v1 - v0 - 2), h - 2), 3, 3);
    }

    /// <summary>A touch or a drag at <paramref name="x"/> of a strip <paramref name="width"/> wide: that part of the canto comes into sight.</summary>
    private void Jump(double x, double width)
    {
        var bars = _score.Bars;
        if (bars == null || bars.Count == 0 || width <= 0) return;
        _score.CenterOn(1 + Math.Clamp(x / width, 0, 1) * bars.Count);
    }
}

/// <summary>Where a touch landed on the score: <see cref="Seconds"/>, the written note (<see cref="Step"/> 0-6 from C, octave) and the staff's nearest note.</summary>
/// <param name="RestPart">On a rest: the part of its staff, as <c>EditNote.Part</c> (-1 = not known).</param>
/// <param name="RestStaff">On a rest: its staff in the part, from 1 as <c>EditNote.Staff</c>.</param>
public readonly record struct PlaceTap(double Seconds, int Step, int Octave, double AnchorSeconds, int AnchorMidi, bool OnRest = false,
    int RestPart = -1, int RestStaff = -1);
