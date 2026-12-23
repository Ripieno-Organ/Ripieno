using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The watch on a card that stops asking for sound without an error (17 Nov 2026).</summary>
public sealed class StallWatchTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void A_card_that_keeps_playing_is_never_stalled()
    {
        var watch = new StallWatch(S(3));
        for (int i = 0; i < 100; i++) Assert.False(watch.Stalled(i * 256, S(i * 0.5)));
    }

    [Fact]
    public void Frames_standing_still_for_the_limit_are_told_once()
    {
        var watch = new StallWatch(S(3));
        Assert.False(watch.Stalled(1000, S(0)));
        Assert.False(watch.Stalled(1000, S(2.5)));
        Assert.True(watch.Stalled(1000, S(3)));
        Assert.False(watch.Stalled(1000, S(10)));     // told already: the session is reopening it
    }

    [Fact]
    public void A_card_that_came_back_and_stops_again_is_told_again()
    {
        var watch = new StallWatch(S(3));
        watch.Stalled(0, S(0));
        Assert.True(watch.Stalled(0, S(3)));
        Assert.False(watch.Stalled(512, S(4)));
        Assert.False(watch.Stalled(512, S(6.9)));
        Assert.True(watch.Stalled(512, S(7)));
    }

    [Fact]
    public void A_card_that_never_started_is_told_too()
    {
        var watch = new StallWatch(S(3));
        Assert.False(watch.Stalled(0, S(0.5)));
        Assert.True(watch.Stalled(0, S(3.5)));
    }
}
