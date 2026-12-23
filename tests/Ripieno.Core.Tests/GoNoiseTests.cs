using Ripieno.Core.Models.Go;
using Xunit;

namespace Ripieno.Core.Tests;

public class GoNoiseTests
{
    [Theory]
    [InlineData("Motor")]
    [InlineData("Gebläse")]
    [InlineData("Kalkant")]
    [InlineData("Calcant")]
    [InlineData("Mantice")]
    [InlineData("Rumore: mantice")]
    [InlineData("Rumore: elettroventilatore")]
    [InlineData("Elettroventilatore")]
    [InlineData("Soffieria")]
    [InlineData("Ventilator")]
    [InlineData("DmuchawaWe")]
    [InlineData("Noises: Blower")]
    [InlineData("Special: BlowerNoise")]
    [InlineData("Noise_Blower.wav")]
    [InlineData("MainBlower")]
    public void A_blower_is_known_by_its_name_in_every_language_of_the_sets(string name)
    {
        Assert.True(GoNoise.SaysBlower(name));
        Assert.Equal(GoNoiseKind.Blower, GoNoise.FromName(name));
        Assert.True(GoNoise.SaysNoise(name));   // never offered as a stop to play
    }

    [Theory]
    [InlineData("Principal 8")]
    [InlineData("Romantic Flute 8")]
    [InlineData("Bourdon 16")]
    [InlineData("Ventil")]          // the wind valve of a division, a drawstop of its own
    [InlineData("Voix céleste")]
    [InlineData("Tremulant")]
    [InlineData("Cornet V")]
    public void A_stop_of_music_is_no_blower(string name)
    {
        Assert.False(GoNoise.SaysBlower(name));
        Assert.Equal(GoNoiseKind.None, GoNoise.FromName(name));
    }
}
