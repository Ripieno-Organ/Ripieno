using System.Reflection;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// What the engine does when the governor asks it to save: which voices go and how. The measured
/// load is replaced by <see cref="SoundEngine.TestLoad"/>, so nothing here depends on the PC's speed.
/// </summary>
public class SoundEngineGovernorTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Rate = 48000;
    private const int Block = 256;

    private static VoiceNow[] Voices(SoundEngine e) => e.VoicesNow();

    private static SampleData Looped(double hz, double seconds = 0.5)
    {
        int period = (int)Math.Round(Rate / hz);
        int frames = (int)(seconds * Rate);
        int periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(hz, seconds, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
    }

    private static SampleData Release(double hz, double seconds = 3) => WavLoader.Decode(TestWav.Sine(hz, seconds, Rate));

    /// <summary><paramref name="pipes"/> pipes with a looped attack and a 3 s release; pipe gain from <paramref name="gain"/>.</summary>
    /// <remarks>The 16-tap filter throughout: the fake load does not change with the filter, and the costs below are in 16-tap units
    /// (in «Automatica» the engine would take the 32 taps at level 0 and learn every fake load as 1.35 times cheaper).</remarks>
    private static SoundEngine Engine(int pipes, QualityMode mode, Func<int, float>? gain = null, bool fine = false)
    {
        var attack = Looped(220);
        var release = Release(220);
        var sounds = new PipeSound?[pipes];
        for (int p = 0; p < pipes; p++)
            sounds[p] = new PipeSound
            {
                Attacks = [new AttackSection { Sample = attack }],
                Releases = [new ReleaseSection { Sample = release }],
                Gain = gain?.Invoke(p) ?? 0.01f,
                MidiKey = 60,
            };
        var organ = new OrganSound { Pipes = sounds, WindchestCount = 1, WindchestTremulants = [[]] };
        // A fake load from the first block: a Debug build on a busy test machine must not decide anything
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1, Quality = mode, TestLoad = 0.0, FineFilter = fine };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        engine.Render(new float[Block * 2]);
        return engine;
    }

    private static void Blocks(SoundEngine engine, int count)
    {
        var buffer = new float[Block * 2];
        for (int i = 0; i < count; i++) engine.Render(buffer);
    }

    /// <summary>Teaches the governor that a voice costs 0.1 % of a block (via fake timings), with <paramref name="voices"/> held notes.</summary>
    private static void Learn(SoundEngine engine, int voices)
    {
        engine.TestLoad = 0.001 * voices;
        Blocks(engine, 400);   // ~2 s
    }

    [Fact]
    public void Under_overload_releases_fade_out_but_held_notes_never_stop_even_older_ones()
    {
        using var engine = Engine(1000, QualityMode.Automatic);
        // 600 notes held from the start (the oldest voices of all) at 66 % of the block: 0.11 % a voice
        for (int p = 0; p < 600; p++) engine.PipeOn(p);
        engine.TestLoad = 0.66;
        Blocks(engine, 400);
        Assert.Equal(0, engine.QualityLevel);

        // 300 more notes, then released, and the blocks really come late: the budget is ~730, and the
        // only voices that may go are the 300 newer releases
        for (int p = 600; p < 900; p++) engine.PipeOn(p);
        engine.TestLoad = 1.1;
        Blocks(engine, 20);
        for (int p = 600; p < 900; p++) engine.PipeOff(p);
        Blocks(engine, 40);
        for (int p = 900; p < 1000; p++) engine.PipeOn(p);
        Blocks(engine, 10);

        var voices = Voices(engine);
        int held = voices.Count(v => v.Active && !v.IsRelease && v.FadeDelta >= 0);
        int releases = voices.Count(v => v.Active && v.IsRelease && !v.Stolen);
        output.WriteLine($"level {engine.QualityLevel} stolen {engine.StolenVoices} held {held} releases {releases} per voice {engine.Governor.LoadPerVoice}");
        Assert.True(engine.QualityLevel >= 1);
        Assert.True(engine.StolenVoices >= 100, $"{engine.StolenVoices} stolen");
        // They went for lack of time, not because nobody could hear them: what holds the wind's pitch (WindHold)
        Assert.True(engine.VoicesTakenForTime >= 100, $"{engine.VoicesTakenForTime} taken for time");
        Assert.True(releases < 300);
        Assert.Equal(700, held);                       // every held note, the oldest included
    }

    [Fact]
    public void A_stolen_voice_fades_out_in_a_few_milliseconds_instead_of_being_cut()
    {
        using var engine = Engine(1000, QualityMode.Automatic, p => p == 0 ? 1f : 0.0002f);
        engine.PipeOn(0);
        Blocks(engine, 80);                    // held long enough for a full release (no staccato fade)
        engine.PipeOff(0);                     // a loud release, ringing for 3 s
        for (int p = 1; p < 100; p++) engine.PipeOn(p);
        Blocks(engine, 60);                    // past the attack/release crossfade
        engine.TestLoad = 0.1;                 // 100 voices = 10 %: a voice costs 0.1 %
        Blocks(engine, 300);
        Assert.Equal(0, engine.QualityLevel);

        // 900 more notes and the blocks come late: the budget is 800 and the only voice that may go is the release
        engine.TestLoad = 1.05;
        var rel = Voices(engine).First(v => v.Active && v.IsRelease);
        float releasePeak = rel.LastPeak;
        output.WriteLine($"release fade {rel.Fade} decay {rel.Decay} peak {releasePeak}");
        // The block before the chord is captured too: a cut would show at the boundary
        const int captured = 20;               // longer than BudgetFadeMs
        var mixed = new float[Block * 2 * captured];
        engine.Render(mixed.AsSpan(0, Block * 2));
        for (int p = 100; p < 1000; p++) engine.PipeOn(p);
        for (int b = 1; b < captured; b++) engine.Render(mixed.AsSpan(b * Block * 2, Block * 2));

        Assert.Equal(1, engine.StolenVoices);
        Assert.DoesNotContain(Voices(engine), v => v.Active && v.IsRelease);
        // A cut would jump by the release's amplitude; a sine at 220 Hz moves less than 0.01 per sample
        float maxStep = 0;
        for (int i = 2; i < mixed.Length; i += 2) maxStep = Math.Max(maxStep, Math.Abs(mixed[i] - mixed[i - 2]));
        output.WriteLine($"max step {maxStep}");
        Assert.True(maxStep < 0.03f, $"step {maxStep}");
        Assert.True(releasePeak > 0.3f, "the release must be loud, or a cut would not show");
    }

    [Fact]
    public void A_chord_change_bigger_than_a_block_is_spread_over_a_few_and_what_leaves_goes_at_once()
    {
        // 600 notes held at 60 % of the block (0.1 % a voice), then a few late blocks: level 2, about 800 voices a block
        using var engine = Engine(1200, QualityMode.Automatic);
        for (int p = 0; p < 600; p++) engine.PipeOn(p);
        Blocks(engine, 20);
        Learn(engine, 600);
        engine.TestLoad = 1.3;
        Blocks(engine, 12);
        engine.TestLoad = 0.6;
        Assert.True(engine.QualityLevel >= 2, $"level {engine.QualityLevel}");
        int limit = engine.Governor.VoiceLimit;
        Assert.InRange(limit, 650, 850);

        // The whole chord changes in one block: 600 attacks leave with their 600 releases, 600 new attacks come
        for (int p = 0; p < 600; p++) engine.PipeOff(p);
        for (int p = 600; p < 1200; p++) engine.PipeOn(p);
        int Held() => Voices(engine).Count(v => v.Active && !v.IsRelease && v.FadeDelta >= 0);
        int Leaving() => Voices(engine).Count(v => v.Active && (v.IsRelease || v.FadeDelta < 0));

        Blocks(engine, 1);
        int first = Held();
        output.WriteLine($"limit {limit}: first block {first} new notes, {Leaving()} leaving");
        Assert.InRange(first, LoadGovernor.MinVoiceBudget, 599);   // some of the chord, not all of it
        Blocks(engine, 1);
        Assert.DoesNotContain(Voices(engine), v => v.Active && v.IsRelease);

        // Every note has started within 12 ms (two more blocks of 5.3 ms), and none was lost
        Blocks(engine, 1);
        Assert.Equal(600, Held());
        // The attacks left do not ring on for their crossfade beside the new ones: what is over the limit goes in the
        // very block the last notes start in (the governor is in the engine)
        Blocks(engine, 1);
        output.WriteLine($"after four blocks {Leaving()} leaving");
        Assert.True(Held() + Leaving() <= limit + 200, $"{Held() + Leaving()} voices, limit {limit}");
        Blocks(engine, 3);
        Assert.Equal(600, Held());
        Assert.True(Held() + Leaving() <= limit + 8, $"{Held() + Leaving()} voices, limit {limit}");
    }

    [Fact]
    public void An_exact_engine_steals_nothing_under_the_same_overload()
    {
        using var engine = Engine(1000, QualityMode.Exact);
        for (int p = 0; p < 300; p++) engine.PipeOn(p);
        Blocks(engine, 20);
        for (int p = 0; p < 300; p++) engine.PipeOff(p);
        for (int p = 300; p < 1000; p++) engine.PipeOn(p);
        engine.TestLoad = 1.5;
        Blocks(engine, 100);
        Assert.Equal(0, engine.QualityLevel);
        Assert.Equal(0, engine.StolenVoices);
        Assert.Equal(1000, engine.ActiveVoices);
        Assert.True(engine.LateBlocks >= 100);
    }

    [Fact]
    public void Releases_far_below_the_mix_are_dropped_once_the_governor_saves()
    {
        // Pipe 0 loud and held, pipe 1 a release 90 dB below it
        using var engine = Engine(2, QualityMode.Performance, p => p == 0 ? 0.5f : 0.5f * 3e-5f);
        engine.PipeOn(0);
        engine.PipeOn(1);
        Blocks(engine, 20);
        engine.PipeOff(1);
        Blocks(engine, 100);   // past the 300 ms a release is left alone
        var voices = Voices(engine);
        Assert.DoesNotContain(voices, v => v.Active && v.IsRelease && !v.Stolen);
        Assert.True(engine.StolenVoices >= 1);
        Assert.Contains(voices, v => v.Active && !v.IsRelease && v.Pipe == 0);
    }

    [Fact]
    public void Long_releases_are_shortened_at_the_cheaper_levels()
    {
        using var engine = Engine(1, QualityMode.Performance, _ => 0.5f);   // level 3: releases at most 1 s
        engine.PipeOn(0);
        Blocks(engine, 20);
        engine.PipeOff(0);
        Blocks(engine, (int)(1.3 * Rate / Block));   // 1 s + the 150 ms fade + margin; the sample lasts 3 s
        Assert.Equal(0, engine.ActiveVoices);
    }

    [Fact]
    public void Late_blocks_are_recorded_with_their_context_for_the_log()
    {
        using var engine = Engine(10, QualityMode.Automatic);
        for (int p = 0; p < 10; p++) engine.PipeOn(p);
        engine.TestLoad = 1.3;
        Blocks(engine, 3);
        long cursor = 0;
        var into = new LateBlock[16];
        int n = engine.ReadLateBlocks(ref cursor, into);
        Assert.Equal(3, n);
        Assert.Equal(3, cursor);
        Assert.All(into[..n], b => { Assert.Equal(1.3, b.Load, 3); Assert.Equal(Block, b.Frames); Assert.Equal(10, b.Voices); });
        Assert.Equal(0, engine.ReadLateBlocks(ref cursor, into));
    }

    [Fact]
    public void The_late_block_ring_skips_the_oldest_when_the_reader_falls_behind()
    {
        using var engine = Engine(1, QualityMode.Exact);
        engine.TestLoad = 2;
        Blocks(engine, 300);
        long cursor = 0;
        var into = new LateBlock[512];
        int n = engine.ReadLateBlocks(ref cursor, into);
        Assert.Equal(128, n);
        Assert.Equal(300, cursor);
    }

    [Fact]
    public void Automatic_mixes_with_the_fine_filter_at_full_quality_and_tells_the_governor()
    {
        // 8 Dec 2026: the 32 taps at level 0; the governor learns their blocks in 16-tap units, and the first step
        // under load gives them back
        using var engine = Engine(600, QualityMode.Automatic, fine: true);
        for (int p = 0; p < 500; p++) engine.PipeOn(p);
        Blocks(engine, 20);
        Learn(engine, 500);
        Assert.Equal(0, engine.QualityLevel);
        Assert.True(engine.FineFilterNow);
        Assert.InRange(engine.Governor.LoadPerVoice, 0.00095 / LoadGovernor.FineCost, 0.00105 / LoadGovernor.FineCost);
        engine.TestLoad = 1.2;
        Blocks(engine, 2);
        Assert.True(engine.QualityLevel >= 1);
        Assert.False(engine.FineFilterNow);
    }

    [Fact]
    public void Maximum_quality_takes_the_finest_filter_only_while_there_is_time_to_spare()
    {
        // 29 Dec 2026: with the blocks at a third of their time the finest filter stays; at 70 % it is given up, and then it is
        // «Automatica» (the 32 taps, no level raised for that); it comes back when the blocks are light again
        using var engine = Engine(600, QualityMode.Maximum, fine: true);
        for (int p = 0; p < 500; p++) engine.PipeOn(p);
        Blocks(engine, 20);
        Learn(engine, 300);
        Assert.Equal(0, engine.QualityLevel);
        Assert.True(engine.FinestFilterNow);
        engine.TestLoad = 0.7;
        Blocks(engine, 400);
        Assert.Equal(0, engine.QualityLevel);
        Assert.False(engine.FinestFilterNow);
        Assert.True(engine.FineFilterNow);
        engine.TestLoad = 0.1;
        Blocks(engine, 800);
        Assert.Equal(0, engine.QualityLevel);
        Assert.True(engine.FinestFilterNow);
    }

    [Fact]
    public void Render_allocates_nothing_while_the_governor_steals()
    {
        using var engine = Engine(1000, QualityMode.Automatic);
        for (int p = 0; p < 500; p++) engine.PipeOn(p);
        Blocks(engine, 20);
        Learn(engine, 500);
        engine.TestLoad = 1.2;
        var buffer = new float[Block * 2];
        int next = 500;
        // Warm-up
        for (int i = 0; i < 20; i++) { engine.PipeOff(next - 500); engine.PipeOn(next++ % 1000); engine.Render(buffer); }
        long allocated = Allocations.EveryRound(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                engine.PipeOff((next - 500) % 1000);
                engine.PipeOn(next++ % 1000);
                engine.Render(buffer);
            }
        });
        Assert.True(engine.StolenVoices > 0);
        Assert.Equal(0, allocated);
    }
}
