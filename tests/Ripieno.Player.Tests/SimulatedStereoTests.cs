using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SimulatedStereoTests
{
    private const int Rate = 48000;

    private static PipeSound Pipe(int midiKey, int channels = 1) => new()
    {
        Attacks = [new AttackSection { Sample = LoopedSine(480, channels) }],
        MidiKey = midiKey,
    };

    private static SampleData LoopedSine(double hz, int channels)
    {
        int period = (int)Math.Round(Rate / hz);
        int frames = Rate / 2;
        int periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(hz, 0.5, Rate, channels: channels, loops: [(period * 2, period * 2 + periods * period - 1)]));
    }

    private static SoundEngine EngineWith(params PipeSound[] pipes)
    {
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] });
        return engine;
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512)
            engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    /// <summary>RMS of the left and right channel over the last half of the buffer.</summary>
    private static (double L, double R) Levels(float[] stereo)
    {
        double l = 0, r = 0;
        int from = stereo.Length / 4;
        for (int f = from; f < stereo.Length / 2; f++) { l += stereo[2 * f] * stereo[2 * f]; r += stereo[2 * f + 1] * stereo[2 * f + 1]; }
        int n = stereo.Length / 2 - from;
        return (Math.Sqrt(l / n), Math.Sqrt(r / n));
    }

    [Fact]
    public void CSideIsLeftAndCSharpSideRight()
    {
        Assert.True(SimulatedStereo.PanOf(Pipe(60)) < 0);
        Assert.True(SimulatedStereo.PanOf(Pipe(61)) > 0);
        Assert.True(SimulatedStereo.PanOf(Pipe(62)) < 0);
    }

    [Fact]
    public void BassStandsOutsideTrebleInside()
    {
        Assert.Equal(-1f, SimulatedStereo.PanOf(Pipe(36)));
        Assert.True(Math.Abs(SimulatedStereo.PanOf(Pipe(36))) > Math.Abs(SimulatedStereo.PanOf(Pipe(60))));
        Assert.True(Math.Abs(SimulatedStereo.PanOf(Pipe(60))) > Math.Abs(SimulatedStereo.PanOf(Pipe(96))));
        Assert.True(Math.Abs(SimulatedStereo.PanOf(Pipe(96))) > 0);
    }

    [Fact]
    public void NoisesStayInTheMiddle() =>
        Assert.Equal(0f, SimulatedStereo.PanOf(new PipeSound { Attacks = [], MidiKey = 37, NoiseKind = GoNoiseKind.Blower }));

    [Theory]
    [InlineData(0f)]
    [InlineData(0.4f)]
    [InlineData(-1f)]
    public void GainsKeepThePower(float pan)
    {
        var (l, r) = SimulatedStereo.Gains(pan);
        Assert.Equal(2.0, l * l + r * r, 1e-5);
        if (pan == 0f) { Assert.Equal(1f, l, 1e-6f); Assert.Equal(1f, r, 1e-6f); }
    }

    [Fact]
    public void EngineSpreadsMonoPipesOverTheWidth()
    {
        var engine = EngineWith(Pipe(48), Pipe(49));
        engine.SimulatedStereoWidth = 1f;
        Render(engine, 0.1);

        engine.PipeOn(0);
        var c = Levels(Render(engine, 0.5));
        Assert.True(c.L > 2 * c.R, $"C pipe L {c.L:0.000} R {c.R:0.000}");
        engine.AllNotesOff();
        Render(engine, 0.3);

        engine.PipeOn(1);
        var cSharp = Levels(Render(engine, 0.5));
        Assert.True(cSharp.R > 2 * cSharp.L, $"C# pipe L {cSharp.L:0.000} R {cSharp.R:0.000}");
    }

    [Fact]
    public void WidthZeroAndBypassLeaveMonoCentred()
    {
        var engine = EngineWith(Pipe(48));
        engine.PipeOn(0);
        var off = Levels(Render(engine, 0.5));
        Assert.Equal(off.L, off.R, 1e-6);

        engine.SimulatedStereoWidth = 1f;
        engine.EnrichmentBypassed = true;
        var bypassed = Levels(Render(engine, 0.5));
        Assert.Equal(bypassed.L, bypassed.R, 1e-6);
    }

    [Fact]
    public void StereoSamplesKeepTheirOwnImage()
    {
        var engine = EngineWith(Pipe(48, channels: 2));
        engine.SimulatedStereoWidth = 1f;
        engine.PipeOn(0);
        var levels = Levels(Render(engine, 0.5));
        Assert.Equal(levels.L, levels.R, 1e-6);
    }

    [Fact]
    public void WidthChangeGlidesWithoutAJump()
    {
        var engine = EngineWith(Pipe(48));
        engine.PipeOn(0);
        var before = Render(engine, 0.3);
        engine.SimulatedStereoWidth = 1f;
        var after = Render(engine, 0.1);
        // The right channel of a sine may not step: compare each frame with the sine's own slope
        float limit = 2f * (float)(2 * Math.PI * 480 / Rate) * 1.5f;
        float last = before[^1];
        foreach (int f in Enumerable.Range(0, after.Length / 2))
        {
            Assert.True(Math.Abs(after[2 * f + 1] - last) < limit, $"jump at frame {f}");
            last = after[2 * f + 1];
        }
    }
}
