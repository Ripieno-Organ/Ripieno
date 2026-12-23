using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>Temperaments (GrandOrgue's list) and the diapason of the whole organ.</summary>
public class TuningTests
{
    private const int Rate = 48000;

    /// <summary>A looped sine over whole periods, played as MIDI <paramref name="midiKey"/>.</summary>
    private static PipeSound Pipe(double hz, int midiKey, bool acceptsRetuning = true)
    {
        int period = (int)Math.Round(Rate / hz);
        int frames = Rate;
        int periods = (frames - period * 4) / period;
        var sample = WavLoader.Decode(TestWav.Sine(Rate / (double)period, 1.0, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
        return new PipeSound { Attacks = [new AttackSection { Sample = sample }], MidiKey = midiKey, AcceptsRetuning = acceptsRetuning };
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
        Assert.All(Temperaments.All.Skip(1), t => Assert.Equal(12, t.Cents.Length));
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
}
