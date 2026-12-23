using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// «Campioni caricati su richiesta» is off until the user lights it, organ by organ (14 Dec 2026; it was on by default
/// from 16 Nov to 13 Dec 2026). The organs already set up keep what they have.
/// </summary>
public class OnDemandDefaultTests
{
    [Fact]
    public void An_organ_never_seen_loads_its_samples_whole()
    {
        Assert.False(new PlayerSettings().LoadFor("new.organ").OnDemand);
    }

    [Fact]
    public void An_organ_never_seen_does_not_take_it_from_the_last_one_loaded()
    {
        var settings = new PlayerSettings();
        settings.KeepLoad("old.organ", new OrganLoad { OnDemand = true, SampleBits = 16 });

        var load = settings.LoadFor("new.organ");

        Assert.False(load.OnDemand);
        Assert.Equal(16, load.SampleBits);   // the other choices still start from the last ones
    }

    [Fact]
    public void Organs_already_set_up_keep_their_choice_through_a_start_of_the_program()
    {
        // As read from a settings file with no mark of the old default
        var settings = new PlayerSettings { LastLoad = new OrganLoad { OnDemand = false } };
        settings.OrganLoads["off.organ"] = new OrganLoad { OnDemand = false, Chosen = true };
        settings.OrganLoads["on.organ"] = new OrganLoad { OnDemand = true, Chosen = true };

        settings.Migrate();

        Assert.False(settings.OrganLoads["off.organ"].OnDemand);
        Assert.True(settings.OrganLoads["on.organ"].OnDemand);
        Assert.True(settings.OnDemandOnByDefault);
    }
}
