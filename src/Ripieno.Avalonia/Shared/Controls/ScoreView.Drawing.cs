using System.Globalization;
using Ripieno.Player.Controls.Notation;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// The score of the MIDI file playing, scrolling (point 39 of the user's notes, 26 Oct 2026): every note a bar in the
/// colour of its keyboard, the pitches from bottom to top, time flowing towards the "now" line. What the organist holds
/// lights up on that line, so playing along shows at once whether one is with the piece; at half speed it is a
/// practice tool. Drawn every frame while the file plays, from cached brushes: nothing is allocated per frame but the
/// clock text, once a second.
/// By default the same notes are shown as real notation (1 Nov 2026, the user: "voglio direttamente il pentagramma"):
/// the score is rebuilt from the file's ticks (<see cref="MidiScore"/>), engraved once on one long line of staves
/// (<see cref="NotationLayout"/>) and slid under the now line; the noteheads sounding light up in their keyboard's
/// colour. A button in the corner switches to the bars and back. The virtual organist's stand shows it too, to see
/// where the hymn has got to.
/// This file is the view's state, frame clock and drawing, ONE source for both programs: ScoreView.cs is the WPF element
/// around it, src/Ripieno.Avalonia/Controls/ScoreView.Avalonia.cs the Avalonia one (each gives <c>Dip</c>).
/// </summary>
public sealed partial class ScoreView
{
    /// <summary>Seconds shown before and after the now line.</summary>
    private const double Past = 2.5, Ahead = 9;

    private static readonly Color[] Palette =
    [
        Color.FromRgb(0xE0, 0xB0, 0x4C),   // brass
        Color.FromRgb(0x5F, 0xA8, 0xD8),   // blue
        Color.FromRgb(0x7C, 0xC4, 0x7A),   // green
        Color.FromRgb(0xD8, 0x6F, 0x6F),   // red
        Color.FromRgb(0xB0, 0x8C, 0xD8),   // violet
        Color.FromRgb(0x5C, 0xC8, 0xB8),   // teal
    ];

    private readonly OrganSession _session;
    private readonly Brush[] _future, _past, _sounding;
    private readonly Brush _ground = Paint.Solid(Color.FromRgb(0x16, 0x14, 0x12));
    private readonly Brush _sharpRow = Paint.Solid(Color.FromRgb(0x1E, 0x1B, 0x18));
    private readonly Brush _cLine = Paint.Solid(Color.FromArgb(70, 0xE8, 0xD9, 0xB8));
    private readonly Brush _held = Paint.Solid(Color.FromRgb(0xFF, 0xF4, 0xD6));
    private readonly Brush _text = Paint.Solid(Color.FromRgb(0xE8, 0xD9, 0xB8));
    private readonly Pen _nowPen = Paint.Stroke(Color.FromRgb(0xF0, 0xE4, 0xC8), 2);
    private FormattedText? _clock;
    private Brush? _clockBrush;
    private int _clockSecond = -1, _clockTotal = -1;
    private double _lastPosition = double.NaN;
    private int _lastVersion = -1;

    // Notation: ink on paper, the keyboard colours darkened to read on it
    private static readonly Color[] InkPalette =
    [
        Color.FromRgb(0xA8, 0x72, 0x08), Color.FromRgb(0x1F, 0x6F, 0xB0), Color.FromRgb(0x2E, 0x8B, 0x3A),
        Color.FromRgb(0xB8, 0x3A, 0x3A), Color.FromRgb(0x7A, 0x4F, 0xB8), Color.FromRgb(0x16, 0x89, 0x7A),
    ];
    private readonly Brush _paper = Paint.Solid(Color.FromRgb(0xF4, 0xEC, 0xDB));
    private readonly Brush _ink = Paint.Solid(Color.FromRgb(0x2A, 0x24, 0x20));
    private readonly Brush _headerEdge = Paint.Solid(Color.FromArgb(40, 0x2A, 0x24, 0x20));
    private readonly Brush _nowBand = Paint.Solid(Color.FromArgb(46, 0xC8, 0x8A, 0x10));
    private readonly Brush _sectionInk = Paint.Solid(Color.FromRgb(0x8A, 0x5A, 0x10));
    private readonly Pen _sectionLine = Paint.Stroke(Color.FromArgb(110, 0x8A, 0x5A, 0x10), 1.5);
    private List<(double Seconds, FormattedText Text)> _sectionLabels = [];   // made with the layout: a frame only draws them
    private readonly Brush _buttonFill = Paint.Solid(Color.FromArgb(200, 0x2A, 0x24, 0x20));
    private readonly Brush[] _inkSounding, _halo;
    private bool _staffMode = true;
    private MidiSong? _modelSong;
    private OrganController? _modelOrgan;
    private ScoreModel? _model;
    private NotationLayout? _layout;
    private Size _layoutSize;
    private double _layoutDip;
    private FormattedText? _toRoll, _toStaff;
    private Rect _buttonRect;

    public ScoreView(OrganSession session)
    {
        _session = session;
        _future = Palette.Select(c => (Brush)Paint.Solid(c)).ToArray();
        _past = Palette.Select(c => (Brush)Paint.Solid(Color.FromArgb(90, c.R, c.G, c.B))).ToArray();
        _sounding = Palette.Select(c => (Brush)Paint.Solid(Color.FromRgb((byte)Math.Min(255, c.R + 50), (byte)Math.Min(255, c.G + 50), (byte)Math.Min(255, c.B + 50)))).ToArray();
        _inkSounding = InkPalette.Select(c => (Brush)Paint.Solid(c)).ToArray();
        _halo = InkPalette.Select(c => (Brush)Paint.Solid(Color.FromArgb(70, c.R, c.G, c.B))).ToArray();
        Attach();
    }

    // The position drawn glides (owner: PlayGlide, shared with the canto editor's score)
    private readonly PlayGlide _glide = new();
    private double _lastFrame = double.NaN;

    /// <summary>A frame of the screen at <paramref name="now"/> seconds: true when the view must be drawn again (the file moved or the organist pressed or released something).</summary>
    private bool Advance(double now)
    {
        if (now == _lastFrame) return false;   // the same frame announced twice
        double dt = double.IsNaN(_lastFrame) ? 0 : Math.Min(0.1, now - _lastFrame);
        _lastFrame = now;
        if (_readClock is { } reading) return AdvanceReading(reading, dt);
        var shown = _session.ScoreShown;
        double actual = shown?.Position ?? 0;
        var player = _session.Song;
        Probe(now, dt, actual, player?.Playing == true);
        // The hymn's introduction is another player than the song's: the glide follows the song shown
        double smooth = _glide.Follow(now, dt, actual, player?.Speed ?? 1, shown?.Song);

        int version = _session.StateVersion;
        if (smooth == _lastPosition && version == _lastVersion) return false;
        _lastPosition = smooth;
        _lastVersion = version;
        return true;
    }

    // Measure of the jerks (19 Nov 2026, user: «frena e accelera, a volte si blocca e poi riparte»): every 10 s of playing
    // one line in audio-log says whether the window missed frames, the player's position stood still, or a frame cost much
    private double _probeFrom = double.NaN, _probeStillSince = double.NaN, _probeMaxGap, _probeMaxStill, _probeMaxRender, _probeLastActual = double.NaN;
    private int _probeFrames, _probeGaps, _probeStills;
    private readonly System.Diagnostics.Stopwatch _probeRender = new();

    private void Probe(double now, double dt, double actual, bool playing)
    {
        if (!playing) { _probeFrom = double.NaN; return; }
        if (double.IsNaN(_probeFrom)) { _probeFrom = now; _probeFrames = _probeGaps = _probeStills = 0; _probeMaxGap = _probeMaxStill = _probeMaxRender = 0; _probeStillSince = now; _probeLastActual = actual; return; }
        _probeFrames++;
        if (dt > 0.05) _probeGaps++;
        _probeMaxGap = Math.Max(_probeMaxGap, dt);
        if (actual != _probeLastActual)
        {
            double still = now - _probeStillSince;
            if (still > 0.05) _probeStills++;
            _probeMaxStill = Math.Max(_probeMaxStill, still);
            _probeStillSince = now;
            _probeLastActual = actual;
        }
        if (now - _probeFrom < 10) return;
        AudioLoadLog.AppendNote("partitura scorre", string.Create(CultureInfo.InvariantCulture,
            $"{_probeFrames} fotogrammi in {now - _probeFrom:0.0} s; fotogrammi oltre 50 ms: {_probeGaps} (il più lungo {_probeMaxGap * 1000:0} ms); posizione del brano ferma oltre 50 ms: {_probeStills} volte (la più lunga {_probeMaxStill * 1000:0} ms); disegno più lento {_probeMaxRender:0.0} ms; passo del foglio rispetto al dovuto: da {_probePaceMin:0.00} a {_probePaceMax:0.00}, sotto metà {_probeSlow} volte, oltre una volta e mezza {_probeFast} volte; fotogrammi tra 25 e 50 ms: {_probeDouble}"));
        _probeFrom = double.NaN;
        _probePaceMin = double.MaxValue; _probePaceMax = 0; _probeSlow = _probeFast = _probeDouble = 0;
    }

    private double _probeShift = double.NaN, _probeShiftAt, _probePaceMin = double.MaxValue, _probePaceMax;
    private int _probeSlow, _probeFast, _probeDouble;

    /// <summary>The paper's pace this frame against the pace the glide asks for: 1 = right, below 0.5 = braking, above 1.5 = rushing.</summary>
    private void ProbePace(NotationLayout layout, double shift, double position)
    {
        double now = _lastFrame;
        if (double.IsNaN(_probeFrom) || double.IsNaN(_probeShift) || now <= _probeShiftAt)
        {
            _probeShift = shift; _probeShiftAt = now;
            return;
        }
        double dt = now - _probeShiftAt;
        double due = (layout.GlideXAt(position) - layout.GlideXAt(position - 0.1)) / 0.1 * (_session.Song?.Speed ?? 1);
        if (due > 1 && dt < 0.2)
        {
            double ratio = (_probeShift - shift) / dt / due;
            _probePaceMin = Math.Min(_probePaceMin, ratio);
            _probePaceMax = Math.Max(_probePaceMax, ratio);
            if (ratio < 0.5) _probeSlow++;
            if (ratio > 1.5) _probeFast++;
            if (dt > 0.025 && dt <= 0.05) _probeDouble++;
        }
        _probeShift = shift; _probeShiftAt = now;
    }

    /// <summary>Everything the view shows, in a <paramref name="w"/> x <paramref name="h"/> area.</summary>
    private void Render(DrawingContext dc, double w, double h)
    {
        _probeRender.Restart();
        RenderAll(dc, w, h);
        _probeMaxRender = Math.Max(_probeMaxRender, _probeRender.Elapsed.TotalMilliseconds);
    }

    private void RenderAll(DrawingContext dc, double w, double h)
    {
        if (w < 20 || h < 20) return;
        var (song, notes, shownNow, clock) = Current();
        // The staves follow the introduction while it plays, then the song; the bars (piano roll) stay on the song
        if (song != null && notes != null && _staffMode && shownNow is { } shown
            && RenderStaves(dc, shown.Song, ReferenceEquals(shown.Song, _glide.Source) ? _glide.Position : shown.Position, w, h))
        {
            DrawClock(dc, clock!.Value, _ink);
            DrawButton(dc, w);
            return;
        }
        dc.DrawRectangle(_ground, null, new Rect(0, 0, w, h));
        if (song == null || notes == null)
        {
            // The three ways the page works, wrapped to its width (drawn only while nothing is loaded)
            double y = Math.Max(16, h / 2 - 80);
            foreach (string line in new[] { HowFromConsole, HowToRead, HowItFollows })
            {
                var text = Text(line, 16);
                text.MaxTextWidth = Math.Max(100, w - 48);
                dc.DrawText(text, new Point(24, y));
                y += text.Height + 14;
            }
            return;
        }

        // Pitches from bottom to top, a semitone of margin each side; black-key rows a shade lighter, a line at every C
        int low = notes.LowestPitch - 1, high = notes.HighestPitch + 1;
        double row = h / (high - low + 1);
        for (int pitch = low; pitch <= high; pitch++)
        {
            double y = h - (pitch - low + 1) * row;
            if ((pitch % 12) is 1 or 3 or 6 or 8 or 10) dc.DrawRectangle(_sharpRow, null, new Rect(0, y, w, row));
            if (pitch % 12 == 0) dc.DrawRectangle(_cLine, null, new Rect(0, y + row - 1, w, 1));
        }

        double position = ReferenceEquals(song, _glide.Source) ? _glide.Position : _readClock?.Position ?? _session.Song?.Position ?? 0, nowX = w * Past / (Past + Ahead), perSecond = w / (Past + Ahead);
        double from = position - Past, to = position + Ahead;
        for (int i = notes.FirstVisible(from); i < notes.Notes.Count; i++)
        {
            var n = notes.Notes[i];
            if (n.Start > to) break;
            if (n.End < from) continue;
            int manual = ManualOf(n.Track, n.Channel);
            int colour = (manual < 0 ? n.Track : manual) % Palette.Length;
            var brush = n.End < position ? _past[colour] : n.Start <= position ? _sounding[colour] : _future[colour];
            double x0 = nowX + (n.Start - position) * perSecond, x1 = nowX + (n.End - position) * perSecond;
            double y = h - (n.Pitch - low + 1) * row;
            Paint.Rounded(dc, brush, null, new Rect(x0, y + row * 0.12, Math.Max(2, x1 - x0 - 1), Math.Max(1, row * 0.76)), row * 0.2, row * 0.2);
        }

        // What the organist holds now, on the now line
        var organ = _session.Organ;
        if (organ != null)
            foreach (var m in organ.Manuals)
                for (int k = 0; k < m.AccessibleKeyCount; k++)
                {
                    int pitch = m.FirstAccessibleMidiNote + k;
                    if (pitch < low || pitch > high || !m.IsKeyDown(k + m.FirstAccessibleLogicalKey - 1)) continue;
                    double y = h - (pitch - low + 1) * row;
                    Paint.Rounded(dc, _held, null, new Rect(nowX - row * 0.6, y, row * 1.2, row), row * 0.3, row * 0.3);
                }
        dc.DrawLine(_nowPen, new Point(nowX, 0), new Point(nowX, h));

        DrawClock(dc, clock!.Value, _text);
        DrawButton(dc, w);
    }

    /// <summary>
    /// The strip at the top of the staves kept for the clock (19 Nov 2026: the name of the first part, «Organo», was
    /// written over «0:00 / 2:32 · velocità 90%»): the music starts below it.
    /// </summary>
    private const double ClockRoom = 30;

    private void DrawClock(DrawingContext dc, (double Elapsed, double Length, double Speed) clock, Brush brush)
    {
        // Real time at the chosen speed (10 Nov 2026, user: 9:29 for a canto of two minutes): the stanzas sung, not the spare
        // ones laid out for «Ancora una strofa»; the speed shown is the one chosen, not the closing ritardando
        var (elapsed, length, chosen) = clock;
        int second = (int)elapsed, totalSeconds = (int)Math.Round(length);
        if (second != _clockSecond || totalSeconds != _clockTotal || _clock == null || _clockBrush != brush)
        {
            _clockSecond = second;
            _clockTotal = totalSeconds;
            _clockBrush = brush;
            string speed = Math.Abs(chosen - 1) > 0.01 ? L.F(" · velocità {0:0}%", chosen * 100) : "";
            _clock = Text(string.Create(CultureInfo.InvariantCulture, $"{second / 60}:{second % 60:00} / {totalSeconds / 60}:{totalSeconds % 60:00}{speed}"), 14, brush);
        }
        dc.DrawText(_clock, new Point(12, 8));
    }

    /// <summary>The corner button that switches between staves and bars.</summary>
    private void DrawButton(DrawingContext dc, double w)
    {
        _toRoll ??= Text(L.T("Piano-roll"), 14, _paper);
        _toStaff ??= Text(L.T("Pentagramma"), 14, _paper);
        var label = _staffMode ? _toRoll : _toStaff;
        _buttonRect = new Rect(w - label.Width - 30, 6, label.Width + 22, label.Height + 10);
        Paint.Rounded(dc, _buttonFill, null, _buttonRect, 6, 6);
        dc.DrawText(label, new Point(_buttonRect.X + 11, _buttonRect.Y + 5));
    }

    /// <summary>A press at <paramref name="at"/>: true when it hit the corner button (staves and bars switched).</summary>
    private bool PressButton(Point at)
    {
        if (Current().Piece == null || !_buttonRect.Contains(at)) return false;
        _staffMode = !_staffMode;
        return true;
    }

    /// <summary>
    /// The staves: rebuilt when the file, the organ (which manual each track plays), the size or the DPI change,
    /// otherwise a frame draws the drawings made at that time, shifted. False when there is nothing to draw
    /// (no music font, or a file the score cannot be made from): the bars are shown instead.
    /// </summary>
    private bool RenderStaves(DrawingContext dc, MidiSong song, double position, double w, double h)
    {
        if (MusicFont.Shared is not { } font || !Model(song)) return false;
        if (ReadSheetShown != ScoreSheet.Scroll) return RenderSheet(dc, song, font, position, w, h);
        bool marker = MarkerShown;
        var layout = Layout(song, font, w, h, h, ClockRoom);

        double nowX = Math.Max(layout.HeaderWidth + 6 * layout.Space, w * 0.3);
        // The paper slides at an even pace; the band stays on the music sounding, so it sways a little round its place
        double shift = _stripShift = nowX - layout.GlideXAt(position) + _stripDrag;
        ProbePace(layout, shift, position);
        double left = layout.HeaderWidth - shift, right = w - shift;
        double bandX = Math.Max(layout.HeaderWidth + layout.Space, layout.XAt(position) + shift);

        dc.DrawRectangle(_paper, null, new Rect(0, 0, w, h));
        Paint.Replay(dc, layout.Lines);
        if (marker) dc.DrawRectangle(_nowBand, null, new Rect(bandX - layout.Space * 0.9, 0, layout.Space * 1.8, h));
        var slide = Paint.Transform(dc, 1, 1, shift, 0);
        // Halos behind the heads sounding, then the music, then those heads again in colour
        int first = layout.FirstChord(left - 4 * layout.Space);
        if (marker) DrawSounding(dc, layout, first, right, position, halos: true);
        foreach (var bar in layout.Bars)
            if (bar.Right >= left && bar.Left <= right) Paint.Replay(dc, bar.Drawing);
        if (marker) DrawSounding(dc, layout, first, right, position, halos: false);
        // The section names under the score where each one begins (Introduzione, Strofa 1, Ritornello...)
        foreach (var (seconds, text) in _sectionLabels)
        {
            double x = layout.XAt(seconds);
            if (x > right || x + text.Width + 12 < left) continue;
            dc.DrawLine(_sectionLine, new Point(x, 0), new Point(x, h));
            dc.DrawRectangle(_paper, null, new Rect(x + 3, h - text.Height - 8, text.Width + 8, text.Height + 4));
            dc.DrawText(text, new Point(x + 7, h - text.Height - 6));
        }
        Paint.Unclip(dc, slide);
        Paint.Replay(dc, layout.Header);
        dc.DrawRectangle(_headerEdge, null, new Rect(layout.HeaderWidth, 0, 3, h));
        return true;
    }

    /// <summary>
    /// The chords sounding at <paramref name="position"/> from chord <paramref name="first"/> up to <paramref name="right"/>:
    /// their halos (behind the music) or their heads in colour (over it). One owner for the sliding paper and the still sheet.
    /// </summary>
    private void DrawSounding(DrawingContext dc, NotationLayout layout, int first, double right, double position, bool halos)
    {
        for (int i = first; i < layout.Chords.Count && layout.Chords[i].X < right; i++)
        {
            var c = layout.Chords[i];
            if (position < c.Start || position >= c.End) continue;
            if (halos) foreach (var centre in c.Centres) dc.DrawEllipse(_halo[c.Colour % _halo.Length], null, centre, layout.Space * 1.1, layout.Space * 0.95);
            else foreach (var run in c.Heads) dc.DrawGlyphRun(_inkSounding[c.Colour % _inkSounding.Length], run);
        }
    }

    /// <summary>The score model of <paramref name="song"/> on this organ, made again when either changes; false when none can be made.</summary>
    private bool Model(MidiSong song)
    {
        var organ = _session.Organ;
        if (!ReferenceEquals(_modelSong, song) || !ReferenceEquals(_modelOrgan, organ))
        {
            _modelSong = song;
            _modelOrgan = organ;
            _layout = null;
            _spacesTall = 0;
            try
            {
                var names = organ?.Manuals.Select(m => m.Name).ToList() ?? [];
                int? pedal = organ != null && organ.Odf.HasPedals && organ.Manuals.Count > 0 ? 0 : null;
                _model = MidiScore.Build(song, ManualOf, names, pedal);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                AudioLoadLog.AppendError("partitura dal file MIDI", ex);
                _model = null;
            }
        }
        return _model != null && _model.Parts.Count > 0;
    }

    /// <summary>
    /// The engraving for a view of <paramref name="w"/> x <paramref name="h"/> whose staves get <paramref name="staffHeight"/>
    /// (the whole height when the paper slides, a row's when the sheet stands still), made again when one of them or the DPI changes.
    /// </summary>
    private NotationLayout Layout(MidiSong song, MusicFont font, double w, double h, double staffHeight, double topRoom, double rowWidth = 0)
    {
        double dip = Dip;
        var size = new Size(w, h);
        if (_layout == null || _layoutSize != size || _layoutDip != dip || _layoutStaff != staffHeight || _layoutRow != rowWidth)
        {
            _layout = NotationLayout.Engrave(_model!, song, font, w, staffHeight, dip, _ink, _paper, topRoom, rowWidth);
            _layoutSize = size;
            _layoutDip = dip;
            _layoutStaff = staffHeight;
            _layoutRow = rowWidth;
            _sectionLabels = song.Sections.Select(s => (s.Seconds, Label(L.T(s.Label)))).ToList();
        }
        return _layout;
    }

    private double _layoutStaff, _layoutRow, _spacesTall;

    private FormattedText Text(string text, double size, Brush? brush = null) => Paint.Text(text, RipienoFonts.Ui, size, brush ?? _text, Dip);

    private FormattedText Label(string text) => Paint.Text(text, RipienoFonts.Ui, 15, _sectionInk, Dip, weight: 600);
}
