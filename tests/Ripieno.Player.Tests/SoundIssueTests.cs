using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SoundIssueTests
{
    private const int Rate = 48000;

    /// <summary>A 480 Hz tone; <paramref name="fadeOut"/> ends it smoothly, otherwise it stops at full level.</summary>
    private static SampleData Tone(double seconds, bool fadeOut = false, (int, int)? loop = null)
    {
        int frames = (int)(seconds * Rate);
        var data = new short[frames];
        for (int f = 0; f < frames; f++)
        {
            double env = fadeOut ? Math.Max(0, 1 - f / (double)frames) : 1;
            data[f] = (short)(16000 * env * Math.Sin(2 * Math.PI * f / 100));
        }
        return new SampleData
        {
            Data = data, Channels = 1, SampleRate = Rate,
            Loops = loop is { } l ? [new SampleLoop(l.Item1, l.Item2)] : [],
        };
    }

    private static PipeSound Pipe(SampleData attack, SampleData? release = null, float gain = 1f) => new()
    {
        Attacks = [new AttackSection { Sample = attack }],
        Releases = release == null ? [] : [new ReleaseSection { Sample = release, CrossfadeMs = 5 }],
        Gain = gain,
    };

    private static SoundEngine EngineWith(int voices, params PipeSound[] pipes)
    {
        var organ = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };
        LoopSmoothing.MeasureAll(organ);
        var engine = new SoundEngine(Rate, voices) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        Render(engine, 0.01);
        return engine;
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512) engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    private static List<SoundIssue> Issues(SoundEngine engine)
    {
        long cursor = 0;
        var into = new SoundIssue[512];
        int n = engine.ReadIssues(ref cursor, into);
        return into.Take(n).ToList();
    }

    [Fact]
    public void SampleEndingAtFullLevelIsAClick()
    {
        var engine = EngineWith(16, Pipe(Tone(0.2)));
        engine.PipeOn(0);
        Render(engine, 0.4);
        var issue = Assert.Single(Issues(engine));
        Assert.Equal(SoundIssueKind.AbruptEnd, issue.Kind);
        Assert.Equal(0, issue.Pipe);
        Assert.True(issue.Value > -6, $"level at the end {issue.Value} dB");
    }

    [Fact]
    public void SampleFadingToSilenceIsClean()
    {
        var engine = EngineWith(16, Pipe(Tone(0.2, fadeOut: true)));
        engine.PipeOn(0);
        Render(engine, 0.4);
        Assert.Empty(Issues(engine));
    }

    [Fact]
    public void ReleaseCutForLackOfVoicesIsReported()
    {
        // Two voices: A's release and B's attack fill them, so B's release can only take A's
        var engine = EngineWith(2, Pipe(Tone(0.5, loop: (1000, 20999)), Tone(2, fadeOut: true)),
                                   Pipe(Tone(0.5, loop: (1000, 20999)), Tone(2, fadeOut: true)));
        engine.PipeOn(0);
        Render(engine, 0.4);
        engine.PipeOff(0);
        Render(engine, 0.2);
        engine.PipeOn(1);
        Render(engine, 0.4);
        engine.PipeOff(1);
        Render(engine, 0.05);
        var cut = Assert.Single(Issues(engine), i => i.Kind == SoundIssueKind.VoiceCut);
        Assert.Equal(0, cut.Pipe);
    }

    [Fact]
    public void NoteWithoutAFreeVoiceIsReported()
    {
        var engine = EngineWith(1, Pipe(Tone(0.5, loop: (1000, 20999))), Pipe(Tone(0.5, loop: (1000, 20999))));
        engine.PipeOn(0);
        Render(engine, 0.05);
        engine.PipeOn(1);
        Render(engine, 0.05);
        var dropped = Assert.Single(Issues(engine));
        Assert.Equal(SoundIssueKind.NoteDropped, dropped.Kind);
        Assert.Equal(1, dropped.Pipe);
    }

    [Fact]
    public void ClickingLoopIsReportedOncePerPipe()
    {
        // Loop end a quarter period early: a jump at every pass
        var engine = EngineWith(16, Pipe(Tone(0.5, loop: (1000, 4974))));
        for (int k = 0; k < 3; k++)
        {
            engine.PipeOn(0);
            Render(engine, 0.2);
            engine.PipeOff(0);
            Render(engine, 0.2);
        }
        var issue = Assert.Single(Issues(engine));
        Assert.Equal(SoundIssueKind.ClickingLoop, issue.Kind);
    }

    [Fact]
    public void ClickingLoopIsQuietWhenSmoothed()
    {
        var engine = EngineWith(16, Pipe(Tone(0.5, loop: (1000, 4974))));
        engine.SmoothLoops = true;
        engine.PipeOn(0);
        Render(engine, 0.2);
        Assert.Empty(Issues(engine));
    }

    [Fact]
    public void HeavyLimitingIsReportedOncePerEpisode()
    {
        var engine = EngineWith(16, Pipe(Tone(0.5, loop: (1000, 20999)), gain: 6f));
        engine.PipeOn(0);
        Render(engine, 1.0);
        var issue = Assert.Single(Issues(engine));
        Assert.Equal(SoundIssueKind.LimiterHeavy, issue.Kind);
        Assert.True(issue.Value <= -6);
    }

    [Fact]
    public void NonFiniteMixIsSilencedAndReported()
    {
        var engine = EngineWith(16, Pipe(Tone(0.5, loop: (1000, 20999)), gain: float.NaN));
        engine.PipeOn(0);
        var output = Render(engine, 0.1);
        Assert.All(output, s => Assert.True(float.IsFinite(s)));
        Assert.Contains(Issues(engine), i => i.Kind == SoundIssueKind.NonFinite);
    }
}
