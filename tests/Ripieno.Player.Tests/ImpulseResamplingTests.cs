using System.Globalization;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// An impulse response (the reverb from a file, the simulated microphones) is brought once to the engine's rate:
/// what comes out must be the response and nothing else, also when the rate comes down.
/// </summary>
public class ImpulseResamplingTests
{
    private static float[] Tone(double hz, int rate, double seconds = 0.5)
    {
        var x = new float[(int)(rate * seconds)];
        for (int i = 0; i < x.Length; i++) x[i] = (float)(0.5 * Math.Sin(2 * Math.PI * hz * i / rate));
        return x;
    }

    private static float[] Stereo(float[] mono)
    {
        var s = new float[mono.Length * 2];
        for (int i = 0; i < mono.Length; i++) s[2 * i] = s[2 * i + 1] = mono[i];
        return s;
    }

    private static double LevelDb(float[] x, int skip)
    {
        double sum = 0;
        for (int i = skip; i < x.Length - skip; i++) sum += x[i] * (double)x[i];
        return 10 * Math.Log10(Math.Max(sum / (x.Length - 2 * skip), 1e-30) / 0.125);
    }

    public static (double Purity, double Level) Measure(double hz, int from, int to)
    {
        var y = ConvolutionReverb.Resample(Tone(hz, from), from, to);
        // Without the two ends, where the filter reaches past the tone
        return (TestWav.PurityDb(Stereo(y[..^2000]), hz, to, 2000), LevelDb(y, 2000));
    }

    // Measured 29 Dec 2026, tone over everything else at 1, 8, 16, 18 kHz: 44.1 -> 48 kHz 115, 119, 115, 115 dB;
    // 48 -> 44.1 120, 128, 122, 119; 48 -> 96 107, 107, 108, 122; 96 -> 44.1 130, 133, 128, 133; 96 -> 48 151 and more.
    // (The 16-tap table of the voices it used before: 90, 82, 76 and 42 dB.)
    [Theory]
    [InlineData(44100, 48000)]
    [InlineData(48000, 44100)]
    [InlineData(96000, 48000)]
    [InlineData(48000, 96000)]
    [InlineData(96000, 44100)]
    public void A_tone_inside_the_band_comes_out_alone_and_at_its_level(int from, int to)
    {
        foreach (int hz in new[] { 1000, 8000, 16000, 18000 })
        {
            var (purity, level) = Measure(hz, from, to);
            Assert.True(purity >= 100, string.Create(CultureInfo.InvariantCulture, $"{from} -> {to}, {hz} Hz: only {purity:0.0} dB"));
            Assert.InRange(level, -0.05, 0.05);
        }
    }

    // Measured: -108, -112 and -100 dB. Before, 0, 0 and -3 dB: a 96 kHz response on a 48 kHz engine kept all of it.
    [Theory]
    [InlineData(96000, 48000, 30000)]
    [InlineData(96000, 44100, 26000)]
    [InlineData(48000, 44100, 23500)]
    public void What_lies_above_the_new_band_does_not_fold_back_into_it(int from, int to, int hz)
    {
        var y = ConvolutionReverb.Resample(Tone(hz, from), from, to);
        double level = LevelDb(y, 2000);
        Assert.True(level <= -90, string.Create(CultureInfo.InvariantCulture, $"{from} -> {to}, {hz} Hz folds back at {level:0.0} dB"));
    }
}
