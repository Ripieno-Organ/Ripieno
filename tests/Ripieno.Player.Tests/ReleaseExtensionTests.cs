using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class ReleaseExtensionTests
{
    private const int Rate = 48000;

    /// <summary>A 100 Hz tone dying 60 dB in <paramref name="reverbSeconds"/>, cut after <paramref name="length"/> seconds.</summary>
    private static SampleData Release(double reverbSeconds, double length)
    {
        int frames = (int)(length * Rate);
        var data = new short[frames];
        for (int f = 0; f < frames; f++)
            data[f] = (short)(16000 * Math.Pow(10, -3.0 * f / Rate / reverbSeconds) * Math.Sin(2 * Math.PI * 100 * f / Rate));
        return new SampleData { Data = data, Channels = 1, SampleRate = Rate };
    }

    private static SampleData LoopedSine()
    {
        int period = 100, frames = Rate / 2, periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(480, 0.5, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
    }

    private static (SoundEngine Engine, ReleaseSection Release) EngineWith(SampleData release)
    {
        var section = new ReleaseSection { Sample = release, CrossfadeMs = 5 };
        section.ExtensionDecay = ReleaseExtension.Measure(section);
        var pipe = new PipeSound { Attacks = [new AttackSection { Sample = LoopedSine() }], Releases = [section] };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, ReleaseAlignment = false };
        engine.Wind.Enabled = false;
        engine.SetOrgan(new OrganSound { Pipes = [pipe], WindchestCount = 1, WindchestTremulants = [[]] });
        return (engine, section);
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512)
            engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    /// <summary>Holds the note long enough for a full release (no staccato shortening), lets it go, returns what follows.</summary>
    private static float[] PlayRelease(SoundEngine engine, double seconds)
    {
        engine.PipeOn(0);
        Render(engine, 0.5);
        engine.PipeOff(0);
        return Render(engine, seconds);
    }

    private static double Rms(float[] stereo, double from, double to)
    {
        double sum = 0;
        int a = (int)(from * Rate), b = (int)(to * Rate);
        for (int f = a; f < b; f++) sum += stereo[2 * f] * stereo[2 * f];
        return Math.Sqrt(sum / (b - a));
    }

    [Fact]
    public void ReleaseCutWhileAudibleIsMeasuredWithItsDecay()
    {
        float decay = ReleaseExtension.Measure(new ReleaseSection { Sample = Release(2.0, 0.5) });
        double expected = 60.0 / 2.0 * Math.Log(10) / 20 / Rate;
        Assert.InRange(decay, expected * 0.85, expected * 1.15);
    }

    [Fact]
    public void ReleaseThatDiesOnItsOwnIsLeftAlone() =>
        Assert.Equal(0f, ReleaseExtension.Measure(new ReleaseSection { Sample = Release(0.5, 0.6) }));

    [Fact]
    public void CutReleaseStopsDeadWithoutTheExtension()
    {
        var (engine, _) = EngineWith(Release(1.0, 0.3));
        var after = PlayRelease(engine, 1.0);
        Assert.True(Rms(after, 0.1, 0.25) > 0.01);
        Assert.Equal(0, Rms(after, 0.35, 0.6), 6);
    }

    [Fact]
    public void ExtendedReleaseGoesOnDyingAway()
    {
        var (engine, _) = EngineWith(Release(1.0, 0.3));
        engine.ExtendReleases = true;
        var after = PlayRelease(engine, 1.5);

        double atCut = Rms(after, 0.25, 0.3), later = Rms(after, 0.45, 0.5), muchLater = Rms(after, 0.65, 0.7);
        Assert.True(later > 0.001, $"silent after the cut ({later})");
        // The same 60 dB/s the release had: 20 ms windows 200 ms apart lose about 12 dB
        Assert.InRange(20 * Math.Log10(later / atCut), -16, -8);
        Assert.InRange(20 * Math.Log10(muchLater / later), -16, -8);
        // and it ends, at -60 dB
        Assert.Equal(0, Rms(after, 1.3, 1.5), 6);
        Assert.Equal(0, engine.ActiveVoices);
    }

    [Fact]
    public void ExtensionTurnsWithoutAJump()
    {
        var (engine, _) = EngineWith(Release(1.0, 0.3));
        engine.ExtendReleases = true;
        var after = PlayRelease(engine, 0.6);
        // A 100 Hz tone moves at most 2*pi*100/48000 of its amplitude per frame; a jump at a turn would be far more
        float largest = 0;
        for (int f = (int)(0.2 * Rate); f < (int)(0.55 * Rate); f++)
            largest = Math.Max(largest, Math.Abs(after[2 * f] - after[2 * f - 2]));
        float slope = (float)(2 * Math.PI * 100 / Rate) * 0.5f * 1.5f;
        Assert.True(largest < slope, $"largest step {largest}, a 100 Hz tone allows {slope}");
    }

    [Fact]
    public void BypassedEngineDoesNotExtend()
    {
        var (engine, _) = EngineWith(Release(1.0, 0.3));
        engine.ExtendReleases = true;
        engine.EnrichmentBypassed = true;
        var after = PlayRelease(engine, 1.0);
        Assert.Equal(0, Rms(after, 0.35, 0.6), 6);
    }
}
