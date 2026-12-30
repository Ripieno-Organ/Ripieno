using System.Globalization;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// How clean a pipe comes out of the resampler: a pure tone goes in, everything that is not that tone at the output
/// is the interpolation's own dirt (images folded back into the audible band, heard as a faint inharmonic veil).
/// </summary>
public class InterpolationPurityTests
{
    private const int Card = 48000;

    /// <summary>A sine looped over a tenth of a second: seamless for every multiple of 10 Hz, at any rate.</summary>
    private static SampleData Tone(int hz, int rate)
    {
        int loop = rate / 10;
        return WavLoader.Decode(TestWav.Sine(hz, 1.0, rate, loops: [(loop, loop * 8 - 1)]));
    }

    /// <summary>One second of the tone played by the engine at the card's rate, retuned by <paramref name="cents"/>.</summary>
    private static float[] Play(int hz, int rate, float cents, bool fine = false, bool finest = false)
    {
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = Tone(hz, rate) }], Releases = [], PitchCents = cents, Gain = 1, MidiKey = 60 }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        // A new engine never reduces (QualityMode.Exact), so it would take the fine filter by itself
        var engine = new SoundEngine(Card) { MasterGain = 1f, RandomDetuneCents = 0, FineFilter = fine || finest, FinestFilter = finest };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        var buffer = new float[Card * 2];
        engine.Render(buffer.AsSpan(0, 512));
        engine.PipeOn(0);
        for (int i = 0; i < buffer.Length; i += 512) engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    private static double Purity(int hz, int rate, float cents, bool fine = false, bool finest = false) =>
        TestWav.PurityDb(Play(hz, rate, cents, fine, finest), hz * Math.Pow(2, cents / 1200.0), Card, Card / 10);

    // The 64 taps with blended rows of «Massima qualità» (29 Dec 2026). Measured, fine -> finest, at 4, 8, 12, 16 kHz:
    // a 48 kHz set retuned 87.4 -> 114.4, 82.5 -> 113.6, 79.1 -> 131.0, 76.5 -> 111.6; a 44.1 kHz set on the 48 kHz card
    // 85.6, 81.4, 77.9, 75.8 -> 91.7 all four (there the 16-bit test tone itself is the floor).
    [Theory]
    [InlineData(44100, 0f)]
    [InlineData(48000, 3f)]
    [InlineData(48000, 454f)]
    [InlineData(44100, -700f)]
    public void The_finest_filter_is_cleaner_than_the_fine_one(int rate, float cents)
    {
        foreach (int hz in new[] { 4000, 8000, 12000, 16000 })
        {
            double fine = Purity(hz, rate, cents, fine: true), finest = Purity(hz, rate, cents, finest: true);
            Assert.True(finest >= 90 && finest >= fine + 5, string.Create(CultureInfo.InvariantCulture, $"{hz} Hz, {rate} Hz set, {cents} cent: finest {finest:0.0} dB, fine {fine:0.0}"));
        }
    }

    // Measured 11 Nov 2026, a 44.1 kHz set on a 48 kHz card (every voice is resampled), tone over everything else in dB:
    //                      500 Hz  1 kHz  2 kHz  4 kHz  8 kHz  12 kHz  16 kHz
    // GrandOrgue's 8 taps    62.7   57.0   52.6   54.6   45.9    41.2    30.3
    // 16 taps, Kaiser        89.7   87.1   87.4   84.4   80.9    78.1    50.6
    // (the test tone itself is 16 bit: about 92 dB is the most that can be read). Same figures for a 48 kHz set
    // retuned by a few cents, by +454 cents or a 44.1 kHz one lowered by a fifth.
    [Theory]
    [InlineData(44100, 0f)]
    [InlineData(48000, 3f)]
    [InlineData(48000, 454f)]
    [InlineData(44100, -700f)]
    public void A_resampled_pipe_keeps_its_images_far_below_the_tone(int rate, float cents)
    {
        foreach (var (hz, atLeast) in new[] { (500, 84.0), (1000, 82.0), (2000, 82.0), (4000, 80.0), (8000, 76.0), (12000, 73.0), (16000, 46.0) })
        {
            double purity = Purity(hz, rate, cents);
            Assert.True(purity >= atLeast, string.Create(CultureInfo.InvariantCulture, $"{hz} Hz, {rate} Hz set, {cents} cent: {purity:0.0} dB, expected {atLeast} or more"));
        }
    }

    // The 32 taps of «Massima qualità» (8 Dec 2026): the last octave as clean as the rest.
    [Theory]
    [InlineData(44100, 0f)]
    [InlineData(48000, 3f)]
    [InlineData(48000, 454f)]
    [InlineData(44100, -700f)]
    public void The_fine_filter_is_clean_in_the_last_octave_too(int rate, float cents)
    {
        foreach (var (hz, atLeast) in new[] { (1000, 82.0), (8000, 76.0), (12000, 73.0), (16000, 70.0) })
        {
            double purity = Purity(hz, rate, cents, fine: true);
            Assert.True(purity >= atLeast, string.Create(CultureInfo.InvariantCulture, $"{hz} Hz, {rate} Hz set, {cents} cent: {purity:0.0} dB, expected {atLeast} or more"));
        }
        // Where the 16 taps are weak: 16 kHz is 0.36 of a 44.1 kHz sample's rate (0.33 of 48 kHz is still clean with 16)
        if (rate == 44100)
            // Measured 8 Dec 2026: 75.7 dB against 50.6 at 16 kHz, 74.7 against 26.3 at 18 kHz
            Assert.True(Purity(16000, rate, cents, fine: true) > Purity(16000, rate, cents) + 15, "16 kHz: the fine filter must be far cleaner than the 16 taps");
    }

    [Fact]
    public void The_top_of_the_band_is_not_dulled()
    {
        // 18 kHz of a 44.1 kHz set: the old table lost 1.2 dB there, this one 0.4
        var buffer = Play(18000, 44100, 0);
        double sum = 0;
        int from = buffer.Length / 2;
        for (int i = from; i < buffer.Length; i += 2) sum += buffer[i] * buffer[i];
        double db = 20 * Math.Log10(Math.Sqrt(sum / ((buffer.Length - from) / 2)) / (0.5 / Math.Sqrt(2)));
        Assert.InRange(db, -0.6, 0.1);
    }
}
