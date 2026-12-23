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
}
