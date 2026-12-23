using System.Diagnostics;
using Ripieno.Player.Engine.Sound;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>
/// After the tests that run side by side, not among them: these force blocking collections of the whole process
/// and stall threads on purpose, which made a test that counts late blocks fail beside them.
/// </summary>
[CollectionDefinition("Scheda nativa", DisableParallelization = true)]
public sealed class NativeCardCollection;

/// <summary>
/// The engine with its blocks asked by the card's own thread, outside .NET (<see cref="SoundEngine.Detach"/>), and
/// what decides left here on a thread apart: the same sound as the engine asked block by block from here, whatever
/// happens to that thread - a stall, a garbage collection - while notes are held.
/// </summary>
[Collection("Scheda nativa")]
public class NativeCardTests(ITestOutputHelper output)
{
    private const int Rate = 48000;
    private const int Block = 512;
    private const int PeriodMicros = Block * 1_000_000 / Rate;

    /// <param name="wind">
    /// The wind of the organ moving (sag under the chord, flutter): decided here block by block, so with the control
    /// thread stopped it stands still for those blocks - fractions of a cent, the one thing of held notes that is
    /// not the same to the last bit.
    /// </param>
    private static SoundEngine Engine(OrganSound organ, bool wind = false)
    {
        var engine = new SoundEngine(Rate) { MasterGain = 0.01f, RandomDetuneCents = 1f, MixThreads = 1 };
        engine.Wind.Enabled = wind;
        engine.SimulatedStereoWidth = 0.6f;
        engine.SmoothLoops = true;
        engine.ExtendReleases = true;
        engine.SetOrgan(organ);
        return engine;
    }

    /// <summary>The engine asked from here: the organ taken, the keys down, <paramref name="held"/> blocks, the keys up, <paramref name="after"/> blocks.</summary>
    private static float[] Reference(OrganSound organ, int pipes, int held, int after, bool wind = false)
    {
        using var engine = Engine(organ, wind);
        var all = new float[(1 + held + after) * Block * 2];
        engine.Render(all.AsSpan(0, Block * 2));
        engine.SetTremulant(0, true);   // nothing happens on an organ without one
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        for (int b = 1; b <= held; b++) engine.Render(all.AsSpan(b * Block * 2, Block * 2));
        for (int p = 0; p < pipes; p++) engine.PipeOff(p);
        for (int b = held + 1; b <= held + after; b++) engine.Render(all.AsSpan(b * Block * 2, Block * 2));
        return all;
    }

    /// <summary>One block for the card, then the control thread reads it and plans the next: the two in step.</summary>
    private static void Step(SoundEngine engine, NativeCard card, Span<float> block)
    {
        card.Run(block, Block, 1, 0);
        engine.ControlSync();
    }

    /// <summary>
    /// A buffer played and keys moved before the control thread looks at either: what the engine asked from here
    /// sees at the start of its next block (a key that comes in after the plan is handed over is added to it with
    /// the wind as it was planned - a block later than here, a difference of the last bit).
    /// </summary>
    private static void Together(SoundEngine engine, Action act)
    {
        engine.ControlSync();
        using var gate = new ManualResetEventSlim(false);
        bool parked = false;
        var before = engine.ControlTurn;
        engine.ControlTurn = () => { Volatile.Write(ref parked, true); gate.Wait(); before?.Invoke(); };
        engine.ControlWake();
        var spin = new SpinWait();
        while (!Volatile.Read(ref parked)) spin.SpinOnce();
        engine.ControlTurn = before;
        act();
        gate.Set();
        engine.ControlSync();
    }

    private static void AssertSame(float[] expected, float[] actual, string what)
    {
        for (int i = 0; i < expected.Length; i++)
            if (BitConverter.SingleToInt32Bits(expected[i]) != BitConverter.SingleToInt32Bits(actual[i]))
                Assert.Fail($"{what}: block {i / (Block * 2)}, sample {i % (Block * 2)}: {actual[i]:R} instead of {expected[i]:R}");
    }

    /// <summary>
    /// The detached engine through the same piece as <see cref="Reference"/>: in step with the control thread around
    /// the keys, left to itself (<paramref name="disturb"/> running) while the notes are held.
    /// </summary>
    private float[] Detached(OrganSound organ, int pipes, int held, int after, Action<SoundEngine>? disturb, bool wind = false)
    {
        using var engine = Engine(organ, wind);
        using var card = engine.Detach(Block)!;
        Assert.NotNull(card);
        Assert.True(engine.Detached);
        var all = new float[(1 + held + after) * Block * 2];
        Together(engine, () =>
        {
            card.Run(all.AsSpan(0, Block * 2), Block, 1, 0);
            engine.SetTremulant(0, true);
            for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        });
        // The first held blocks in step (the gains glide to where they stay), then the card alone, at its pace
        const int settle = 8;
        for (int b = 1; b <= settle; b++) Step(engine, card, all.AsSpan(b * Block * 2, Block * 2));
        Assert.Equal(pipes, engine.ActiveVoices);
        long turnsBefore = engine.ControlTurns;
        disturb?.Invoke(engine);
        int alone = held - 1 - settle;
        double worst = card.Run(all.AsSpan((settle + 1) * Block * 2, alone * Block * 2), Block, alone, PeriodMicros);
        long turns = engine.ControlTurns - turnsBefore;
        engine.ControlTurn = null;
        output.WriteLine($"{alone} blocks by the card alone: the longest took {worst:0.000} ms of {PeriodMicros / 1000.0:0.00}; control turns {turns}");
        Together(engine, () =>
        {
            card.Run(all.AsSpan(held * Block * 2, Block * 2), Block, 1, 0);
            for (int p = 0; p < pipes; p++) engine.PipeOff(p);
        });
        for (int b = held + 1; b <= held + after; b++) Step(engine, card, all.AsSpan(b * Block * 2, Block * 2));
        Assert.Equal(1 + held + after, card.Blocks);
        return all;
    }

    [Fact]
    public void The_card_asking_the_blocks_itself_plays_what_the_engine_asked_from_here_plays()
    {
        const int pipes = 300;
        var organ = NativeMixerTests.RandomOrgan(pipes);
        var expected = Reference(organ, pipes, held: 60, after: 40);
        var actual = Detached(organ, pipes, held: 60, after: 40, disturb: null);
        Assert.Contains(expected, s => Math.Abs(s) > 1e-3f);
        AssertSame(expected, actual, "detached");
    }

    [Fact]
    public void A_stalled_control_thread_changes_nothing_of_the_notes_held()
    {
        const int pipes = 300;
        var organ = NativeMixerTests.RandomOrgan(pipes);
        var expected = Reference(organ, pipes, held: 150, after: 30);
        int turn = 0;
        // Stopped for 200 ms (twenty buffers), three times, while the card goes on asking
        var actual = Detached(organ, pipes, held: 150, after: 30,
            disturb: engine => engine.ControlTurn = () => { if (++turn % 10 == 3) Thread.Sleep(200); });
        Assert.True(turn > 0);
        AssertSame(expected, actual, "with the control thread stalled");
    }

    /// <summary>
    /// A key goes up and the plan that says so lands three blocks late (the control thread was stopped after it had
    /// read where the note was): the release must start in phase with where the attack is by then, not where it had
    /// been. One pipe, a sine of 1024 frames a period held on its loop, its release the same sine going on: in phase
    /// the crossfade keeps the level; three blocks (a period and a half) out, attack and release cancel.
    /// Returns the lowest level through the crossfade over the level of the held note.
    /// </summary>
    private static double LevelThroughALateRelease()
    {
        const int period = 1024;
        var attack = Ripieno.Player.Engine.Samples.WavLoader.Decode(TestWav.Sine((double)Rate / period, 1.0, Rate, amplitude: 0.3, loops: [(8 * period, 40 * period - 1)]));
        var release = Ripieno.Player.Engine.Samples.WavLoader.Decode(TestWav.Sine((double)Rate / period, 1.0, Rate, amplitude: 0.3));
        var organ = new OrganSound
        {
            Pipes =
            [
                new PipeSound
                {
                    Attacks = [new AttackSection { Sample = attack }],
                    Releases = [new ReleaseSection { Sample = release, CrossfadeMs = 100, Aligner = ReleaseAlignTable.Compute(release, 0, maxAmplitude: 10000, maxDerivative: 64) }],
                    Gain = 1f, MidiKey = 60, Windchest = 0,
                },
            ],
            WindchestCount = 1,
            Tremulants = [],
            WindchestTremulants = [[]],
        };
        using var engine = new SoundEngine(Rate) { MasterGain = 0.5f, RandomDetuneCents = 0f, MixThreads = 1 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        using var card = engine.Detach(Block)!;
        const int held = 40, after = 16;
        var all = new float[(held + after) * Block * 2];
        var scratch = new float[3 * Block * 2];
        Together(engine, () => { card.Run(scratch.AsSpan(0, Block * 2), Block, 1, 0); engine.PipeOn(0); });
        for (int b = 0; b < held; b++) Step(engine, card, all.AsSpan(b * Block * 2, Block * 2));
        // The control thread has read the last block; before it plans, the card plays three more
        Together(engine, () =>
        {
            engine.ControlBeforePlan = () => { engine.ControlBeforePlan = null; card.Run(scratch, Block, 3, 0); };
            engine.PipeOff(0);
        });
        for (int b = held; b < held + after; b++) Step(engine, card, all.AsSpan(b * Block * 2, Block * 2));

        // The level over one period, sliding: whatever the phase, a steady sine gives the same number
        double Level(int frame)
        {
            double sum = 0;
            for (int i = 0; i < period; i++) sum += (double)all[2 * (frame + i)] * all[2 * (frame + i)];
            return Math.Sqrt(sum / period);
        }
        double steady = Level((held - 4) * Block), lowest = double.MaxValue;
        for (int frame = held * Block; frame + period <= (held + after) * Block; frame += 128) lowest = Math.Min(lowest, Level(frame));
        Assert.True(steady > 1e-3, "the held note is silent");
        return lowest / steady;
    }

    [Fact]
    public void A_release_whose_plan_lands_late_still_starts_in_phase_with_the_attack()
    {
        // The release is started by the engine itself, from where the attack is when the key up is taken (keys.rs)
        double level = LevelThroughALateRelease();
        output.WriteLine($"lowest level through the crossfade over the held note: {level:0.000}");
        Assert.True(level > 0.9, $"the level falls to {level:0.000} of the held note: the release is not in phase");
    }

    /// <summary>The biggest difference between two renderings, over the peak of the first.</summary>
    private static double Apart(float[] expected, float[] actual)
    {
        float peak = expected.Max(Math.Abs);
        double worst = 0;
        for (int i = 0; i < expected.Length; i++) worst = Math.Max(worst, Math.Abs(expected[i] - actual[i]) / peak);
        return worst;
    }

    [Fact]
    public void A_tremulant_goes_on_beating_while_the_control_thread_is_stopped()
    {
        const int pipes = 200;
        var organ = NativeMixerTests.RandomOrgan(pipes, tremulant: true);
        var expected = Reference(organ, pipes, held: 60, after: 20);
        // One stop of 150 ms (fourteen buffers, most of a beat of the tremulant) as soon as the card is left alone
        Action<SoundEngine> stall = engine =>
        {
            int stalled = 0;
            engine.ControlTurn = () => { if (Interlocked.Exchange(ref stalled, 1) == 0) Thread.Sleep(150); };
        };
        // The tremulant beats in the engine itself (wind.rs): what the control thread does changes nothing of it
        var actual = Detached(organ, pipes, held: 60, after: 20, disturb: stall);
        Assert.True(Apart(expected, Reference(NativeMixerTests.RandomOrgan(pipes), pipes, held: 60, after: 20)) > 1e-2, "the tremulant is not heard: the test proves nothing");
        AssertSame(expected, actual, "with the control thread stopped");
    }

    [Fact]
    public void Garbage_collections_change_nothing_of_the_notes_held() => Collections(wind: false);

    [Fact]
    public void With_the_wind_moving_garbage_collections_are_not_heard() => Collections(wind: true);

    private void Collections(bool wind)
    {
        const int pipes = 300;
        var organ = NativeMixerTests.RandomOrgan(pipes);
        var expected = Reference(organ, pipes, held: 200, after: 30, wind);
        bool stop = false;
        int collections = 0;
        Thread? collector = null;
        float[] actual;
        try
        {
            actual = Detached(organ, pipes, held: 200, after: 30, wind: wind, disturb: _ =>
            {
                // A heap worth walking, and blocking collections of it one after the other
                collector = new Thread(() =>
                {
                    var live = new List<object[]>();
                    for (int i = 0; i < 2000; i++) live.Add(new object[2000]);
                    var random = new Random(1);
                    while (!Volatile.Read(ref stop))
                    {
                        for (int i = 0; i < 200; i++) live[random.Next(live.Count)] = new object[2000];
                        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                        collections++;
                    }
                }) { IsBackground = true };
                collector.Start();
            });
        }
        finally
        {
            Volatile.Write(ref stop, true);
            collector?.Join();
        }
        output.WriteLine($"{collections} blocking collections while the card played");
        Assert.True(collections > 0);
        // With the wind too: the reservoirs move in the engine, block by block (wind.rs), whatever .NET is doing
        AssertSame(expected, actual, "with collections going on");
    }

    [Fact]
    public void Keys_pressed_while_the_card_plays_start_and_stop_their_notes()
    {
        const int pipes = 50;
        var organ = NativeMixerTests.RandomOrgan(pipes);
        using var engine = Engine(organ);
        using var card = engine.Detach(Block)!;
        var capture = new float[100 * Block * 2];
        // The card on a thread of its own, at its pace; the keys from here, as the MIDI thread would
        var playing = new Thread(() => card.Run(capture, Block, 100, PeriodMicros));
        playing.Start();
        // Counted in buffers played, not on the clock: on a busy PC the card's thread may start late
        SpinWait.SpinUntil(() => card.Blocks >= 10);
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        playing.Join();
        engine.ControlSync();
        Assert.Equal(pipes, engine.ActiveVoices);
        Assert.Contains(capture.AsSpan(98 * Block * 2).ToArray(), s => Math.Abs(s) > 1e-4f);
        Assert.True(capture.AsSpan(0, 5 * Block * 2).ToArray().All(s => s == 0f), "sound before any key");

        engine.AllNotesOff();
        engine.ControlSync();
        card.Run(capture, Block, 30, PeriodMicros);
        engine.ControlSync();
        Assert.Equal(0, engine.ActiveVoices);
        Assert.True(capture.AsSpan(28 * Block * 2, 2 * Block * 2).ToArray().All(s => s == 0f), "sound after all notes off");
    }

    [Fact]
    public void A_key_pressed_between_two_buffers_sounds_in_the_next_one()
    {
        var organ = NativeMixerTests.RandomOrgan(10);
        using var engine = Engine(organ);
        using var card = engine.Detach(Block)!;
        var block = new float[Block * 2];
        engine.ControlSync();
        for (int i = 0; i < 5; i++) Step(engine, card, block);
        // The plan of the next buffer is already handed over; the key makes the control thread hand over another
        engine.PipeOn(3);
        var wait = Stopwatch.StartNew();
        engine.ControlSync();
        card.Run(block, Block, 1, 0);
        Assert.Contains(block, s => s != 0f);
        output.WriteLine($"the key was in the plan after {wait.Elapsed.TotalMilliseconds:0.000} ms");
    }

    [Fact]
    public void What_the_card_plays_can_be_read_back_for_the_recorder()
    {
        const int pipes = 40;
        var organ = NativeMixerTests.RandomOrgan(pipes);
        using var engine = Engine(organ);
        using var card = engine.Detach(Block)!;
        engine.ControlSync();
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        engine.ControlSync();
        var played = new float[20 * Block * 2];
        var read = new float[played.Length + 64];
        card.Run(played, Block, 3, 0);            // not kept: nobody asked
        Assert.Equal(0, card.Read(read));
        card.Tapped = true;
        card.Run(played, Block, 20, 0);
        int frames = card.Read(read.AsSpan(0, 7 * Block * 2 + 2));      // in two goes, the first not a whole number of buffers
        frames += card.Read(read.AsSpan(frames * 2));
        Assert.Equal(20 * Block, frames);
        Assert.Equal(played, read.AsSpan(0, played.Length).ToArray());
        Assert.Contains(played, s => Math.Abs(s) > 1e-4f);
        Assert.Equal(0, card.Dropped);
    }

    [Fact]
    public void Sound_made_here_is_added_to_what_the_card_plays_and_recorded_only_when_asked()
    {
        // The metronome's way: clicks made here ahead of time, added by the card to what the engine renders
        using var engine = Engine(NativeMixerTests.RandomOrgan(4));
        using var card = engine.Detach(Block)!;
        engine.ControlSync();
        card.Tapped = true;
        var extra = new float[3 * Block * 2 + 200];        // not a whole number of buffers
        for (int i = 0; i < extra.Length; i++) extra[i] = (i % 97 - 48) / 100f;
        var played = new float[5 * Block * 2];
        var read = new float[played.Length];

        Assert.Equal(extra.Length / 2, card.WriteExtra(extra));
        Assert.Equal(extra.Length / 2, card.ExtraQueued);
        card.Run(played, Block, 5, 0);
        Assert.Equal(0, card.ExtraQueued);
        Assert.Equal(extra, played.AsSpan(0, extra.Length).ToArray());
        Assert.True(played.AsSpan(extra.Length).ToArray().All(s => s == 0f), "sound after the queue ran out");
        Assert.Equal(5 * Block, card.Read(read));
        Assert.True(read.All(s => s == 0f), "the extra sound was recorded without being asked");

        card.ExtraRecorded = true;
        card.WriteExtra(extra);
        card.Run(played, Block, 5, 0);
        Assert.Equal(5 * Block, card.Read(read));
        Assert.Equal(played, read);
        Assert.Equal(extra, read.AsSpan(0, extra.Length).ToArray());
    }

    [Fact]
    public void After_the_card_is_gone_the_engine_is_asked_from_here_again()
    {
        const int pipes = 60;
        var organ = NativeMixerTests.RandomOrgan(pipes);
        using var engine = Engine(organ);
        var block = new float[Block * 2];
        var card = engine.Detach(Block)!;
        engine.ControlSync();
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        engine.ControlSync();
        for (int i = 0; i < 5; i++) Step(engine, card, block);
        engine.Render(block);
        Assert.True(block.All(s => s == 0f), "Render gave sound while the card had the engine");
        card.Dispose();
        Assert.False(engine.Detached);
        engine.Render(block);
        Assert.Equal(pipes, engine.ActiveVoices);
        Assert.Contains(block, s => Math.Abs(s) > 1e-4f);
    }
}
