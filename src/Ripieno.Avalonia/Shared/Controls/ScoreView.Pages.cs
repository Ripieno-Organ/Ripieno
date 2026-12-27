using Ripieno.Player.Controls.Notation;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// The score read while playing as a sheet that stands still (19 Dec 2026, user: «è abituato a vedere nello schermo il
/// foglio fermo e poi eventualmente girare pagina … sia con segnaposto … oppure senza nulla e uno può girare la pagina come
/// quando scorri un foglio da tablet»): the long line of the engraving cut in rows (<see cref="ScoreRows"/>, the owner of
/// rows and pages), as many a page as fit at a readable size. The place shown always comes from the read-along clock: a
/// page turned by hand moves the clock (<see cref="ReadAlongClock.Seek"/>), so the two never disagree.
/// </summary>
public sealed partial class ScoreView
{
    /// <summary>The smallest staff space (pixels) a row is given: more rows than this allows are not put on a page.</summary>
    private const double ReadableSpace = 8;

    private const int MostRows = 6;

    private ScoreRows? _rows;
    private NotationLayout? _rowsLayout;
    private double _firstRow = double.NaN;   // the row drawn on top (between two while the rows climb)
    private int _rowTarget;
    private FormattedText? _pageText;
    private int _pageShown = -1, _pageCount = -1;
    private ScoreRows.Spread _book = ScoreRows.Spread.None, _bookNamed = ScoreRows.Spread.None;   // the pages of the book, and those its texts name
    private FormattedText? _besideText;

    /// <summary>How the sheet is shown now: the choice of the settings for a piece read, the sliding paper for what the organ plays.</summary>
    private ScoreSheet ReadSheetShown => _readClock != null ? _session.Settings.ReadSheet : ScoreSheet.Scroll;

    /// <summary>The place reached is marked: always for what the organ plays; for a piece read when asked, never when it is turned by hand (there is no place reached).</summary>
    private bool MarkerShown => _readClock is not { } clock || _session.Settings.ReadMarker && clock.Advance != ReadAlongAdvance.ByHand;

    /// <summary>The sheet standing still: its rows, the place marked on them, the page number.</summary>
    private bool RenderSheet(DrawingContext dc, MidiSong song, MusicFont font, double position, double w, double h)
    {
        var sheet = _session.Settings.ReadSheet;
        // An open book: two pages side by side, each half the width (19 Dec 2026, user: «nello schermo 16:9 credo ce ne stiano 2»)
        bool book = sheet == ScoreSheet.Book;
        double room = Math.Max(40, h - ClockRoom), pageWidth = book ? w / 2 : w;
        // How many rows: the height the staves want is known from an engraving, so the first one of a piece is made at
        // one row and made again when more fit (once per piece and size)
        int per = RowsFor(room);
        var layout = Layout(song, font, pageWidth, h, room / per, 0, pageWidth);
        if (_spacesTall != layout.SpacesTall)
        {
            _spacesTall = layout.SpacesTall;
            if (RowsFor(room) != per)
            {
                per = RowsFor(room);
                layout = Layout(song, font, pageWidth, h, room / per, 0, pageWidth);
            }
        }
        if (_rows == null || !ReferenceEquals(_rowsLayout, layout) || _rows.PerPage != per)
        {
            _rows = new ScoreRows(layout.BarXs, layout.RowRoom(pageWidth), per);
            _rowsLayout = layout;
            _firstRow = double.NaN;
        }
        var rows = _rows;
        double x = layout.XAt(position), rowHeight = room / per;
        bool climb = sheet == ScoreSheet.Rows;
        var (halfFirst, turned) = sheet == ScoreSheet.Halves ? rows.HalfPageAt(x) : (0, -1);
        if (double.IsNaN(_firstRow)) _book = ScoreRows.Spread.None;
        if (book) _book = rows.BookAt(x, _book);
        _rowTarget = book ? _book.Played * per : climb ? rows.ClimbRowAt(x) : turned >= 0 ? halfFirst : rows.PageRowAt(x);
        (_sheetRowHeight, _sheetPageWidth) = (rowHeight, pageWidth);
        if (double.IsNaN(_firstRow)) (_shownFirst, _flipDir) = (-1, 0);   // another piece, sheet or size: nothing to turn from
        // Pages are turned at once; rows climb (ClimbRows), but a jump of more than a row is a turn too
        if (!climb || double.IsNaN(_firstRow) || Math.Abs(_firstRow - _rowTarget) > 1.01) _firstRow = _rowTarget;
        bool marker = MarkerShown;

        dc.DrawRectangle(_paper, null, new Rect(0, 0, w, h));
        if (book)
        {
            BookPage(_book.Left, 0);
            BookPage(_book.Right, pageWidth);
            void BookPage(int page, double left)
            {
                if (page < 0) return;   // one page only: the paper beside it is blank
                DrawLeaf(dc, layout, rows, page * per, per, rowHeight, pageWidth, room, position, x, marker, 1, left);
                // A page already played is greyed, so nobody reads on into it; the page being played is under a brown line
                if (page < _book.Played) dc.DrawRectangle(_flipShade[3], null, new Rect(left, ClockRoom, pageWidth, room));
                if (page == _book.Played && rows.Pages > 1) dc.DrawRectangle(_sectionInk, null, new Rect(left, ClockRoom - 3, pageWidth, 3));
            }
            // The spine: the paper gets darker towards it, as two pages that go down into the binding
            for (int i = 1; i <= 4; i++) dc.DrawRectangle(_flipShade[1], null, new Rect(pageWidth - i * 7, ClockRoom, i * 14, room));
            dc.DrawRectangle(_headerEdge, null, new Rect(pageWidth - 1, ClockRoom, 2, room));
        }
        else if (sheet == ScoreSheet.Pages)
        {
            // The page shown changed (the organist got there, a turn by hand, a piston): the leaf is seen turning
            if (_flipDir != 0 && _flipGoal == 1 && _flipNew != _rowTarget) _flipDir = 0;
            if (_flipDir == 0 && _flipTry > 0 && TurnRow(rows, 1) != _rowTarget) (_flipOld, _flipNew, _flipDir, _flipGoal, _flipT) = (_rowTarget, TurnRow(rows, 1), 1, -1, _flipTry);
            if (_flipDir == 0)
            {
                if (_shownFirst >= 0 && _shownFirst != _rowTarget) (_flipOld, _flipNew, _flipDir, _flipGoal, _flipT) = (_shownFirst, _rowTarget, _rowTarget > _shownFirst ? 1 : -1, 1, 0);
                else _shownFirst = _rowTarget;
            }
            void Leaf(int start, double scale, double left) => DrawLeaf(dc, layout, rows, start, per, rowHeight, pageWidth, room, position, x, marker, scale, left);
            if (_flipDir == 0)
                Leaf(_rowTarget, 1, 0);
            else
            {
                // One page: the leaf on top is lifted from its right edge towards the left, the next one is under it
                bool on = _flipDir > 0;
                Leaf(on ? _flipNew : _flipOld, 1, 0);
                Leaf(on ? _flipOld : _flipNew, on ? 1 - _flipT : _flipT, 0);
            }
        }
        else
        {
            int top = (int)Math.Floor(_firstRow);
            double part = _firstRow - top;
            var page = Paint.Clip(dc, new Rect(0, ClockRoom, w, room));
            for (int i = 0; i <= per && top + i < rows.Rows.Count; i++)
            {
                if (i == per && part <= 0) break;
                // Half a page at a time: the rows at the top are already the next page's
                int row = i < turned ? top + rows.PerPage + i : top + i;
                DrawRow(dc, layout, rows.Rows[row], ClockRoom + (i - part) * rowHeight, rowHeight, position, x, marker);
            }
            if (turned > 0) dc.DrawRectangle(_sectionInk, null, new Rect(0, ClockRoom + turned * rowHeight - 1.5, w, 3));
            Paint.Unclip(dc, page);
        }

        int number = _rowTarget / per + 1, count = (rows.Rows.Count + per - 1) / per;
        if (count > 1)
        {
            var named = book ? _book : ScoreRows.Spread.None;
            if (_pageText == null || number != _pageShown || count != _pageCount || named != _bookNamed)
            {
                (_pageShown, _pageCount, _bookNamed) = (number, count, named);
                _pageText = Text(L.F("pagina {0} di {1}", number, count), 14, book ? _sectionInk : _ink);
                _besideText = !book ? null : Text(named.OtherIsNext ? L.F("poi pagina {0}", named.Other + 1) : L.F("pagina {0} già suonata", named.Other + 1), 14, _ink);
            }
            if (_besideText is { } beside)
            {
                // A book: each page is named on its own side of the spine
                var (onLeft, onRight) = _book.Left == _book.Played ? (_pageText, beside) : (beside, _pageText);
                dc.DrawText(onLeft, new Point(pageWidth - 14 - onLeft.Width, 6));
                dc.DrawText(onRight, new Point(pageWidth + 14, 6));
            }
            else dc.DrawText(_pageText, new Point(w / 2 - _pageText.Width / 2, 8));
        }
        return true;
    }

    // The leaf seen turning: from the page that was shown to the new one, 0..1; the goal is 1 (turned), 0 (let go, it falls
    // back) or -1 while a finger holds it
    private int _shownFirst = -1, _flipOld, _flipNew, _flipDir, _flipGoal;
    private double _flipT, _flipTry, _sheetPageWidth;
    private const double FlipSeconds = 0.45;
    private readonly Brush[] _flipShade = Enumerable.Range(0, 9).Select(i => (Brush)Paint.Solid(Color.FromArgb((byte)(i * 11), 0x2A, 0x24, 0x20))).ToArray();

    /// <summary>For the shots: the leaf shown held at <paramref name="value"/> of its turn (0 = not at all).</summary>
    internal double FlipTry { set => _flipTry = value; }

    /// <summary>
    /// One leaf: the rows from <paramref name="start"/> on their paper, <paramref name="scale"/> narrow (a leaf seen turning,
    /// darker the more it is on edge) with its left edge at <paramref name="left"/>.
    /// </summary>
    private void DrawLeaf(DrawingContext dc, NotationLayout layout, ScoreRows rows, int start, int per, double rowHeight, double pageWidth, double room,
        double position, double x, bool marker, double scale, double left)
    {
        if (scale < 0.004) return;
        var place = Paint.Transform(dc, scale, 1, left, 0);
        var cut = Paint.Clip(dc, new Rect(0, ClockRoom, pageWidth, room));
        dc.DrawRectangle(_paper, null, new Rect(0, ClockRoom, pageWidth, room));
        for (int i = 0; i < per && start + i < rows.Rows.Count; i++)
            if (start + i >= 0) DrawRow(dc, layout, rows.Rows[start + i], ClockRoom + i * rowHeight, rowHeight, position, x, marker);
        if (scale < 1)
        {
            dc.DrawRectangle(_flipShade[Math.Clamp((int)((1 - scale) * 8.99), 0, 8)], null, new Rect(0, ClockRoom, pageWidth, room));
            dc.DrawRectangle(_ink, null, new Rect(0, ClockRoom, 1.5 / scale, room));
            dc.DrawRectangle(_ink, null, new Rect(pageWidth - 1.5 / scale, ClockRoom, 1.5 / scale, room));
        }
        Paint.Unclip(dc, cut);
        Paint.Unclip(dc, place);
    }

    /// <summary>A frame while a leaf turns by itself (let go, or turned from the buttons): true as long as it moves.</summary>
    private bool FlipStep(double dt)
    {
        if (_flipDir == 0 || _flipGoal < 0) return false;
        double step = dt / FlipSeconds;
        _flipT = _flipGoal == 1 ? Math.Min(1, _flipT + step) : Math.Max(0, _flipT - step);
        if (_flipT == _flipGoal)
        {
            if (_flipGoal == 1) _shownFirst = _flipNew;
            _flipDir = 0;
        }
        return true;
    }

    /// <summary>The first row shown after a turn forward (1) or back (-1): a page, or the rows shown but one when they climb (the eye keeps a row it knows).</summary>
    private int TurnRow(ScoreRows rows, int direction)
    {
        bool climb = ReadSheetShown == ScoreSheet.Rows && rows.PerPage > 1;
        int row = Math.Clamp(_rowTarget + direction * (climb ? rows.PerPage - 1 : rows.PerPage), 0, rows.Rows.Count - 1);
        return climb ? row : row / rows.PerPage * rows.PerPage;
    }

    private int RowsFor(double room) => _spacesTall <= 0 ? 1 : Math.Clamp((int)(room / (_spacesTall * ReadableSpace)), 1, MostRows);

    /// <summary>One row at height <paramref name="y"/>: the staves as long as its bars, the bars, the clefs on the left.</summary>
    private void DrawRow(DrawingContext dc, NotationLayout layout, ScoreRows.Row row, double y, double height, double position, double x, bool marker)
    {
        double start = layout.HeaderWidth, width = row.To - row.From, sp = layout.Space;
        var place = Paint.Transform(dc, 1, 1, 0, y);
        var cut = Paint.Clip(dc, new Rect(0, 0, start + width + sp * 0.2, height));
        Paint.Replay(dc, layout.Lines);
        bool here = marker && x >= row.From && x < row.To;
        if (here) dc.DrawRectangle(_nowBand, null, new Rect(start + x - row.From - sp * 0.9, 0, sp * 1.8, height));
        var slide = Paint.Transform(dc, 1, 1, start - row.From, 0);
        int first = layout.FirstChord(row.From);
        if (here) DrawSounding(dc, layout, first, row.To, position, halos: true);
        foreach (var bar in layout.Bars)
            if (bar.Right > row.From && bar.Left < row.To) Paint.Replay(dc, bar.Drawing);
        if (here) DrawSounding(dc, layout, first, row.To, position, halos: false);
        foreach (var (seconds, text) in _sectionLabels)
        {
            double at = layout.XAt(seconds);
            if (at < row.From || at >= row.To) continue;
            dc.DrawRectangle(_paper, null, new Rect(at + 3, height - text.Height - 6, text.Width + 8, text.Height + 4));
            dc.DrawText(text, new Point(at + 7, height - text.Height - 4));
        }
        Paint.Unclip(dc, slide);
        Paint.Replay(dc, layout.Header);
        Paint.Unclip(dc, cut);
        Paint.Unclip(dc, place);
    }

    /// <summary>A frame while the rows climb to the one being played: true as long as they move.</summary>
    private bool ClimbRows(double dt)
    {
        if (_session.Settings.ReadSheet != ScoreSheet.Rows || double.IsNaN(_firstRow) || _firstRow == _rowTarget) return false;
        _firstRow += (_rowTarget - _firstRow) * (1 - Math.Exp(-dt * 9));
        if (Math.Abs(_firstRow - _rowTarget) < 0.004) _firstRow = _rowTarget;
        return true;
    }

    /// <summary>
    /// The organist turns the score read: a page (or the rows shown but one, so the eye keeps a row it knows) forward
    /// (<paramref name="direction"/> 1) or back (-1); the sliding paper moves by most of what is in sight.
    /// </summary>
    public void TurnPage(int direction)
    {
        if (_readClock is not { } clock || direction == 0) return;
        double to;
        if (_staffMode && _layout is { } layout && ReferenceEquals(_rowsLayout, layout) && _rows is { } rows && ReadSheetShown != ScoreSheet.Scroll)
        {
            int row = TurnRow(rows, direction);
            if (row == _rowTarget) return;
            to = row == 0 ? 0 : layout.SecondsAtX(rows.Rows[row].From + 0.5);
        }
        else if (_staffMode && _layout is { } line)
            to = line.SecondsAtX(line.XAt(clock.Position) + direction * 0.6 * Math.Max(100, _layoutSize.Width - line.HeaderWidth));
        else to = clock.Position + direction * 0.6 * Ahead;
        ReadFrom(to);
    }

    /// <summary>For the shots: the pages of the book drawn last (numbered from 0).</summary>
    internal ScoreRows.Spread BookShown => _book;

    /// <summary>The score read put at <paramref name="seconds"/>, as after a turn; the shots also bring it there as if it was <paramref name="played"/>.</summary>
    internal void ReadFrom(double seconds, bool played = false)
    {
        _readClock?.Seek(seconds);
        _lastPosition = double.NaN;
        if (!played) _book = ScoreRows.Spread.None;   // moved by hand, not played: the next page is beside it at once
        Changed();
    }

    private double _sheetRowHeight, _stripShift;

    /// <summary>
    /// The piece read starts again from the bar touched twice at <paramref name="at"/> (19 Dec 2026, user: «toccare una
    /// battuta per ripartire da lì»): the score stands at its beginning, as after a turn.
    /// </summary>
    private void StartAtBar(Point at)
    {
        if (_readClock == null || !_staffMode || _layout is not { } layout) return;
        double x;
        if (ReadSheetShown == ScoreSheet.Scroll) x = at.X - _stripShift;
        else
        {
            if (_rows is not { } rows || !ReferenceEquals(_rowsLayout, layout) || _sheetRowHeight <= 0 || at.Y < ClockRoom) return;
            int slot = (int)((at.Y - ClockRoom) / _sheetRowHeight), first = _rowTarget;
            int turned = ReadSheetShown == ScoreSheet.Halves ? rows.HalfPageAt(layout.XAt(_readClock.Position)).Turned : 0;
            // A book: the rows of the page that stands on the side touched
            bool book = ReadSheetShown == ScoreSheet.Book, right = book && at.X >= _sheetPageWidth;
            if (book) first = (right ? _book.Right : _book.Left) * rows.PerPage;
            if (slot >= rows.PerPage || first < 0) return;
            int row = slot < turned ? first + rows.PerPage + slot : first + slot;
            if ((uint)row >= (uint)rows.Rows.Count) return;
            x = Math.Clamp(rows.Rows[row].From + at.X - (right ? _sheetPageWidth : 0) - layout.HeaderWidth, rows.Rows[row].From, rows.Rows[row].To - 1);
        }
        var bars = layout.BarXs;
        int bar = 0;
        while (bar + 1 < bars.Count - 1 && bars[bar + 1] <= x) bar++;
        ReadFrom(bar == 0 ? 0 : layout.SecondsAtX(bars[bar] + 0.5));
    }

    private Point _pressedAt;
    private bool _pressed, _dragging;
    private double _stripDrag;

    /// <summary>A finger or the mouse went down on the score read (not on the corner button); twice = start again from that bar.</summary>
    internal void PressSheet(Point at, bool twice)
    {
        _pressed = _readClock != null && !twice;
        _dragging = false;
        _pressedAt = at;
        if (twice) StartAtBar(at);
    }

    /// <summary>
    /// ...moved while down (19 Dec 2026, user: «tipo quando sfogli una pagina dello smartphone, tocco e strisciamento verso
    /// sinistra gira pagina»): the leaf follows the finger, the strip slides under it. True when the view must be drawn again.
    /// </summary>
    internal bool DragSheet(Point at, double width)
    {
        if (!_pressed || _readClock == null) return false;
        double dx = at.X - _pressedAt.X;
        if (!_dragging && Math.Abs(dx) < 8) return false;
        _dragging = true;
        if (!_staffMode || _layout is not { } layout) return false;
        var sheet = ReadSheetShown;
        if (sheet == ScoreSheet.Scroll) { _stripDrag = dx; return true; }
        if (sheet != ScoreSheet.Pages || _rows is not { } rows || !ReferenceEquals(_rowsLayout, layout)) return false;
        int direction = dx < 0 ? 1 : -1, to = TurnRow(rows, direction);
        if (to == _rowTarget) _flipDir = 0;   // the first or the last page: nothing under it
        else (_flipOld, _flipNew, _flipDir, _flipGoal, _flipT) = (_rowTarget, to, direction, -1, Math.Clamp(Math.Abs(dx) / (width * 0.5), 0, 1));
        return true;
    }

    /// <summary>...and came up: a leaf pulled far enough is turned, else it falls back; the strip stays where it was left. A touch alone turns nothing.</summary>
    internal void ReleaseSheet(Point at)
    {
        if (!_pressed) return;
        _pressed = false;
        if (!_dragging) return;
        _dragging = false;
        double dx = at.X - _pressedAt.X;
        if (ReadSheetShown == ScoreSheet.Scroll || !_staffMode)
        {
            _stripDrag = 0;
            if (_staffMode && _layout is { } layout && _readClock is { } clock) ReadFrom(layout.SecondsAtX(layout.XAt(clock.Position) - dx));
            else if (Math.Abs(dx) >= 40) TurnPage(dx < 0 ? 1 : -1);
        }
        else if (_flipDir != 0 && _flipGoal < 0)
        {
            if (_flipT >= 0.2) TurnPage(_flipDir);
            _flipGoal = _flipT >= 0.2 ? 1 : 0;
        }
        else if (Math.Abs(dx) >= 40) TurnPage(dx < 0 ? 1 : -1);   // rows that climb, half pages, the book: turned when let go
        _lastPosition = double.NaN;
    }
}
