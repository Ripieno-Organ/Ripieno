using Ripieno.Core.Audio;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The simulated stereo with the room (StereoPlaces, places.rs) through the whole engine.</summary>
public class StereoRoomTests
{
    private const int Rate = 48000;

    private static PipeSound Pipe(int midiKey, int channels = 1)
    {
        int period = Rate / 480, frames = Rate / 2;
        var sample = WavLoader.Decode(TestWav.Sine(480, 0.5, Rate, channels: channels, loops: [(period * 2, period * 2 + (frames - period * 4) / period * period - 1)]));
        return new PipeSound { Attacks = [new AttackSection { Sample = sample }], MidiKey = midiKey };
    }

    private static SoundEngine EngineWith(bool room, params PipeSound[] pipes)
    {
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, SimulatedStereoRoom = room, SimulatedStereoWidth = room ? 1f : 0f };
        engine.Wind.Enabled = false;
        engine.SetOrgan(new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] });
        // The seats are worked out beside the blocks: asked at the first one, used from the next
        Render(engine, 0.05);
        engine.WaitForStereoRoom();
        Render(engine, 0.05);
        return engine;
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512) engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    /// <summary>RMS of the two sides over the last half of the buffer.</summary>
    private static (double L, double R) Levels(float[] stereo)
    {
        double l = 0, r = 0;
        int from = stereo.Length / 4, n = stereo.Length / 2 - from;
        for (int f = from; f < stereo.Length / 2; f++) { l += stereo[2 * f] * stereo[2 * f]; r += stereo[2 * f + 1] * stereo[2 * f + 1]; }
        return (Math.Sqrt(l / n), Math.Sqrt(r / n));
    }

    [Fact]
    public void AHeldPipeKeepsItsLoudnessOnEachSideOfItsPlace()
    {
        using var plain = EngineWith(false, Pipe(48));
        plain.PipeOn(0);
        double mono = Levels(Render(plain, 1.0)).L;

        using var engine = EngineWith(true, Pipe(48));
        Assert.Equal(1, engine.StereoRoomPipes);
        engine.PipeOn(0);
        var got = Levels(Render(engine, 1.0));
        // Key 48 at full width stands in the leftmost place: each side at that place's pan, whatever its tail does to 480 Hz
        var pan = StereoPlaces.Pan(0);
        Assert.InRange(20 * Math.Log10(got.L / (mono * pan[0])), -0.3, 0.3);
        Assert.InRange(20 * Math.Log10(got.R / (mono * pan[1])), -0.3, 0.3);
    }

    [Fact]
    public void TheTailRingsOnAfterThePipeStops()
    {
        using var plain = EngineWith(false, Pipe(48));
        using var engine = EngineWith(true, Pipe(48));
        foreach (var e in new[] { plain, engine })
        {
            e.PipeOn(0);
            Render(e, 0.5);
            e.AllNotesOff();
        }
        // Past the release crossfade: the plain engine is silent, the room still gives its tail
        Render(plain, 0.1);
        Render(engine, 0.1);
        double Sum(float[] x) => x.Sum(v => v * (double)v);
        double dry = Sum(Render(plain, 0.1)), wet = Sum(Render(engine, 0.1));
        Assert.True(wet > 100 * dry + 1e-9, $"dry {dry:e2} wet {wet:e2}");
    }

    [Fact]
    public void TheSwitchGivesTheSoundAsRecorded()
    {
        using var engine = EngineWith(true, Pipe(48));
        engine.EnrichmentBypassed = true;
        engine.PipeOn(0);
        var levels = Levels(Render(engine, 0.5));
        Assert.Equal(levels.L, levels.R, 1e-6);
    }

    [Fact]
    public void StereoSamplesHaveNoPlace()
    {
        using var engine = EngineWith(true, Pipe(48, channels: 2));
        Assert.Equal(0, engine.StereoRoomPipes);
        engine.PipeOn(0);
        var levels = Levels(Render(engine, 0.5));
        Assert.Equal(levels.L, levels.R, 1e-6);
    }
}
