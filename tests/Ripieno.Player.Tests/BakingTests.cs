using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>The tuning baked into the samples at the load (<see cref="Baking"/>): which samples, by how much, and that the organ then sounds at the same pitch.</summary>
public class BakingTests
{
    private const int Rate = 48000;

    private static SampleData Tone(double hz) => WavLoader.Decode(TestWav.Sine(hz, 1.0, Rate, loops: [(12000, 40799)]));

    private static OrganSound Organ(params PipeSound[] pipes) => new() { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };

    private static double Hz(OrganSound organ, Temperament temperament, int pipe = 0)
    {
        using var engine = new SoundEngine(Rate, 64) { MixThreads = 1, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetTemperament(temperament);
        engine.SetOrgan(organ);
        var block = new float[2 * 512];
        engine.Render(block);
        engine.PipeOn(pipe);
        var mono = new List<float>();
        for (int b = 0; b < 60; b++)
        {
            engine.Render(block);
            for (int i = 0; i < block.Length; i += 2) mono.Add(block[i]);
        }
        // The pitch from the zero crossings of the second half second (a sine: nothing else is there)
        int from = Rate / 4, crossings = 0;
        double first = -1, last = -1;
        for (int i = from + 1; i < mono.Count; i++)
        {
            if (!(mono[i - 1] < 0 && mono[i] >= 0)) continue;
            double at = i - 1 + mono[i - 1] / (mono[i - 1] - mono[i]);
            if (first < 0) first = at;
            last = at;
            crossings++;
        }
        return (crossings - 1) * Rate / (last - first);
    }

    [Fact]
    public void A_pipe_tuned_by_its_own_cents_is_baked_and_sounds_at_the_same_pitch()
    {
        if (!Baking.Available) return;   // a library older than the baking: nothing to check
        PipeSound Pipe() => new()
        {
            Attacks = [new AttackSection { Sample = Tone(440) }], Releases = [new ReleaseSection { Sample = Tone(440), Start = 30000 }],
            MidiKey = 69, PitchCents = 37.5f, OwnPitchCents = 37.5f,
        };
        var live = Organ(Pipe());
        var baked = Organ(Pipe());
        var original = baked.Pipes[0]!.Attacks[0].Sample;
        int originalFrames = original.Data.Length / original.Channels;
        var done = Baking.Apply(baked, Temperaments.Original);

        Assert.NotNull(done);
        Assert.Equal(2, done.Samples);
        var sample = baked.Pipes[0]!.Attacks[0].Sample;
        Assert.NotSame(original, sample);
        Assert.Contains(original, done.Replaced);
        // The frames baked are the original read 37.5 cents sharper: fewer of them, the loop still whole
        Assert.InRange(sample.BakedCents, 37.5f - Baking.NearCents, 37.5f + Baking.NearCents);
        double step = Math.Pow(2, sample.BakedCents / 1200.0);
        Assert.InRange(sample.Data.Length / sample.Channels, (int)(originalFrames / step) - 2, (int)(originalFrames / step) + 2);
        // The original let go of its frames: the organ is never twice in memory
        Assert.Empty(original.Data);
        Assert.Single(sample.Loops);
        Assert.InRange((sample.Loops[0].End - sample.Loops[0].Start + 1) * step / 28800.0, 0.999999, 1.000001 * Math.Ceiling((sample.Loops[0].End - sample.Loops[0].Start + 1) * step / 28800.0));
        Assert.InRange(baked.Pipes[0]!.Releases[0].Start, (int)(30000 / step) - 30000, (int)(30000 / step) + 2 + sample.Data.Length);
        Assert.Equal(0f, Baking.Left(37.5f, sample));

        // And the organ sounds where it did: 440 Hz, 37.5 cents sharp
        double want = 440 * Math.Pow(2, 37.5 / 1200.0);
        Assert.InRange(Hz(live, Temperaments.Original), want * 0.99995, want * 1.00005);
        Assert.InRange(Hz(baked, Temperaments.Original), want * 0.99995, want * 1.00005);
    }

    [Fact]
    public void A_baked_sample_played_with_another_tuning_is_still_in_tune()
    {
        if (!Baking.Available) return;
        // A C (the A is where most temperaments start from, and does not move)
        var temperament = Temperaments.All.First(t => t.Cents.Length == 12 && t.Cents[0] != 0f);
        var organ = Organ(new PipeSound { Attacks = [new AttackSection { Sample = Tone(261.6) }], MidiKey = 60, PitchCents = -20f, OwnPitchCents = -20f });
        Assert.NotNull(Baking.Apply(organ, Temperaments.Original));
        // Baked for «Originale», played with a temperament that moves the C: the note is tuned by what is left
        double want = 261.6 * Math.Pow(2, (-20.0 + temperament.Cents[0]) / 1200.0);
        Assert.InRange(Hz(organ, temperament), want * 0.99995, want * 1.00005);
    }

    [Fact]
    public void A_sample_at_its_pipes_pitch_is_left_as_it_is()
    {
        if (!Baking.Available) return;
        var organ = Organ(new PipeSound { Attacks = [new AttackSection { Sample = Tone(440) }], MidiKey = 69 });
        var sample = organ.Pipes[0]!.Attacks[0].Sample;
        var done = Baking.Apply(organ, Temperaments.Original);
        Assert.NotNull(done);
        Assert.Equal(0, done.Samples);
        Assert.Same(sample, organ.Pipes[0]!.Attacks[0].Sample);
    }

    [Fact]
    public void A_release_is_not_baked_when_its_attack_cannot_be()
    {
        if (!Baking.Available) return;
        // Several loops: one step cannot keep them all whole, so the attack stays as it is, and so does its release
        var attack = WavLoader.Decode(TestWav.Sine(440, 1.0, Rate, loops: [(6000, 17999), (12000, 40799)]));
        var organ = Organ(new PipeSound
        {
            Attacks = [new AttackSection { Sample = attack }], Releases = [new ReleaseSection { Sample = Tone(440), Start = 30000 }],
            MidiKey = 69, PitchCents = 25f, OwnPitchCents = 25f,
        });
        var release = organ.Pipes[0]!.Releases[0].Sample;
        var done = Baking.Apply(organ, Temperaments.Original);
        Assert.NotNull(done);
        Assert.Equal(0, done.Samples);
        Assert.Same(attack, organ.Pipes[0]!.Attacks[0].Sample);
        Assert.Same(release, organ.Pipes[0]!.Releases[0].Sample);
    }

    [Fact]
    public void A_release_keeps_no_turns_of_its_loop()
    {
        if (!Baking.Available) return;
        // A release file that still carries a loop (31 Dec 2026, read in the review): a release plays straight through,
        // and the loop written several times over, as the baking writes a short one, was that much pipe after key up
        SampleData Short() => WavLoader.Decode(TestWav.Sine(440, 1.0, Rate, loops: [(12000, 12108)]));
        var organ = Organ(new PipeSound
        {
            Attacks = [new AttackSection { Sample = Short() }], Releases = [new ReleaseSection { Sample = Short(), Start = 0 }],
            MidiKey = 69, PitchCents = 37.5f, OwnPitchCents = 37.5f,
        });
        int frames = organ.Pipes[0]!.Releases[0].Sample.Frames;
        Assert.NotNull(Baking.Apply(organ, Temperaments.Original));
        var (attack, release) = (organ.Pipes[0]!.Attacks[0].Sample, organ.Pipes[0]!.Releases[0].Sample);
        double step = Math.Pow(2, 37.5 / 1200.0);
        // The attack's loop is written many times (109 frames cannot be a whole number of frames at this pitch)...
        Assert.True(attack.BakedCents != 0f && attack.Loops.Count == 1 && attack.Frames > frames / step + 1000, "attacco: " + attack.Frames);
        // ...the release has none of it: as long as the original at that pitch
        Assert.True(release.BakedCents != 0f && release.Loops.Count == 0, "rilascio cotto senza loop");
        Assert.InRange(release.Frames, (int)(frames / step) - 2, (int)(frames / step) + 2);

        // One file for both, the release starting inside the loop: left as it is
        var both = Short();
        var one = Organ(new PipeSound
        {
            Attacks = [new AttackSection { Sample = both }], Releases = [new ReleaseSection { Sample = both, Start = 12050 }],
            MidiKey = 69, PitchCents = 37.5f, OwnPitchCents = 37.5f,
        });
        Assert.NotNull(Baking.Apply(one, Temperaments.Original));
        Assert.Same(both, one.Pipes[0]!.Attacks[0].Sample);
    }
}
