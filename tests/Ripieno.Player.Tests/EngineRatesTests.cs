using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>
/// The engine at the rate of the organ's samples and the card at its own (27 Dec 2026): the pipe sounds at its pitch
/// and its level, and nothing false comes with it.
/// </summary>
[Collection("Scheda nativa")]
public class EngineRatesTests(ITestOutputHelper output)
{
    private const int Block = 512;

    /// <summary>One pipe: a looped tone of <paramref name="hz"/> recorded at <paramref name="rate"/>, a whole number of periods in its loop.</summary>
    private static OrganSound Tone(int rate, double hz, int channels = 2)
    {
        int period = (int)Math.Round(rate / hz);   // the tone is rate / period exactly
        var sample = WavLoader.Decode(TestWav.Sine((double)rate / period, 1.0, rate, bits: 24, channels: channels, amplitude: 0.5,
            loops: [(period * 10, period * 400 - 1)]));
        return new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], MidiKey = 60 }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
    }

    /// <summary>The level of the tone of <paramref name="hz"/> in the left channel and of all the rest, in dB (least squares).</summary>
    private static (double Level, double Others) Measure(ReadOnlySpan<float> stereo, int rate, double hz)
    {
        int n = stereo.Length / 2;
        double w = 2 * Math.PI * hz / rate, ss = 0, cc = 0, sc = 0, xs = 0, xc = 0;
        for (int k = 0; k < n; k++)
        {
            double sin = Math.Sin(w * k), cos = Math.Cos(w * k), x = stereo[2 * k];
            ss += sin * sin; cc += cos * cos; sc += sin * cos; xs += x * sin; xc += x * cos;
        }
        double det = ss * cc - sc * sc, a = (xs * cc - xc * sc) / det, b = (xc * ss - xs * sc) / det, rest = 0;
        for (int k = 0; k < n; k++)
        {
            double d = stereo[2 * k] - a * Math.Sin(w * k) - b * Math.Cos(w * k);
            rest += d * d;
        }
        return (20 * Math.Log10(Math.Sqrt(a * a + b * b)), 10 * Math.Log10(2 * rest / n + 1e-30));
    }

    private static float[] Play(OrganSound organ, int engineRate, int cardRate, int blocks)
    {
        using var engine = new SoundEngine(engineRate) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        var all = new float[blocks * Block * 2];
        using var card = engine.Detach(Block, 2, cardRate)!;
        card.Run(all.AsSpan(0, Block * 2), Block, 1, 0);
        engine.ControlSync();
        engine.PipeOn(0);
        for (int b = 1; b < blocks; b++)
        {
            engine.ControlSync();
            card.Run(all.AsSpan(b * Block * 2, Block * 2), Block, 1, 0);
        }
        return all;
    }

    [Theory]
    [InlineData(44100, 48000, 1000)]
    [InlineData(44100, 48000, 9000)]
    [InlineData(48000, 44100, 1000)]
    [InlineData(96000, 48000, 3000)]
    public void An_organ_at_its_own_rate_sounds_at_its_pitch_and_level_on_a_card_at_another(int organRate, int cardRate, double hz)
    {
        if (!NativeAudio.CanResample(organRate, cardRate)) return;   // a library without it: nothing to check
        var organ = Tone(organRate, hz);
        double exact = (double)organRate / (int)Math.Round(organRate / hz);
        Assert.Equal(organRate, EngineRates.For(EngineRates.Of(organ), cardRate));

        float[] own = Play(organ, organRate, cardRate, 80);
        float[] before = Play(organ, cardRate, cardRate, 80);   // as it was: the engine at the card's rate, every voice worked out

        // The second half: the attack is over, the loop turns
        var (tone, rest) = Measure(own.AsSpan(own.Length / 2), cardRate, exact);
        var (toneBefore, restBefore) = Measure(before.AsSpan(before.Length / 2), cardRate, exact);
        output.WriteLine($"{organRate} -> {cardRate}, {exact:0.0} Hz: tono {tone:0.00} dB, resto {rest:0.0} dB; prima: tono {toneBefore:0.00} dB, resto {restBefore:0.0} dB");
        Assert.InRange(tone - toneBefore, -0.1, 0.1);   // the same level as before
        Assert.True(tone - rest > 80, $"what is not the tone is only {tone - rest:0.0} dB under it");
        // (under -110 dB both are at the floor of the numbers themselves: nothing to compare)
        Assert.True(rest <= Math.Max(restBefore + 3, -110), $"dirtier than before: {rest:0.0} against {restBefore:0.0} dB");
    }

    /// <summary>
    /// The whole chain as the program has it for a slow PC: «Massime prestazioni», the wind on, the card's own thread
    /// asking the blocks. The wind's pitch is held, so the pipe sounds exactly at its pitch (it copies its sample);
    /// with the wind free it moves a little, as it always did.
    /// </summary>
    [Fact]
    public void With_the_winds_pitch_held_a_pipe_sounds_exactly_at_its_pitch()
    {
        const int rate = 44100, blocks = 400;   // 4.6 s: the pitch is at rest after the first
        var organ = Tone(rate, 1000);
        double exact = (double)rate / (int)Math.Round(rate / 1000.0);
        (double Level, double Others) Play(QualityMode quality)
        {
            using var engine = new SoundEngine(rate) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1, Quality = quality };
            engine.SetOrgan(organ);
            var all = new float[blocks * Block * 2];
            using var card = engine.Detach(Block)!;
            card.Run(all.AsSpan(0, Block * 2), Block, 1, 0);
            engine.ControlSync();
            engine.PipeOn(0);
            for (int b = 1; b < blocks; b++)
            {
                engine.ControlSync();
                card.Run(all.AsSpan(b * Block * 2, Block * 2), Block, 1, 0);
            }
            return Measure(all.AsSpan(all.Length / 2), rate, exact);
        }
        var held = Play(QualityMode.Performance);
        var free = Play(QualityMode.Exact);
        output.WriteLine($"altezza ferma: resto {held.Others:0.0} dB; vento libero: resto {free.Others:0.0} dB (tono {held.Level:0.00} / {free.Level:0.00})");
        // Held, what is left beside the tone is the loudness still breathing with the wind (some 60 dB under it); free, the
        // pitch wanders too, and that is far more
        Assert.True(held.Level - held.Others > 55, $"not a steady pitch: {held.Level - held.Others:0.0} dB");
        Assert.True(free.Others > held.Others + 20, "the free wind should move the pitch");
    }

    [Fact]
    public void The_rate_of_an_organ_is_the_one_of_most_of_its_pipes()
    {
        var a = Tone(44100, 440).Pipes[0];
        var b = Tone(48000, 440).Pipes[0];
        OrganSound Of(params PipeSound?[] pipes) => new() { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };
        Assert.Equal(44100, EngineRates.Of(Of(a, a, b, null)));
        Assert.Equal(48000, EngineRates.Of(Of(a, b, b)));
        Assert.Equal(48000, EngineRates.Of(Of(a, b)));   // as many of each: the higher
        Assert.Equal(0, EngineRates.Of(Of((PipeSound?)null)));
    }

    [Fact]
    public void The_engine_takes_the_cards_rate_when_there_is_no_organ_or_the_rates_are_the_same_or_cannot_be_joined()
    {
        Assert.Equal(48000, EngineRates.For(0, 48000));
        Assert.Equal(48000, EngineRates.For(48000, 48000));
        Assert.Equal(48000, EngineRates.For(44100, 48000) == 44100 ? EngineRates.For(47999, 48000) : 48000);   // an odd pair is refused
    }
}
