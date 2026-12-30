using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>Temperaments (GrandOrgue's list) and the diapason of the whole organ.</summary>
public class TuningTests
{
    private const int Rate = 48000;

    /// <summary>A looped sine over whole periods, played as MIDI <paramref name="midiKey"/>.</summary>
    private static PipeSound Pipe(double hz, int midiKey, bool acceptsRetuning = true, float ownCents = 0, float rankCents = 0, float organCents = 0)
    {
        int period = (int)Math.Round(Rate / hz);
        int frames = Rate;
        int periods = (frames - period * 4) / period;
        var sample = WavLoader.Decode(TestWav.Sine(Rate / (double)period, 1.0, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
        return new PipeSound { Attacks = [new AttackSection { Sample = sample }], MidiKey = midiKey, AcceptsRetuning = acceptsRetuning,
            PitchCents = organCents + rankCents + ownCents, OwnPitchCents = ownCents, KeptPitchCents = rankCents };
    }

    private static SoundEngine EngineWith(params PipeSound[] pipes)
    {
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.SetOrgan(new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] });
        Render(engine, 0.01);
        return engine;
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512)
            engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }

    private static double Played(SoundEngine engine, int pipe)
    {
        engine.PipeOn(pipe);
        double hz = TestWav.MeasureHz(Render(engine, 1.0), Rate, Rate / 10);
        engine.PipeOff(pipe);
        Render(engine, 0.5);
        return hz;
    }

    private static double Cents(double hz, double reference) => 1200 * Math.Log2(hz / reference);

    [Fact]
    public void GrandOrgue_temperaments_are_all_there_and_Originale_comes_first()
    {
        Assert.Same(Temperaments.Original, Temperaments.All[0]);
        Assert.True(Temperaments.All.Count > 100, $"{Temperaments.All.Count} temperaments");
        Assert.Same(Temperaments.Recorded, Temperaments.All[1]);   // Ripieno's own, beside «Originale»: it adds nothing by note either
        Assert.All(Temperaments.All.Skip(2), t => Assert.Equal(12, t.Cents.Length));
        Assert.Equal(Temperaments.All.Count, Temperaments.All.Select(t => t.Name).Distinct().Count());
        Assert.Same(Temperaments.Original, Temperaments.ByName("non esiste"));
    }

    [Fact]
    public void Werckmeister_III_moves_each_note_by_its_cents_and_leaves_A_alone()
    {
        // GrandOrgue: C +11.73, C# +1.95, E +1.96, F +9.78, A 0 (cents from equal temperament)
        var w3 = Temperaments.ByName("Werckmeister III");
        Assert.Equal(11.73f, w3.OffsetFor(60), 2);
        double[] equal = [261.63, 277.18, 329.63, 349.23, 440.0];
        int[] keys = [60, 61, 64, 65, 69];
        var engine = EngineWith(keys.Select((k, i) => Pipe(equal[i], k)).ToArray());
        engine.SetTemperament(w3.Cents);

        for (int i = 0; i < keys.Length; i++)
        {
            double expected = Cents(equal[i], equal[i]) + w3.OffsetFor(keys[i]);
            double measured = Cents(Played(engine, i), Rate / Math.Round(Rate / equal[i]));
            Assert.InRange(measured, expected - 0.6, expected + 0.6);
        }
    }

    [Fact]
    public void A_pipe_that_refuses_retuning_ignores_the_temperament()
    {
        var engine = EngineWith(Pipe(261.63, 60, acceptsRetuning: false));
        engine.SetTemperament(Temperaments.ByName("Werckmeister III").Cents);
        double source = Rate / Math.Round(Rate / 261.63);
        Assert.InRange(Cents(Played(engine, 0), source), -0.5, 0.5);
    }

    [Fact]
    public void The_original_temperament_adds_nothing()
    {
        var engine = EngineWith(Pipe(440, 69));
        engine.SetTemperament(Temperaments.Original.Cents);
        double source = Rate / Math.Round(Rate / 440.0);
        Assert.InRange(Cents(Played(engine, 0), source), -0.5, 0.5);
    }

    [Fact]
    public void A_diapason_a_semitone_down_lowers_new_and_held_notes_by_5_9_percent()
    {
        var engine = EngineWith(Pipe(480, 71));
        double before = Played(engine, 0);

        engine.PitchCents = -100;
        Assert.InRange(Played(engine, 0) / before, 0.9428, 0.9447);   // 2^(-1/12) = 0.94387

        // A held note follows the change at once, the release too
        engine.PitchCents = 0;
        engine.PipeOn(0);
        Render(engine, 0.3);
        engine.PitchCents = -100;
        double held = TestWav.MeasureHz(Render(engine, 1.0), Rate, Rate / 10);
        Assert.InRange(held / before, 0.9428, 0.9447);
    }

    [Fact]
    public void As_recorded_a_pipe_sounds_where_its_sample_does_and_Originale_where_the_import_put_it()
    {
        // What the import of a Hauptwerk organ writes: each pipe its own cents to equal temperament
        var engine = EngineWith(Pipe(440, 69, ownCents: 23.4f), Pipe(480, 71, ownCents: -17.1f), Pipe(520, 72, ownCents: 31f));
        double[] source = [Rate / Math.Round(Rate / 440.0), Rate / Math.Round(Rate / 480.0), Rate / Math.Round(Rate / 520.0)];
        float[] own = [23.4f, -17.1f, 31f];
        for (int i = 0; i < 3; i++)
            Assert.InRange(Cents(Played(engine, i), source[i]), own[i] - 0.6, own[i] + 0.6);

        engine.SetTemperament(Temperaments.Recorded);
        for (int i = 0; i < 3; i++)
            Assert.InRange(Cents(Played(engine, i), source[i]), -0.3, 0.3);

        // and back: nothing of the organ was changed
        engine.SetTemperament(Temperaments.Original);
        Assert.InRange(Cents(Played(engine, 0), source[0]), own[0] - 0.6, own[0] + 0.6);
    }

    [Fact]
    public void As_recorded_a_borrowed_pipe_goes_down_with_the_organ_and_a_rank_keeps_its_own_tuning()
    {
        // Azzio on the laptop: recorded at A = 420 (every pipe near +80), six pipes on a neighbour's sample
        var pipes = new[]
        {
            Pipe(440, 69, ownCents: 80f), Pipe(440, 69, ownCents: 82f), Pipe(440, 69, ownCents: 78f),
            Pipe(440, 71, ownCents: 283.5f),                       // the sample of a pipe two semitones below
            Pipe(440, 69, ownCents: 80f, rankCents: 8f),           // a rank tuned sharp on purpose: its 8 cents stay
            Pipe(440, 69, acceptsRetuning: false, ownCents: 79f),
        };
        Assert.Equal(80f, RecordedPitch.Level(pipes));
        Assert.Equal(420.1, RecordedPitch.Diapason(pipes), 1);
        Assert.Equal([-80f, -82f, -78f, -80f, -80f, 0f], RecordedPitch.Offsets(pipes));
        Assert.Equal([-79f, -82f, -78f, -80f, -80f, 0f], RecordedPitch.With(pipes, [1f]));   // the organist's own tuning on top

        var engine = EngineWith(pipes);
        engine.SetTemperament(Temperaments.Recorded);
        double source = Rate / Math.Round(Rate / 440.0);
        Assert.InRange(Cents(Played(engine, 0), source), -0.3, 0.3);
        // two semitones above its lender as recorded, as its neighbours are: not 80 cents sharp
        Assert.InRange(Cents(Played(engine, 3), source), 202.9, 204.1);
        Assert.InRange(Cents(Played(engine, 4), source), 7.4, 8.6);
        Assert.InRange(Cents(Played(engine, 5), source), 78.4, 79.6);
    }

    [Fact]
    public void An_organ_recorded_a_semitone_low_is_all_its_own_samples()
    {
        var pipes = new[] { Pipe(440, 69, ownCents: 101f), Pipe(440, 70, ownCents: 96f), Pipe(440, 71, ownCents: 108f), null };
        Assert.Equal([-101f, -96f, -108f, 0f], RecordedPitch.Offsets(pipes));
        // nothing to take away: as «Originale», and the A is 440
        Assert.Equal([0f, 0f], RecordedPitch.Offsets([Pipe(440, 69), Pipe(440, 70)]));
        Assert.Equal(440.0, RecordedPitch.Diapason([Pipe(440, 69), Pipe(440, 70)]));
        Assert.Equal(440.0, RecordedPitch.Diapason([]));
    }

    [Fact]
    public void A_pipe_with_no_tuning_of_its_own_is_left_alone_and_a_few_corrected_pipes_make_no_level()
    {
        // Azzio has 168 such pipes beside the 552: their samples are as recorded already
        var azzio = new[] { Pipe(440, 69, ownCents: 80f), Pipe(440, 70, ownCents: 82f), Pipe(440, 71, ownCents: 78f), Pipe(440, 72), Pipe(440, 73) };
        Assert.Equal(80f, RecordedPitch.Level(azzio));
        Assert.Equal([-80f, -82f, -78f, 0f, 0f], RecordedPitch.Offsets(azzio));
        // a set whose maker corrected two pipes of many: no level, only those two go back to their samples
        var few = new[] { Pipe(440, 69, ownCents: 6f), Pipe(440, 70, ownCents: 4f), Pipe(440, 71), Pipe(440, 72), Pipe(440, 73), Pipe(440, 74) };
        Assert.Equal(0f, RecordedPitch.Level(few));
        Assert.Equal([-6f, -4f, 0f, 0f, 0f, 0f], RecordedPitch.Offsets(few));
    }

    [Fact]
    public void An_organ_with_a_declared_diapason_sounds_as_recorded_and_not_twice_lowered()
    {
        // Hauptwerk set declared at 415 Hz: the organ at -101 cents, each pipe brought to 440 by about +101
        var pipes = new[] { Pipe(440, 69, ownCents: 101f, organCents: -101f), Pipe(440, 70, ownCents: 99f, organCents: -101f), Pipe(440, 71, ownCents: 104f, organCents: -101f) };
        Assert.Equal(415.0, RecordedPitch.Diapason(pipes), 0);
        Assert.Equal(415.0, RecordedPitch.TunedDiapason(pipes), 0);
        var engine = EngineWith(pipes);
        double source = Rate / Math.Round(Rate / 440.0);
        Assert.InRange(Cents(Played(engine, 1), source), -2.6, -1.4);   // «Originale»: 99 - 101
        engine.SetTemperament(Temperaments.Recorded);
        Assert.InRange(Cents(Played(engine, 1), source), -0.3, 0.3);    // the sample as it is, not 101 cents under it
        Assert.Equal(440.0, RecordedPitch.TunedDiapason([Pipe(440, 69, ownCents: 80f)]));
    }

    [Fact]
    public void A_composition_of_several_organs_is_never_played_as_recorded()
    {
        string work = Path.Combine(Path.GetTempPath(), "ripieno-prova-lavoro");
        // What the program has in its hands: the working .organ the composition was unpacked into
        string loaded = Path.Combine(work, "Aperti", "Composizione Tre organi abc123", "Tre organi.organ");
        string file = Path.Combine(work, "Tre organi" + Ripieno.Player.Engine.Loading.Composition.OrganComposition.Extension);
        foreach (string composition in new[] { loaded, file })
        {
            Assert.DoesNotContain(Temperaments.Recorded, Temperaments.For(composition, work));
            Assert.Equal(Temperaments.All.Count - 1, Temperaments.For(composition, work).Count);
            Assert.Same(Temperaments.Original, Temperaments.ByName(Temperaments.AsRecordedName, composition, work));   // a choice saved before
            Assert.Equal("Werckmeister III", Temperaments.ByName("Werckmeister III", composition, work).Name);
        }
        string organ = Path.Combine(work, "Aperti", "Azzio abc123", "Azzio.organ");
        Assert.Contains(Temperaments.Recorded, Temperaments.For(organ, work));
        Assert.Same(Temperaments.Recorded, Temperaments.ByName(Temperaments.AsRecordedName, organ, work));
        Assert.Same(Temperaments.Recorded, Temperaments.ByName(Temperaments.AsRecordedName, null, work));
    }
}
