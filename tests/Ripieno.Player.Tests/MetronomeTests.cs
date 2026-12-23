using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class MetronomeTests
{
    private const int Rate = 48000;

    private static float[] Render(Metronome m, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 1024)
            m.Render(buffer.AsSpan(i, Math.Min(1024, buffer.Length - i)), Rate);
        return buffer;
    }

    /// <summary>Frames where a sound starts after at least 10 ms of silence.</summary>
    private static List<int> Onsets(float[] stereo, float threshold = 0.01f)
    {
        var onsets = new List<int>();
        int silent = Rate / 100;
        for (int f = 0; f < stereo.Length / 2; f++)
        {
            if (Math.Abs(stereo[2 * f]) > threshold) { if (silent >= Rate / 100) onsets.Add(f); silent = 0; }
            else silent++;
        }
        return onsets;
    }

    /// <summary>Energy of the 10 ms after an onset: a sample peak would depend on the tone's phase.</summary>
    private static float EnergyAfter(float[] stereo, int frame, int ms = 10)
    {
        float energy = 0;
        for (int f = frame; f < frame + Rate * ms / 1000 && 2 * f < stereo.Length; f++) energy += stereo[2 * f] * stereo[2 * f];
        return energy;
    }

    [Fact]
    public void Beats_fall_on_the_grid_and_the_first_one_is_louder()
    {
        var m = new Metronome { Bpm = 120, BeatsPerBar = 4, Running = true, Sound = MetronomeSound.Click };
        var beats = new List<(int, bool)>();
        m.Beat += (i, accent) => beats.Add((i, accent));
        var output = Render(m, 2.0);

        var onsets = Onsets(output);
        Assert.Equal(4, onsets.Count);
        for (int i = 0; i < 4; i++) Assert.InRange(onsets[i], i * Rate / 2 - Rate / 1000, i * Rate / 2 + Rate / 1000);
        Assert.True(EnergyAfter(output, onsets[0]) > EnergyAfter(output, onsets[1]) * 2.5f, $"the downbeat is not louder: {EnergyAfter(output, onsets[0])} vs {EnergyAfter(output, onsets[1])}"); // +6 dB = 4x the energy
        Assert.Equal([(0, true), (1, false), (2, false), (3, false)], beats);
    }

    [Fact]
    public void Eighths_double_the_ticks_and_swing_delays_the_second_one()
    {
        var straight = new Metronome { Bpm = 120, Subdivision = MetronomeSubdivision.Eighths, Running = true, Sound = MetronomeSound.Click };
        Assert.Equal(8, Onsets(Render(straight, 2.0)).Count);

        var swing = new Metronome { Bpm = 120, Subdivision = MetronomeSubdivision.Swing, Running = true, Sound = MetronomeSound.Click };
        var onsets = Onsets(Render(swing, 1.0));
        Assert.Equal(4, onsets.Count);
        Assert.InRange(onsets[1], Rate / 2 * 2 / 3 - Rate / 1000, Rate / 2 * 2 / 3 + Rate / 1000); // 2/3 of the beat
    }

    [Fact]
    public void A_count_in_of_one_bar_calls_back_after_four_beats()
    {
        var m = new Metronome { Bpm = 120, BeatsPerBar = 4, CountInBars = 1, Sound = MetronomeSound.Click };
        int beatsBefore = -1, beats = 0;
        m.Beat += (_, _) => beats++;
        m.StartWithCountIn(() => beatsBefore = beats);
        Render(m, 3.0);
        Assert.Equal(4, beatsBefore);
        Assert.True(m.Running);
    }

    [Fact]
    public void Tap_tempo_averages_the_intervals()
    {
        // Taps at 0.49, 0.5 and 0.51 s apart: their mean is 120 BPM, whatever the load of the PC
        var m = new Metronome();
        long half = System.Diagnostics.Stopwatch.Frequency / 2, jitter = System.Diagnostics.Stopwatch.Frequency / 100;
        long[] at = [0, half - jitter, 2 * half - jitter, 3 * half];
        foreach (long t in at) m.Tap(1_000_000 + t);
        Assert.Equal(120, m.Bpm);
    }

    [Fact]
    public void Volume_zero_is_silent_and_bpm_changes_apply_from_the_next_beat()
    {
        var silent = new Metronome { Bpm = 120, Volume = 0, Running = true };
        Assert.Empty(Onsets(Render(silent, 1.0)));

        var m = new Metronome { Bpm = 60, Running = true, Sound = MetronomeSound.Click };
        Render(m, 0.5);    // first beat at 0, the second is due at 1.0 s
        m.Bpm = 120;       // applies from the beat after the next
        var onsets = Onsets(Render(m, 2.0));
        Assert.InRange(onsets[0], Rate / 2 - 50, Rate / 2 + 50);     // 1.0 s from start = 0.5 s into this block
        Assert.InRange(onsets[1], Rate - 50, Rate + 50);             // then every 0.5 s
    }

    [Theory]
    [InlineData(MetronomeSound.Wood)]
    [InlineData(MetronomeSound.Bell)]
    [InlineData(MetronomeSound.Rimshot)]
    [InlineData(MetronomeSound.Cowbell)]
    public void Every_sound_strikes_on_every_beat_without_clipping(MetronomeSound sound)
    {
        var m = new Metronome { Bpm = 120, Running = true, Sound = sound, Volume = 1 };
        var output = Render(m, 2.0);
        Assert.Equal(4, Onsets(output).Count);
        Assert.True(output.Max(Math.Abs) <= 1f);
    }
}
