using Ripieno.Player.Controls.Notation;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The rows and pages of the score read as a sheet that stands still (19 Dec 2026).</summary>
public class ScoreRowsTests
{
    /// <summary>Ten bars of 100 each.</summary>
    private static double[] Bars(int count = 10, double width = 100) => Enumerable.Range(0, count + 1).Select(i => i * width).ToArray();

    [Fact]
    public void Whole_bars_fill_a_row_as_long_as_they_fit()
    {
        var rows = new ScoreRows(Bars(), 350, 2);
        Assert.Equal(4, rows.Rows.Count);                       // 3 + 3 + 3 + 1 bars
        Assert.Equal(new ScoreRows.Row(0, 300, 200), rows.Rows[0]);
        Assert.Equal(new ScoreRows.Row(900, 1000, 900), rows.Rows[3]);
        Assert.Equal(2, rows.Pages);
        Assert.Equal(0, rows.RowAt(299));
        Assert.Equal(1, rows.RowAt(300));
        Assert.Equal(3, rows.RowAt(5000));
    }

    [Fact]
    public void Rows_are_filled_to_the_edge_and_cut_the_same_again()
    {
        // 3 + 3 + 3 bars lack 49.5 each; the last row (one bar of 350) is short and stays so
        var slack = ScoreRows.Slack(Bars(), 350);
        Assert.Equal(new[] { (0, 3, 49.5), (3, 6, 49.5), (6, 9, 49.5), (9, 10, 0.0) }, slack);
        // The bars moved as the layout moves them: the same rows come out, each as wide as the sheet
        var moved = Bars();
        foreach (var (from, to, missing) in slack)
            for (int b = from + 1; b < moved.Length; b++) moved[b] += missing * Math.Min(1, (b - from) / (double)(to - from));
        var rows = new ScoreRows(moved, 350, 1).Rows;
        Assert.Equal(4, rows.Count);
        Assert.All(rows.Take(3), row => Assert.Equal(349.5, row.To - row.From, 6));
        Assert.Equal(100, rows[3].To - rows[3].From, 6);
    }

    [Fact]
    public void A_last_row_nearly_full_is_filled_and_a_bar_wider_than_the_sheet_is_left()
    {
        Assert.Equal(new[] { (0, 3, 49.5), (3, 6, 49.5) }, ScoreRows.Slack(Bars(6), 350));
        Assert.Empty(ScoreRows.Slack(new double[] { 0, 1000 }, 350));
    }

    [Fact]
    public void The_page_is_turned_a_bar_early_but_not_the_last_one()
    {
        var rows = new ScoreRows(Bars(), 350, 2);
        Assert.Equal(0, rows.PageRowAt(310));    // second row, its first bar
        Assert.Equal(0, rows.PageRowAt(499));
        Assert.Equal(2, rows.PageRowAt(500));    // the last bar of the page: the next page is shown
        Assert.Equal(2, rows.PageRowAt(990));    // the last page stays
    }

    [Fact]
    public void Climbing_rows_keep_the_row_played_on_top_and_the_last_page_full()
    {
        var rows = new ScoreRows(Bars(), 350, 2);
        Assert.Equal(0, rows.ClimbRowAt(100));
        Assert.Equal(1, rows.ClimbRowAt(400));
        Assert.Equal(2, rows.ClimbRowAt(950));   // 4 rows, 2 shown: never past row 2
    }

    [Fact]
    public void A_bar_wider_than_the_sheet_is_cut_where_the_row_ends()
    {
        var rows = new ScoreRows([0, 1000], 400, 1);   // a chant: one bar as long as the piece
        Assert.Equal(3, rows.Rows.Count);
        Assert.Equal(400, rows.Rows[1].From);
        Assert.Equal(1000, rows.Rows[2].To);
    }

    [Fact]
    public void Half_a_page_at_a_time_the_upper_half_shows_the_next_page_while_the_lower_one_is_played()
    {
        var rows = new ScoreRows(Bars(24), 350, 4);        // 8 rows of 3 bars, 4 a page
        Assert.Equal((0, 0), rows.HalfPageAt(100));        // row 0: the page as it is
        Assert.Equal((0, 0), rows.HalfPageAt(400));        // row 1
        Assert.Equal((0, 2), rows.HalfPageAt(700));        // row 2: the two rows on top are the next page's
        Assert.Equal((4, 0), rows.HalfPageAt(1300));       // next page: its top was there already
        Assert.Equal((4, 0), rows.HalfPageAt(2300));       // the last page has nothing after it
    }

    private static (int, int) Sides(ScoreRows.Spread s) => (s.Left, s.Right);

    [Fact]
    public void A_book_played_through_shows_the_next_page_early_and_never_changes_the_page_played()
    {
        var rows = new ScoreRows(Bars(30), 350, 2);        // 10 rows of 3 bars, 2 a page: 5 pages of 600
        var shown = ScoreRows.Spread.None;
        for (double x = 0; x < 3000; x += 5)
        {
            var before = shown;
            shown = rows.BookAt(x, shown);
            int page = (int)(x / 600);
            double inPage = x - page * 600;
            Assert.Equal(page, shown.Played);
            Assert.Equal(page, page % 2 == 0 ? shown.Left : shown.Right);
            if (before.Played >= 0 && before.Played != page) Assert.Equal(before.Other, page);   // it was there before it was reached
            // The page finished stays for the first bar of the new one, then the next page; the last page keeps the one before
            Assert.Equal(page == 4 || page > 0 && inPage < 100 ? page - 1 : page + 1, shown.Other);
        }
        Assert.Equal((4, 3), Sides(shown));                // odd pages: nothing after the last, the one before is not «next»
        Assert.False(shown.OtherIsNext);
    }

    [Fact]
    public void A_small_step_back_does_not_change_the_pages_of_a_book()
    {
        var rows = new ScoreRows(Bars(30), 350, 2);
        var shown = rows.BookAt(500, ScoreRows.Spread.None);
        foreach (double x in new double[] { 595, 605, 590, 610, 598, 640, 599, 699 })   // round the edge of pages 0 and 1
            Assert.Equal((0, 1), Sides(shown = rows.BookAt(x, shown)));
        foreach (double x in new double[] { 700, 690, 705, 602, 1100 })                  // round the place where page 2 comes
            Assert.Equal((2, 1), Sides(shown = rows.BookAt(x, shown)));
    }

    [Fact]
    public void A_jump_or_a_turn_by_hand_shows_the_page_played_and_the_next()
    {
        var rows = new ScoreRows(Bars(30), 350, 2);
        Assert.Equal((2, 1), Sides(rows.BookAt(650, ScoreRows.Spread.None)));            // put at the start of page 1 by hand
        Assert.Equal((2, 3), Sides(rows.BookAt(1200, ScoreRows.Spread.None)));
        Assert.Equal((0, 1), Sides(rows.BookAt(10, new ScoreRows.Spread(4, 3))));        // the piece begins again
        Assert.Equal((2, 1), Sides(rows.BookAt(620, new ScoreRows.Spread(3, 4))));       // back two pages: the next one, 2, on the left
        Assert.Equal((2, 3), Sides(rows.BookAt(1790, new ScoreRows.Spread(3, 4))));      // back one page, past the edge
        Assert.Equal((4, 3), Sides(rows.BookAt(1810, new ScoreRows.Spread(0, 1))));      // ahead, a stanza skipped
    }

    [Fact]
    public void A_book_of_one_page_two_pages_or_one_long_bar()
    {
        Assert.Equal((0, -1), Sides(new ScoreRows(Bars(4), 350, 2).BookAt(390, ScoreRows.Spread.None)));
        var two = new ScoreRows(Bars(10), 350, 2);
        Assert.Equal((0, 1), Sides(two.BookAt(0, ScoreRows.Spread.None)));
        Assert.Equal((0, 1), Sides(two.BookAt(990, new ScoreRows.Spread(0, 1))));
        // A chant cut where the rows end, one row a page: the page finished goes half way through the new one
        var chant = new ScoreRows([0, 1200], 400, 1);
        Assert.Equal((0, 1), Sides(chant.BookAt(599, new ScoreRows.Spread(0, 1))));
        Assert.Equal((2, 1), Sides(chant.BookAt(600, new ScoreRows.Spread(1, 0))));
        // A row that is one bar only, too: never later than half of it
        Assert.Equal((2, 1), Sides(new ScoreRows(Bars(6, 300), 350, 1).BookAt(450, new ScoreRows.Spread(1, 0))));
    }

    [Fact]
    public void Margins_grow_only_for_the_ink_cut_at_an_edge()
    {
        // A drawing 300 tall, staff space 10: first staff at 32, the music ends at 260
        var usual = SheetMargins.Usual;
        Assert.Equal(usual, usual.For(0, 300, 32, 260, 300, 10));        // all inside, right up to the edges
        var high = usual.For(-25, 280, 32, 260, 300, 10);                // a note 5.7 spaces over the first staff
        Assert.Equal(6.1, high.Top, 6);
        Assert.Equal(usual.Bottom, high.Bottom);
        var low = usual.For(5, 330, 32, 260, 300, 10);
        Assert.Equal((usual.Top, 7.4), (low.Top, Math.Round(low.Bottom, 6)));
    }
}
