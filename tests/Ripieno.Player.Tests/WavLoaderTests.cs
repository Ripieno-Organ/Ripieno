using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

public class WavLoaderTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void Pcm_decodes_to_16_bit_at_the_same_level(int bits)
    {
        var s = WavLoader.Decode(TestWav.Build([0.5, -0.5, 0.25, 0], 44100, bits, 1));

        Assert.Equal(1, s.Channels);
        Assert.Equal(44100, s.SampleRate);
        Assert.Equal(4, s.Frames);
        int tolerance = bits == 8 ? 300 : 2;
        Assert.InRange(s.Data[0], 16384 - tolerance, 16384 + tolerance);
        Assert.InRange(s.Data[1], -16384 - tolerance, -16384 + tolerance);
        Assert.InRange(s.Data[2], 8192 - tolerance, 8192 + tolerance);
        Assert.InRange(s.Data[3], -tolerance, tolerance);
    }

    [Fact]
    public void A_24_bit_file_keeps_all_its_bits_unless_16_bit_loading_is_chosen()
    {
        // 0x123456 and -0x123457: the low byte (0x56 / 0xA9) is what 16-bit loading throws away
        var bytes = TestWav.Build([0x123456 / 8388607.0, -0x123457 / 8388607.0], 48000, 24, 1);

        var full = WavLoader.Decode(bytes);
        Assert.NotNull(full.Low);
        Assert.Equal(0x123456 / 256f, full[0]);
        Assert.Equal(-0x123457 / 256f, full[1]);
        Assert.Equal(full.Data.Length * 3L, full.MemoryBytes);

        var light = WavLoader.Decode(bytes, fullResolution: false);
        Assert.Null(light.Low);
        Assert.Equal(0x1234, light.Data[0]);     // rounded to the nearest 16-bit step
        Assert.Equal(-0x1234, light.Data[1]);    // -4660.34 -> -4660
    }

    [Fact]
    public void Sixteen_bit_material_takes_no_extra_memory()
    {
        var s = WavLoader.Decode(TestWav.Build([0.5, -0.5], 48000, 16, 1));
        Assert.Null(s.Low);
    }

    [Fact]
    public void Float_and_extensible_formats_are_read()
    {
        var f = WavLoader.Decode(TestWav.Build([0.5, -1.0], 48000, 32, 1, isFloat: true));
        Assert.Equal(16384, f.Data[0]);
        Assert.Equal(-32768, f.Data[1]);

        var e = WavLoader.Decode(TestWav.Build([0.5, -0.5, 0.5, -0.5], 48000, 24, 2, extensible: true));
        Assert.Equal(2, e.Channels);
        Assert.Equal(2, e.Frames);
    }

    [Fact]
    public void Loops_unity_note_and_the_last_cue_point_come_from_the_metadata()
    {
        var bytes = TestWav.Sine(440, 0.5, loops: [(1000, 9999), (2000, 5000)], cues: [12000, 15000, 3000], unityNote: 69);

        var s = WavLoader.Decode(bytes);

        Assert.Equal([new SampleLoop(1000, 9999), new SampleLoop(2000, 5000)], s.Loops);
        Assert.Equal(15000, s.CuePoint); // GOWave keeps the highest cue position
        Assert.Equal(69, s.MidiUnityNote);
    }

    [Fact]
    public void Loops_and_cues_past_the_data_are_dropped()
    {
        var s = WavLoader.Decode(TestWav.Sine(440, 0.1, loops: [(100, 999_999)], cues: [999_999]));

        Assert.Empty(s.Loops);
        Assert.Equal(-1, s.CuePoint);
    }

    [Fact]
    public void A_truncated_data_chunk_keeps_the_frames_it_has()
    {
        var bytes = TestWav.Build([0.1, 0.2, 0.3, 0.4], 48000, 16, 1);
        var cut = bytes[..^3];

        var s = WavLoader.Decode(cut);

        Assert.Equal(2, s.Frames); // 1.5 frames on disk -> the whole ones
    }

    [Fact]
    public void Not_a_wav_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => WavLoader.Decode("hello world, not a wave"u8.ToArray()));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void Stereo_loaded_as_mono_is_the_average_of_the_two_channels(int bits)
    {
        // Left 0.5 and right 0.1 of the same sine: the mono sample is 0.3 of it, same length and loops
        int rate = 48000, frames = 4800;
        var samples = new double[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            double s = Math.Sin(2 * Math.PI * 440 * f / rate);
            samples[2 * f] = 0.5 * s;
            samples[2 * f + 1] = 0.1 * s;
        }
        var file = TestWav.Build(samples, rate, bits, 2, loops: [(100, 4000)]);

        var stereo = WavLoader.Decode(file);
        var mono = WavLoader.Decode(file, mono: true);

        Assert.Equal(2, stereo.Channels);
        Assert.Equal(1, mono.Channels);
        Assert.Equal(stereo.Frames, mono.Frames);
        Assert.Equal(stereo.Loops, mono.Loops);
        Assert.Equal(bits == 24, mono.Low != null);
        for (int f = 0; f < frames; f += 37)
        {
            double expected = 0.3 * Math.Sin(2 * Math.PI * 440 * f / rate) * 32768;
            double got = mono.Data[f] + (mono.Low == null ? 0 : mono.Low[f] / 256.0);
            Assert.InRange(got, expected - 1.5, expected + 1.5);
        }
    }
}
