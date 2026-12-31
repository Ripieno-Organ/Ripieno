using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>
/// The wind lanes (windlane.rs) from the outside: with the wind held a lane is only a wait, so the organ must be the
/// same sound a few frames later, whatever its samples are like (several loops, mono, releases of their own).
/// 30 Dec 2026: at home NEOCLASSIC came out 0.3 dB away with the lanes, the wind held too: its borrowed pipes, which
/// are not on a lane, were not as late as the others. Now every note waits the same (engine.rs, `wait`).
/// </summary>
public class WindLaneTests
{
    private const int Rate = 48000;

    private static float[] Played(bool lanes, int channels, bool severalLoops, bool releases, bool someRetuned)
    {
        (int, int)[] loops = severalLoops ? [(6000, 17999), (9000, 29999), (12000, 40799)] : [(12000, 40799)];
        PipeSound Pipe(int k)
        {
            double hz = 220 * Math.Pow(2, k / 12.0);
            return new PipeSound
            {
                Attacks = [new AttackSection { Sample = WavLoader.Decode(TestWav.Sine(hz, 1.0, Rate, channels: channels, loops: loops)) }],
                Releases = releases ? [new ReleaseSection { Sample = WavLoader.Decode(TestWav.Sine(hz, 0.4, Rate, channels: channels)), Start = 0 }] : [],
                MidiKey = 57 + k,
                // Every other pipe retuned (a borrowed sample): filtered by itself, never on a lane
                PitchCents = someRetuned && k % 2 == 1 ? 30f : 0f, OwnPitchCents = someRetuned && k % 2 == 1 ? 30f : 0f,
            };
        }
        using var engine = new SoundEngine(Rate, 256) { MixThreads = 1, RandomDetuneCents = 0, WindLanes = lanes };
        engine.Wind.Enabled = false;
        engine.SetOrgan(new OrganSound { Pipes = Enumerable.Range(0, 8).Select(Pipe).ToArray(), WindchestCount = 1, WindchestTremulants = [[]] });
        var block = new float[2 * 256];
        var all = new List<float>();
        for (int b = 0; b < 400; b++)
        {
            // Notes that begin and end at different blocks, some played again while their release still sounds
            for (int k = 0; k < 8; k++)
            {
                if (b == 4 + 9 * k || b == 190 + 7 * k) engine.PipeOn(k);
                if (b == 120 + 5 * k || b == 330 + 3 * k) engine.PipeOff(k);
            }
            engine.Render(block);
            all.AddRange(block);
        }
        return all.ToArray();
    }

    /// <summary>How far `b` is from `a` at its best shift of 0..80 frames, in dB under `a`, and that shift.</summary>
    private static (double Db, int Shift) Apart(float[] a, float[] b)
    {
        (double Db, int Shift) best = (double.MaxValue, 0);
        for (int shift = 0; shift <= 80; shift++)
        {
            double error = 0, power = 0;
            for (int i = 0; i + 2 * shift < b.Length; i++) { double d = a[i] - b[i + 2 * shift]; error += d * d; power += (double)a[i] * a[i]; }
            double db = 10 * Math.Log10(Math.Max(error / power, 1e-30));
            if (db < best.Db) best = (db, shift);
        }
        return best;
    }

    [Theory]
    [InlineData(2, false, false, false)]
    [InlineData(2, true, false, false)]
    [InlineData(2, false, true, false)]
    [InlineData(2, true, true, false)]
    [InlineData(1, false, true, false)]
    [InlineData(1, true, true, false)]
    [InlineData(2, true, true, true)]
    [InlineData(1, false, false, true)]
    public void With_the_wind_held_the_lanes_are_the_same_sound_a_little_later(int channels, bool severalLoops, bool releases, bool someRetuned)
    {
        var plain = Played(false, channels, severalLoops, releases, someRetuned);
        var again = Played(false, channels, severalLoops, releases, someRetuned);
        var laned = Played(true, channels, severalLoops, releases, someRetuned);
        Assert.True(plain.Max(Math.Abs) > 0.01f, "nothing sounded");
        var same = Apart(plain, again);
        var lanes = Apart(plain, laned);
        Assert.True(same.Db < -100, $"two plain runs are {same.Db:0.0} dB apart");
        Assert.True(lanes.Db < -100, $"with the lanes {lanes.Db:0.0} dB from without, at {lanes.Shift} frames");
    }

    /// <summary>
    /// On one thread, when every pipe is on the one lane, the sums are made in the same order: then the lanes with the
    /// wind held are the very same samples, bit for bit, 34 frames later (the user asked, 30 Dec 2026).
    /// </summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void With_the_wind_held_one_lane_gives_the_same_bits_34_frames_later(int channels, bool releases)
    {
        var plain = Played(false, channels, false, releases, false);
        var laned = Played(true, channels, false, releases, false);
        const int late = 2 * 34;
        int different = 0;
        for (int i = 0; i + late < laned.Length; i++)
            if (BitConverter.SingleToInt32Bits(plain[i]) != BitConverter.SingleToInt32Bits(laned[i + late])) different++;
        Assert.True(plain.Max(Math.Abs) > 0.01f, "nothing sounded");
        Assert.Equal(0, different);
        Assert.All(laned.Take(late), s => Assert.Equal(0f, s));
    }
}
