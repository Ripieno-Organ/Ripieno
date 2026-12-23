using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class LimiterTests
{
    private const int Rate = 48000;

    private static float[] Sine(double seconds, float amplitude, double hz = 440)
    {
        var stereo = new float[(int)(seconds * Rate) * 2];
        for (int f = 0; f < stereo.Length / 2; f++)
            stereo[2 * f] = stereo[2 * f + 1] = amplitude * (float)Math.Sin(2 * Math.PI * hz * f / Rate);
        return stereo;
    }

    private static void Run(Limiter limiter, float[] stereo)
    {
        for (int i = 0; i < stereo.Length; i += 512)
            limiter.Process(stereo.AsSpan(i, Math.Min(512, stereo.Length - i)), Rate);
    }

    [Fact]
    public void QuietSignalPassesUntouched()
    {
        var input = Sine(0.5, 0.5f);
        var output = (float[])input.Clone();
        Run(new Limiter(), output);
        Assert.Equal(input, output);
    }

    [Fact]
    public void LoudSignalNeverExceedsTheCeiling()
    {
        var output = Sine(0.5, 3f);
        Run(new Limiter(), output);
        const float ulp = 1e-6f; // Ceiling / peak * peak may round one step up
        Assert.All(output, s => Assert.InRange(s, -Limiter.Ceiling - ulp, Limiter.Ceiling + ulp));
    }

    [Fact]
    public void LoudSignalIsTurnedDownNotSquared()
    {
        // A clipped sine stays at the ceiling for a large part of each cycle; a limited one only touches it
        var output = Sine(0.5, 3f);
        Run(new Limiter(), output);
        int atCeiling = 0, frames = 0;
        for (int i = Rate / 2; i < output.Length; i += 2, frames++)
            if (Math.Abs(output[i]) > Limiter.Ceiling * 0.999f) atCeiling++;
        Assert.True(atCeiling < frames / 10, $"{atCeiling}/{frames} frames at the ceiling");
    }

    [Fact]
    public void GainRecoversAfterAPeak()
    {
        var limiter = new Limiter();
        Run(limiter, Sine(0.1, 3f));
        var quiet = Sine(2, 0.5f);
        Run(limiter, quiet);
        // One second later the quiet tone is back to its own level
        float peak = 0;
        for (int i = Rate * 2; i < quiet.Length; i++) peak = Math.Max(peak, Math.Abs(quiet[i]));
        Assert.InRange(peak, 0.49f, 0.5f);
    }

    [Fact]
    public void ChannelsAreTurnedDownTogether()
    {
        // Linked gain keeps the stereo image: a loud left channel also lowers the right one
        var stereo = Sine(0.2, 3f);
        for (int f = 0; f < stereo.Length / 2; f++) stereo[2 * f + 1] *= 0.1f;
        Run(new Limiter(), stereo);
        for (int f = Rate / 10; f < stereo.Length / 2; f++)
        {
            if (Math.Abs(stereo[2 * f]) < 0.1f) continue;
            Assert.InRange(stereo[2 * f + 1] / stereo[2 * f], 0.099f, 0.101f);
        }
    }
    [Fact]
    public void SingleLoudChordLeavesTheTrimAlone()
    {
        var limiter = new Limiter();
        Run(limiter, Sine(0.3, 3f));
        Assert.Equal(1f, limiter.Trim);
    }

    [Fact]
    public void FullOrganPlayedOnIsTrimmedInsteadOfPumping()
    {
        // A loud chord held for seconds: the trim comes down until the limiter rests
        var limiter = new Limiter();
        var output = Sine(6, 2f);
        Run(limiter, output);
        Assert.InRange(limiter.Trim, 0.35f, 0.6f);
        Assert.True(limiter.Gain > 0.95f, $"limiter still at {limiter.Gain}");
        const float ulp = 1e-6f;
        Assert.All(output, s => Assert.InRange(s, -Limiter.Ceiling - ulp, Limiter.Ceiling + ulp));
    }

    [Fact]
    public void TrimMovesWithoutSteps()
    {
        // The trim ramps inside each block: no sample jumps more than the sine itself can move
        var limiter = new Limiter();
        var output = Sine(3, 2f, hz: 50);
        Run(limiter, output);
        double maxSineStep = 2 * Math.PI * 50 / Rate * Limiter.Ceiling * 1.05;
        for (int i = Rate * 2; i + 2 < output.Length; i += 2)
            Assert.True(Math.Abs(output[i + 2] - output[i]) <= maxSineStep, $"jump at frame {i / 2}");
    }

    [Fact]
    public void TrimComesBackAfterACalmSpell()
    {
        var limiter = new Limiter();
        Run(limiter, Sine(4, 2f));
        float trimmed = limiter.Trim;
        Assert.True(trimmed < 0.7f);
        Run(limiter, Sine(4, 0.2f));
        Assert.Equal(trimmed, limiter.Trim, 0.05f); // still waiting: no level swell right after the loud passage
        Run(limiter, Sine(40, 0.2f));
        Assert.Equal(1f, limiter.Trim);
    }
}
