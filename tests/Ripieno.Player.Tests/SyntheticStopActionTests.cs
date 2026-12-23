using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SyntheticStopActionTests
{
    private const int Rate = 48000;

    [Fact]
    public void A_theme_without_a_sound_is_silent_and_an_unknown_one_gets_the_first()
    {
        Assert.Null(SyntheticStopAction.VoiceOf(null));
        Assert.Null(SyntheticStopAction.VoiceOf(" "));
        Assert.Same(SyntheticStopAction.Voices[0], SyntheticStopAction.VoiceOf("pomello"));
        Assert.Same(SyntheticStopAction.Voices[0], SyntheticStopAction.VoiceOf("non-esiste"));
    }

    [Fact]
    public void Every_stop_has_its_own_take_always_the_same()
    {
        string[] stops = ["Principal 8'", "Octava 4'", "Quinta 3'", "Mixtur 6 fach", "Trommeten 8'", "Flött 4'", "Dulcian 16'", "Regal 8'"];
        Assert.All(stops, s => Assert.InRange(SyntheticStopAction.TakeOf(s), 0, SyntheticStopAction.Variants - 1));
        Assert.Equal(SyntheticStopAction.TakeOf("Principal 8'"), SyntheticStopAction.TakeOf("Principal 8'"));
        Assert.True(stops.Select(SyntheticStopAction.TakeOf).Distinct().Count() >= 4);   // spread over the takes
    }

    [Fact]
    public void Every_take_is_short_percussive_different_and_never_too_loud()
    {
        var pipes = SyntheticStopAction.Pipes(windchest: 3);
        Assert.Equal(SyntheticStopAction.PipeCount, pipes.Length);
        Assert.All(pipes, p =>
        {
            Assert.True(p.Percussive);
            Assert.Equal(GoNoiseKind.StopAction, p.NoiseKind);
            Assert.Equal(3, p.Windchest);
            var sample = p.Attacks[0].Sample;
            Assert.Empty(sample.Loops);
            Assert.Equal((int)(SyntheticStopAction.Seconds * Rate), sample.Frames);
            int peak = sample.Data.Max(s => Math.Abs((int)s));
            Assert.True(peak > 0);
            Assert.True(20 * Math.Log10(peak / 32768.0) <= SyntheticStopAction.PeakDbfs + 0.1);
            Assert.Equal(0, sample.Data[^1]);   // ends in silence: no click at its end
        });
        Assert.Equal(pipes.Length, pipes.Select(p => p.Attacks[0].Sample.Data.Sum(s => (long)Math.Abs((int)s))).Distinct().Count());   // every take its own
        Assert.Same(pipes[0].Attacks[0].Sample, SyntheticStopAction.Pipes(0)[0].Attacks[0].Sample);   // made once
    }

    private static (SoundEngine Engine, OrganSound Organ) EngineWithStopActionsOnly()
    {
        var organ = new OrganSound
        {
            Pipes = SyntheticStopAction.Pipes(windchest: 0),
            WindchestCount = 1,
            WindchestTremulants = [[]],
            SyntheticStopActions = 0,
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        return (engine, organ);
    }

    private static double Rms(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512) engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        double sum = 0;
        foreach (float s in buffer) sum += (double)s * s;
        return Math.Sqrt(sum / buffer.Length);
    }

    [Fact]
    public void A_knob_moved_sounds_once_then_dies_and_the_organ_s_stop_noise_switch_silences_it()
    {
        var (engine, organ) = EngineWithStopActionsOnly();
        Assert.Equal(0, Rms(engine, 0.1));

        engine.StopAction(organ, pulled: true, take: 0);
        Assert.True(Rms(engine, 0.5) > 0);
        Rms(engine, 1.0);
        Assert.Equal(0, Rms(engine, 0.2));   // percussive: rang to its end, as long as a take

        // The organ's «Rumore dei registri» acts on it like on a recorded one
        engine.SetNoise(GoNoiseKind.StopAction, false, 0);
        Rms(engine, 0.1);   // the level glides to it over a block
        Thread.Sleep(SoundEngine.StopActionGap * 2);
        engine.StopAction(organ, pulled: false, take: 0);
        Assert.Equal(0, Rms(engine, 0.5));
    }

    [Fact]
    public void Stops_moved_together_knock_once()
    {
        var (engine, organ) = EngineWithStopActionsOnly();
        engine.StopAction(organ, pulled: true, take: 0);
        double one = Rms(engine, 0.5);

        Thread.Sleep(SoundEngine.StopActionGap * 2);
        for (int i = 0; i < 10; i++) engine.StopAction(organ, pulled: true, take: i);   // a combination drawing ten stops
        double ten = Rms(engine, 0.5);
        Assert.True(ten < one * 1.5, $"uno {one}, dieci insieme {ten}");
    }

    [Fact]
    public void An_organ_without_ripieno_s_stop_noise_ignores_the_call()
    {
        var engine = new SoundEngine(Rate) { MixThreads = 1 };
        engine.StopAction(OrganSound.Empty, pulled: true, take: 0);
        Assert.Equal(0, Rms(engine, 0.1));
    }
}
