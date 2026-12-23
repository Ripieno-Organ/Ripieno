using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

/// <summary>
/// The pieces GoPanelView needs besides the layout: which organs go to GrandOrgue's built-in
/// console, and GrandOrgue's way of breaking the captions (GODC::WrapText).
/// </summary>
public class GoBuiltInConsoleTests
{
    // A monospaced "font": 5 pixels a character, spaces included
    private static double Measure(string s) => s.Length * 5;

    [Fact]
    public void Text_breaks_between_words_at_the_break_width()
    {
        // " Sous-basse" is 11 chars = 55 px: fits in 60; adding " 16'" makes 75 px, too wide
        Assert.Equal("Sous-basse\n16'", GoTextWrap.Wrap("Sous-basse 16'", 60, Measure));
        Assert.Equal("Sous-basse 16'", GoTextWrap.Wrap("Sous-basse 16'", 80, Measure));
    }

    [Fact]
    public void A_single_letter_stays_with_the_next_word()
    {
        // GrandOrgue never breaks after a one-letter word: "a Flute" is one piece
        Assert.Equal("Bourdon\na Flute", GoTextWrap.Wrap("Bourdon a Flute", 40, Measure));
    }

    [Fact]
    public void A_word_wider_than_the_limit_stays_whole_and_extra_spaces_collapse()
    {
        Assert.Equal("Contrebombarde\n32'", GoTextWrap.Wrap("Contrebombarde   32'", 20, Measure));
        Assert.Equal("", GoTextWrap.Wrap("", 50, Measure));
    }

    [Fact]
    public void Line_height_follows_GrandOrgue_font_scale()
    {
        // initFont: a 39 point font is 62 pixels high
        Assert.Equal(62, GoTextWrap.LineHeight(39), 6);
        Assert.Equal(10 * 62.0 / 39, GoTextWrap.LineHeight(10), 6);
    }

    [Fact]
    public void Organ_without_panels_or_elements_needs_the_built_in_console()
    {
        Assert.True(GoBuiltInConsole.IsNeeded(new GoOrgan()));
        var organ = new GoOrgan();
        organ.Panels.Add(new GoPanel());
        Assert.True(GoBuiltInConsole.IsNeeded(organ));
    }

    [Fact]
    public void Grid_placed_elements_need_it_positioned_ones_do_not()
    {
        // GrandOrgue's demo: most elements by DispDrawstopRow/Col, a couple (Set, GC) by PositionX/Y
        var demo = OrganWith((0, 0), (0, 0), (0, 0), (335, 510));
        Assert.True(GoBuiltInConsole.IsNeeded(demo));

        // A pre-drawn console: everything at its pixel, one element on purpose at the corner
        var drawn = OrganWith((0, 0), (120, 40), (200, 40), (280, 40));
        Assert.False(GoBuiltInConsole.IsNeeded(drawn));
    }

    private static GoOrgan OrganWith(params (int X, int Y)[] positions)
    {
        var organ = new GoOrgan();
        var panel = new GoPanel();
        foreach (var (x, y) in positions)
            panel.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Stop, PositionX = x, PositionY = y });
        organ.Panels.Add(panel);
        return organ;
    }
}
