using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

public class ConsoleLayoutTests
{
    private static bool Overlap(LayoutRect a, LayoutRect b) =>
        a.X < b.X + b.Width - 1e-6 && b.X < a.X + a.Width - 1e-6 && a.Y < b.Y + b.Height - 1e-6 && b.Y < a.Y + a.Height - 1e-6;

    private static bool Inside(LayoutRect inner, LayoutRect outer) =>
        inner.X >= outer.X - 1e-6 && inner.Y >= outer.Y - 1e-6
        && inner.X + inner.Width <= outer.X + outer.Width + 1e-6 && inner.Y + inner.Height <= outer.Y + outer.Height + 1e-6;

    // A four-manual organ like NEOCLASSIC: pedal 15, RP 12, HW 15, OB 14 stops, 6 shared switches
    private static ConsoleGeometry FourManuals(bool keyboards = true) =>
        ConsoleLayout.Arrange(1920, 1000, [15, 12, 15, 14, 6], [32, 32, 32], [3, 2, 1], (0, 19), 2, keyboards, 1.0, StopOrientation.Horizontal);

    [Fact]
    public void Stops_go_on_the_jambs_and_keyboards_in_the_centre()
    {
        var g = FourManuals();
        Assert.Equal(62, g.Groups.Sum(x => x.Pieces.Count));
        foreach (var piece in g.Groups.SelectMany(x => x.Pieces))
        {
            Assert.True(Inside(piece, g.LeftJamb!.Value) || Inside(piece, g.RightJamb!.Value), $"{piece} off the jambs");
            Assert.False(Overlap(piece, g.Centre!.Value));
        }
        foreach (var m in g.Manuals)
        {
            Assert.True(Inside(m.Keys, g.Centre!.Value));
            Assert.True(Inside(m.Slip, g.Centre!.Value));
        }
        Assert.True(Inside(g.Pedal!.Area, g.Centre!.Value));
    }

    // 13 Nov 2026, user: the manuals in perspective «come sono nel 3d, attaccate», for 2, 3, 4... keyboards
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Stacked_manuals_touch_and_carry_their_slip_on_the_case_front(int count)
    {
        var stack = new ManualStack(3.1, 2.6, 0.4);
        var g = ConsoleLayout.Arrange(1920, 1000, [15, 12, 15, 14, 6], Enumerable.Repeat(36, count).ToList(),
            Enumerable.Range(1, count).Reverse().ToList(), (0, 19), 2, true, 1.0, StopOrientation.Horizontal, stack: stack);
        Assert.Equal(count, g.Manuals.Count);
        for (int i = 0; i < count; i++)
        {
            var m = g.Manuals[i];
            Assert.Equal((i == 0 ? stack.TopDepth : stack.Depth) * m.Unit, m.Keys.Height, 6);
            Assert.Equal(m.Keys.Y + m.Keys.Height, m.Slip.Y + m.Slip.Height, 6);
            Assert.True(Inside(m.Slip, m.Keys));
            if (i > 0) Assert.Equal(g.Manuals[i - 1].Keys.Y + g.Manuals[i - 1].Keys.Height, m.Keys.Y, 6);
        }
        Assert.True(g.Manuals[^1].Keys.Y + g.Manuals[^1].Keys.Height <= g.Pedal!.Area.Y + 1e-6);
    }

    [Fact]
    public void Keyboards_are_stacked_top_first_with_the_pedal_below_them()
    {
        var g = FourManuals();
        Assert.Equal([3, 2, 1], g.Manuals.Select(m => m.Manual));
        for (int i = 1; i < g.Manuals.Count; i++)
            Assert.True(g.Manuals[i].Keys.Y >= g.Manuals[i - 1].Slip.Y + g.Manuals[i - 1].Slip.Height - 1e-6);
        var lowest = g.Manuals[^1];
        Assert.True(g.Pedal!.Area.Y >= lowest.Slip.Y + lowest.Slip.Height - 1e-6);
        Assert.True(g.Shoes!.Value.Y >= lowest.Slip.Y + lowest.Slip.Height - 1e-6);
    }

    [Fact]
    public void Keys_keep_real_proportions()
    {
        var m = FourManuals().Manuals[0];
        Assert.Equal(ConsoleLayout.KeyDepth, m.Keys.Height / m.Unit, 6);
        Assert.Equal(32, m.Keys.Width / m.Unit, 6);
    }

    // Four manuals and the pedal (a big organ): the keyboards shrink with the window, keep their proportions
    // and the pedalboard stays below them, never overlapping
    [Theory]
    [InlineData(1920, 1000)]
    [InlineData(1366, 700)]
    [InlineData(1100, 560)]
    [InlineData(1920, 500)]
    public void Four_manuals_and_the_pedal_fit_in_any_window(double width, double height)
    {
        var g = ConsoleLayout.Arrange(width, height, [15, 12, 15, 14, 6], [61, 61, 61, 61], [4, 3, 2, 1], (0, 32), 2, true, 1.0, StopOrientation.Horizontal);
        Assert.Equal(4, g.Manuals.Count);
        foreach (var m in g.Manuals)
        {
            Assert.True(Inside(m.Keys, g.Centre!.Value), $"keys {m.Keys} out of the centre at {width}x{height}");
            Assert.True(Inside(m.Slip, g.Centre!.Value));
            Assert.Equal(ConsoleLayout.KeyDepth, m.Keys.Height / m.Unit, 6);   // shrunk, not squashed
        }
        for (int i = 1; i < g.Manuals.Count; i++)
            Assert.False(Overlap(g.Manuals[i - 1].Keys, g.Manuals[i].Keys));
        var lowest = g.Manuals[^1];
        Assert.True(g.Pedal!.Area.Y >= lowest.Slip.Y + lowest.Slip.Height - 1e-6, $"pedal overlaps the keyboards at {width}x{height}");
        Assert.True(Inside(g.Pedal.Area, g.Centre!.Value));
    }

    [Fact]
    public void Divisions_stay_whole_and_the_jambs_even()
    {
        Assert.Equal(2, ConsoleLayout.Split([15, 12, 15, 14, 6]));   // 27 left, 35 right
        Assert.Equal(1, ConsoleLayout.Split([10, 10]));
    }

    [Fact]
    public void The_organs_own_sides_give_way_when_they_shrink_the_stops()
    {
        var left = new LayoutRect(0, 0, 500, 900);
        var right = new LayoutRect(1400, 0, 500, 900);
        // only the pedal on the left, every manual on the right (8 Dec 2026): the jambs are evened out instead
        var lopsided = ConsoleLayout.Jambs([8, 16, 16, 14], left, right, 1, 1.0, StopOrientation.Vertical, 0.6, null, 500);
        var even = ConsoleLayout.Jambs([8, 16, 16, 14], left, right, null, 1.0, StopOrientation.Vertical, 0.6, null, 500);
        Assert.Equal(even.Select(g => g.Area), lopsided.Select(g => g.Area));
        // a panel split that costs nothing is kept: 10 + 10 against 10 + 10
        var kept = ConsoleLayout.Jambs([5, 5, 10], left, right, 2, 1.0, StopOrientation.Vertical, 0.6, null, 500);
        Assert.True(kept[1].Area.X < 700 && kept[2].Area.X > 700);
    }

    [Fact]
    public void Without_keyboards_the_stops_take_the_whole_window()
    {
        var g = FourManuals(keyboards: false);
        Assert.Null(g.Centre);
        Assert.Empty(g.Manuals);
        Assert.Equal(62, g.Groups.Sum(x => x.Pieces.Count));
    }

    [Fact]
    public void Many_manuals_shrink_to_fit_the_height()
    {
        var g = ConsoleLayout.Arrange(1600, 700, [10, 10, 10, 10, 10, 10], [30, 30, 30, 30, 30], [5, 4, 3, 2, 1], (0, 19), 3, true, 1.0, StopOrientation.Vertical);
        var last = g.Manuals[^1];
        Assert.True(last.Slip.Y + last.Slip.Height <= g.Pedal!.Area.Y + 1e-6);
    }

    [Theory]
    [InlineData(StopOrientation.Vertical)]
    [InlineData(StopOrientation.Horizontal)]
    public void Both_jambs_use_one_stop_size_and_it_is_capped(StopOrientation orientation)
    {
        // Lopsided: a big left jamb and a nearly empty right one, then a tiny organ
        foreach (int[] counts in new[] { new[] { 30, 4 }, new[] { 3, 2 } })
        {
            var g = ConsoleLayout.Arrange(1920, 1000, counts, [30, 30], [2, 1], (0, 19), 2, true, 1.5, orientation);
            var sizes = g.Groups.SelectMany(x => x.Pieces).Select(p => (Math.Round(p.Width, 3), Math.Round(p.Height, 3))).Distinct().ToList();
            Assert.Single(sizes);
            Assert.True(g.Groups.SelectMany(x => x.Pieces).All(p => Math.Min(p.Width, p.Height) <= 1000 * ConsoleLayout.MaxPieceShare + 1e-6 || Math.Max(p.Width, p.Height) <= 1000 * ConsoleLayout.MaxPieceShare * 1.5 + 1e-6));
        }
    }
}
