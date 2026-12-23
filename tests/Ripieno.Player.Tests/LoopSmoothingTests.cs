using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class LoopSmoothingTests
{
    private const int Rate = 48000;
    private const int Period = 100;          // 480 Hz
    private const int LoopStart = 1000;
    private const int SeamlessEnd = LoopStart + 40 * Period - 1;
    private const int ClickingEnd = SeamlessEnd - 25;   // ends a quarter period early: the jump lands on a peak's worth of step

    private static SampleData Sine(int loopEnd, int channels = 1)
    {
        int frames = Rate / 2;
        var data = new short[frames * channels];
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++)
                data[f * channels + c] = (short)(16000 * Math.Sin(2 * Math.PI * f / Period));
        return new SampleData { Data = data, Channels = channels, SampleRate = Rate, Loops = [new SampleLoop(LoopStart, loopEnd)] };
    }

    private static SoundEngine EngineWith(SampleData sample)
    {
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }] }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        LoopSmoothing.MeasureAll(organ);
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        return engine;
    }

    /// <summary>Largest frame-to-frame step of the left channel over a second of a held note (many loop passes).</summary>
    private static float LargestStep(SoundEngine engine)
    {
        engine.PipeOn(0);
        var buffer = new float[Rate * 2];
        for (int i = 0; i < buffer.Length; i += 512) engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        float largest = 0;
        for (int f = Rate / 10; f < Rate; f++) largest = Math.Max(largest, Math.Abs(buffer[2 * f] - buffer[2 * f - 2]));
        return largest;
    }

    /// <summary>The steepest a 480 Hz sine at this level ever moves per frame, with some margin.</summary>
    private const float SineStep = (float)(2 * Math.PI / Period * 16000 / 32768 * 1.3);

    [Fact]
    public void SeamlessLoopNeedsNothing()
    {
        var sample = Sine(SeamlessEnd);
        Assert.InRange(LoopSmoothing.Roughness(sample, sample.Loops[0]), 0, 1.5);
        Assert.Equal(0, LoopSmoothing.CrossfadeFor(sample, sample.Loops[0]));
    }

    [Fact]
    public void LoopWithAJumpIsFound()
    {
        var sample = Sine(ClickingEnd);
        Assert.True(LoopSmoothing.Roughness(sample, sample.Loops[0]) > LoopSmoothing.ClickRatio);
        Assert.Equal((int)(LoopSmoothing.CrossfadeSeconds * Rate), LoopSmoothing.CrossfadeFor(sample, sample.Loops[0]));
    }

    [Fact]
    public void LoopTooCloseToTheStartIsNotFaded()
    {
        var data = Sine(ClickingEnd);
        var early = new SampleData { Data = data.Data, Channels = 1, SampleRate = Rate, Loops = [new SampleLoop(20, ClickingEnd)] };
        Assert.Equal(0, LoopSmoothing.CrossfadeFor(early, early.Loops[0]));
    }

    [Fact]
    public void ClickingLoopJumpsWithoutSmoothing()
    {
        var engine = EngineWith(Sine(ClickingEnd));
        Assert.True(LargestStep(engine) > 5 * SineStep);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SmoothedLoopRunsOnWithoutAJump(int channels)
    {
        var engine = EngineWith(Sine(ClickingEnd, channels));
        engine.SmoothLoops = true;
        float largest = LargestStep(engine);
        Assert.True(largest < SineStep, $"largest step {largest}, the sine itself {SineStep}");
    }

    [Fact]
    public void SeamlessLoopSoundsTheSameWithSmoothingOn()
    {
        var off = EngineWith(Sine(SeamlessEnd));
        var on = EngineWith(Sine(SeamlessEnd));
        on.SmoothLoops = true;
        Assert.Equal(LargestStep(off), LargestStep(on));
    }

    [Fact]
    public void BypassedEngineDoesNotSmooth()
    {
        var engine = EngineWith(Sine(ClickingEnd));
        engine.SmoothLoops = true;
        engine.EnrichmentBypassed = true;
        Assert.True(LargestStep(engine) > 5 * SineStep);
    }

    [Fact]
    public void AnalysisCountsTheClickingLoops()
    {
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = Sine(ClickingEnd) }] },
                     new PipeSound { Attacks = [new AttackSection { Sample = Sine(SeamlessEnd) }] }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        LoopSmoothing.MeasureAll(organ);
        Assert.Equal(1, SampleSetAnalyzer.Analyze(organ).ClickyLoops);
    }
}
