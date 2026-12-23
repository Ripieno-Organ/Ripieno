using Ripieno.Player.Engine.Sound;
using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The blower chosen organ by organ (10 Dec 2026), and what an organ saved before keeps.</summary>
public class OrganBlowerTests
{
    private static readonly string FirstVoice = SyntheticBlower.Voices[0].Key;
    private static readonly string OtherVoice = SyntheticBlower.Voices[^1].Key;

    [Theory]
    [InlineData(true, OrganBlower.Original)]
    [InlineData(false, OrganBlower.Off)]
    public void A_new_organ_starts_from_its_recorded_blower_or_none(bool ownBlower, string expected)
    {
        var audio = new OrganAudio();
        Assert.True(OrganBlower.Decide(audio, ownBlower, new PlayerSettings { RipienoBlower = true }));
        Assert.Equal(expected, audio.Blower);
        Assert.False(OrganBlower.Decide(audio, !ownBlower, new PlayerSettings()));
        Assert.Equal(expected, audio.Blower);
    }

    [Fact]
    public void An_organ_saved_before_keeps_what_it_played()
    {
        var general = new PlayerSettings { RipienoBlower = true, RipienoBlowerVoice = OtherVoice };
        Assert.Equal(OrganBlower.Off, Decided(blowerOn: false, ownBlower: true, general));
        Assert.Equal(OrganBlower.Original, Decided(blowerOn: true, ownBlower: true, general));
        Assert.Equal(OtherVoice, Decided(blowerOn: true, ownBlower: false, general));
        Assert.Equal(OrganBlower.Off, Decided(blowerOn: true, ownBlower: false, new PlayerSettings()));
    }

    private static string? Decided(bool blowerOn, bool ownBlower, PlayerSettings general)
    {
        var audio = new OrganAudio { BlowerOn = blowerOn };
        OrganBlower.Decide(audio, ownBlower, general);
        Assert.Null(audio.BlowerOn);
        return audio.Blower;
    }

    [Fact]
    public void The_choice_falls_back_to_what_the_organ_can_play()
    {
        Assert.Equal(OrganBlower.Off, OrganBlower.Choice(new OrganAudio { Blower = OrganBlower.Original }, ownBlower: false));
        Assert.Equal(FirstVoice, OrganBlower.Choice(new OrganAudio { Blower = "voce-che-non-c-e-piu" }, ownBlower: true));
        Assert.Equal(OtherVoice, OrganBlower.Choice(new OrganAudio { Blower = OtherVoice }, ownBlower: true));
        Assert.Equal(OrganBlower.Original, OrganBlower.Choice(new OrganAudio(), ownBlower: true));
        Assert.Null(OrganBlower.VoiceOf(OrganBlower.Original));
        Assert.Equal(OtherVoice, OrganBlower.VoiceOf(OtherVoice));
    }
}
