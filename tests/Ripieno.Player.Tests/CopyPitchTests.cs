using Ripieno.Core.Synthesis;

namespace Ripieno.Player.Tests;

/// <summary>Where a pipe played from its copy sounds, read from the numbers alone (23 Nov 2026).</summary>
public sealed class CopyPitchTests
{
    private const int Rate = 48000;

    private static PipeCopy Pipe(double attackHz = 0, double slow = 0, double releaseHz = 0)
    {
        double PerHop(double hz, int hop) => 2 * Math.PI * hz * hop / Rate;
        return new PipeCopy
        {
            Note = 69,
            PitchSway = [slow, 0, 0, 0, 0, 0, 0, 0],
            ReleasePitch = Enumerable.Range(0, 100).Select(h => h * PerHop(releaseHz, CopyLayout.ReleaseHop)).ToArray(),
            Channels =
            [
                new ChannelCopy
                {
                    Amp = [0.2],
                    AttackAmp = [Enumerable.Range(0, CopyLayout.AttackHops).Select(h => h < 20 ? 0.0 : 1.0).ToArray()],
                    AttackPhase = [Enumerable.Range(0, CopyLayout.AttackHops).Select(h => (h - CopyLayout.AttackHops + 1) * PerHop(attackHz, CopyLayout.AttackHop)).ToArray()],
                },
            ],
        };
    }

    [Fact]
    public void A_copy_that_stands_still_is_on_its_note()
    {
        var r = CopyPitch.Read(Pipe(), Rate);
        Assert.Equal(0, r.Worst, 6);
    }

    [Fact]
    public void An_attack_that_turns_against_the_steady_sound_reads_as_its_cents()
    {
        // 440 Hz played 4 Hz low through the attack: about 16 cents flat
        var r = CopyPitch.Read(Pipe(attackHz: -4), Rate);
        Assert.Equal(1200 * Math.Log2(436.0 / 440), r.AttackCents, 1);
        Assert.Equal(0, r.ReleaseCents, 6);
    }

    [Fact]
    public void A_release_that_sags_and_a_slow_wandering_are_read_apart()
    {
        var r = CopyPitch.Read(Pipe(slow: 30, releaseHz: -2), Rate);
        Assert.Equal(1200 * Math.Log2(438.0 / 440), r.ReleaseCents, 1);
        // 30 radians in the slowest band (0.08-0.25 Hz): 30 x 0.165 Hz = about 5 Hz, 19 cents
        Assert.InRange(r.DriftCents, 17, 21);
        Assert.Equal(0, r.FlutterCents, 6);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(12, 0.0)]
    [InlineData(19, 1.955)]     // the fifth of the Decimanona
    [InlineData(31, 1.955)]
    [InlineData(28, -13.686)]   // the third of a Cornetto
    [InlineData(2, 3.910)]      // a major second is the harmonic 9/8
    [InlineData(6, 0.0)]        // a tritone is no harmonic
    public void A_mutation_is_raised_to_its_pure_harmonic(int semitones, double cents) =>
        Assert.Equal(cents, CopyPitch.PureCents(semitones), 2);
}
