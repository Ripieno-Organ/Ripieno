namespace Ripieno.Player.Controls.Notation;

/// <summary>
/// The one long line of a <see cref="NotationLayout"/> cut into the rows of a sheet that stands still (19 Dec 2026, user:
/// «è abituato a vedere nello schermo il foglio fermo e poi eventualmente girare pagina»): whole bars as long as they fit
/// the width, <see cref="PerPage"/> rows a page. The ONE owner of which row and page a place of the music is on; the view
/// only draws them (ScoreView.Pages.cs).
/// </summary>
public sealed class ScoreRows
{
    /// <summary>A row: the stretch of the long line it shows, and where its last bar starts.</summary>
    public readonly record struct Row(double From, double To, double LastBar);

    public IReadOnlyList<Row> Rows { get; }

    /// <summary>Rows shown together.</summary>
    public int PerPage { get; }

    /// <param name="barX">Where each bar starts on the long line, and the end of the last one.</param>
    /// <param name="room">Width a row has for its bars.</param>
    public ScoreRows(IReadOnlyList<double> barX, double room, int perPage)
    {
        PerPage = Math.Max(1, perPage);
        room = Math.Max(1, room);
        var rows = new List<Row>();
        int bar = 0, bars = barX.Count - 1;
        while (bar < bars)
        {
            double from = barX[bar];
            int last = bar;
            while (last + 1 < bars && barX[last + 2] - from <= room) last++;
            if (barX[last + 1] - from <= room) rows.Add(new Row(from, barX[last + 1], barX[last]));
            else
                // A bar wider than the sheet (a chant is one bar as long as the piece): cut where the row ends
                for (double x = from; x < barX[last + 1] - 0.5; x += room) rows.Add(new Row(x, Math.Min(x + room, barX[last + 1]), x));
            bar = last + 1;
        }
        if (rows.Count == 0) rows.Add(new Row(0, room, 0));
        Rows = rows;
        _leftBehind = new double[Pages];
        for (int page = 0, next = 0; page < _leftBehind.Length; page++)
        {
            Row first = rows[page * PerPage];
            while (next < barX.Count && barX[next] <= first.From) next++;
            double width = first.To - first.From, bar1 = (next < barX.Count ? barX[next] : first.To) - first.From;
            _leftBehind[page] = first.From + Math.Clamp(bar1, width / 4, width / 2);
        }
    }

    /// <summary>For each page, the place from which the page before it is left for good (<see cref="BookAt"/>).</summary>
    private readonly double[] _leftBehind;

    /// <summary>The last row of a piece is filled to the edge only when its music already takes this much of it.</summary>
    private const double LastRowFill = 0.7;

    /// <summary>
    /// What each row of whole bars lacks to end at the right edge, as a printed page does (19 Dec 2026): the bars it
    /// holds (<c>From</c> to <c>To</c>, the second not included) and the width missing. Half a pixel is left, so the rows
    /// cut again from the bars moved are the same ones. The last row is left short when it is short, and so are the
    /// pieces of a bar wider than the sheet (nothing to fill).
    /// </summary>
    public static List<(int From, int To, double Missing)> Slack(IReadOnlyList<double> barX, double room)
    {
        var rows = new ScoreRows(barX, room, 1).Rows;
        var slack = new List<(int, int, double)>(rows.Count);
        int bar = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            while (bar < barX.Count - 1 && barX[bar] < rows[r].From) bar++;
            int from = bar;
            while (bar < barX.Count - 1 && barX[bar] < rows[r].To) bar++;
            if (barX[from] != rows[r].From || barX[bar] != rows[r].To) continue;
            double width = rows[r].To - rows[r].From;
            slack.Add((from, bar, r + 1 < rows.Count || width >= LastRowFill * room ? Math.Max(0, room - 0.5 - width) : 0));
        }
        return slack;
    }

    public int Pages => (Rows.Count + PerPage - 1) / PerPage;

    /// <summary>The row the music at <paramref name="x"/> of the long line is on.</summary>
    public int RowAt(double x)
    {
        int lo = 0, hi = Rows.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >>> 1;
            if (Rows[mid].From <= x) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>
    /// The first row of the page to show while the music is at <paramref name="x"/>. The page is turned a bar early, as a
    /// page turner does: in the last bar of a page the eyes are already on the next one.
    /// </summary>
    public int PageRowAt(double x)
    {
        int row = RowAt(x), first = row / PerPage * PerPage;
        bool lastOfPage = row == first + PerPage - 1 && row + 1 < Rows.Count;
        return lastOfPage && Rows[row].LastBar > Rows[row].From && x >= Rows[row].LastBar ? first + PerPage : first;
    }

    /// <summary>The first row to show when the rows climb one at a time: the one being played stays on top, the next ones under it.</summary>
    public int ClimbRowAt(double x) => PerPage > 1 ? Math.Min(RowAt(x), Math.Max(0, Rows.Count - PerPage)) : PageRowAt(x);

    /// <summary>
    /// Half a page at a time (19 Dec 2026, user): the first row of the page the music at <paramref name="x"/> is on, and
    /// how many rows at its top already show the next page - the upper half, as soon as the lower half is being played,
    /// so the eyes find the next rows where they will look while the ones played stay where they are.
    /// </summary>
    public (int First, int Turned) HalfPageAt(double x)
    {
        if (PerPage < 2) return (PageRowAt(x), 0);
        int row = RowAt(x), first = row / PerPage * PerPage, half = PerPage / 2;
        bool lower = row - first >= half && first + PerPage < Rows.Count;
        return (first, lower ? Math.Min(half, Rows.Count - first - PerPage) : 0);
    }

    /// <summary>
    /// The two pages of a book (numbered from 0): the one being played and the one beside it, -1 when there is none. A page
    /// always stands on its own side, the even numbers on the left (the first page is 0) and the odd ones on the right.
    /// </summary>
    public readonly record struct Spread(int Played, int Other)
    {
        /// <summary>Nothing shown yet, or the music was moved by hand: the next page is shown at once.</summary>
        public static readonly Spread None = new(-1, -1);

        public int Left => Played % 2 == 0 ? Played : Other;
        public int Right => Played % 2 == 0 ? Other : Played;

        /// <summary>The page beside is the one to play next (else it was played already, or there is none).</summary>
        public bool OtherIsNext => Other > Played;
    }

    /// <summary>
    /// The pages of a book while the music is at <paramref name="x"/>, after <paramref name="shown"/> (24 Dec 2026, user: as
    /// the right page is being finished the left one already shows the next, no leaf seen turning). The page played never
    /// changes; the one beside it holds the next page. Only when the organist has just crossed over does the page finished
    /// stay, for the first bar of the new page (a quarter to a half of its first row): its last notes may still be looked
    /// at, and a step back over the edge changes nothing. The last page has nothing after it: the one before stays.
    /// </summary>
    public Spread BookAt(double x, Spread shown)
    {
        int page = RowAt(x) / PerPage;
        if (page + 1 >= Pages) return new Spread(page, page - 1);
        bool justCrossed = shown.Played == page - 1 || shown.Played == page && shown.Other == page - 1;
        return new Spread(page, page > 0 && justCrossed && x < _leftBehind[page] ? page - 1 : page + 1);
    }
}
