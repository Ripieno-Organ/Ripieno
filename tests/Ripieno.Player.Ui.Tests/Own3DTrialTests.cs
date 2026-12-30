using Ripieno.Player.Controls.Organ3D;

namespace Ripieno.Player.Ui.Tests;

/// <summary>What the trial of the graphics card chooses for the 3D organ drawn by Ripieno's own renderer.</summary>
public class Own3DTrialTests
{
    [Fact]
    public void A_slow_card_turns_the_organ_with_fewer_points()
    {
        Assert.Equal(1, Ripieno.Player.Controls.Organ3D.Rust3DView.MovingPart(1, 12));       // keeps up: whole
        Assert.Equal(0.65, Ripieno.Player.Controls.Organ3D.Rust3DView.MovingPart(1, 30));    // twice too slow
        Assert.Equal(0.5, Ripieno.Player.Controls.Organ3D.Rust3DView.MovingPart(0.65, 22));  // still slow: a step more
        Assert.Equal(0.5, Ripieno.Player.Controls.Organ3D.Rust3DView.MovingPart(0.5, 15));   // enough: it stays there
        Assert.Equal(0.4, Ripieno.Player.Controls.Organ3D.Rust3DView.MovingPart(1, 900));    // never under 0.4
    }

    [Fact]
    public void A_card_that_keeps_up_draws_everything()
    {
        var chosen = new Own3DTrial { FullMs = 9, NoContactMs = 5, LightMs = 4 }.Choice();
        Assert.True(chosen.ContactShadows && chosen.Shadows && chosen.Reflections && chosen.WoodRelief);
    }

    [Fact]
    public void A_card_slow_only_with_contact_shading_loses_that_alone()
    {
        var chosen = new Own3DTrial { FullMs = 28, NoContactMs = 12, LightMs = 8 }.Choice();
        Assert.False(chosen.ContactShadows);
        Assert.True(chosen.Shadows && chosen.Reflections && chosen.WoodRelief);
    }

    [Fact]
    public void A_weak_card_draws_the_organ_alone()
    {
        var chosen = new Own3DTrial { FullMs = 70, NoContactMs = 40, LightMs = 22 }.Choice();
        Assert.False(chosen.ContactShadows || chosen.Shadows || chosen.Reflections || chosen.WoodRelief);
    }

    [Fact]
    public void Exactly_at_the_limit_still_counts_as_keeping_up()
    {
        Assert.True(new Own3DTrial { FullMs = Own3DTrial.SmoothMs, NoContactMs = 5, LightMs = 4 }.Choice().ContactShadows);
    }
}