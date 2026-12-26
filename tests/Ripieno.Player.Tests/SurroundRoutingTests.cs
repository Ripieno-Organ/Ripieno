using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// Surround without a surround card (6 Dec 2026): what <see cref="SurroundRouting"/> decides, and the engine rendering
/// blocks of 4, 6 and 8 channels as a card would ask them - which speaker gets which microphone.
/// </summary>
public class SurroundRoutingTests
{
    private const int Rate = 48000;

    [Theory]
    [InlineData(SurroundMode.Auto, 8, 6, 6)]      // Windows says 5.1
    [InlineData(SurroundMode.Auto, 2, 2, 2)]
    [InlineData(SurroundMode.Auto, 8, 0, 2)]      // ASIO with 8 outputs: nobody knows the speakers
    [InlineData(SurroundMode.Auto, 6, 3, 2)]      // 2.1: no rear pair
    [InlineData(SurroundMode.Stereo, 8, 8, 2)]
    [InlineData(SurroundMode.Surround51, 8, 0, 6)]
    [InlineData(SurroundMode.Surround71, 6, 6, 2)] // more than the card opens
    [InlineData(SurroundMode.Quad, 4, 0, 4)]
    public void The_channels_come_from_the_speakers_Windows_has_or_from_the_users_choice(SurroundMode mode, int card, int speakers, int expected) =>
        Assert.Equal(expected, SurroundRouting.ChannelsFor(mode, card, speakers));

    [Fact]
    public void Only_the_modes_the_card_can_open_are_offered()
    {
        Assert.Equal([SurroundMode.Auto, SurroundMode.Stereo], SurroundRouting.Offered(2));
        Assert.Equal([SurroundMode.Auto, SurroundMode.Stereo, SurroundMode.Quad, SurroundMode.Surround51], SurroundRouting.Offered(6));
    }

    [Fact]
    public void Far_and_rear_microphones_go_behind_the_others_stay_in_front()
    {
        var routing = SurroundRouting.For(6, false, ["DIR", "DIFF", "Rear"], [true, true, true], null);
        Assert.Equal(2, routing.Buses);
        Assert.Equal([0, 0, 1], new[] { routing.BusOf(0), routing.BusOf(1), routing.BusOf(2) });
        Assert.Equal(0, routing.BusOf(-1));
        Assert.Equal("Rear", routing.Behind);
    }

    [Fact]
    public void Stereo_card_no_rear_microphone_only_rear_ones_or_the_organs_own_choice_all_in_front()
    {
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(2, false, ["DIR", "Rear"], [true, true], null));
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(6, false, ["DIR", "DIFF"], [true, true], null));
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(6, false, ["DIR", "Rear"], [false, true], null));
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(6, false, ["DIR", "Rear"], [true, false], null));
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(6, true, ["DIR", "Rear"], [true, true], null));
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(6, false, [], [], null));
    }

    [Fact]
    public void A_simulated_far_microphone_goes_behind_too()
    {
        var routing = SurroundRouting.For(4, false, [], [], ["Lontano"]);
        Assert.Equal((2, 1), (routing.Buses, routing.WetBus));
        Assert.Same(SurroundRouting.Stereo, SurroundRouting.For(4, false, [], [], ["DIFF"]));
    }

    // ------------------------------------------------------------------ the engine

    private static SampleData Sine(double hz)
    {
        int period = (int)Math.Round(Rate / hz), frames = Rate / 2;
        int periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(hz, 0.5, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
    }

    private static PipeSound Pipe(double hz, int microphone) => new()
    {
        Attacks = [new AttackSection { Sample = Sine(hz) }],
        Releases = [],
        Gain = 0.25f,
        MidiKey = 60,
        Microphone = microphone,
    };

    private static SoundEngine EngineWith(OrganSound organ)
    {
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        return engine;
    }

    /// <summary>A front pipe at 440 Hz and its rear microphone at 660 Hz, so each can be told in every channel.</summary>
    private static OrganSound FrontAndRear() => new()
    {
        Pipes = [Pipe(440, 0), Pipe(660, 1)],
        Microphones = ["Front", "Rear"],
        WindchestCount = 1,
        WindchestTremulants = [[]],
    };

    private static (float[] Out, float[] Down) Render(SoundEngine engine, int channels, double seconds = 0.5)
    {
        int frames = (int)(seconds * Rate);
        var output = new float[frames * channels];
        var down = new float[frames * 2];
        for (int f = 0; f < frames; f += 256)
        {
            int n = Math.Min(256, frames - f);
            engine.Render(output.AsSpan(f * channels, n * channels), channels, down.AsSpan(f * 2, n * 2));
        }
        return (output, down);
    }

    /// <summary>How much of a tone a channel holds (amplitude), over the last half of the take.</summary>
    private static double Tone(float[] interleaved, int channels, int channel, double hz)
    {
        int frames = interleaved.Length / channels, from = frames / 2;
        double re = 0, im = 0;
        for (int f = from; f < frames; f++)
        {
            double w = 2 * Math.PI * hz * f / Rate;
            re += interleaved[f * channels + channel] * Math.Cos(w);
            im += interleaved[f * channels + channel] * Math.Sin(w);
        }
        return 2 * Math.Sqrt(re * re + im * im) / (frames - from);
    }

    [Theory]
    [InlineData(4, new[] { 2, 3 })]
    [InlineData(6, new[] { 4, 5 })]
    [InlineData(8, new[] { 4, 5, 6, 7 })]
    public void The_rear_microphone_plays_from_the_rear_speakers_and_the_front_one_from_the_front(int channels, int[] rear)
    {
        using var engine = EngineWith(FrontAndRear());
        Render(engine, channels, 0.01);
        engine.PipeOn(0);
        engine.PipeOn(1);
        var (output, down) = Render(engine, channels);

        Assert.Equal("Rear", engine.Surround.Behind);
        for (int c = 0; c < channels; c++)
        {
            double front = Tone(output, channels, c, 440), behind = Tone(output, channels, c, 660);
            if (c < 2) { Assert.True(front > 0.1, $"front tone missing in channel {c}: {front}"); Assert.True(behind < 0.002, $"rear tone in front channel {c}: {behind}"); }
            else if (rear.Contains(c)) { Assert.True(behind > 0.05, $"rear tone missing in channel {c}: {behind}"); Assert.True(front < 0.002, $"front tone in rear channel {c}: {front}"); }
            else Assert.True(front + behind < 0.002, $"channel {c} (centre, subwoofer) is not silent");
        }
        // What is recorded is the stereo of before: both microphones
        Assert.True(Tone(down, 2, 0, 440) > 0.1 && Tone(down, 2, 0, 660) > 0.1);
    }

    [Fact]
    public void The_recorded_stereo_of_a_surround_block_is_the_stereo_block()
    {
        using var wide = EngineWith(FrontAndRear());
        using var stereo = EngineWith(FrontAndRear());
        Render(wide, 6, 0.01);
        var warm = new float[2 * 480];
        stereo.Render(warm);
        foreach (var engine in new[] { wide, stereo }) { engine.PipeOn(0); engine.PipeOn(1); }
        var (_, down) = Render(wide, 6, 0.25);
        var plain = new float[down.Length];
        for (int i = 0; i < plain.Length; i += 512) stereo.Render(plain.AsSpan(i, Math.Min(512, plain.Length - i)));

        for (int i = 0; i < down.Length; i++) Assert.True(Math.Abs(down[i] - plain[i]) < 1e-5, $"sample {i}: {down[i]} vs {plain[i]}");
    }

    [Fact]
    public void All_stereo_keeps_the_rear_microphone_in_front_on_a_surround_card()
    {
        using var engine = EngineWith(FrontAndRear());
        engine.AllStereo = true;
        Render(engine, 6, 0.01);
        engine.PipeOn(0);
        engine.PipeOn(1);
        var (output, _) = Render(engine, 6);

        Assert.True(Tone(output, 6, 0, 660) > 0.1);
        Assert.True(Tone(output, 6, 4, 660) < 0.002);
    }

    [Fact]
    public void A_simulated_far_microphone_plays_behind_and_its_source_in_front()
    {
        var organ = new OrganSound { Pipes = [Pipe(440, -1)], WindchestCount = 1, WindchestTremulants = [[]] };
        using var engine = EngineWith(organ);
        // The far microphone: the source again 30 ms later at half the level
        var taps = new float[Rate * 30 / 1000 + 1];
        taps[^1] = 0.5f;
        engine.SetMicrophoneSimulation(organ, new MicrophoneSimulation("Vicino", ["Lontano"], [true], new ImpulseResponse(taps, (float[])taps.Clone(), Rate), ""));
        // Built on the side: under load it can take longer than any fixed wait, so wait for it to end (26 Dec 2026)
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (engine.MicrophoneSimulationBuilding && wait.Elapsed.TotalSeconds < 20) Thread.Sleep(5);
        Assert.False(engine.MicrophoneSimulationBuilding);
        Render(engine, 4, 0.2);   // the response fades in
        engine.PipeOn(0);
        var (output, _) = Render(engine, 4, 1.0);

        double front = Tone(output, 4, 0, 440), behind = Tone(output, 4, 2, 440);
        Assert.Equal((2, 1), (engine.Surround.Buses, engine.Surround.WetBus));
        Assert.InRange(front, 0.11, 0.135);           // the source alone, not source + copy
        Assert.InRange(behind / front, 0.45, 0.55); // the copy alone, behind
    }
}
