using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

public class RepertoireVersesTests
{
    [Theory]
    [InlineData("Santo", 1)]
    [InlineData("Alleluia", 1)]
    [InlineData("Ingresso", 3)]
    public void Moments_without_verses_play_once(string moment, int expected) =>
        Assert.Equal(expected, new RepertoireItem { Moment = moment, Verses = 3 }.EffectiveVerses);

    [Fact]
    public void Explicit_choice_overrides_the_moment()
    {
        Assert.Equal(3, new RepertoireItem { Moment = "Santo", Verses = 3, Strophic = true }.EffectiveVerses);
        Assert.Equal(1, new RepertoireItem { Moment = "Ingresso", Verses = 3, Strophic = false }.EffectiveVerses);
    }
}
