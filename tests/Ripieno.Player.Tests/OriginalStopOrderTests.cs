using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

public class OriginalStopOrderTests
{
    private static PixelRect? At(int x, int y) => new PixelRect(x, y, 60, 60);

    [Fact]
    public void Stops_listed_zig_zag_are_read_column_by_column()
    {
        // The ODF lists a division left, right, left, right... (NEOCLASSIC Hauptwerk); the panel has two columns
        var places = new[] { At(100, 0), At(190, 40), At(102, 80), At(188, 120), At(99, 160) };

        var lines = OriginalStopOrder.Lines(places, byColumns: true);

        Assert.Equal([0, 2, 4, 1, 3], lines.Order);
        Assert.Equal([0, 0, 0, 1, 1], lines.Lines);
    }

    [Fact]
    public void A_horizontal_layout_reads_the_rows()
    {
        var places = new[] { At(100, 0), At(190, 2), At(100, 90), At(190, 88) };

        var lines = OriginalStopOrder.Lines(places, byColumns: false);

        Assert.Equal([0, 1, 2, 3], lines.Order);
        Assert.Equal([0, 0, 1, 1], lines.Lines);
    }

    [Fact]
    public void Stops_the_panel_does_not_show_keep_their_order_at_the_end_without_lines()
    {
        var places = new[] { null, At(190, 0), At(100, 0) };

        var lines = OriginalStopOrder.Lines(places, byColumns: true);

        Assert.Equal([2, 1, 0], lines.Order);
        Assert.Null(lines.Lines);
    }

    [Fact]
    public void Divisions_go_on_the_side_of_the_panel_they_are_on()
    {
        // Listed pedal, positive, great, swell; on the panel positive and great left, swell and pedal right
        var pedal = new[] { At(1700, 0) };
        var positive = new[] { At(100, 0) };
        var great = new[] { At(400, 0) };
        var swell = new[] { At(1300, 0) };
        var general = new PixelRect?[] { null };

        var sides = OriginalStopOrder.Sides([pedal, positive, great, swell, general], 2000);

        Assert.NotNull(sides);
        Assert.Equal([1, 2, 3, 0, 4], sides.Value.Order);
        Assert.Equal(2, sides.Value.LeftCount);
    }

    [Fact]
    public void Jambs_far_apart_in_size_are_evened_out_keeping_the_order()
    {
        // GrandOrgue's own console (Pibrac): the pedal's 2 stops left of the middle, the manuals' 18 right of it
        var pedal = new[] { At(300, 0), At(300, 80) };
        var great = Enumerable.Range(0, 11).Select(i => At(1200 + 100 * (i % 2), i * 80)).ToArray();
        var swell = Enumerable.Range(0, 7).Select(i => At(1500, i * 80)).ToArray();

        var sides = OriginalStopOrder.Sides([pedal, great, swell], 2000);

        Assert.NotNull(sides);
        Assert.Equal([0, 1, 2], sides.Value.Order);
        Assert.Equal(2, sides.Value.LeftCount);
    }

    [Fact]
    public void A_panel_with_every_stop_on_one_side_does_not_decide_the_jambs()
    {
        Assert.Null(OriginalStopOrder.Sides([[At(100, 0)], [At(300, 0)]], 2000));
    }

    [Fact]
    public void The_theme_keeps_the_columns_of_the_panel_when_they_fit()
    {
        // 3 + 4 stops: spread evenly they would be 4 + 3; the panel's columns stay 3 + 4
        var layout = ThemeLayout.Arrange([7], 400, 1000, 1, StopOrientation.Vertical, lines: [[0, 0, 0, 1, 1, 1, 1]]);

        var pieces = layout[0].Pieces;
        Assert.Equal(pieces[0].X, pieces[2].X);
        Assert.True(pieces[3].X > pieces[2].X);
        Assert.Equal(pieces[0].Y, pieces[3].Y);
        Assert.Equal(pieces[3].X, pieces[6].X);
    }
}
