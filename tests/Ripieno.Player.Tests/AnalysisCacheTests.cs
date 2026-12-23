using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public sealed class AnalysisCacheTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ripieno-analysis-" + Guid.NewGuid().ToString("N"));
    private readonly string _organ;

    public AnalysisCacheTests()
    {
        Directory.CreateDirectory(_folder);
        _organ = Path.Combine(_folder, "test.organ");
        File.WriteAllText(_organ, "[Organ]");
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private string CacheFile => AnalysisCache.PathFor(Path.Combine(_folder, "cache"), _organ)!;

    // A loop ending a quarter period early clicks; a release cut while still loud gets an extension
    private static OrganSound Organ(int frames = Rate / 2)
    {
        var tone = new short[frames];
        for (int f = 0; f < frames; f++) tone[f] = (short)(16000 * Math.Sin(2 * Math.PI * f / 100));
        var attack = new SampleData { Data = tone, Channels = 1, SampleRate = Rate, Loops = [new SampleLoop(1000, 4975)] };
        var release = new SampleData { Data = (short[])tone.Clone(), Channels = 1, SampleRate = Rate };
        return new OrganSound
        {
            Pipes = [null, new PipeSound { Attacks = [new AttackSection { Sample = attack }], Releases = [new ReleaseSection { Sample = release }] }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
    }

    private void Measure(OrganSound sound, AnalysisCache.Restored restored)
    {
        ReleaseExtension.MeasureAll(sound, known: restored.Has);
        LoopSmoothing.MeasureAll(sound);
        AnalysisCache.Save(CacheFile, _organ, sound, restored);
    }

    [Fact]
    public void TheSecondLoadReadsTheMeasuresBack()
    {
        var first = Organ();
        var none = AnalysisCache.Restore(CacheFile, _organ, first);
        Assert.Equal(0, none.Count);
        Measure(first, none);
        var pipe = first.Pipes[1]!;
        Assert.True(pipe.Releases[0].ExtensionDecay > 0);
        Assert.True(pipe.Attacks[0].Sample.LoopCrossfades![0] > 0);

        var second = Organ();
        var restored = AnalysisCache.Restore(CacheFile, _organ, second);
        Assert.Equal(2, restored.Count);
        Assert.Equal(pipe.Releases[0].ExtensionDecay, second.Pipes[1]!.Releases[0].ExtensionDecay);
        Assert.Equal(pipe.Attacks[0].Sample.LoopCrossfades, second.Pipes[1]!.Attacks[0].Sample.LoopCrossfades);
    }

    [Fact]
    public void ADifferentSampleOrOrganIsMeasuredAgain()
    {
        var first = Organ();
        Measure(first, AnalysisCache.Restore(CacheFile, _organ, first));

        Assert.Equal(0, AnalysisCache.Restore(CacheFile, _organ, Organ(Rate / 3)).Count);

        File.AppendAllText(_organ, "\n");
        Assert.Equal(0, AnalysisCache.Restore(CacheFile, _organ, Organ()).Count);
    }
}
