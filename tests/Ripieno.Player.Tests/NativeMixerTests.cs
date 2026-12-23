using System.Diagnostics;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>
/// The whole engine (native since 21 Nov 2026, the C# mixing removed): the same notes on one thread and over the cores,
/// with every feature the mixing has to handle, give the same output up to the order of the sums.
/// </summary>
public class NativeMixerTests(ITestOutputHelper output)
{
    private const int Rate = 48000;
    private const int Block = 512;

    /// <summary>Random pipes over random samples (16/24 bit, mono/stereo, looped), some with a release sample.</summary>
    /// <param name="tremulant">Every windchest under one tremulant (number 0): a quarter of the volume, six beats a second.</param>
    internal static OrganSound RandomOrgan(int pipes, int seed = 7, int windchests = 4, bool tremulant = false)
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
        var tails = new SampleData[8];
        for (int i = 0; i < tails.Length; i++)
            tails[i] = WavLoader.Decode(TestWav.Sine(110 * (i + 1), 0.2, Rate, bits: i % 2 == 0 ? 24 : 16, channels: i % 2 + 1, amplitude: 0.2));
        var sounds = new PipeSound?[pipes];
        for (int p = 0; p < pipes; p++)
            sounds[p] = new PipeSound
            {
                Attacks = [new AttackSection { Sample = pool[random.Next(pool.Length)] }],
                Releases = p % 3 == 0 ? [Aligned(tails[random.Next(tails.Length)])] : [],
                PitchCents = (float)(random.NextDouble() * 2400 - 1200),
                Gain = (float)(0.2 + random.NextDouble() * 0.8),
                MidiKey = 36 + random.Next(61),
                Windchest = random.Next(windchests),
            };
        return new OrganSound
        {
            Pipes = sounds,
            WindchestCount = windchests,
            Tremulants = tremulant ? [new TremulantSettings(IsWave: false, PeriodMs: 160, StartRate: 40, StopRate: 40, AmpModDepth: 25)] : [],
            WindchestTremulants = Enumerable.Range(0, windchests).Select(_ => tremulant ? new[] { 0 } : Array.Empty<int>()).ToArray(),
        };
    }

    /// <summary>A release started in phase with the attack it follows, as the loader sets them up.</summary>
    private static ReleaseSection Aligned(SampleData tail) =>
        new() { Sample = tail, Aligner = ReleaseAlignTable.Compute(tail, 0, maxAmplitude: 22000, maxDerivative: 6000) };


    private static SoundEngine Engine(OrganSound organ, int threads)
    {
        var engine = new SoundEngine(Rate) { MasterGain = 0.01f, RandomDetuneCents = 1f, MixThreads = threads };
        // Everything the mixing must handle: simulated stereo, loops smoothed, releases going on, the swell box
        engine.SimulatedStereoWidth = 0.6f;
        engine.SmoothLoops = true;
        engine.ExtendReleases = true;
        engine.SetOrgan(organ);
        engine.Render(new float[Block * 2]);
        return engine;
    }

    /// <summary>The same notes on both engines for <paramref name="blocks"/> blocks; returns the worst difference relative to the peak.</summary>
    private double PlayBoth(SoundEngine one, SoundEngine other, int pipes, int blocks)
    {
        var random = new Random(3);
        var a = new float[Block * 2];
        var b = new float[Block * 2];
        double worst = 0;
        int peakVoices = 0;
        for (int block = 0; block < blocks; block++)
        {
            int events = block == 0 ? pipes : random.Next(0, 40);
            for (int e = 0; e < events; e++)
            {
                int pipe = block == 0 ? e : random.Next(pipes);
                bool off = block > 0 && random.Next(3) == 0;
                if (off) { one.PipeOff(pipe); other.PipeOff(pipe); }
                else { one.PipeOn(pipe); other.PipeOn(pipe); }
            }
            if (block % 9 == 4)
            {
                float closed = (float)random.NextDouble();
                one.SetWindchestClosed(1, closed);
                other.SetWindchestClosed(1, closed);
                one.SetWindchestGain(2, 1f - 0.5f * closed);
                other.SetWindchestGain(2, 1f - 0.5f * closed);
            }
            one.Render(a);
            other.Render(b);
            Assert.Equal(one.ActiveVoices, other.ActiveVoices);
            peakVoices = Math.Max(peakVoices, one.ActiveVoices);
            float peak = 0;
            for (int i = 0; i < a.Length; i++) peak = Math.Max(peak, Math.Abs(a[i]));
            for (int i = 0; i < a.Length; i++)
            {
                Assert.True(float.IsFinite(b[i]), $"block {block}, sample {i}: {b[i]}");
                worst = Math.Max(worst, Math.Abs(a[i] - b[i]) / Math.Max(peak, 1e-3f));
            }
        }
        output.WriteLine($"{blocks} blocks, up to {peakVoices} voices, threads {other.MixThreadsUsed}, worst relative difference {worst:E2}");
        Assert.True(peakVoices >= pipes, $"only {peakVoices} voices");
        return worst;
    }

    [Fact]
    public void The_dll_is_beside_the_tests() => Assert.True(NativeAudio.Available);

    [Fact]
    public void Over_the_cores_the_mix_differs_from_one_thread_only_by_the_order_of_the_sums()
    {
        const int pipes = 2000;
        var organ = RandomOrgan(pipes);
        using var single = Engine(organ, threads: 1);
        using var multi = Engine(organ, threads: 0);
        double worst = PlayBoth(single, multi, pipes, blocks: 300);
        Assert.True(multi.MixThreadsUsed > 1 || Environment.ProcessorCount < 2, "the native mixer stayed on one thread");
        Assert.True(worst < 1e-5, $"relative difference {worst:E2}");
    }

    [Fact]
    public void Simulated_microphones_get_their_voices_in_the_second_lane_on_every_thread()
    {
        // Half of the pipes feed a simulation (a response of one tap): the lanes must be filled the same way
        const int pipes = 400;
        var organ = RandomOrgan(pipes);
        var feed = Enumerable.Range(0, pipes).Select(p => p % 2 == 0).ToArray();
        using var single = Engine(organ, threads: 1);
        using var multi = Engine(organ, threads: 0);
        foreach (var engine in new[] { single, multi })
        {
            var impulse = new float[100];
            impulse[44] = 1;
            engine.SetMicrophoneSimulation(organ, new MicrophoneSimulation("DIR", ["DIST"], feed, new ImpulseResponse(impulse, impulse.ToArray(), Rate), ""));
            var wait = Stopwatch.StartNew();
            while (engine.MicrophoneSimulationBuilding && wait.Elapsed.TotalSeconds < 20) Thread.Sleep(5);
            Assert.False(engine.MicrophoneSimulationBuilding);
        }
        double worst = PlayBoth(single, multi, pipes, blocks: 120);
        Assert.True(multi.SimulatingMicrophones);
        Assert.True(worst < 1e-5, $"relative difference {worst:E2}");
    }

    [Fact]
    public void Rendering_allocates_nothing()
    {
        const int pipes = 1500;
        var organ = RandomOrgan(pipes);
        using var engine = Engine(organ, threads: 0);
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        var buffer = new float[Block * 2];
        for (int i = 0; i < 20; i++) engine.Render(buffer);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) engine.Render(buffer);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}