using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class OpusTailTests
{
    private const int Rate = 44100;

    /// <summary>A decaying organ-ish tone (a few partials) with a little noise, as a release recording.</summary>
    private static short[] Tone(int frames, int channels)
    {
        var rnd = new Random(5);
        var pcm = new short[frames * channels];
        for (int f = 0; f < frames; f++)
        {
            double t = f / (double)Rate, env = Math.Exp(-t * 1.5);
            double v = 0.4 * Math.Sin(2 * Math.PI * 220 * t) + 0.2 * Math.Sin(2 * Math.PI * 660 * t) + 0.1 * Math.Sin(2 * Math.PI * 1320.5 * t);
            for (int c = 0; c < channels; c++)
                pcm[f * channels + c] = (short)(32767 * (env * v * (c == 0 ? 1 : 0.8) + 0.002 * (rnd.NextDouble() - 0.5)));
        }
        return pcm;
    }

    private static double SnrDb(short[] a, short[] b, int from, int to)
    {
        double signal = 0, noise = 0;
        for (int i = from; i < to; i++)
        {
            signal += (double)a[i] * a[i];
            double d = a[i] - b[i];
            noise += d * d;
        }
        return 10 * Math.Log10(signal / Math.Max(noise, 1e-9));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_lossless_tail_comes_back_to_the_bit_in_less_memory_and_through_the_cache(int channels)
    {
        var pcm = Tone(Rate * 3, channels);
        int raw = Rate * 4 / 10;
        var tail = OpusTail.EncodeLossless(pcm, channels, raw);
        Assert.True(tail.Lossless);
        Assert.True(tail.MemoryBytes < (long)tail.TailFrames * channels * 2 * 3 / 4, $"{tail.MemoryBytes} bytes");

        // Saved and read back as the on-disk cache does
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) tail.Write(w);
        ms.Position = 0;
        var read = OpusTail.Read(new BinaryReader(ms));
        Assert.True(read.Lossless);

        var buffer = new short[read.BufferLength];
        int published = 0;
        read.DecodeInto(OpusTail.CreateDecoder(channels), pcm[..(raw * channels)], buffer, n => published = n, () => false);
        Assert.Equal(raw - read.BufferBase + read.TailFrames, published);
        Assert.Equal(pcm[(read.BufferBase * channels)..], buffer);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_tail_comes_back_with_the_same_length_and_little_error(int channels)
    {
        var pcm = Tone(Rate * 3, channels);
        int raw = Rate * 4 / 10;
        var tail = OpusTail.Encode(pcm, channels, raw, 192 / (3 - channels));

        var buffer = new short[tail.BufferLength];
        int published = 0;
        tail.DecodeInto(OpusTail.CreateDecoder(channels), pcm[..(raw * channels)], buffer, n => published = n, () => false);

        int overlap = raw - tail.BufferBase;
        Assert.Equal(overlap + tail.TailFrames, published);
        Assert.Equal(pcm.Length / channels, raw + tail.TailFrames);
        // Compared against the original from the start of the buffer: the overlap is exact, the tail close
        var original = pcm[(tail.BufferBase * channels)..];
        Assert.True(original.AsSpan(0, overlap * channels).SequenceEqual(buffer.AsSpan(0, overlap * channels)));
        Assert.True(SnrDb(original, buffer, overlap * channels, original.Length) > 18);
        // No jump where the raw frames end and the decoded ones begin
        for (int c = 0; c < channels; c++)
            Assert.InRange(Math.Abs(buffer[overlap * channels + c] - buffer[(overlap - 1) * channels + c]), 0, 1500);
        Assert.True(tail.MemoryBytes < (long)tail.TailFrames * channels * 2 / 5);
    }

    [Fact]
    public void A_cancelled_decode_stops_early()
    {
        var pcm = Tone(Rate * 2, 2);
        var tail = OpusTail.Encode(pcm, 2, Rate / 2, 128);
        var buffer = new short[tail.BufferLength];
        int published = 0, calls = 0;
        tail.DecodeInto(OpusTail.CreateDecoder(2), pcm[..(Rate / 2 * 2)], buffer, n => published = n, () => ++calls > 2);
        Assert.True(published < tail.BufferLength / 2);
    }

    private static (SoundEngine Engine, OrganSound Organ) EngineWith(SampleData attack, SampleData release)
    {
        var pipe = new PipeSound
        {
            Attacks = [new AttackSection { Sample = attack }],
            Releases = [new ReleaseSection { Sample = release }],
            MidiKey = 60,
        };
        var organ = new OrganSound { Pipes = [pipe], WindchestCount = 1, WindchestTremulants = [[]] };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        return (engine, organ);
    }

    private static SampleData Sample(short[] pcm, int channels, (int, int)[]? loops = null) => new()
    {
        Data = pcm,
        Channels = channels,
        SampleRate = Rate,
        Loops = loops?.Select(l => new SampleLoop(l.Item1, l.Item2)).ToList() ?? [],
    };

    private static float[] Release(SampleData attack, SampleData release, bool wait)
    {
        var (engine, _) = EngineWith(attack, release);
        var buffer = new float[Rate * 3 * 2];
        engine.Render(buffer.AsSpan(0, 512));
        engine.PipeOn(0);
        for (int i = 512; i < Rate * 2 * 2; i += 512) engine.Render(buffer.AsSpan(i, 512));   // held for a second: no staccato
        engine.PipeOff(0);
        int start = Rate * 2 * 2 / 512 * 512;
        for (int i = start; i + 512 <= buffer.Length; i += 512)
        {
            // The renderer runs far ahead of real time: a quarter of a second waited for each one played, so that the decoder workers
            // keep up as they do on a live stream (29 Dec 2026: 80 ms were not enough on a slow, busy PC)
            if (wait && (i - start) % (Rate / 4 * 2 / 512 * 512) == 0) Thread.Sleep(250);
            engine.Render(buffer.AsSpan(i, 512));
        }
        engine.Dispose();
        return buffer;
    }

    [Fact]
    public void A_compressed_release_sounds_like_the_raw_one()
    {
        var attackPcm = new short[Rate];
        for (int i = 0; i < attackPcm.Length; i++) attackPcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 441 * i / Rate));
        var attack = Sample(attackPcm, 1, [(441, 441 + 100 * 100 - 1)]);
        var pcm = Tone(Rate * 2, 2);
        var raw = Sample(pcm, 2);
        var packed = raw.Compressed(Rate * 4 / 10, 192);
        Assert.NotNull(packed.Tail);
        Assert.Equal(raw.Frames, packed.Frames);
        Assert.Equal(raw.Levels, packed.Levels);

        var expected = Release(attack, raw, wait: false);
        var actual = Release(attack, packed, wait: true);

        int from = Rate * 2 * 2, to = Math.Min(expected.Length, from + Rate * 2);
        double signal = 0, noise = 0;
        for (int i = from; i < to; i++)
        {
            signal += expected[i] * expected[i];
            noise += (expected[i] - actual[i]) * (expected[i] - actual[i]);
        }
        Assert.True(signal > 0);
        Assert.True(10 * Math.Log10(signal / Math.Max(noise, 1e-12)) > 15, "the compressed release drifts from the raw one");
    }
}
