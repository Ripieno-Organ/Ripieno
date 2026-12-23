using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

/// <summary>How the organist ends a hymn: easing off, a chord that resolves, a fermata.</summary>
public class ClosingTests
{
    private static readonly MusicalKey CMajor = new(0, false);

    [Fact]
    public void Ritardando_starts_flat_and_eases_off_more_and_more()
    {
        Assert.Equal(1, HymnPlayer.Ritardando(0, 0, 0.4));
        double a = HymnPlayer.Ritardando(0.5, 0, 0.4), b = HymnPlayer.Ritardando(0.8, 0, 0.4), c = HymnPlayer.Ritardando(1, 0, 0.4);
        Assert.True(1 > a && a > b && b > c);
        Assert.Equal(0.6, c, 3);
        Assert.Equal(1, HymnPlayer.Ritardando(0.3, 0.55, 0.45));     // before its start nothing changes
    }

    [Theory]
    [InlineData(new[] { 48, 55, 60, 64 }, true)]      // C G c e
    [InlineData(new[] { 52, 55, 60, 72 }, true)]      // first inversion
    [InlineData(new[] { 60 }, true)]                  // the tonic alone
    [InlineData(new[] { 43, 59, 62, 67 }, false)]     // G chord: the dominant, no tonic
    [InlineData(new[] { 55 }, false)]                 // a lone fifth
    [InlineData(new[] { 41, 57, 60, 65 }, false)]     // F chord
    public void An_ending_resolves_only_on_the_tonic_chord(int[] chord, bool resolved) =>
        Assert.Equal(resolved, Harmony.IsResolved(CMajor, chord));

    [Fact]
    public void An_empty_chord_is_left_alone() => Assert.True(Harmony.IsResolved(CMajor, []));
}
