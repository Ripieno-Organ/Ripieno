using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class ReleaseAlignTableTests
{
    private const int Rate = 48000;

    // ------------------------------------------------------------------ table maths (GrandOrgue's own tests)

    [Theory]
    [InlineData(10, 10, 4, 2)]   // midpoint -> centre bucket
    [InlineData(-5, 10, 4, 0)]   // below range clamps to the first
    [InlineData(20, 10, 4, 3)]   // above range clamps to the last
    [InlineData(0, 0, 8, 4)]     // no table: midpoint
    [InlineData(0, 10, 4, 0)]
    [InlineData(19, 10, 4, 3)]
    public void Values_fall_in_the_GrandOrgue_buckets(int value, int max, int buckets, int expected) =>
        Assert.Equal(expected, ReleaseAlignTable.BucketIndex(value, max, buckets));

    [Fact]
    public void An_empty_cell_borrows_the_nearest_filled_one_same_row_first()
    {
        var filled = new bool[ReleaseAlignTable.Derivatives, ReleaseAlignTable.Amplitudes];
        filled[0, 16] = true;
        Assert.Equal((0, 16), ReleaseAlignTable.NearestFilled(filled, 1, 16));

        filled[1, 0] = filled[0, 0] = true;
        Assert.Equal((0, 0), ReleaseAlignTable.NearestFilled(filled, 0, 1));

        var two = new bool[ReleaseAlignTable.Derivatives, ReleaseAlignTable.Amplitudes];
        two[0, 3] = two[0, 7] = true;
        Assert.Equal((0, 7), ReleaseAlignTable.NearestFilled(two, 0, 5));   // +2 is visited before -2
    }

    // ------------------------------------------------------------------ what it is for

    /// <summary>
    /// The attack is released half a period into its wave; the release recording starts at phase 0.
    /// Started blindly the two are in antiphase and the crossfade nearly cancels; aligned, they add up.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_aligned_release_does_not_cancel_the_attack_it_replaces(bool aligned)
    {
        // 480 Hz at 48 kHz: exactly 100 frames a period
        var attack = WavLoader.Decode(TestWav.Sine(480, 0.5, loops: [(200, 200 + 40 * 100 - 1)]));
        var release = new ReleaseSection { Sample = WavLoader.Decode(TestWav.Sine(480, 0.3)) };
        var attacks = new[] { new AttackSection { Sample = attack } };
        OrganLoader.AlignReleases(attacks, [release]);
        Assert.NotNull(release.Aligner);

        // No random speaking: the release must meet the attack at exactly the same pitch
        var engine = new SoundEngine(Rate) { MasterGain = 1f, ReleaseAlignment = aligned, RandomDetuneCents = 0 };
        engine.SetOrgan(new OrganSound
        {
            Pipes = [new PipeSound { Attacks = attacks, Releases = [release], MidiKey = 60 }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        });
        Render(engine, 64);
        engine.PipeOn(0);
        Render(engine, Rate + 50);       // one second plus half a period
        engine.PipeOff(0);
        var output = Render(engine, Rate / 8);    // the ~110 ms crossfade: attack falling, release rising

        // Halfway through the crossfade both are at half volume: in phase they still add up to full,
        // in antiphase they cancel
        int firstPeriod = Rate * 50 / 1000 / 100;   // 100-frame periods from 50 ms to 60 ms
        float weakest = Enumerable.Range(firstPeriod, 5).Min(p => TestWav.Peak(output, p * 100, p * 100 + 100));
        if (aligned) Assert.True(weakest > 0.45f, $"aligned crossfade dipped to {weakest}");
        else Assert.True(weakest < 0.2f, $"blind start should cancel, weakest {weakest}");
    }

    /// <summary>
    /// A release file that is a whole recording (attack, then the release at its cue point: the short and long
    /// releases of a Hauptwerk set). With its tail compressed, what stays raw must reach past the cue point, where
    /// the release starts and the alignment reads (10 Dec 2026: the loader crashed on Norrfjärden and Nordheim).
    /// </summary>
    [Fact]
    public void A_release_file_with_a_late_cue_point_keeps_raw_what_its_alignment_reads()
    {
        var attack = WavLoader.Decode(TestWav.Sine(480, 0.5, loops: [(200, 200 + 40 * 100 - 1)]));
        var whole = WavLoader.Decode(TestWav.Sine(480, 3, cues: [Rate]));   // the release starts a second in
        int keep = OrganLoader.RawFramesToKeep(whole, releaseOnly: true);
        Assert.True(keep >= Rate + Rate / 20, $"only {keep} frames kept raw, the release starts at {Rate}");

        var release = new ReleaseSection { Sample = whole.Compressed(keep, 192), Start = whole.CuePoint };
        OrganLoader.AlignReleases([new AttackSection { Sample = attack }], [release]);
        Assert.NotNull(release.Aligner);
    }

    private static float[] Render(SoundEngine engine, int frames)
    {
        var buffer = new float[frames * 2];
        for (int i = 0; i < buffer.Length; i += 512)
            engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }
}
