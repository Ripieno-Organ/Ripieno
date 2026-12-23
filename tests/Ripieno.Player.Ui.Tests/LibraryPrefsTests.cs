using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

public class LibraryPrefsTests
{
    private sealed record Organ(string Path, string Name, DateTime? Used, DateTime File);

    private static readonly DateTime D = new(2026, 10, 1);

    private static readonly Organ[] Organs =
    [
        new("c.organ", "Cracovia", D.AddDays(5), D),
        new("a.organ", "Aosta", null, D.AddDays(9)),
        new("b.organ", "Bologna", D.AddDays(7), D),
        new("z.organ", "Zara", null, D.AddDays(2)),
    ];

    private static string[] Order(LibrarySort sort, params string[] manual) =>
        LibraryPrefs.Order(Organs, o => o.Path, o => o.Name, o => o.Used, o => o.File, sort, manual).Select(o => o.Path).ToArray();

    [Fact]
    public void Current_puts_used_organs_first_latest_on_top_then_by_name() =>
        Assert.Equal(["b.organ", "c.organ", "a.organ", "z.organ"], Order(LibrarySort.Current));

    [Fact]
    public void Recent_sorts_unused_organs_by_the_date_of_their_file() =>
        Assert.Equal(["b.organ", "c.organ", "a.organ", "z.organ"], Order(LibrarySort.Recent));

    [Fact]
    public void Manual_keeps_the_dragged_order_and_puts_new_organs_last() =>
        Assert.Equal(["z.organ", "c.organ", "b.organ", "a.organ"], Order(LibrarySort.Manual, "z.organ", "c.organ", "b.organ"));

    [Fact]
    public void Hiding_an_organ_removes_it_from_the_manual_order_and_loading_brings_it_back()
    {
        var prefs = new LibraryPrefs { ManualOrder = ["a.organ", "b.organ"] };
        prefs.Hide("A.ORGAN");
        Assert.True(prefs.IsHidden("a.organ"));
        Assert.Equal(["b.organ"], prefs.ManualOrder);
        prefs.Unhide("a.organ");
        Assert.False(prefs.IsHidden("a.organ"));
    }

    [Fact]
    public void Forgetting_an_organ_clears_its_settings_and_leaves_the_others()
    {
        var settings = new PlayerSettings();
        settings.RecentOrgans.Add(new RecentOrgan { Path = "x.organ", Name = "X" });
        settings.RecentOrgans.Add(new RecentOrgan { Path = "y.organ", Name = "Y" });
        settings.ManualMidi["x.organ"] = [];
        settings.ManualMidi["y.organ"] = [];
        settings.StartupOrgan = "x.organ";
        LibraryPrefs.ForgetOrganSettings(settings, "x.organ");
        Assert.Single(settings.RecentOrgans);
        Assert.False(settings.ManualMidi.ContainsKey("x.organ"));
        Assert.True(settings.ManualMidi.ContainsKey("y.organ"));
        Assert.Null(settings.StartupOrgan);
    }
}
