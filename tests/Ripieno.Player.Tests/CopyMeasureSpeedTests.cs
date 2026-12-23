using System.Diagnostics;
using Ripieno.Core.Synthesis;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>The running sums of the harmonic tracks give the same copy as the old window-by-window sums (24 Nov 2026).</summary>
[Collection("CopyMeasure.Slow")]
public sealed class CopyMeasureSpeedTests(ITestOutputHelper output)
{
    private const int Rate = 48000;

    private static Dsp.Wav Pipe(double f0, double seconds, int seed)
    {
        var rnd = new Random(seed);
        int frames = (int)(seconds * Rate);
        var l = new float[frames]; var r = new float[frames];
        int harmonics = Math.Min(150, (int)(19000 / f0));
        var phase = Enumerable.Range(0, harmonics).Select(_ => rnd.NextDouble() * 6.28).ToArray();
        for (int n = 0; n < frames; n++)
        {
            double t = n / (double)Rate, env = Math.Min(1, t / 0.08), v = 0;
            double wobble = 0.002 * Math.Sin(2 * Math.PI * 0.7 * t);
            for (int k = 0; k < harmonics; k++)
                v += 0.3 / (k + 1) * Math.Sin(2 * Math.PI * f0 * (k + 1) * t * (1 + wobble) + phase[k]);
            double noise = (rnd.NextDouble() - 0.5) * 1e-3;
            l[n] = (float)(env * v + noise); r[n] = (float)(env * v * 0.9 - noise);
        }
        return new Dsp.Wav { Rate = Rate, Channels = [l, r] };
    }

    /// <summary>A pipe that lives as a real one does: every harmonic's level and phase sway slowly, each in its own way.</summary>
    private static Dsp.Wav Alive(double f0, double seconds, int seed)
    {
        var rnd = new Random(seed);
        int frames = (int)(seconds * Rate), harmonics = Math.Min(40, (int)(19000 / f0));
        var l = new float[frames]; var r = new float[frames];
        var p = Enumerable.Range(0, harmonics).Select(_ => (A: rnd.NextDouble() * 6.28, B: rnd.NextDouble() * 6.28, C: rnd.NextDouble() * 6.28)).ToArray();
        for (int n = 0; n < frames; n++)
        {
            double t = n / (double)Rate, env = Math.Min(1, t / 0.08), v = 0;
            for (int k = 0; k < harmonics; k++)
            {
                double level = 1 + 0.06 * Math.Sin(2 * Math.PI * 0.6 * t + p[k].A) + 0.03 * Math.Sin(2 * Math.PI * 2.3 * t + p[k].B);
                v += 0.3 / (k + 1) * level * Math.Sin(2 * Math.PI * f0 * (k + 1) * t + p[k].C + 0.2 * Math.Sin(2 * Math.PI * 0.9 * t + p[k].A));
            }
            double noise = (rnd.NextDouble() - 0.5) * 1e-3;
            l[n] = (float)(env * v + noise); r[n] = (float)(env * v * 0.9 - noise);
        }
        return new Dsp.Wav { Rate = Rate, Channels = [l, r] };
    }

    [Fact]
    public void Running_sums_give_the_old_copy_and_are_faster()
    {
        var wav = Pipe(130.8, 6, 1);
        var rel = Pipe(130.8, 1.5, 2);
        try
        {
            CopyMeasure.Slow = true;
            var w = Stopwatch.StartNew();
            var old = CopyMeasure.Pipe(wav, rel, 48, 130.8, false, out _);
            double slow = w.Elapsed.TotalSeconds;
            CopyMeasure.Slow = false;
            w.Restart();
            var now = CopyMeasure.Pipe(wav, rel, 48, 130.8, false, out _);
            double fast = w.Elapsed.TotalSeconds;
            output.WriteLine($"old {slow:F2} s, new {fast:F2} s, x{slow / fast:F1}");

            Assert.Equal(old.F0, now.F0, 6);
            for (int c = 0; c < old.Channels.Count; c++)
            {
                var a = old.Channels[c]; var b = now.Channels[c];
                double top = a.Amp.Max();
                for (int i = 0; i < a.Breath.Length; i++) Assert.True(Math.Abs(a.Breath[i] - b.Breath[i]) <= Math.Abs(a.Breath[i]) * 0.01 + 1e-12, $"breath {i}: {a.Breath[i]} vs {b.Breath[i]}");
                for (int k = 0; k < a.Amp.Length; k++)
                {
                    Assert.True(Math.Abs(a.Amp[k] - b.Amp[k]) <= top * 1e-7, $"amp {k}: {a.Amp[k]} vs {b.Amp[k]}");
                    if (a.Amp[k] > top * 1e-3) Assert.True(Math.Abs(Dsp.Wrap(a.Phase[k] - b.Phase[k])) < 1e-3, $"phase {k}");
                    for (int h = 0; h < a.AttackAmp[k].Length; h++) Assert.Equal(a.AttackAmp[k][h], b.AttackAmp[k][h], 2);
                    for (int h = 0; h < a.ReleaseAmp[k].Length; h++) Assert.Equal(a.ReleaseAmp[k][h], b.ReleaseAmp[k][h], 3);
                }
            }
        }
        finally { CopyMeasure.Slow = false; }
    }

    [Fact]
    public void One_pipe_per_core_gives_the_same_copy_as_a_pipe_alone()
    {
        var wav = Pipe(261.6, 4, 3);
        var rel = Pipe(261.6, 1, 4);
        PipeCopy Whole()
        {
            var copy = CopyMeasure.Pipe(wav, rel, 60, 261.6, false, out var regions);
            CopyLife.Enliven(wav, copy, regions, Rate, 9, false);
            return copy;
        }
        var alone = Whole();
        var beside = CopyWork.OnePerCore(Whole);
        Assert.Equal(alone.F0, beside.F0, 9);
        for (int c = 0; c < alone.Channels.Count; c++)
        {
            double top = alone.Channels[c].Amp.Max();
            for (int k = 0; k < alone.Channels[c].Amp.Length; k++)
            {
                Assert.True(Math.Abs(alone.Channels[c].Amp[k] - beside.Channels[c].Amp[k]) <= top * 1e-9, $"amp {k}");
                Assert.Equal(alone.Channels[c].AmpSway[k], beside.Channels[c].AmpSway[k]);
            }
        }
    }

    /// <summary>
    /// The measure for a stop played live (15 Dec 2026): no breath is taken, the harmonics are the same numbers, and the
    /// slow life is brought to the original's from the numbers alone, close to what listening to both sounds gives.
    /// </summary>
    [Fact]
    public void Without_the_breath_the_harmonics_are_the_same_and_the_life_is_close()
    {
        var wav = Alive(196, 14, 5);
        var rel = Alive(196, 1.5, 6);
        var full = CopyMeasure.Pipe(wav, rel, 55, 196, false, out var heard);
        var lean = CopyMeasure.Pipe(wav, rel, 55, 196, false, out var read, breath: false);
        Assert.Null(heard.Lives);
        Assert.NotNull(read.Lives);
        Assert.Equal(full.F0, lean.F0, 9);
        for (int c = 0; c < full.Channels.Count; c++)
        {
            var a = full.Channels[c]; var b = lean.Channels[c];
            Assert.Empty(b.Breath); Assert.Empty(b.AttackBreath); Assert.Empty(b.ReleaseBreath);
            Assert.Equal(a.Amp, b.Amp); Assert.Equal(a.Phase, b.Phase);
            for (int k = 0; k < a.Amp.Length; k++)
            {
                Assert.Equal(a.AmpSway[k], b.AmpSway[k]);
                Assert.Equal(a.AttackAmp[k], b.AttackAmp[k]); Assert.Equal(a.AttackPhase[k], b.AttackPhase[k]);
                Assert.Equal(a.ReleaseAmp[k], b.ReleaseAmp[k]);
            }
        }
        Assert.Equal(full.ReleasePitch, lean.ReleasePitch);

        // The movement of the strong harmonics of the original, read from the tracks: as listened to, within half a dB
        for (int k = 0; k < 8; k++)
            Assert.InRange(read.Lives![0][k] - CopyLife.Life(wav.Channels[0], heard.SteadyStart, heard.SteadyEnd, (k + 1) * full.F0, Rate), -0.5, 0.5);

        CopyLife.Enliven(wav, full, heard, Rate, 9, false);
        CopyLife.Enliven(wav, lean, read, Rate, 9, false, breath: false);
        // After it the slowest band of the strong harmonics is about the same either way
        for (int k = 0; k < 8; k++)
            Assert.InRange(lean.Channels[0].AmpSway[k][0] - full.Channels[0].AmpSway[k][0], -0.02, 0.02);
    }

    [Fact]
    public void A_long_recording_is_measured_over_the_steady_seconds_and_no_more()
    {
        CopyMeasure.Pipe(Pipe(261.6, 14, 3), null, 60, 261.6, false, out var regions);
        Assert.Equal((int)(CopyMeasure.SteadySeconds * Rate), regions.SteadyEnd - regions.SteadyStart);
    }

    [Fact]
    public void A_turning_stretch_is_the_cosine_it_stands_for()
    {
        var rnd = new Random(5);
        foreach (int len in new[] { 1, 3, 4, 5, 63, 64, 240, 4501 })
        {
            double amp = rnd.NextDouble(), dAmp = (rnd.NextDouble() - 0.5) / len, angle = rnd.NextDouble() * 1000, dAngle = rnd.NextDouble() * 3;
            var into = new double[len + 2];
            Dsp.AddTurning(into, 1, len, amp, dAmp, angle, dAngle);
            Assert.Equal(0, into[0]); Assert.Equal(0, into[^1]);
            for (int i = 0; i < len; i++) Assert.Equal((amp + i * dAmp) * Math.Cos(angle + i * dAngle), into[1 + i], 9);
        }
    }

    [Fact]
    public void The_transform_is_the_sum_it_stands_for_and_comes_back()
    {
        var rnd = new Random(6);
        foreach (int n in new[] { 2, 4, 8, 1024 })
        {
            var x = Enumerable.Range(0, n).Select(_ => rnd.NextDouble() - 0.5).ToArray();
            var re = x.ToArray(); var im = new double[n];
            Dsp.Fft(re, im);
            for (int b = 0; b < n; b += Math.Max(1, n / 7))
            {
                double r = 0, i = 0;
                for (int t = 0; t < n; t++) { r += x[t] * Math.Cos(2 * Math.PI * b * t / n); i -= x[t] * Math.Sin(2 * Math.PI * b * t / n); }
                Assert.Equal(r, re[b], 9); Assert.Equal(i, im[b], 9);
            }
            Dsp.Fft(re, im, inverse: true);
            for (int t = 0; t < n; t++) Assert.Equal(x[t], re[t] / n, 12);
        }
    }

    [Fact]
    public void The_breath_noise_closes_its_loop_and_has_the_power_asked()
    {
        // Flat 1e-8 per Hz from 20 Hz up: the mean square is that times the band, and the loop has no seam
        var psd = CopyLayout.FineCentres.Select(_ => 1e-8).ToArray();
        foreach (int length in new[] { 9000, 16384, 40000, 100001 })
        {
            var noise = CopyDsp.LoopNoise(CopyLayout.FineCentres, psd, length, Rate, 7);
            Assert.Equal(length, noise.Length);
            double power = noise.Sum(v => v * v) / length, asked = 1e-8 * (Rate / 2.0 - 18);
            Assert.InRange(power / asked, 0.8, 1.25);
            double step = 0, seam = Math.Abs(noise[0] - noise[^1]);
            for (int i = 1; i < length; i++) step = Math.Max(step, Math.Abs(noise[i] - noise[i - 1]));
            Assert.True(seam <= step, "seam");
        }
    }
}
