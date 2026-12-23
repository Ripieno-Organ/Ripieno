using System.Diagnostics;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// A signal through the whole native engine: an organ of one pipe whose sample is the signal, played once at unity gain
/// from the first frame. What the engine adds after the voices (the reverb stage, the simulated microphones) is then
/// the output less the same engine's output with nothing set (<see cref="Dry"/>). Since 21 Nov 2026 the stages live only
/// in the native engine, so their tests go through it.
/// </summary>
internal sealed class ThroughEngine : IDisposable
{
    public const int Rate = 48000;

    public SoundEngine Engine { get; }

    /// <param name="mono">The signal, full scale = 1 (stored at 24 bit, so the dry output is its 24-bit rounding).</param>
    /// <param name="looped">Played on and on (the whole signal is the loop).</param>
    public ThroughEngine(double[] mono, bool looped = false)
    {
        var sample = WavLoader.Decode(TestWav.Build(mono, Rate, 24, 1, loops: looped ? [(0, mono.Length - 1)] : null));
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], Releases = [], MidiKey = 69 }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        Engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1, ReverbTailOnAudioThread = true };
        Engine.SetOrgan(organ);
        Engine.Render(new float[2 * 256]);   // installs the organ (events queued before that are dropped)
    }

    /// <summary>The reverb of <paramref name="settings"/>, waited for until the engine has it.</summary>
    public ThroughEngine With(ReverbSettings settings)
    {
        Engine.SetReverb(settings);
        return Wait();
    }

    /// <summary>A hand-made response as the reverb, waited for.</summary>
    public ThroughEngine With(Func<ConvolutionReverb?> build)
    {
        Engine.SetReverb(build);
        return Wait();
    }

    private ThroughEngine Wait()
    {
        var clock = Stopwatch.StartNew();
        while (Engine.ReverbBuilding && clock.ElapsedMilliseconds < 20000) Thread.Sleep(2);
        Assert.False(Engine.ReverbBuilding);
        Assert.Null(Engine.ReverbError);
        return this;
    }

    /// <summary>Starts the signal at the next block.</summary>
    public ThroughEngine Start()
    {
        Engine.PipeOn(0);
        return this;
    }

    /// <summary><paramref name="frames"/> frames of output (interleaved stereo) in blocks of <paramref name="block"/>.</summary>
    public float[] Play(int frames, int block = 512)
    {
        var all = new float[2 * frames];
        var buffer = new float[2 * block];
        for (int at = 0; at < frames; at += block)
        {
            int n = Math.Min(block, frames - at);
            Engine.Render(buffer.AsSpan(0, 2 * n));
            buffer.AsSpan(0, 2 * n).CopyTo(all.AsSpan(2 * at));
        }
        return all;
    }

    /// <summary>The same signal through an engine with nothing after the voices: what the stages are measured against.</summary>
    public static float[] Dry(double[] mono, int frames, bool looped = false, int block = 512)
    {
        using var plain = new ThroughEngine(mono, looped);
        return plain.Start().Play(frames, block);
    }

    public void Dispose() => Engine.Dispose();
}
