using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SampleSetAnalyzerTests
{
    private const int Rate = 48000;

    private static SampleData Make(int channels, double seconds, Func<int, int, double> value)
    {
        int frames = (int)(seconds * Rate);
        var data = new short[frames * channels];
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++)
                data[f * channels + c] = (short)Math.Clamp(Math.Round(value(f, c) * 20000), short.MinValue, short.MaxValue);
        return new SampleData { Data = data, Channels = channels, SampleRate = Rate };
    }

    /// <summary>A tone with independent noise per channel mixed in by <paramref name="noise"/> (0 = identical channels).</summary>
    private static SampleData Sustain(int channels, double noise, int seed = 1)
    {
        var random = new Random(seed);
        return Make(channels, 1, (f, c) => 0.5 * Math.Sin(2 * Math.PI * 220 * f / Rate) + noise * (random.NextDouble() - 0.5));
    }

    /// <summary>Noise decaying 60 dB in <paramref name="reverbSeconds"/>, cut after <paramref name="length"/> seconds.</summary>
    private static SampleData Release(double reverbSeconds, double length, int seed = 2)
    {
        var random = new Random(seed);
        return Make(2, length, (f, c) => Math.Pow(10, -3.0 * f / Rate / reverbSeconds) * (random.NextDouble() - 0.5));
    }

    private static OrganSound Organ(Func<int, PipeSound?> pipe, int count = 20) => new()
    {
        Pipes = Enumerable.Range(0, count).Select(pipe).ToArray(),
        WindchestCount = 1,
        WindchestTremulants = [[]],
    };

    private static PipeSound Pipe(SampleData attack, SampleData? release = null) => new()
    {
        Attacks = [new AttackSection { Sample = attack }],
        Releases = release == null ? [] : [new ReleaseSection { Sample = release }],
    };

    [Fact]
    public void MonoFilesMakeAMonoSet()
    {
        var analysis = SampleSetAnalyzer.Analyze(Organ(_ => Pipe(Sustain(1, 0.1))));
        Assert.True(analysis.IsMono);
    }

    [Fact]
    public void StereoFilesWithIdenticalChannelsAreMono()
    {
        var analysis = SampleSetAnalyzer.Analyze(Organ(i => Pipe(Make(2, 1, (f, c) => Math.Sin(f * 0.01 * (i + 1))))));
        Assert.True(analysis.IsMono);
    }

    [Fact]
    public void ChannelsRecordedApartAreStereo()
    {
        var analysis = SampleSetAnalyzer.Analyze(Organ(i => Pipe(Sustain(2, 1.0, seed: i))));
        Assert.False(analysis.IsMono);
        Assert.InRange(analysis.StereoCorrelation, 0.3, 0.97);
    }

    [Theory]
    [InlineData(0.4, SetAcoustics.Dry)]
    [InlineData(1.2, SetAcoustics.Medium)]
    [InlineData(3.0, SetAcoustics.Wet)]
    public void ReleaseDecayGivesTheRoom(double reverbSeconds, SetAcoustics expected)
    {
        var analysis = SampleSetAnalyzer.Analyze(Organ(i => Pipe(Sustain(2, 1.0, i), Release(reverbSeconds, reverbSeconds, i))));
        Assert.Equal(expected, analysis.Acoustics);
        Assert.InRange(analysis.ReverbSeconds, reverbSeconds * 0.85, reverbSeconds * 1.15);
        Assert.False(analysis.HasTruncatedReleases);
    }

    [Fact]
    public void ReleaseCutWhileAudibleIsTruncated()
    {
        // 2 s of reverb cut after 0.5 s: still at -15 dB when the file ends
        var analysis = SampleSetAnalyzer.Analyze(Organ(i => Pipe(Sustain(2, 1.0, i), Release(2.0, 0.5, i))));
        Assert.True(analysis.HasTruncatedReleases);
        Assert.Equal(1.0, analysis.TruncatedShare);
    }

    [Fact]
    public void NoisesAndMissingPipesAreLeftOut()
    {
        var analysis = SampleSetAnalyzer.Analyze(Organ(i => i % 3 == 0 ? null
            : i % 3 == 1 ? new PipeSound { Attacks = [new AttackSection { Sample = Sustain(2, 1.0, i) }], NoiseKind = GoNoiseKind.Blower }
            : Pipe(Sustain(1, 0.1))));
        Assert.True(analysis.IsMono);
        Assert.Equal(6, analysis.PipesMeasured);
    }

    [Fact]
    public void EmptyOrganMeasuresNothing()
    {
        var analysis = SampleSetAnalyzer.Analyze(Organ(_ => null));
        Assert.Equal(0, analysis.PipesMeasured);
        Assert.False(analysis.IsMono);
        Assert.Equal(SetAcoustics.Unknown, analysis.Acoustics);
    }
}
