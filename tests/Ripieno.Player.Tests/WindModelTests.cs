using System.Diagnostics;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

// Wall-clock measures (cost of the model, allocation counts): other test classes rendering at the same time would skew them
[Collection(nameof(RealTimeCollection))]
public class WindModelTests
{
    private const int Rate = 48000;
    private const int Block = 512;

    private static SampleData LoopedSine(double hz, double seconds = 0.5)
    {
        int period = (int)Math.Round(Rate / hz);
        int frames = (int)(seconds * Rate);
        int periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(hz, seconds, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
    }

    private static PipeSound Pipe(SampleData attack, int midiKey, int windchest = 0, float gain = 1f) => new()
    {
        Attacks = [new AttackSection { Sample = attack }],
        MidiKey = midiKey,
        Windchest = windchest,
        Gain = gain,
    };

    /// <summary>A 480 Hz probe (pipe 0) and <paramref name="bass"/> 16' pipes, quiet so the probe's zero crossings stay clean.</summary>
    private static SoundEngine EngineWith(int bass, int bassWindchest = 0, int windchests = 1, TremulantSettings[]? tremulants = null)
    {
        var probe = LoopedSine(480);
        var low = LoopedSine(60);
        var pipes = new PipeSound?[1 + bass];
        pipes[0] = Pipe(probe, 60);
        for (int i = 0; i < bass; i++) pipes[1 + i] = Pipe(low, 36, bassWindchest, gain: 0.002f);
        var organ = new OrganSound
        {
            Pipes = pipes,
            WindchestCount = windchests,
            Tremulants = tremulants ?? [],
            WindchestTremulants = Enumerable.Range(0, windchests).Select(w => tremulants == null ? Array.Empty<int>() : new[] { 0 }).ToArray(),
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.SetOrgan(organ);
        Render(engine, 0.01);
        return engine;
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += Block * 2)
            engine.Render(buffer.AsSpan(i, Math.Min(Block * 2, buffer.Length - i)));
        return buffer;
    }

    private static double Cents(double hz, double reference) => 1200 * Math.Log2(hz / reference);

    /// <summary>
    /// Like TestWav.MeasureHz but with the zero crossings interpolated between samples: over a 10 ms
    /// window the whole-frame quantization would be worth several cents.
    /// </summary>
    private static double PreciseHz(ReadOnlySpan<float> stereo, int rate)
    {
        int frames = stereo.Length / 2;
        double first = -1, last = -1;
        int count = 0;
        for (int f = 1; f < frames; f++)
        {
            float a = stereo[2 * (f - 1)], b = stereo[2 * f];
            if (a < 0 && b >= 0)
            {
                double at = f - 1 + a / (a - b);
                if (first < 0) first = at; else count++;
                last = at;
            }
        }
        return count == 0 ? 0 : count * (double)rate / (last - first);
    }
    private static double Db(double level, double reference) => 20 * Math.Log10(level / reference);

    [Fact]
    public void A_pipe_alone_keeps_its_pitch_and_level()
    {
        var engine = EngineWith(bass: 0);
        Assert.True(engine.Wind.Enabled);
        engine.PipeOn(0);
        Render(engine, 0.5);
        var output = Render(engine, 1.0);

        Assert.InRange(Cents(TestWav.MeasureHz(output, Rate), 480), -0.5, 0.5);
        Assert.InRange(Db(Amplitude(output), 0.5), -0.1, 0.1);
    }

    /// <summary>Amplitude of the probe, fitted at the pitch it actually has (a fit at 480 Hz would drift out of phase when flattened).</summary>
    private static double Amplitude(float[] output) => TestWav.FitAmplitude(output, TestWav.MeasureHz(output, Rate), Rate, 0);

    [Fact]
    public void A_big_bass_chord_pulls_the_wind_down_and_it_recovers_when_the_chord_stops()
    {
        var engine = EngineWith(bass: 40);
        engine.PipeOn(0);
        Render(engine, 0.5);
        double alone = TestWav.MeasureHz(Render(engine, 0.5), Rate);

        for (int i = 1; i <= 40; i++) engine.PipeOn(i);
        Render(engine, 0.3);
        double loaded = TestWav.MeasureHz(Render(engine, 0.3), Rate);
        Assert.InRange(Cents(loaded, alone), -10, -1);

        for (int i = 1; i <= 40; i++) engine.PipeOff(i);
        Render(engine, 0.5);
        double after = TestWav.MeasureHz(Render(engine, 0.3), Rate);
        Assert.InRange(Cents(after, alone), -0.5, 0.5);
    }

    [Fact]
    public void A_big_chord_softens_its_windchest_a_little()
    {
        var engine = EngineWith(bass: 40);
        engine.PipeOn(0);
        Render(engine, 0.5);
        double alone = Amplitude(Render(engine, 0.5));

        for (int i = 1; i <= 40; i++) engine.PipeOn(i);
        Render(engine, 0.3);
        double loaded = Amplitude(Render(engine, 0.3));

        Assert.InRange(Db(loaded, alone), -1.0, -0.2);
    }

    [Fact]
    public void Another_windchest_is_not_affected()
    {
        var engine = EngineWith(bass: 40, bassWindchest: 1, windchests: 2);
        engine.PipeOn(0);
        for (int i = 1; i <= 40; i++) engine.PipeOn(i);
        Render(engine, 0.5);
        var output = Render(engine, 0.5);

        Assert.InRange(Cents(TestWav.MeasureHz(output, Rate), 480), -0.5, 0.5);
    }

    [Fact]
    public void Switched_off_the_wind_model_is_bit_identical_to_zero_depth_and_leaves_the_chord_in_tune()
    {
        float[] Run(Action<WindSettings> configure)
        {
            var engine = EngineWith(bass: 40);
            configure(engine.Wind);
            engine.PipeOn(0);
            for (int i = 1; i <= 40; i++) engine.PipeOn(i);
            Render(engine, 0.3);
            var output = Render(engine, 0.5);
            for (int i = 1; i <= 40; i++) engine.PipeOff(i);
            return output.Concat(Render(engine, 0.3)).ToArray();
        }

        var off = Run(w => w.Enabled = false);
        var flat = Run(w => w.Depth = 0);
        Assert.Equal(off, flat);   // the disabled path and a model at zero depth multiply by exactly 1
        Assert.InRange(Cents(TestWav.MeasureHz(off, Rate), 480), -0.05, 0.05);

        var natural = Run(_ => { });
        Assert.NotEqual(off, natural);
    }

    [Fact]
    public void Presets_map_to_depths_and_back()
    {
        var s = new WindSettings();
        Assert.Equal(WindPreset.Natural, s.Preset);
        s.Preset = WindPreset.Lively;
        Assert.Equal(0.85f, s.Depth);
        s.Preset = WindPreset.Steady;
        Assert.Equal(0.25f, s.Depth);
        s.Depth = 2f;
        Assert.Equal(1f, s.Depth);
        Assert.Equal(WindPreset.Lively, s.Preset);
    }

    // The reservoir alone and what a pipe draws are tested where they live: native/ripieno-audio, wind.rs

    [Fact]
    public void A_synth_tremulant_also_wavers_the_pitch_at_its_own_period()
    {
        // 200 ms period, 40 % depth: +-4 cents of vibrato in phase with the tremolo
        var engine = EngineWith(bass: 0, tremulants: [new TremulantSettings(false, 200, 100, 100, 40)]);
        engine.Wind.Enabled = false;
        engine.PipeOn(0);
        engine.SetTremulant(0, true);
        Render(engine, 0.5);
        var output = Render(engine, 2.0);

        // Instantaneous pitch over 10 ms windows, then the 5 Hz component of that series by least squares
        int window = Rate / 100;
        int count = output.Length / 2 / window;
        var cents = new double[count];
        for (int n = 0; n < count; n++)
            cents[n] = Cents(PreciseHz(output.AsSpan(n * window * 2, window * 2), Rate), 480);
        double a = 0, b = 0, w = 2 * Math.PI * 5 / 100.0;
        for (int n = 0; n < count; n++) { a += cents[n] * Math.Sin(w * n); b += cents[n] * Math.Cos(w * n); }
        double vibrato = Math.Sqrt(a * a + b * b) * 2 / count;

        Assert.InRange(vibrato, 3.0, 5.0);
        Assert.InRange(cents.Average(), -1, 1);   // around the nominal pitch, not above or below it
    }

    [Fact]
    public void Render_does_not_allocate_with_the_wind_model_on()
    {
        var engine = EngineWith(bass: 40, tremulants: [new TremulantSettings(false, 200, 100, 100, 40)]);
        engine.PipeOn(0);
        for (int i = 1; i <= 40; i++) engine.PipeOn(i);
        engine.SetTremulant(0, true);
        var buffer = new float[Block * 2];
        for (int i = 0; i < 50; i++) engine.Render(buffer);   // warm up

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) engine.Render(buffer);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(before, after);
    }

    [Fact]
    public void The_wind_model_costs_next_to_nothing_on_a_full_voice_pool()
    {
        // 4096 voices of the pool all busy; the model adds a demand sum per block and one ratio per windchest
        var sample = LoopedSine(480, seconds: 2.0);
        var pipes = Enumerable.Range(0, 4096).Select(i => (PipeSound?)Pipe(sample, 36 + i % 60, i % 8, gain: 0.001f)).ToArray();
        var organ = new OrganSound { Pipes = pipes, WindchestCount = 8, WindchestTremulants = Enumerable.Repeat(Array.Empty<int>(), 8).ToArray() };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, Polyphase = false };
        engine.SetOrgan(organ);
        var buffer = new float[Block * 2];
        engine.Render(buffer);
        for (int i = 0; i < 4096; i++) engine.PipeOn(i);
        for (int i = 0; i < 20; i++) engine.Render(buffer);
        Assert.Equal(4096, engine.ActiveVoices);

        // Interleaved runs, best of each: other work on the machine hits both the same way
        double Time(bool enabled)
        {
            engine.Wind.Enabled = enabled;
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < 10; i++) engine.Render(buffer);
            return Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 10;
        }
        double off = double.MaxValue, on = double.MaxValue;
        for (int r = 0; r < 4; r++)
        {
            off = Math.Min(off, Time(false));
            on = Math.Min(on, Time(true));
        }
        Assert.True(on < off * 1.25, $"a block of 4096 voices takes {on:0.00} ms with the wind model, {off:0.00} ms without");
    }
}
