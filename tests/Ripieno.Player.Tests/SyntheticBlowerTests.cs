using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SyntheticBlowerTests
{
    private const int Rate = 48000;

    [Fact]
    public void Every_voice_has_its_own_key_and_an_unknown_key_gives_the_first()
    {
        Assert.Equal(SyntheticBlower.Voices.Count, SyntheticBlower.Voices.Select(v => v.Key).Distinct().Count());
        Assert.Same(SyntheticBlower.Voices[0], SyntheticBlower.VoiceOf(null));
        Assert.Same(SyntheticBlower.Voices[0], SyntheticBlower.VoiceOf("non-esiste"));
        Assert.Equal("industriale", SyntheticBlower.VoiceOf("industriale").Key);
    }

    [Theory]
    [InlineData("ventola-fischi-attenuati")]
    [InlineData("come-szczecinek")]
    public void The_sound_starts_quiet_then_loops_without_a_seam_and_never_too_loud(string key)
    {
        var voice = SyntheticBlower.VoiceOf(key);
        var sample = SyntheticBlower.Sample(key);
        int spin = SyntheticBlower.SpinUpFrames(voice);
        var loop = Assert.Single(sample.Loops);
        Assert.Equal(new Engine.Samples.SampleLoop(spin, spin + SyntheticBlower.LoopFrames - 1), loop);
        Assert.Same(sample, SyntheticBlower.Sample(key));   // made once

        double Rms(int from, int frames)
        {
            double sum = 0;
            for (int i = 2 * from; i < 2 * (from + frames); i++) sum += (double)sample.Data[i] * sample.Data[i];
            return Math.Sqrt(sum / (2.0 * frames));
        }
        // The motor comes up to speed: quieter at its start than running (a voice with the falling start noise is loud there on purpose)
        if (voice.Whoop == 0) Assert.True(Rms(Rate / 5, Rate / 5) < Rms(spin, Rate) / 2);
        // Never over the peak allowed
        int peak = sample.Data.Max(s => Math.Abs((int)s));
        Assert.True(20 * Math.Log10(peak / 32768.0) <= SyntheticBlower.PeakDbfs + 0.1);
        // From the loop's last frame back to its first: a step like any other inside the sound, not a click
        int typical = 0, joint = 0;
        for (int i = 2 * spin + 2; i < sample.Data.Length; i++) typical = Math.Max(typical, Math.Abs(sample.Data[i] - sample.Data[i - 2]));
        for (int c = 0; c < 2; c++) joint = Math.Max(joint, Math.Abs(sample.Data[2 * spin + c] - sample.Data[sample.Data.Length - 2 + c]));
        Assert.True(joint <= typical, $"giunzione {joint}, dentro il suono al più {typical}");
    }

    [Fact]
    public void A_recorded_blower_comes_up_to_speed_over_a_few_seconds()
    {
        Assert.Equal(Math.Pow(10, SoundEngine.BlowerRiseFromDb / 20), SoundEngine.BlowerRise(0), 1e-4);
        Assert.True(SoundEngine.BlowerRise(1) > SoundEngine.BlowerRise(0.5));
        Assert.True(SoundEngine.BlowerRise(SoundEngine.BlowerRiseSeconds / 2) > 0.5);   // fast at first
        Assert.Equal(1f, SoundEngine.BlowerRise(SoundEngine.BlowerRiseSeconds));
        Assert.Equal(1f, SoundEngine.BlowerRise(60));
    }

    private static (SoundEngine Engine, OrganSound Organ) EngineWithBlowerOnly(bool ownBlower = false)
    {
        var organ = new OrganSound
        {
            Pipes = [SyntheticBlower.Pipe(windchest: 0, "industriale")],
            WindchestCount = 1,
            WindchestTremulants = [[]],
            SyntheticBlower = 0,
            OwnBlower = ownBlower,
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
    public void Ripieno_s_blower_plays_only_when_asked_and_rises_at_its_start()
    {
        var (engine, _) = EngineWithBlowerOnly();
        Assert.Equal(0, Rms(engine, 0.5));

        engine.SyntheticBlowerOn = true;
        double first = Rms(engine, 0.5);
        Rms(engine, 3);
        double steady = Rms(engine, 1);
        Assert.True(first > 0);
        Assert.True(steady > 3 * first, $"inizio {first}, a regime {steady}");

        // The organ's «Rumore del mantice» acts on it like on a recorded blower
        engine.SetNoise(GoNoiseKind.Blower, false, 0);
        Rms(engine, 0.2);
        Assert.Equal(0, Rms(engine, 0.2));

        engine.SetNoise(GoNoiseKind.Blower, true, 0);
        engine.SyntheticBlowerOn = false;
        Rms(engine, 1);
        Assert.Equal(0, Rms(engine, 0.2));
    }

    [Fact]
    public void A_blower_that_sounds_is_a_voice_but_nobody_playing()
    {
        var (engine, _) = EngineWithBlowerOnly();
        engine.SyntheticBlowerOn = true;
        Rms(engine, 0.5);
        Assert.True(engine.ActiveVoices > 0);
        Assert.Equal(0, engine.NotesSounding);
    }

    [Fact]
    public void Switched_on_again_the_blower_starts_again_from_its_switch_on()
    {
        var (engine, _) = EngineWithBlowerOnly();
        engine.SyntheticBlowerOn = true;
        Rms(engine, 4);
        double steady = Rms(engine, 0.5);

        engine.SetNoise(GoNoiseKind.Blower, false, 0);
        Rms(engine, 0.5);
        engine.SetNoise(GoNoiseKind.Blower, true, 0);
        Rms(engine, 0.1);
        double again = Rms(engine, 0.3);
        Assert.True(again < steady / 2, $"riacceso {again}, a regime {steady}");
    }

    [Fact]
    public void An_organ_with_its_own_blower_plays_ripieno_s_in_the_preview_or_when_chosen_in_its_place()
    {
        var (engine, organ) = EngineWithBlowerOnly(ownBlower: true);
        Assert.Equal(0, Rms(engine, 0.5));   // its recorded one chosen (none in this organ: silence)

        engine.SetNoise(GoNoiseKind.Blower, false, 0);   // even with the organ's blower switched off
        engine.SyntheticBlowerPreview = true;
        Rms(engine, 3);
        Assert.True(Rms(engine, 0.5) > 0);

        // Another voice while previewing: the engine takes it between two blocks
        engine.ChangeSyntheticBlower(organ, SyntheticBlower.Pipe(0, "industriale-grave"));
        Rms(engine, 0.1);
        Assert.Equal("industriale-grave", SyntheticBlower.Voices.First(v => SyntheticBlower.Sample(v.Key) == organ.Pipes[0]!.Attacks[0].Sample).Key);

        engine.SyntheticBlowerPreview = false;
        Rms(engine, 1);
        Assert.Equal(0, Rms(engine, 0.2));

        // One of Ripieno's chosen for the organ (OrganBlower, 10 Dec 2026): it plays in place of the recorded one
        engine.SetNoise(GoNoiseKind.Blower, true, 0);
        engine.SyntheticBlowerOn = true;
        Rms(engine, 3);
        Assert.True(Rms(engine, 0.5) > 0);
    }

    [Fact]
    public void Ripieno_s_blower_follows_the_loudness_of_the_organ()
    {
        // At the reference level it stays as made; a loud organ (turned down by its correction) gets it back, a soft one lowers it
        Assert.Equal(0 + OrganLevel.StandardBlowerDb, OrganLevel.SyntheticBlowerDb(OrganLevel.TargetDb, 0));
        Assert.Equal(6 + OrganLevel.StandardBlowerDb, OrganLevel.SyntheticBlowerDb(OrganLevel.TargetDb + 6, -6), 3);
        Assert.Equal(-9 + OrganLevel.StandardBlowerDb, OrganLevel.SyntheticBlowerDb(OrganLevel.TargetDb - 9, 0), 3);
        // Measured before the peak was kept: from the correction alone, or as made when there is none
        Assert.Equal(4 + OrganLevel.StandardBlowerDb, OrganLevel.SyntheticBlowerDb(null, -4), 3);
        Assert.Equal(0 + OrganLevel.StandardBlowerDb, OrganLevel.SyntheticBlowerDb(null, null));
        Assert.Equal(OrganLevel.MaxTrimDb + OrganLevel.StandardBlowerDb, OrganLevel.SyntheticBlowerDb(60, null));
    }
}
