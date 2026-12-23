using System.Diagnostics;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>The native engine mixing over the cores (mixer.rs), seen through the whole engine.</summary>
public class MixingThreadsTests(ITestOutputHelper output)
{
    private const int Rate = 48000;
    private const int Block = 512;

    /// <summary>An organ of <paramref name="pipes"/> random pipes over a pool of random samples (16/24 bit, mono/stereo).</summary>
    private static OrganSound RandomOrgan(int pipes, int seed = 7, int windchests = 4)
    {
        var random = new Random(seed);
        var pool = new SampleData[48];
        for (int i = 0; i < pool.Length; i++)
        {
            double hz = 60 * Math.Pow(2, random.NextDouble() * 6);
            int frames = (int)(0.15 * Rate);
            pool[i] = WavLoader.Decode(TestWav.Sine(hz, 0.15, Rate, bits: i % 2 == 0 ? 16 : 24, channels: i % 3 == 0 ? 2 : 1,
                amplitude: 0.3, loops: [(1000, frames - 100)]));
        }
        var sounds = new PipeSound?[pipes];
        for (int p = 0; p < pipes; p++)
            sounds[p] = new PipeSound
            {
                Attacks = [new AttackSection { Sample = pool[random.Next(pool.Length)] }],
                PitchCents = (float)(random.NextDouble() * 2400 - 1200),
                Gain = (float)(0.2 + random.NextDouble() * 0.8),
                MidiKey = 36 + random.Next(61),
                Windchest = random.Next(windchests),
            };
        return new OrganSound
        {
            Pipes = sounds,
            WindchestCount = windchests,
            WindchestTremulants = Enumerable.Range(0, windchests).Select(_ => Array.Empty<int>()).ToArray(),
        };
    }

    private static SoundEngine Engine(OrganSound organ, int threads, int maxVoices = 4096)
    {
        var engine = new SoundEngine(Rate, maxVoices) { MasterGain = 0.01f, RandomDetuneCents = 1f, MixThreads = threads };
        engine.SetOrgan(organ);
        engine.Render(new float[Block * 2]);
        return engine;
    }

    private static void AllOn(SoundEngine engine, int pipes)
    {
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
    }

    [Fact]
    public void Multicore_output_equals_single_core_within_summation_order_error()
    {
        const int pipes = 2000;
        var organ = RandomOrgan(pipes);
        using var single = Engine(organ, threads: 1);
        using var multi = Engine(organ, threads: 0);
        AllOn(single, pipes);
        AllOn(multi, pipes);

        var a = new float[Block * 2];
        var b = new float[Block * 2];
        double worst = 0;
        for (int block = 0; block < 40; block++)
        {
            single.Render(a);
            multi.Render(b);
            float peak = 0;
            for (int i = 0; i < a.Length; i++) peak = Math.Max(peak, Math.Abs(a[i]));
            for (int i = 0; i < a.Length; i++) worst = Math.Max(worst, Math.Abs(a[i] - b[i]) / Math.Max(peak, 1e-3f));
            Assert.Equal(single.ActiveVoices, multi.ActiveVoices);
        }
        output.WriteLine($"threads used: {multi.MixThreadsUsed}, worst relative difference {worst:E2}, {single.ActiveVoices} voices");
        Assert.True(single.ActiveVoices >= pipes, $"only {single.ActiveVoices} voices active");
        Assert.True(worst < 1e-5, $"relative difference {worst:E2}");
    }

    [Fact]
    public void Voices_that_end_during_a_parallel_block_are_stopped_exactly_once()
    {
        // Short unlooped samples: 300 voices die inside the same few blocks, on whichever thread mixed them
        var sample = WavLoader.Decode(TestWav.Sine(440, 0.03, Rate));
        var pipes = Enumerable.Range(0, 300).Select(_ => (PipeSound?)new PipeSound { Attacks = [new AttackSection { Sample = sample }] }).ToArray();
        var organ = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };
        using var engine = Engine(organ, threads: 0);
        AllOn(engine, 300);
        var buffer = new float[Block * 2];
        engine.Render(buffer);
        Assert.Equal(300, engine.ActiveVoices);
        for (int i = 0; i < 6; i++) engine.Render(buffer);
        Assert.Equal(0, engine.ActiveVoices);

        // and the pool is reusable: every pipe sounds again
        AllOn(engine, 300);
        engine.Render(buffer);
        Assert.Equal(300, engine.ActiveVoices);
    }

    [Fact]
    public void Render_does_not_allocate_after_warm_up_on_any_thread()
    {
        const int pipes = 1500;
        var organ = RandomOrgan(pipes);
        using var engine = Engine(organ, threads: 0);
        AllOn(engine, pipes);
        var buffer = new float[Block * 2];
        for (int i = 0; i < 20; i++) engine.Render(buffer);
        Assert.True(engine.ActiveVoices >= pipes);

        // The mixing threads are native: only the thread asking for the blocks can allocate
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) engine.Render(buffer);
        long after = GC.GetAllocatedBytesForCurrentThread();
        output.WriteLine($"audio thread {after - before} bytes over 200 blocks ({engine.MixThreadsUsed} threads)");
        Assert.Equal(0, after - before);
    }

    [Fact]
    public void Few_voices_stay_on_the_audio_thread()
    {
        var organ = RandomOrgan(20);
        using var engine = Engine(organ, threads: 0);
        AllOn(engine, 20);
        engine.Render(new float[Block * 2]);
        engine.Render(new float[Block * 2]);
        Assert.Equal(20, engine.ActiveVoices);
        Assert.Equal(1, engine.MixThreadsUsed);
    }

    [Fact]
    public void Scaling_benchmark_reports_time_per_block_and_speeds_up_with_four_threads()
    {
        int cores = Environment.ProcessorCount;
        int maxThreads = Math.Min(cores, 9);
        var threadCounts = new[] { 1, 2, 4, maxThreads }.Where(t => t <= maxThreads).Distinct().ToArray();
        double blockMs = Block * 1000.0 / Rate;
        output.WriteLine($"ProcessorCount {cores}, block {Block} frames = {blockMs:0.00} ms at {Rate} Hz");
        var buffer = new float[Block * 2];
        double speedup4At2000 = 0;

        foreach (int pipes in new[] { 500, 1000, 2000, 4000 })
        {
            var organ = RandomOrgan(pipes);
            double singleMs = 0;
            foreach (int threads in threadCounts)
            {
                using var engine = Engine(organ, threads, maxVoices: 4096);
                AllOn(engine, pipes);
                for (int i = 0; i < 30; i++) engine.Render(buffer);   // warm up: JIT, workers, caches
                const int blocks = 200;
                double best = double.MaxValue, total = 0;
                for (int run = 0; run < 3; run++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < blocks; i++) engine.Render(buffer);
                    double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / blocks;
                    best = Math.Min(best, ms);
                    total += ms;
                }
                if (threads == 1) singleMs = best;
                double speedup = singleMs / best;
                if (threads == 4 && pipes == 2000) speedup4At2000 = speedup;
                output.WriteLine($"{pipes,5} voices x {threads} thread(s) (used {engine.MixThreadsUsed}): " +
                    $"best {best:0.000} ms/block = {best / blockMs * 100:0.0}% of the block, avg {total / 3:0.000} ms, " +
                    $"speedup x{speedup:0.00}");
            }
        }

        if (cores >= 4) Assert.True(speedup4At2000 >= 1.5, $"4 threads at 2000 voices: x{speedup4At2000:0.00}");
        else output.WriteLine("fewer than 4 cores: speedup not asserted");
    }

    [Fact]
    public async Task Stress_voices_starting_and_stopping_at_random_for_ten_thousand_blocks()
    {
        const int pipes = 600;
        var organ = RandomOrgan(pipes);
        int blocksDone = 0;
        var task = Task.Run(() =>
        {
            using var engine = Engine(organ, threads: 0);
            var random = new Random(3);
            var buffer = new float[Block * 2];
            int peakVoices = 0;
            for (int block = 0; block < 10_000; block++)
            {
                Volatile.Write(ref blocksDone, block);
                int events = random.Next(0, 24);
                for (int e = 0; e < events; e++)
                {
                    int pipe = random.Next(pipes);
                    if (random.Next(3) == 0) engine.PipeOff(pipe); else engine.PipeOn(pipe);
                }
                if (block % 997 == 0) engine.AllNotesOff();
                if (block % 2000 == 1000) engine.MixThreads = random.Next(1, 5);
                if (block % 2000 == 0) engine.MixThreads = 0;
                engine.Render(buffer);
                peakVoices = Math.Max(peakVoices, engine.ActiveVoices);
                for (int i = 0; i < buffer.Length; i += 97) if (float.IsNaN(buffer[i])) throw new InvalidOperationException($"NaN at block {block}");
            }
            return peakVoices;
        });
        // A deadlock is a run that stops going on, not a run that is slow: on a busy PC the ten thousand blocks took more
        // than the two minutes this used to allow (11 Nov 2026, full suite beside other builds) with nothing stuck
        int seen = -1;
        while (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(30))) != task)
        {
            int now = Volatile.Read(ref blocksDone);
            Assert.True(now > seen, $"deadlock: the stress run stood still for 30 seconds at block {now}");
            seen = now;
        }
        int peak = await task;
        output.WriteLine($"peak voices {peak}");
        Assert.True(peak > 48, "the stress never reached the parallel path (MIN_VOICES_FOR_PARALLEL in mixer.rs)");
    }

    [Fact]
    public void Dispose_stops_the_engine_and_rendering_afterwards_gives_silence()
    {
        const int pipes = 300;
        var organ = RandomOrgan(pipes);
        var engine = Engine(organ, threads: 0);
        AllOn(engine, pipes);
        var buffer = new float[Block * 2];
        engine.Render(buffer);
        Assert.True(engine.MixThreadsUsed > 1 || Environment.ProcessorCount < 2);
        engine.Dispose();
        Array.Fill(buffer, 1f);
        engine.Render(buffer);
        Assert.All(buffer, s => Assert.Equal(0f, s));
        engine.Dispose(); // twice is harmless
    }
}
