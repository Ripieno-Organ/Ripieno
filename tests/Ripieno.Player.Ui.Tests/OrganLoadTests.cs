using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The per-organ loading choices (29 Oct 2026): where new organs start from, and what an old settings file becomes.</summary>
public class OrganLoadTests
{
    [Fact]
    public void A_new_organ_starts_from_the_last_choices_but_is_not_chosen_yet()
    {
        var settings = new PlayerSettings { LastLoad = new OrganLoad { SampleBits = 16, WholeOrganCache = true, Microphones = new() { ["A"] = MicMode.Real } } };
        var load = settings.LoadFor("x.organ");
        Assert.False(load.Chosen);
        Assert.Equal(16, load.SampleBits);
        Assert.True(load.WholeOrganCache);
        Assert.Null(load.Microphones);
        Assert.Same(load, settings.LoadFor("X.ORGAN"));
    }

    [Fact]
    public void Keeping_the_choices_marks_them_chosen_and_makes_them_the_start_for_the_next_organ()
    {
        var settings = new PlayerSettings();
        var chosen = new OrganLoad { SampleBits = 16, LoadStereoAsMono = true, Microphones = new() { ["A"] = MicMode.Off } };
        settings.KeepLoad("x.organ", chosen);
        Assert.True(settings.LoadFor("x.organ").Chosen);
        Assert.True(settings.LastLoad!.LoadStereoAsMono);
        Assert.Null(settings.LastLoad.Microphones);
        var next = settings.LoadFor("y.organ");
        Assert.Equal(16, next.SampleBits);
        Assert.False(next.Chosen);
    }

    [Fact]
    public void An_old_settings_file_keeps_its_global_choices_and_its_microphones_per_organ()
    {
        var settings = new PlayerSettings { SampleBits = 16, CompressionKbps = 128, WholeOrganCache = true };
        settings.RecentOrgans.Add(new RecentOrgan { Path = "old.organ", Name = "Old" });
        settings.AudioFor("mics.organ").Microphones = new() { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Simulated };
        settings.Migrate();

        Assert.Equal(16, settings.LastLoad!.SampleBits);
        var old = settings.LoadFor("old.organ");
        Assert.True(old.Chosen);
        Assert.Equal(128, old.CompressionKbps);
        Assert.True(old.WholeOrganCache);
        var mics = settings.LoadFor("mics.organ");
        Assert.True(mics.Chosen);
        Assert.Equal(MicMode.Simulated, mics.Microphones!["DIFF"]);
        Assert.Null(settings.AudioFor("mics.organ").Microphones);
        Assert.False(settings.LoadFor("new.organ").Chosen);
    }

    [Fact]
    public void Migrating_twice_changes_nothing()
    {
        var settings = new PlayerSettings();
        settings.KeepLoad("x.organ", new OrganLoad { SampleBits = 16 });
        settings.Migrate();
        Assert.Equal(16, settings.LoadFor("x.organ").SampleBits);
        Assert.True(settings.LoadFor("x.organ").Chosen);
    }

    [Fact]
    public void Forgetting_an_organ_drops_its_loading_choices()
    {
        var settings = new PlayerSettings();
        settings.KeepLoad("x.organ", new OrganLoad());
        LibraryPrefs.ForgetOrganSettings(settings, "x.organ");
        Assert.False(settings.OrganLoads.ContainsKey("x.organ"));
    }

    [Fact]
    public void The_cost_follows_the_choices()
    {
        var load = new OrganLoad { SampleBits = 16, SampleCompression = CompressionMode.On, CompressionKbps = 0 };
        Assert.False(load.Cost.FullResolution);
        Assert.Equal(0.5, load.Cost.TailFactor);
        Assert.Equal(2, load.Cost.BytesPerSample(3));
    }
}
