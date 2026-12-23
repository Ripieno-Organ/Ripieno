using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

public class ThemeLayoutTests
{
    private static IEnumerable<LayoutRect> All(IReadOnlyList<GroupLayout> layout) => layout.SelectMany(g => g.Pieces);

    private static void AssertFitsWithoutOverlap(IReadOnlyList<GroupLayout> layout, double width, double height)
    {
        var pieces = All(layout).ToList();
        foreach (var p in pieces)
        {
            Assert.InRange(p.X, -1e-6, width - p.Width + 1e-6);
            Assert.InRange(p.Y, -1e-6, height - p.Height + 1e-6);
        }
        for (int i = 0; i < pieces.Count; i++)
            for (int j = i + 1; j < pieces.Count; j++)
            {
                var a = pieces[i];
                var b = pieces[j];
                bool overlap = a.X < b.X + b.Width - 1e-6 && b.X < a.X + a.Width - 1e-6 && a.Y < b.Y + b.Height - 1e-6 && b.Y < a.Y + a.Height - 1e-6;
                Assert.False(overlap, $"pieces {i} and {j} overlap");
            }
    }

    [Theory]
    [InlineData(StopOrientation.Vertical)]
    [InlineData(StopOrientation.Horizontal)]
    public void Every_stop_is_placed_on_screen_with_the_theme_proportions(StopOrientation orientation)
    {
        int[] counts = [7, 12, 9];   // pedal, great, swell
        var layout = ThemeLayout.Arrange(counts, 1920, 1000, 2.2, orientation);

        Assert.Equal(28, All(layout).Count());
        Assert.All(All(layout), p => Assert.Equal(2.2, p.Width / p.Height, 6));
        Assert.Single(All(layout).Select(p => Math.Round(p.Height, 6)).Distinct());   // one size for all
        AssertFitsWithoutOverlap(layout, 1920, 1000);
    }

    [Fact]
    public void Fewer_stops_get_bigger_pieces()
    {
        double Size(int[] counts) => All(ThemeLayout.Arrange(counts, 1920, 1000, 2.2, StopOrientation.Vertical)).First().Height;

        Assert.True(Size([4, 6]) > Size([16, 24, 18]));
    }

    [Fact]
    public void Divisions_keep_their_own_columns_in_order()
    {
        var layout = ThemeLayout.Arrange([5, 5], 1600, 900, 2, StopOrientation.Vertical);

        Assert.Equal([0, 1], layout.Select(g => g.Group));
        double firstRight = layout[0].Pieces.Max(p => p.X + p.Width);
        Assert.True(layout[1].Pieces.Min(p => p.X) > firstRight);   // second division entirely to the right
    }

    [Fact]
    public void Columns_of_a_division_are_filled_evenly()
    {
        // A tall narrow screen: one row is not enough for 7, the columns split 4 + 3 rather than 6 + 1
        var layout = ThemeLayout.Arrange([7], 500, 900, 2, StopOrientation.Vertical);
        var columns = layout[0].Pieces.GroupBy(p => Math.Round(p.X, 3)).Select(c => c.Count()).OrderDescending().ToList();

        Assert.True(columns.Max() - columns.Min() <= 1, string.Join(",", columns));
    }

    [Fact]
    public void Empty_divisions_take_no_room()
    {
        var layout = ThemeLayout.Arrange([0, 6, 0], 1000, 600, 2, StopOrientation.Vertical);

        Assert.Equal([1], layout.Select(g => g.Group));
        Assert.Empty(ThemeLayout.Arrange([], 1000, 600, 2, StopOrientation.Vertical));
    }

    [Theory]
    [InlineData(StopOrientation.Vertical)]
    [InlineData(StopOrientation.Horizontal)]
    public void Every_division_gets_a_title_band_right_above_its_stops(StopOrientation orientation)
    {
        int[] counts = [7, 12, 9];
        var layout = ThemeLayout.Arrange(counts, 1200, 900, 1.0, orientation, header: 0.4);

        AssertFitsWithoutOverlap(layout, 1200, 900);
        foreach (var g in layout)
        {
            var h = g.Header;
            double piece = g.Pieces[0].Height;
            Assert.Equal(0.4 * piece, h.Height, 6);
            Assert.Equal(g.Area.Y, h.Y + h.Height, 6);            // sits on top of the stops
            Assert.Equal(g.Area.X, h.X, 6);
            Assert.Equal(g.Area.Width, h.Width, 6);
            Assert.True(h.Y >= -1e-6);
            // no title band covers a piece of another division
            foreach (var other in layout.Where(o => o != g).SelectMany(o => o.Pieces))
                Assert.False(h.X < other.X + other.Width - 1e-6 && other.X < h.X + h.Width - 1e-6
                    && h.Y < other.Y + other.Height - 1e-6 && other.Y < h.Y + h.Height - 1e-6);
        }
    }

    [Fact]
    public void Without_titles_the_band_is_empty()
    {
        var layout = ThemeLayout.Arrange([5, 5], 1600, 900, 2, StopOrientation.Vertical);
        Assert.All(layout, g => Assert.Equal(0, g.Header.Height));
    }

    [Fact]
    public void Horizontal_divisions_are_stacked_with_the_first_at_the_bottom()
    {
        // Pedal (group 0) at the bottom, then the first manual, then the next one up
        var layout = ThemeLayout.Arrange([4, 4, 4], 900, 900, 2, StopOrientation.Horizontal);
        Assert.Equal([0, 1, 2], layout.Select(g => g.Group));
        Assert.True(layout[0].Area.Y > layout[1].Area.Y);
        Assert.True(layout[1].Area.Y > layout[2].Area.Y);
    }
}
