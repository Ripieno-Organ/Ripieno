using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The swell box that darkens (<see cref="SwellBox"/>): open it changes nothing, closed it takes the highs away.</summary>
public class SwellBoxTests
{
    private const int Rate = 48000;

    private static SoundEngine EngineWith(int hz, int channels = 1)
    {
        int loop = Rate / 10;   // seamless for every multiple of 10 Hz
        var sample = WavLoader.Decode(TestWav.Sine(hz, 1.0, Rate, channels: channels, loops: [(loop, loop * 8 - 1)]));
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], Releases = [], Gain = 1, MidiKey = 60 }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        engine.Render(new float[1024]);
        return engine;
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512) engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    private static double Rms(float[] stereo, int channel = 0)
    {
        double sum = 0;
        int from = stereo.Length / 4 * 2;   // the second half: the box has settled
        for (int i = from + channel; i < stereo.Length; i += 2) sum += stereo[i] * stereo[i];
        return Math.Sqrt(sum / ((stereo.Length - from) / 2));
    }

    [Fact]
    public void An_open_box_leaves_the_sound_bit_for_bit_as_without_it()
    {
        float[] Play(bool darkens)
        {
            var engine = EngineWith(2000);
            engine.SwellBoxDarkens = darkens;
            engine.SetWindchestClosed(0, 0f);
            engine.PipeOn(0);
            return Render(engine, 0.5);
        }

        Assert.Equal(Play(false), Play(true));
    }

    [Theory]
    [InlineData(250)]
    [InlineData(800)]
    [InlineData(2000)]
    [InlineData(4000)]
    [InlineData(8000)]
    public void A_closed_box_takes_the_highs_away_and_leaves_the_bass(int hz)
    {
        double Level(float closed, int channels)
        {
            var engine = EngineWith(hz, channels);
            engine.SetWindchestClosed(0, closed);
            engine.PipeOn(0);
            var output = Render(engine, 0.5);
            Assert.Equal(Rms(output, 0), Rms(output, 1), 4);   // both channels alike
            return Rms(output);
        }

        foreach (int channels in new[] { 1, 2 })
        {
            double open = Level(0f, channels);
            Assert.Equal(SwellBox.ResponseDb(hz, 1), 20 * Math.Log10(Level(1f, channels) / open), 0.25);
            Assert.Equal(SwellBox.ResponseDb(hz, 0.5), 20 * Math.Log10(Level(0.5f, channels) / open), 0.25);
        }
        // What the curve promises: next to nothing in the bass, more than 8 dB at 4 kHz
        Assert.InRange(SwellBox.ResponseDb(250, 1), -0.6, 0);
        Assert.InRange(SwellBox.ResponseDb(4000, 1), -9, -8);
        Assert.Equal(0, SwellBox.ResponseDb(8000, 0), 9);
    }

    [Fact]
    public void Closing_the_box_on_a_held_note_never_clicks()
    {
        var engine = EngineWith(1000);
        engine.PipeOn(0);
        Render(engine, 0.2);
        engine.SetWindchestClosed(0, 1f);   // slammed shut between two blocks
        var output = Render(engine, 0.2);
        engine.SetWindchestClosed(0, 0f);   // and thrown open
        var back = Render(engine, 0.2);

        // A 1 kHz sine of amplitude 0.5 never moves more than this from one frame to the next; a click would
        double largestStep = 0.5 * 2 * Math.PI * 1000 / Rate * 1.02;
        foreach (var buffer in new[] { output, back })
            for (int f = 1; f < buffer.Length / 2; f++)
                Assert.True(Math.Abs(buffer[2 * f] - buffer[2 * f - 2]) <= largestStep, $"step at frame {f}");
    }

    [Fact]
    public void The_original_sound_of_the_A_B_button_and_the_switch_leave_the_box_as_GrandOrgue_plays_it()
    {
        double Level(Action<SoundEngine> set)
        {
            var engine = EngineWith(4000);
            set(engine);
            engine.SetWindchestClosed(0, 1f);
            engine.PipeOn(0);
            return Rms(Render(engine, 0.5));
        }

        double plain = Level(e => e.SwellBoxDarkens = false);
        Assert.Equal(plain, Level(e => e.EnrichmentBypassed = true), 6);
        Assert.True(Level(_ => { }) < plain * 0.5);
    }
}
