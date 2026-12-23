using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The A/B switch of the reverb (<see cref="SoundEngine.EnrichmentBypassed"/>), through the native engine.</summary>
public class ReverbBypassTests
{
    private const int Rate = ThroughEngine.Rate;
    private const int Frames = Rate;   // one second of noise

    private static double[] Noise(int frames, int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, frames).Select(_ => (random.NextDouble() - 0.5) * 0.2).ToArray();
    }

    private static ThroughEngine Chapel(double[] signal) =>
        new ThroughEngine(signal).With(new ReverbSettings { Enabled = true, Kind = "Cappella", WetDb = 0, DryDb = -6 });

    /// <summary>The last <paramref name="frames"/> frames (interleaved) of a run.</summary>
    private static float[] Last(float[] run, int frames) => run.AsSpan(run.Length - 2 * frames).ToArray();

    [Fact]
    public void BypassedStagePlaysTheDryMixAlone()
    {
        var signal = Noise(Frames, 1);
        var dry = ThroughEngine.Dry(signal, Frames);
        using var chapel = Chapel(signal);
        chapel.Engine.EnrichmentBypassed = true;
        var output = chapel.Start().Play(Frames);
        // Past the 20 ms glide: the dry mix, to the bit
        Assert.Equal(Last(dry, Rate / 2), Last(output, Rate / 2));
    }

    [Fact]
    public void ReverbComesBackAfterTheBypass()
    {
        var signal = Noise(Frames, 1);
        var dry = Last(ThroughEngine.Dry(signal, Frames), Rate / 4);
        using var chapel = Chapel(signal);
        chapel.Engine.EnrichmentBypassed = true;
        chapel.Start().Play(Rate / 2);
        chapel.Engine.EnrichmentBypassed = false;
        var output = Last(chapel.Play(Rate / 2), Rate / 4);
        // Dry at -6 dB plus the room: not the dry mix any more, not silence either
        double diff = dry.Zip(output, (a, b) => (double)(a - b) * (a - b)).Sum();
        Assert.True(diff > 0.01, $"difference {diff}");
    }

    [Fact]
    public void SwitchingFadesFromTheRoomToTheDryMix()
    {
        // Two identical rooms fed the same: one stays on, the other is bypassed. Over 20 ms the bypassed one must slide
        // from the first one's output to the dry mix, frame by frame
        var signal = Noise(Frames, 500);
        // Whole blocks of 512 in every engine: the wind and the gains move block by block, so the blocks must fall alike
        const int before = 47 * 512, after = 2048;
        var dry = ThroughEngine.Dry(signal, before + after);
        using var on = Chapel(signal);
        using var off = Chapel(signal);
        on.Start().Play(before);
        off.Start().Play(before);
        off.Engine.EnrichmentBypassed = true;
        var a = on.Play(after);
        var b = off.Play(after);
        int ramp = 20 * Rate / 1000;
        for (int i = 0; i < b.Length; i++)
        {
            float m = Math.Min(1f, (i / 2 + 1) / (float)ramp);
            float d = dry[2 * before + i];
            Assert.Equal(a[i] + m * (d - a[i]), b[i], 1e-5f);
        }
    }
}
