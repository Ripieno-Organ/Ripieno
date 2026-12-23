using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>Impostazioni organo › «Schermi», shared by the WPF and the Avalonia tab (19 Nov 2026).</summary>
public class ScreenChoicesTests
{
    private static readonly List<ScreenChoices.ViewOption> Own = [new("panel:0", "Consolle"), new("go:0", "Console originale"), new("go:1", "Pedaliera")];

    [Fact]
    public void A_choice_keeps_its_own_theme_and_nothing_has_no_theme()
    {
        Assert.Equal("console|Legno chiaro", ScreenChoices.Join("console", "Legno chiaro"));
        Assert.Equal("console", ScreenChoices.Join("console", ""));
        Assert.Equal(ScreenChoices.Nothing, ScreenChoices.Join(ScreenChoices.Nothing, "Legno chiaro"));
        Assert.Equal(("console", "Legno chiaro"), ScreenChoices.Split("console|Legno chiaro"));
        Assert.Equal(("keys", (string?)null), ScreenChoices.Split("keys"));
    }

    [Fact]
    public void Applying_keeps_only_the_screens_that_show_something()
    {
        var applied = ScreenChoices.Applied(new Dictionary<string, string> { [@"\\.\DISPLAY2"] = "keys", [@"\\.\DISPLAY3"] = ScreenChoices.Nothing });
        Assert.Equal("keys", Assert.Single(applied).Value);
        Assert.True(applied.ContainsKey(@"\\.\display2"));
    }

    [Fact]
    public void Free_windows_offer_the_views_of_the_look_in_use_and_the_score_always()
    {
        var all = new List<ScreenChoices.ViewOption> { new("panel:0", "P"), new("go", "G"), new("console", "C"), new("keys", "K"), new(ScreenChoices.ScoreKey, "S") };
        Assert.Equal(["panel:0", "go", ScreenChoices.ScoreKey], ScreenChoices.FreeOptions(all, themed: false).Select(o => o.Key));
        Assert.Equal(["console", "keys", ScreenChoices.ScoreKey], ScreenChoices.FreeOptions(all, themed: true).Select(o => o.Key));
    }

    [Fact]
    public void The_main_console_is_the_chosen_one_else_the_last_tab_else_GrandOrgues()
    {
        var view = new OrganView();
        Assert.Equal("go:0", ScreenChoices.MainConsoleKey(view, Own));
        view.Tab = "Pedaliera";
        Assert.Equal("go:1", ScreenChoices.MainConsoleKey(view, Own));
        view.MainConsole = "panel:0";
        Assert.Equal("panel:0", ScreenChoices.MainConsoleKey(view, Own));
        Assert.Equal(ScreenChoices.ThemedKey, ScreenChoices.MainConsoleKey(new OrganView(), []));
    }

    [Fact]
    public void Choosing_the_main_screen_switches_between_own_and_themed_console()
    {
        var view = new OrganView();
        ScreenChoices.ChooseMain(view, Own, ScreenChoices.ThemedKey);
        Assert.Equal(ScreenChoices.ThemedKey, ScreenChoices.MainScreenKey(view, Own));
        ScreenChoices.ChooseMain(view, Own, "go:1");
        Assert.False(view.Themed);
        Assert.Equal("go:1", ScreenChoices.MainScreenKey(view, Own));
        // a key the organ has not got changes nothing
        ScreenChoices.ChooseMain(view, Own, "go:7");
        Assert.Equal("go:1", view.MainConsole);
        Assert.Equal(["panel:0", "go:0", "go:1", ScreenChoices.ThemedKey], ScreenChoices.MainOptions(Own).Select(o => o.Key));
    }

    [Fact]
    public void Panel_keys_name_their_panel()
    {
        Assert.Equal(2, ScreenChoices.PanelOf("panel:2"));
        Assert.Equal(1, ScreenChoices.PanelOf("go:1"));
        Assert.Equal(0, ScreenChoices.PanelOf("go"));
        Assert.Null(ScreenChoices.PanelOf("console"));
        Assert.True(ScreenChoices.IsOwnConsole("go:3") && !ScreenChoices.IsOwnConsole("stops"));
    }

    [Fact]
    public void The_map_keeps_the_screens_in_place_and_inside_it()
    {
        var left = new MonitorInfo(@"\\.\DISPLAY1", new ScreenRect(0, 0, 1920, 1080), true);
        var right = new MonitorInfo(@"\\.\DISPLAY2", new ScreenRect(1920, 0, 1920, 1080), false);
        var map = ScreenChoices.Map([left, right], 400, 170);
        Assert.Equal(2, map.Count);
        Assert.True(map[1].X > map[0].X + map[0].Width);
        Assert.All(map, p => Assert.True(p.X + p.Width <= 400 && p.Y + p.Height <= 170));
        Assert.Empty(ScreenChoices.Map([left], 10, 170));
        Assert.Equal(2, right.Number);
        Assert.Equal("Ripieno", ScreenChoices.MapLabel([], "keys", main: true));
    }
}
