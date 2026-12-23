using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SoundEngineTests
{
    private const int Rate = 48000;

    private static SampleData LoopedSine(double hz, int rate = Rate, double seconds = 0.5, int[]? cues = null)
    {
        // A loop over a whole number of periods, as a sample set editor would place it
        int period = (int)Math.Round(rate / hz);
        int frames = (int)(seconds * rate);
        int periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(hz, seconds, rate, loops: [(period * 2, period * 2 + periods * period - 1)], cues: cues));
    }

    private static (SoundEngine Engine, OrganSound Organ) EngineWith(params PipeSound?[] pipes)
    {
        var organ = new OrganSound
        {
            Pipes = pipes,
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        // Exact pitch under test: GrandOrgue's 1-cent random speaking and the wind model's flutter
        // (both kept on in the player) are off here; the wind model has its own tests
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        return (engine, organ);
    }

    private static PipeSound Pipe(SampleData attack, float cents = 0, float gain = 1, ReleaseSection[]? releases = null, int midiKey = 60) => new()
    {
        Attacks = [new AttackSection { Sample = attack }],
        Releases = releases ?? [],
        PitchCents = cents,
        Gain = gain,
        MidiKey = midiKey,
    };

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512)
            engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    [Fact]
    public void A_pipe_sounds_at_the_pitch_of_its_sample()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(480)));
        Render(engine, 0.01);

        engine.PipeOn(0);
        var output = Render(engine, 1.0);

        Assert.Equal(480, TestWav.MeasureHz(output, Rate), 0.2);
    }

    [Fact]
    public void Perspectives_of_one_pipe_share_the_random_detune()
    {
        // Two microphone recordings of the same pipe, started together: with the detune drawn per voice they
        // beat (29 Oct 2026, metallic mixtures); drawn once per physical pipe their sum keeps a steady level
        var second = Pipe(LoopedSine(480));
        second.PhysicalPipe = 0;
        var (engine, _) = EngineWith(Pipe(LoopedSine(480)), second);
        engine.RandomDetuneCents = 20;
        Render(engine, 0.01);

        engine.PipeOn(0);
        engine.PipeOn(1);
        Render(engine, 0.2); // past the fade-in
        var output = Render(engine, 2.0);

        Assert.InRange(LevelSpread(output), 0, 0.5);
    }

    [Fact]
    public void Microphone_level_turns_its_pipes_down_while_they_sound()
    {
        var close = Pipe(LoopedSine(480), gain: 0.25f); // quiet enough for the limiter to stay out of it
        var far = Pipe(LoopedSine(480), gain: 0.25f);
        close.Microphone = 0;
        far.Microphone = 1;
        var (engine, _) = EngineWith(close, far);
        engine.RandomDetuneCents = 0;
        Render(engine, 0.01);
        engine.PipeOn(0);
        engine.PipeOn(1);
        Render(engine, 0.2);
        double both = Rms(Render(engine, 0.5));

        engine.SetMicrophoneLevel(1, -120); // the far microphone pulled all the way down
        Render(engine, 0.1);
        double closeOnly = Rms(Render(engine, 0.5));

        Assert.Equal(0.5, closeOnly / both, 0.02);
    }

    private static double Rms(float[] stereo) => Math.Sqrt(stereo.Sum(s => (double)s * s) / stereo.Length);

    [Fact]
    public void Unrelated_pipes_get_their_own_random_detune()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(480)), Pipe(LoopedSine(480)));
        engine.RandomDetuneCents = 20;
        Render(engine, 0.01);

        engine.PipeOn(0);
        engine.PipeOn(1);
        Render(engine, 0.2);
        var output = Render(engine, 2.0);

        Assert.True(LevelSpread(output) > 2, "two detuned copies must beat");
    }

    /// <summary>Peak-to-trough swing of the level, in dB, over 50 ms windows.</summary>
    private static double LevelSpread(float[] stereo)
    {
        int window = Rate / 20 * 2;
        double min = double.MaxValue, max = 0;
        for (int i = 0; i + window <= stereo.Length; i += window)
        {
            double sum = 0;
            for (int j = i; j < i + window; j++) sum += stereo[j] * stereo[j];
            double rms = Math.Sqrt(sum / window);
            min = Math.Min(min, rms);
            max = Math.Max(max, rms);
        }
        return 20 * Math.Log10(max / Math.Max(min, 1e-9));
    }

    [Fact]
    public void PitchTuning_in_cents_retunes_the_sample()
    {
        // 480 Hz = exactly 100 frames per period, so the test loop is seamless
        var (engine, _) = EngineWith(Pipe(LoopedSine(480), cents: 1200), Pipe(LoopedSine(480), cents: -100));
        Render(engine, 0.01);

        engine.PipeOn(0);
        Assert.Equal(960, TestWav.MeasureHz(Render(engine, 0.5), Rate), 1);
        engine.AllNotesOff();
        Render(engine, 0.01);

        engine.PipeOn(1);
        Assert.Equal(480 / Math.Pow(2, 1 / 12.0), TestWav.MeasureHz(Render(engine, 1.0), Rate), 0.5);
    }

    [Fact]
    public void Polyphase_interpolation_keeps_bright_retuned_sines_purer_than_Hermite()
    {
        // The polyphase sinc (GrandOrgue's 8 taps when this was written, 16 since 11 Nov 2026: see InterpolationPurityTests)
        // vs the old 4-point Hermite, on sines shifted up 454 cents; the figures below are the 8-tap ones.
        // Hermite is the cleaner of the two below ~4 kHz (both beyond 50 dB there, inaudible); the sinc
        // wins where it matters for an organ's upper harmonics: measured 46 vs 35 dB at 8 kHz, 47 vs 23 at 12 kHz
        double Purity(int hz, bool polyphase)
        {
            var (engine, _) = EngineWith(Pipe(LoopedSine(hz, seconds: 1.0), cents: 454));
            engine.Polyphase = polyphase;
            Render(engine, 0.01);
            engine.PipeOn(0);
            return TestWav.PurityDb(Render(engine, 1.0), hz * Math.Pow(2, 454 / 1200.0), Rate, Rate / 10);
        }

        Assert.True(Purity(1000, true) > 50, $"polyphase at 1 kHz: {Purity(1000, true):0.0} dB");
        Assert.True(Purity(8000, true) > Purity(8000, false) + 6, $"8 kHz: polyphase {Purity(8000, true):0.0} dB, Hermite {Purity(8000, false):0.0} dB");
        Assert.True(Purity(12000, true) > Purity(12000, false) + 10, $"12 kHz: polyphase {Purity(12000, true):0.0} dB, Hermite {Purity(12000, false):0.0} dB");
    }

    [Fact]
    public void Random_detuning_spreads_the_notes_within_the_chosen_cents_and_can_be_switched_off()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(480)));
        engine.RandomDetuneCents = 0;
        Render(engine, 0.01);
        engine.PipeOn(0);
        Assert.Equal(480, TestWav.MeasureHz(Render(engine, 1.0), Rate), 0.05);
        engine.PipeOff(0);
        Render(engine, 0.5);

        engine.RandomDetuneCents = 20; // wide enough to measure; GrandOrgue's default is 1 cent
        var seen = new List<double>();
        for (int n = 0; n < 8; n++)
        {
            engine.PipeOn(0);
            seen.Add(TestWav.MeasureHz(Render(engine, 0.5), Rate, Rate / 10));
            engine.PipeOff(0);
            Render(engine, 0.5);
        }
        double limit = 480 * Math.Pow(2, 20 / 1200.0) - 480; // +-5.6 Hz
        Assert.All(seen, hz => Assert.InRange(hz, 480 - limit - 0.1, 480 + limit + 0.1));
        Assert.True(seen.Max() - seen.Min() > 1, $"all notes at {string.Join(", ", seen.Select(h => h.ToString("0.00")))}");
    }

    [Fact]
    public void Brightness_lifts_the_highs_and_dips_the_lows()
    {
        double Level(int hz, float tilt)
        {
            var (engine, _) = EngineWith(Pipe(LoopedSine(hz, seconds: 1.0)));
            engine.BrightnessDb = tilt;
            Render(engine, 0.01);
            engine.PipeOn(0);
            // Fitted amplitude, not the sample peak: 6 samples per period at 8 kHz would miss the crest
            return TestWav.FitAmplitude(Render(engine, 0.5), hz, Rate, Rate / 5);
        }
        Assert.InRange(Level(8000, 6) / Level(8000, 0), 1.7, 2.1);   // +6 dB high up
        Assert.InRange(Level(200, 6) / Level(200, 0), 0.47, 0.6);    // -6 dB low down
        Assert.InRange(Level(1000, 6) / Level(1000, 0), 0.8, 1.25);  // the middle hardly moves
    }

    [Fact]
    public void A_44100_sample_keeps_its_pitch_on_a_48000_output()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(441, rate: 44100))); // 100 frames per period at 44100
        Render(engine, 0.01);

        engine.PipeOn(0);

        Assert.Equal(441, TestWav.MeasureHz(Render(engine, 1.0), Rate), 0.5);
    }

    [Fact]
    public void A_looped_pipe_keeps_sounding_while_held()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(440, seconds: 0.3)));
        Render(engine, 0.01);

        engine.PipeOn(0);
        var output = Render(engine, 2.0);

        int frames = output.Length / 2;
        Assert.InRange(TestWav.Peak(output, frames - 4800, frames), 0.45f, 0.55f);
        Assert.Equal(1, engine.ActiveVoices);
    }

    [Fact]
    public void Without_loops_the_sample_plays_once()
    {
        var (engine, _) = EngineWith(Pipe(WavLoader.Decode(TestWav.Sine(440, 0.2))));
        Render(engine, 0.01);

        engine.PipeOn(0);
        var output = Render(engine, 0.5);

        Assert.Equal(0f, TestWav.Peak(output, Rate / 4, Rate / 2));
        Assert.Equal(0, engine.ActiveVoices);
    }

    [Fact]
    public void Releasing_without_release_sample_fades_out_in_the_GrandOrgue_default_time()
    {
        var pipe = Pipe(LoopedSine(440), midiKey: 90); // treble: 6 ms crossfade
        var (engine, _) = EngineWith(pipe);
        Render(engine, 0.01);
        engine.PipeOn(0);
        Render(engine, 0.2);

        engine.PipeOff(0);
        var output = Render(engine, 0.1);

        Assert.Equal(6, pipe.DefaultCrossfadeMs);
        Assert.Equal(0f, TestWav.Peak(output, Rate / 50, output.Length / 2));
        Assert.Equal(0, engine.ActiveVoices);
    }

    [Fact]
    public void The_release_sample_follows_the_attack()
    {
        var release = WavLoader.Decode(TestWav.Sine(440, 0.3, amplitude: 0.2));
        var (engine, _) = EngineWith(Pipe(LoopedSine(440), releases: [new ReleaseSection { Sample = release }]));
        Render(engine, 0.01);
        engine.PipeOn(0);
        Render(engine, 1.0); // past the attack time, so the release is not scaled down

        engine.PipeOff(0);
        var output = Render(engine, 0.5);

        Assert.InRange(TestWav.Peak(output, Rate / 5, Rate / 4), 0.18f, 0.22f); // only the release left
        Assert.Equal(0f, TestWav.Peak(output, Rate * 2 / 5, output.Length / 2));
    }

    [Fact]
    public void The_release_fades_in_while_the_attack_fades_out_so_the_level_never_jumps()
    {
        // GrandOrgue (GOSoundSamplerPlayer::CreateReleaseSampler) sets the release fader to rise
        // over the same crossfade the attack decays in. Starting the release at full volume
        // made the note louder for a moment at every key release, with a click.
        var release = WavLoader.Decode(TestWav.Sine(220, 1.0, amplitude: 0.5));
        var (engine, _) = EngineWith(Pipe(LoopedSine(220), releases: [new ReleaseSection { Sample = release }]));
        engine.ReleaseAlignment = false;
        Render(engine, 0.01);
        engine.PipeOn(0);
        float sustain = TestWav.Peak(Render(engine, 1.0), Rate / 2, Rate);

        engine.PipeOff(0);
        var output = Render(engine, 0.4);

        for (int from = 0; from + Rate / 100 <= output.Length / 2; from += Rate / 100)
            Assert.True(TestWav.Peak(output, from, from + Rate / 100) <= sustain * 1.05f,
                $"level jumps to {TestWav.Peak(output, from, from + Rate / 100):0.000} at {from * 1000 / Rate} ms (sustain {sustain:0.000})");
        Assert.InRange(TestWav.Peak(output, Rate / 4, Rate * 3 / 10), sustain * 0.9f, sustain * 1.05f); // the release alone, at full level
    }

    [Fact]
    public void A_cue_point_starts_the_release_inside_the_attack_file()
    {
        // Attack at 0.5 for 0.4 s, then a quieter tail (release) from the cue point
        int cue = (int)(0.4 * Rate);
        var samples = new double[(int)(0.7 * Rate)];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (i < cue ? 0.5 : 0.1) * Math.Sin(2 * Math.PI * 480 * i / Rate);
        var data = WavLoader.Decode(TestWav.Build(samples, Rate, 16, 1, loops: [(4800, 14399)], cues: [cue]));
        var pipe = new PipeSound
        {
            Attacks = [new AttackSection { Sample = data }],
            Releases = [new ReleaseSection { Sample = data, Start = data.CuePoint }],
            MidiKey = 90,
        };
        var (engine, _) = EngineWith(pipe);
        Render(engine, 0.01);
        engine.PipeOn(0);
        Render(engine, 1.0);

        engine.PipeOff(0);
        var output = Render(engine, 0.4);

        Assert.InRange(TestWav.Peak(output, Rate / 10, Rate / 5), 0.09f, 0.11f);
    }

    // Which release a key up plays, how soft and how short after a staccato note: keys.rs, with its tests there

    [Fact]
    public void The_release_of_a_staccato_note_fades_out_but_a_held_note_keeps_its_whole_release()
    {
        var release = WavLoader.Decode(TestWav.Sine(220, 1.5, amplitude: 0.5)); // 1.5 s: the room fills in 130 ms
        var (engine, _) = EngineWith(Pipe(LoopedSine(220), releases: [new ReleaseSection { Sample = release }], midiKey: 100));
        engine.ReleaseAlignment = false;
        Render(engine, 0.01);

        engine.PipeOn(0);
        Render(engine, 0.01); // 10 ms: decays over 130 + 6000 * 10 / 130 = 591 ms
        engine.PipeOff(0);
        var staccato = Render(engine, 1.2);
        Assert.InRange(TestWav.Peak(staccato, Rate / 10, Rate / 5), 0.1f, 0.5f);      // sounding at 100-200 ms
        Assert.InRange(TestWav.Peak(staccato, Rate * 7 / 10, Rate), 0f, 0.005f);      // gone after 700 ms

        engine.PipeOn(0);
        Render(engine, 1.0);
        engine.PipeOff(0);
        var held = Render(engine, 1.2);
        Assert.InRange(TestWav.Peak(held, Rate * 7 / 10, Rate), 0.45f, 0.55f);        // still at full level
    }

    [Fact]
    public void The_release_tail_setting_cuts_long_releases_short()
    {
        var release = WavLoader.Decode(TestWav.Sine(220, 2.0, amplitude: 0.5));
        var (engine, _) = EngineWith(Pipe(LoopedSine(220), releases: [new ReleaseSection { Sample = release }]));
        engine.ReleaseAlignment = false;
        engine.ReleaseTailMs = 300;
        Render(engine, 0.01);
        engine.PipeOn(0);
        Render(engine, 1.0);
        engine.PipeOff(0);
        var output = Render(engine, 1.0);
        Assert.InRange(TestWav.Peak(output, Rate / 10, Rate / 5), 0.1f, 0.5f);
        Assert.InRange(TestWav.Peak(output, Rate * 4 / 10, Rate / 2), 0f, 0.005f);
    }

    [Fact]
    public void Pipe_gain_and_windchest_gain_scale_the_output()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(440), gain: 0.5f));
        Render(engine, 0.01);
        engine.PipeOn(0);
        Assert.InRange(TestWav.Peak(Render(engine, 0.5), Rate / 5, Rate / 2), 0.23f, 0.27f);

        engine.SetWindchestGain(0, 0.5f);
        var output = Render(engine, 0.5);
        Assert.InRange(TestWav.Peak(output, Rate / 5, Rate / 2), 0.11f, 0.14f);
    }

    [Fact]
    public void A_synth_tremulant_modulates_the_amplitude_of_its_windchest()
    {
        var organ = new OrganSound
        {
            Pipes = [Pipe(LoopedSine(440))],
            WindchestCount = 1,
            Tremulants = [new TremulantSettings(false, 200, 100, 100, 40)],
            WindchestTremulants = [[0]],
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f };
        engine.SetOrgan(organ);
        Render(engine, 0.01);
        engine.PipeOn(0);
        engine.SetTremulant(0, true);

        var output = Render(engine, 1.0);

        // +-20% around 0.5 once the tremulant has started
        Assert.InRange(TestWav.Peak(output, Rate / 2, Rate), 0.57f, 0.63f);
    }

    [Fact]
    public void A_held_note_switches_to_the_tremulant_attack_when_the_wave_tremulant_starts()
    {
        // GrandOrgue's SwitchToAnotherAttack: the plain attack decays, the tremulant one rises
        // 240 and 320 Hz: whole periods of 200 and 150 frames, so the loops do not detune them
        var plain = new AttackSection { Sample = LoopedSine(240), TremulantState = 0 };
        var withTrem = new AttackSection { Sample = LoopedSine(320), TremulantState = 1 };
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [plain, withTrem], MidiKey = 60 }],
            WindchestCount = 1,
            Tremulants = [new TremulantSettings(true, 200, 100, 100, 0)],
            WindchestTremulants = [[0]],
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f };
        engine.SetOrgan(organ);
        Render(engine, 0.01);
        engine.PipeOn(0);
        Assert.Equal(240, TestWav.MeasureHz(Render(engine, 0.5), Rate), 0.5);

        engine.SetTremulant(0, true);
        var switching = Render(engine, 0.3);
        Assert.Equal(320, TestWav.MeasureHz(Render(engine, 0.5), Rate), 0.5);
        Assert.InRange(TestWav.Peak(switching, 0, (int)(0.3 * Rate)), 0.3f, 0.55f); // no gap, no doubling

        engine.SetTremulant(0, false);
        Render(engine, 0.3);
        Assert.Equal(240, TestWav.MeasureHz(Render(engine, 0.5), Rate), 0.5);
        Assert.Equal(1, engine.ActiveVoices); // the old attacks faded away
    }

    [Fact]
    public void An_independent_release_starts_at_once_while_the_attack_rings_on()
    {
        // GrandOrgue HasIndependentRelease (drawstop and key noises): pull noise = attack, push noise = release
        var attack = WavLoader.Decode(TestWav.Sine(300, 1.0, amplitude: 0.4));
        var release = WavLoader.Decode(TestWav.Sine(600, 0.5, amplitude: 0.4));
        var pipe = new PipeSound
        {
            Attacks = [new AttackSection { Sample = attack }],
            Releases = [new ReleaseSection { Sample = release }],
            Percussive = true,
            IndependentRelease = true,
        };
        var (engine, _) = EngineWith(pipe);
        engine.ReleaseAlignment = false;
        Render(engine, 0.01);
        engine.PipeOn(0);
        Render(engine, 0.2);
        engine.PipeOff(0);
        var output = Render(engine, 0.1);

        Assert.InRange(TestWav.FitAmplitude(output, 300, Rate, 0), 0.35, 0.45); // the attack goes on, not faded
        Assert.InRange(TestWav.FitAmplitude(output, 600, Rate, 0), 0.35, 0.45); // the release at full level from the start
    }

    [Fact]
    public void Each_kind_of_noise_can_be_switched_off_or_set_lower()
    {
        var pipe = new PipeSound { Attacks = [new AttackSection { Sample = LoopedSine(480) }], NoiseKind = Ripieno.Core.Models.Go.GoNoiseKind.KeyAction };
        var (engine, _) = EngineWith(pipe);
        Render(engine, 0.01);
        engine.PipeOn(0);
        float full = TestWav.Peak(Render(engine, 0.3), Rate / 10, Rate * 3 / 10);

        engine.SetNoise(Ripieno.Core.Models.Go.GoNoiseKind.KeyAction, false, 0);
        Render(engine, 0.05);
        Assert.Equal(0f, TestWav.Peak(Render(engine, 0.1), 0, Rate / 10));

        engine.SetNoise(Ripieno.Core.Models.Go.GoNoiseKind.KeyAction, true, -6);
        Render(engine, 0.05);
        Assert.InRange(TestWav.Peak(Render(engine, 0.1), 0, Rate / 10) / full, 0.45, 0.55);

        engine.SetNoise(Ripieno.Core.Models.Go.GoNoiseKind.Blower, false, 0); // another kind leaves this one alone
        Assert.InRange(engine.NoiseGain(Ripieno.Core.Models.Go.GoNoiseKind.KeyAction), 0.49f, 0.51f);
    }

    [Fact]
    public void Installing_another_organ_silences_the_previous_one()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(440)));
        Render(engine, 0.01);
        engine.PipeOn(0);
        Render(engine, 0.1);

        engine.SetOrgan(new OrganSound { Pipes = [], WindchestCount = 1, WindchestTremulants = [[]] });
        var output = Render(engine, 0.1);

        Assert.Equal(0f, TestWav.Peak(output, 0, output.Length / 2));
    }

    [Fact]
    public void A_pipe_switched_on_right_after_the_organ_is_set_sounds()
    {
        // OrganSession.LoadAsync: SetOrgan, then OrganController.Start() at once engages the
        // DefaultToEngaged stops - the blower - before the audio thread has rendered a block
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(new OrganSound { Pipes = [Pipe(LoopedSine(480))], WindchestCount = 1, WindchestTremulants = [[]] });
        engine.PipeOn(0);

        var output = Render(engine, 0.3);

        Assert.True(TestWav.Peak(output, Rate / 10, Rate * 3 / 10) > 0.1f, "the blower started with the organ is heard");
    }

    [Fact]
    public void Pipe_events_of_the_previous_organ_do_not_reach_the_next()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(440)));
        Render(engine, 0.01);
        engine.PipeOn(0); // for the old organ, not rendered yet
        engine.SetOrgan(new OrganSound { Pipes = [Pipe(LoopedSine(440))], WindchestCount = 1, WindchestTremulants = [[]] });

        Render(engine, 0.1);

        Assert.Equal(0, engine.ActiveVoices);
    }

    [Fact]
    public void Out_of_range_pipes_are_ignored()
    {
        var (engine, _) = EngineWith(Pipe(LoopedSine(440)), null);
        Render(engine, 0.01);

        engine.PipeOn(1);
        engine.PipeOn(99);
        engine.PipeOff(-1);
        Render(engine, 0.1);

        Assert.Equal(0, engine.ActiveVoices);
    }
}
