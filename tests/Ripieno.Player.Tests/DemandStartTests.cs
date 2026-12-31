using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// Samples read on demand (10 Nov 2026): the load may decode only the start of every sample («solo l'inizio»), and a voice
/// whose start runs out before the whole sample arrives fades out and back in instead of clicking.
/// </summary>
public sealed class DemandStartTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-demand-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "cache");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static double[] Noise(int frames, int channels, double amplitude, int seed)
    {
        var random = new Random(seed);
        var s = new double[frames * channels];
        for (int i = 0; i < s.Length; i++) s[i] = amplitude * (random.NextDouble() * 2 - 1);
        return s;
    }

    /// <summary>Longer than twice the start (1 s at 48 kHz), every layout: mono/stereo, 16/24 bit, cue points, one plain.</summary>
    private static readonly Dictionary<string, Func<byte[]>> Wavs = new()
    {
        ["m16.wav"] = () => TestWav.Build(Noise(70001, 1, 0.6, 1), 48000, 16, 1),
        ["s16cue.wav"] = () => TestWav.Build(Noise(90000, 2, 0.45, 2), 48000, 16, 2, loops: [(30000, 50000)], cues: [60000]),
        ["m24cue.wav"] = () => TestWav.Build(Noise(80000, 1, 0.6, 3), 48000, 24, 1, cues: [77000]),
        ["s24.wav"] = () => TestWav.Build(Noise(100000, 2, 0.45, 4), 48000, 24, 2, loops: [(100, 3000)], unityNote: 60),
        ["s24cue.wav"] = () => TestWav.Build(Noise(100000, 2, 0.45, 5), 48000, 24, 2, cues: [24000]),
        ["opposite16.wav"] = () => TestWav.Sine(220, 1.6, 48000, 16, 2, amplitude: 1.0, cues: [50001]),
        ["short.wav"] = () => TestWav.Build(Noise(30000, 1, 0.5, 6), 48000, 16, 1),
        // Normalised to full scale at 24 bit, as many Hauptwerk sets are: the top value does not round into 16 bits + a
        // signed byte, so the package keeps them in the plain layout
        ["peak24.wav"] = () => TestWav.Sine(330, 1.3, 48000, 24, 1, amplitude: 1.0),
        ["peak24s.wav"] = () => TestWav.Sine(180, 1.3, 48000, 24, 2, amplitude: 1.0),
    };

    /// <summary>
    /// One sample played alone by a real engine (the notes start in the native engine, the control side feeds them):
    /// as an attack held, or as a release that starts at its full level. At half level, under the limiter.
    /// </summary>
    private sealed class Solo : IDisposable
    {
        private readonly SoundEngine _engine = new(48000) { MasterGain = 1f, RandomDetuneCents = 0f, MixThreads = 1 };
        private readonly bool _release;
        public const float Level = 0.5f;

        public Solo(SampleData sample, bool release = false, float cents = 0f)
        {
            _release = release;
            _engine.Wind.Enabled = false;
            var quiet = new SampleData { Data = new short[64], Channels = 1, SampleRate = 48000 };
            var pipe = release
                ? new PipeSound { Attacks = [new AttackSection { Sample = quiet }], Releases = [new ReleaseSection { Sample = sample }], Percussive = true, IndependentRelease = true, Gain = Level, PitchCents = cents, MidiKey = 30 }
                : new PipeSound { Attacks = [new AttackSection { Sample = sample }], Gain = Level, PitchCents = cents, MidiKey = 30 };
            _engine.SetOrgan(new OrganSound { Pipes = [pipe], WindchestCount = 1, WindchestTremulants = [[]] });
            _engine.PipeOn(0);
            if (!release) return;
            var scratch = new float[32];
            _engine.Render(scratch);
            _engine.PipeOff(0);
            _engine.Render(scratch);
        }

        private VoiceNow? Now => _engine.VoicesNow().Where(v => v.Active && v.IsRelease == _release).Cast<VoiceNow?>().FirstOrDefault();
        public double Pos => Now?.Pos ?? -1;
        public void KeyUp() => _engine.PipeOff(0);

        /// <summary>The next block; false when the voice has ended.</summary>
        public bool Mix(Span<float> stereo, int frames)
        {
            _engine.Render(stereo[..(2 * frames)]);
            return Now != null;
        }

        public void Dispose() => _engine.Dispose();
    }

    private static bool MixNatively(Solo voice, Span<float> stereo, int frames) => voice.Mix(stereo, frames);

    [Theory]
    [InlineData("opposite16.wav", false)]
    [InlineData("m24cue.wav", false)]
    [InlineData("m16.wav", false)]
    [InlineData("s24cue.wav", true)]
    [InlineData("m16.wav", true)]
    public void A_sample_read_on_demand_plays_its_start_then_the_rest_when_it_comes(string wav, bool release)
    {
        // The start runs out with no decoder at work (a held note stays on it, a release dies away and ends), then the
        // rest arrives and the held note goes on into the whole sample; never a sample that is not a number
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, true, false, 0);
        var sample = demand.ReadStart(wav)!;
        Assert.NotNull(sample.Demand);
        using var here = new Solo(sample, release, cents: 50f);
        const int block = 256;
        var a = new float[2 * block];
        bool aliveHere = true;
        int blocks = 0;
        void Play(int count)
        {
            for (int i = 0; i < count && aliveHere; i++, blocks++)
            {
                Array.Clear(a);
                aliveHere = MixNatively(here, a, block);
                foreach (float s in a) Assert.True(float.IsFinite(s), $"{wav}, blocco {blocks}: {s}");
            }
        }
        Play(200);   // well past the half second of the start
        if (release) Assert.False(aliveHere, "un rilascio senza il resto finisce");
        else
        {
            Assert.True(aliveHere, "una nota tenuta resta sul suo inizio");
            using (sample.Hold()) Play(120);   // the rest is there: on from the start into the whole sample
            Assert.True(here.Pos > 24000 || !aliveHere, "va avanti nel campione");
        }
        Assert.True(blocks > 60);
    }

    [Fact]
    public void Samples_at_full_scale_are_kept_plain_and_decoding_them_on_demand_makes_no_garbage()
    {
        // 16 Nov 2026: a plain sample read on demand went through arrays as big as itself at every decoding
        string package = MakePackage();
        using var pack = WholeOrganPack.TryOpen(package)!;
        Assert.True(pack.PlainCount >= 3, $"{pack.PlainCount} in formato semplice");
        foreach (bool full in new[] { true, false })
            foreach (bool mono in new[] { false, true })
            {
                using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, full, mono, 0);
                foreach (string wav in new[] { "peak24.wav", "peak24s.wav", "opposite16.wav" })
                {
                    var sample = demand.ReadStart(wav)!;
                    Assert.NotNull(sample.Demand);
                    sample.Hold(giveBack: true).Dispose();
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    using (sample.Hold(giveBack: true)) Assert.NotNull(sample.Resident);
                    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                    Assert.False(sample.Demand!.Whole, "restituito alla fine della presa");
                    Assert.True(allocated < 2000, $"{wav} {(full ? 24 : 16)} bit {(mono ? "mono" : "stereo")}: {allocated} byte allocati");
                }
            }
    }

    private string MakePackage()
    {
        string folder = Path.Combine(_dir, "organ");
        Directory.CreateDirectory(folder);
        var organ = new GoOrgan { ChurchName = "D", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "G" };
        int n = 0;
        foreach (var (wav, make) in Wavs)
        {
            File.WriteAllBytes(Path.Combine(folder, wav), make());
            var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
            rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = wav });
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = ++n });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        string path = Path.Combine(folder, "D.organ");
        new OdfWriter().Write(organ, path);
        var loaded = OrganLoader.Load(path, compression: new SampleCompression(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true });
        Assert.True(loaded.PackWritten!.Result);
        WholeOrganPack.Find(Cache, path, "D", out string package)!.Dispose();
        return package;
    }

    private static void Same<T>(T[]? expected, T[]? actual, string what)
    {
        Assert.True((expected == null) == (actual == null), what + " presenti");
        if (expected != null) Assert.True(expected.AsSpan().SequenceEqual(actual!), what);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Decoding_only_the_start_gives_the_same_start_and_cue_window_as_the_whole_decode(bool full, bool mono)
    {
        string package = MakePackage();
        using var reference = WholeOrganPack.TryOpen(package)!;
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, full, mono, 0);
        foreach (string wav in Wavs.Keys)
        {
            string what = $"{wav} {(full ? 24 : 16)} bit {(mono ? "mono" : "stereo")}";
            var whole = reference.Read(wav, full, mono)!;
            var expected = demand.StartOf(wav, whole) ?? whole;
            var actual = demand.ReadStart(wav)!;
            Assert.True((expected.Demand == null) == (actual.Demand == null), what + " su richiesta");
            Assert.Equal(expected.Frames, actual.Frames);
            Assert.Equal(expected.Channels, actual.Channels);
            Same(expected.HeadData, actual.HeadData, what + " inizio");
            Same(expected.HeadLow, actual.HeadLow, what + " bit bassi dell'inizio");
            Same(expected.CueWindow, actual.CueWindow, what + " finestra del rilascio");
            Same(expected.CueWindowLow, actual.CueWindowLow, what + " bit bassi del rilascio");
            Assert.Equal(expected.CueWindowStart, actual.CueWindowStart);
            Assert.Equal(expected.Levels, actual.Levels);
            Assert.Equal(expected.Loops, actual.Loops);
            Assert.Equal(expected.CuePoint, actual.CuePoint);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void An_organ_baked_while_it_is_read_is_the_organ_baked_after_the_read(bool full, bool mono)
    {
        if (!Baking.Available) return;
        // 31 Dec 2026, user: «la ram deve restare la stessa, il cotto deve sostituire il non cotto subito appena
        // generato». The loader bakes each sample as it reads it from the package (Baking.AtRead), so the original is
        // never a part of the organ; what the pipes get must be what the baking after the read gave, to the bit, at
        // every load: nothing of the baking is kept on the disk (user, the same day: «mai salvare in più la cache su disco»)
        string package = MakePackage();
        string organ = Path.Combine(_dir, "organ", "D.organ");
        var temperament = Temperaments.All.First(t => t.Cents.Length == 12 && t.Cents.Any(c => Math.Abs(c) > 1));
        SampleCompression How() => new(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true };
        var reference = OrganLoader.Load(organ, compression: How(), fullResolution: full, mono: mono);
        Assert.Null(reference.PackWritten);
        Assert.NotNull(Baking.Apply(reference.Sound, temperament));
        for (int round = 0; round < 2; round++)
        {
            var loaded = OrganLoader.Load(organ, OrganLoader.ReadOdf(organ), compression: How(), fullResolution: full, mono: mono, bake: temperament);
            Assert.NotNull(loaded.Baked);
            Assert.True(loaded.Baked.AtRead && loaded.Baked.Samples > 0, "cotto durante la lettura");
            // (nothing of it is kept on the disk: the second load bakes again, and gives the same)
            Assert.Empty(Directory.EnumerateFiles(Cache, "*.cott*", SearchOption.AllDirectories));
            Assert.Equal(reference.Sound.Pipes.Length, loaded.Sound.Pipes.Length);
            int baked = 0;
            for (int i = 0; i < loaded.Sound.Pipes.Length; i++)
            {
                var (want, got) = (reference.Sound.Pipes[i], loaded.Sound.Pipes[i]);
                Assert.Equal(want == null, got == null);
                if (want == null || want.Live != null) continue;
                Assert.Equal(want.Attacks.Length, got!.Attacks.Length);
                Assert.Equal(want.Releases.Length, got.Releases.Length);
                void Equal(SampleData a, SampleData b, string what)
                {
                    Assert.Equal(a.BakedCents, b.BakedCents);
                    Assert.Equal(a.Loops, b.Loops);
                    Assert.Equal(a.CuePoint, b.CuePoint);
                    Assert.Equal(a.SampleRate, b.SampleRate);
                    Assert.Equal(a.Levels, b.Levels);
                    Same(a.Data, b.Data, what);
                    Same(a.Low, b.Low, what + " bit bassi");
                    if (a.BakedCents != 0f) baked++;
                }
                for (int k = 0; k < want.Attacks.Length; k++)
                {
                    Equal(want.Attacks[k].Sample, got.Attacks[k].Sample, $"giro {round} canna {i} attacco {k}");
                    Assert.Equal(want.Attacks[k].Aligner == null, got.Attacks[k].Aligner == null);
                }
                for (int k = 0; k < want.Releases.Length; k++)
                {
                    Equal(want.Releases[k].Sample, got.Releases[k].Sample, $"giro {round} canna {i} rilascio {k}");
                    Assert.Equal(want.Releases[k].Start, got.Releases[k].Start);
                    Assert.Equal(want.Releases[k].Aligner == null, got.Releases[k].Aligner == null);
                }
            }
            Assert.True(baked > 0, "nessun campione cotto da confrontare");
        }
    }

    [Fact]
    public void An_organ_read_on_demand_is_never_baked()
    {
        if (!Baking.Available) return;
        // 1 Jan 2027, Cracow at home: read on demand and baked, the decoders could not bake in time what the voices
        // asked for, and 16 559 releases were cut short. User: «limita la cottura agli organi in memoria, su richiesta
        // la scartiamo». Asked with the baking, such an organ is loaded as it is
        MakePackage();
        string organ = Path.Combine(_dir, "organ", "D.organ");
        var temperament = Temperaments.All.First(t => t.Cents.Length == 12 && t.Cents.Any(c => Math.Abs(c) > 1));
        var loaded = OrganLoader.Load(organ, OrganLoader.ReadOdf(organ),
            compression: new SampleCompression(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true, OnDemand = true }, bake: temperament);
        Assert.Null(loaded.Baked);
        Assert.Contains(loaded.Sound.Pipes, p => p != null && p.Attacks.Any(a => a.Sample.Demand != null));
        Assert.All(loaded.Sound.Pipes.Where(p => p != null).SelectMany(p => p!.Attacks.Select(a => a.Sample).Concat(p.Releases.Select(r => r.Sample))),
            sample => Assert.Equal(0f, sample.BakedCents));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_sample_read_on_demand_is_baked_to_the_frames_the_baking_in_memory_gives(bool full, bool mono)
    {
        if (!Baking.Available) return;
        // The tuning baked into a sample read on demand (31 Dec 2026): its start and the moments from its cue point at
        // the load, the rest by the decoders. All of it must be the sample baked whole in memory, to the bit: a voice
        // moves from one to the other while it plays
        string package = MakePackage();
        using var reference = WholeOrganPack.TryOpen(package)!;
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, full, mono, 0);
        OrganSound Organ(SampleData sample) => new()
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], MidiKey = 60, PitchCents = 31.5f, OwnPitchCents = 31.5f }],
            WindchestCount = 1, WindchestTremulants = [[]],
        };
        int baked = 0;
        foreach (string wav in Wavs.Keys)
        {
            string what = $"{wav} {(full ? 24 : 16)} bit {(mono ? "mono" : "stereo")}";
            var start = demand.ReadStart(wav)!;
            if (start.Demand == null) continue;
            var memory = Organ(reference.Read(wav, full, mono)!);
            var onDemand = Organ(start);
            Assert.NotNull(Baking.Apply(memory, Temperaments.Original));
            var done = Baking.Apply(onDemand, Temperaments.Original);
            Assert.NotNull(done);
            var (whole, sample) = (memory.Pipes[0]!.Attacks[0].Sample, onDemand.Pipes[0]!.Attacks[0].Sample);
            Assert.True(whole.BakedCents != 0f, what + ": cotto in memoria");
            Assert.True(sample.BakedCents == whole.BakedCents && sample.Demand != null && !ReferenceEquals(sample, start), what + ": cotto su richiesta");
            Assert.Equal(whole.Frames, sample.Frames);
            Assert.Equal(whole.Loops, sample.Loops);
            Assert.Equal(whole.CuePoint, sample.CuePoint);
            int ch = whole.Channels;
            // The start: nearly as long as the original's, and the first frames of the whole baking
            Assert.InRange(sample.HeadData.Length / ch, (int)(start.HeadData.Length / ch / 1.02) - 40, start.HeadData.Length / ch);
            Same(whole.Data[..sample.HeadData.Length], sample.HeadData, what + " inizio");
            Same(whole.Low?[..sample.HeadData.Length], sample.HeadLow, what + " bit bassi dell'inizio");
            if (start.CueWindow != null)
            {
                Assert.NotNull(sample.CueWindow);
                Assert.Equal(whole.CuePoint, sample.CueWindowStart);
                var at = (sample.CueWindowStart * ch)..(sample.CueWindowStart * ch + sample.CueWindow.Length);
                Assert.InRange(sample.CueWindow.Length / ch, (int)(start.CueWindow.Length / ch / 1.02) - 40, start.CueWindow.Length / ch);
                // To the bit when the package gave the frames before the cue point that the filter reads; when the
                // block that holds the point begins nearer than that, from where the filter no longer reads before it
                int led = (start.CueLead?.Length ?? 0) / ch, skip = led >= DemandSamples.CueLeadFrames ? 0 : (DemandSamples.CueLeadFrames - led) * ch;
                Same(whole.Data[at][skip..], sample.CueWindow[skip..], what + " finestra del rilascio");
                Same(whole.Low?[at][skip..], sample.CueWindowLow?[skip..], what + " bit bassi del rilascio");
            }
            using (sample.Hold(giveBack: true))
            {
                Assert.NotNull(sample.Resident);
                Same(whole.Data, sample.Resident.Data.ToArray(), what + " intero");
                Same(whole.Low, LowOf(sample.Resident), what + " bit bassi dell'intero");
            }
            baked++;
        }
        Assert.True(baked >= 5, "campioni cotti su richiesta: " + baked);
    }

    /// <summary>The low 8 bits of a sample decoded outside the collector's heap, as an array (null for 16-bit material).</summary>
    private static byte[]? LowOf(NativeSamples samples) => samples.HasLow ? samples.Low.ToArray() : null;

    [Fact]
    public void When_24_bit_does_not_fit_the_whole_sample_comes_at_16_bit_rounded_from_the_24()
    {
        string package = MakePackage();
        using var reference = WholeOrganPack.TryOpen(package)!;
        var whole = reference.Read("s24cue.wav", true, false)!;
        Assert.NotNull(whole.Low);
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, true, false, 0);
        var sample = demand.ReadStart("s24cue.wav")!;
        Assert.NotNull(sample.HeadLow);            // the start stays at 24 bit
        Assert.False(demand.WholeIn16Bit);
        demand.DecodeWholeIn16Bit();
        Assert.True(demand.WholeIn16Bit);

        using (sample.Hold())
        {
            var resident = sample.Resident!;
            Assert.False(resident.HasLow);
            var at16 = resident.Data.ToArray();
            Assert.Equal(whole.Data.Length, at16.Length);
            // Within half a step of 16 bit from the 24-bit value: nothing a voice moving from the start could click on
            for (int i = 0; i < at16.Length; i++)
                Assert.InRange(at16[i] * 256 - (whole.Data[i] * 256 + whole.Low![i]), -128, 128);
        }
        Assert.Contains("16 bit", demand.ToString());
    }

    [Fact]
    public void The_organ_on_demand_loads_only_the_starts_and_keeps_far_less_than_the_whole_organ()
    {
        MakePackage();
        string organ = Path.Combine(_dir, "organ", "D.organ");
        var whole = OrganLoader.Load(organ, compression: new SampleCompression(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true });
        var start = OrganLoader.Load(organ, compression: new SampleCompression(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true, OnDemand = true });
        try
        {
            Assert.Null(whole.Demand);
            Assert.Empty(start.BrokenFiles);
            Assert.True(start.Demand!.Count > 0);
            Assert.True(start.SampleBytes < whole.SampleBytes, $"{start.SampleBytes} bytes on demand, {whole.SampleBytes} whole");
        }
        finally
        {
            start.Demand?.Dispose();
        }
    }

    [Fact]
    public void A_note_held_whose_start_runs_out_goes_on_sounding_on_it_and_moves_on_when_the_rest_comes()
    {
        // 14 Nov 2026: it faded to silence and back in (a hole in the music when the decoders cannot keep up: a big
        // organ at full organ on 8 cores); now it stays on the last moments of its start, read back and forth
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, false, false, 0);
        var sample = demand.ReadStart("opposite16.wav")!;   // a full-scale sine: a cut would jump by up to 1
        Assert.NotNull(sample.Demand);
        using var voice = new Solo(sample);
        long missedBefore = Interlocked.Read(ref DemandSamples.MissedFrames), heldBefore = Interlocked.Read(ref DemandSamples.HeldOnStart);
        // No decoder runs: the start (0.5 s = 24000 frames) runs out, the note is held a second and a half
        const int block = 256;
        var out1 = new float[2 * 72192];
        int frames = 0;
        while (frames + block <= 72192) { Assert.True(MixNatively(voice, out1.AsSpan(2 * frames, 2 * block), block)); frames += block; }
        float Peak(float[] of, int from, int to) { float p = 0; for (int i = 2 * from; i < 2 * to; i += 2) p = MathF.Max(p, MathF.Abs(of[i])); return p; }
        for (int from = 0; from + 2400 <= frames; from += 2400) Assert.True(Peak(out1, from, from + 2400) > 0.9f * Solo.Level, $"suona ancora a {from}");
        Assert.True(voice.Pos < 24000, "resta sull'inizio");
        Assert.Equal(missedBefore, Interlocked.Read(ref DemandSamples.MissedFrames));
        Assert.True(Interlocked.Read(ref DemandSamples.HeldOnStart) > heldBefore, "contato");
        // The whole sample arrives: on from there, past the start
        using (sample.Hold())
        {
            var out2 = new float[2 * 16384];
            for (int at = 0; at < 16384; at += block) Assert.True(MixNatively(voice, out2.AsSpan(2 * at, 2 * block), block));
            Assert.True(voice.Pos > 24000, "va avanti nel campione");
            Assert.True(Peak(out2, 16384 - 2400, 16384) > 0.9f * Solo.Level);
            var all = out1.AsSpan(0, 2 * frames).ToArray().Concat(out2).ToArray();
            // A 220 Hz full-scale sine moves by at most 2*pi*220/48000 = 0.029 a frame; a cut would jump by up to 1
            float jump = 0f;
            for (int i = 2; i < all.Length; i += 2) jump = MathF.Max(jump, MathF.Abs(all[i] - all[i - 2]));
            Assert.True(jump < 0.05f * Solo.Level, $"salto {jump}");
        }
    }

    [Fact]
    public void A_note_held_on_its_start_whose_key_goes_up_dies_away_without_a_click()
    {
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, false, false, 0);
        var sample = demand.ReadStart("opposite16.wav")!;
        using var voice = new Solo(sample);
        const int block = 256;
        var output = new float[2 * 60000];
        int frames = 0;
        // Key up at every point of the back and forth: a slow fade (longer than what is left of the start) each time
        bool alive = true;
        while (frames < 30000) { MixNatively(voice, output.AsSpan(2 * frames, 2 * block), block); frames += block; }
        voice.KeyUp();
        while (alive && frames + block <= 60000) { alive = MixNatively(voice, output.AsSpan(2 * frames, 2 * block), block); frames += block; }
        Assert.False(alive);   // ended at the end of its start: nobody waits for an attack that is fading away
        float jump = 0f;
        for (int i = 2; i < 2 * frames; i += 2) jump = MathF.Max(jump, MathF.Abs(output[i] - output[i - 2]));
        Assert.True(jump < 0.05f * Solo.Level, $"salto {jump}");
    }

    [Fact]
    public void A_release_whose_rest_does_not_come_dies_away_and_ends_instead_of_waiting_in_silence()
    {
        // 13 Nov 2026: under a full organ the decoders could not keep up, and the releases left waiting came back out of
        // the silence in the middle of their tails; now a release ends where its start ends, dying away
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, false, false, 0);
        var sample = demand.ReadStart("opposite16.wav")!;
        using var voice = new Solo(sample, release: true);
        long cutBefore = Interlocked.Read(ref DemandSamples.CutReleases), missedBefore = Interlocked.Read(ref DemandSamples.MissedFrames);
        const int block = 256;
        var output = new float[2 * 30000];
        int frames = 0;
        bool alive = true;
        while (alive && frames + block <= 30000) { alive = MixNatively(voice, output.AsSpan(2 * frames, 2 * block), block); frames += block; }
        Assert.False(alive);                                   // ended by itself, no decoder ran
        Assert.InRange(frames, 24000, 24000 + 2 * block);      // at the end of its start (0.5 s)
        Assert.Equal(cutBefore + 1, Interlocked.Read(ref DemandSamples.CutReleases));
        Assert.Equal(missedBefore, Interlocked.Read(ref DemandSamples.MissedFrames));
        float jump = 0f;
        for (int i = 2; i < 2 * frames; i += 2) jump = MathF.Max(jump, MathF.Abs(output[i] - output[i - 2]));
        Assert.True(jump < 0.05f * Solo.Level, $"salto {jump}");
        // Still at full level 150 ms before the end, silent at the end: it died away over its last moments only
        float Peak(int from, int to) { float p = 0; for (int i = 2 * from; i < 2 * to; i += 2) p = MathF.Max(p, MathF.Abs(output[i])); return p; }
        Assert.True(Peak(24000 - 9600, 24000 - 7200) > 0.9f * Solo.Level);
        Assert.True(Peak(24000 - 64, 24000) < 0.05f * Solo.Level);
    }

    [Fact]
    public void A_short_note_does_not_ask_for_the_rest_of_its_attack_and_a_held_one_does_in_time()
    {
        // 13 Nov 2026: every attack asked for its whole sample at key down; under a full organ of short notes the
        // decoders spent themselves on attacks nobody would hear past their start, and the releases came late
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, false, false, 0);
        var sample = demand.ReadStart("opposite16.wav")!;
        using var voice = new Solo(sample);
        const int block = 256;
        var output = new float[2 * block];
        int frames = 0;
        // No decoder runs, so a request stays in the queue: 0.25 s in, nothing was asked
        while (frames < 12000) { MixNatively(voice, output, block); frames += block; }
        Assert.False(sample.Demand!.Queued);
        // Asked 0.2 s before the start ends (0.5 s), as a held note
        while (frames < 15000) { MixNatively(voice, output, block); frames += block; }
        Assert.True(sample.Demand.Queued);
        Assert.True(sample.Demand.Held);

        // A release asks at once
        var release = demand.ReadStart("s16cue.wav")!;
        using var tail = new Solo(release, release: true);
        Assert.True(release.Demand!.Queued);
        Assert.False(release.Demand.Held);
    }

    [Fact]
    public void A_note_moves_onto_the_rest_of_its_sample_while_the_control_side_is_stopped()
    {
        // 11 Dec 2026: the engine's block feeds the voice by itself (demand.rs); before, the voice waited for the
        // control thread's next plan, so a pause of .NET longer than the start left it standing there
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, false, false, 0);
        var sample = demand.ReadStart("opposite16.wav")!;
        using var whole = sample.Hold();   // decoded: in memory beside its start
        using var engine = new SoundEngine(48000) { MasterGain = 1f, RandomDetuneCents = 0f, MixThreads = 1 };
        engine.Wind.Enabled = false;
        var pipe = new PipeSound { Attacks = [new AttackSection { Sample = sample }], Gain = 0.5f, MidiKey = 30 };
        engine.SetOrgan(new OrganSound { Pipes = [pipe], WindchestCount = 1, WindchestTremulants = [[]] });
        const int block = 256, blocks = 150;   // 0.8 s: well past the half second of the start
        using var card = engine.Detach(block)!;
        Assert.NotNull(card);
        engine.ControlSync();
        long heldBefore = Interlocked.Read(ref DemandSamples.HeldOnStart);
        using var gate = new ManualResetEventSlim(false);
        bool parked = false;
        engine.ControlTurn = () => { Volatile.Write(ref parked, true); gate.Wait(); };
        engine.ControlWake();
        var spin = new SpinWait();
        while (!Volatile.Read(ref parked)) spin.SpinOnce();
        engine.ControlTurn = null;

        engine.PipeOn(0);
        var played = new float[2 * block * blocks];
        card.Run(played, block, blocks, 0);

        gate.Set();
        engine.ControlSync();
        var voices = engine.VoicesNow();
        var voice = Assert.Single(voices, v => v.Active);
        Assert.True(voice.Pos > 30000, $"oltre l'inizio senza il lato di controllo: {voice.Pos}");
        Assert.Equal(heldBefore, Interlocked.Read(ref DemandSamples.HeldOnStart));
        float peak = 0f;
        for (int i = played.Length - 2 * 2400; i < played.Length; i += 2) peak = MathF.Max(peak, MathF.Abs(played[i]));
        Assert.True(peak > 0.4f, $"suona ancora alla fine: {peak}");
    }

    [Fact]
    public void A_release_asked_for_at_key_down_is_decoded_before_any_voice_plays_it()
    {
        string package = MakePackage();
        // A reserve no PC has free: nothing is decoded ahead of play by itself
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, false, false, reserve: long.MaxValue / 8);
        var sample = demand.ReadStart("s16cue.wav")!;
        var other = demand.ReadStart("s24.wav")!;
        demand.Start(_ => 0, threads: 2);
        sample.Demand!.Prepare();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!sample.Demand.Whole && clock.Elapsed.TotalSeconds < 10)
        {
            sample.Demand.Touch();   // as the voice of the held note does every block
            Thread.Sleep(5);
        }
        Assert.True(sample.Demand.Whole);
        Assert.False(other.Demand!.Whole);
        using var reference = WholeOrganPack.TryOpen(package)!;
        using (sample.Hold()) Same(reference.Read("s16cue.wav", false, false)!.Data, sample.Resident!.Data.ToArray(), "campioni chiesti al tasto");
    }

    [Fact]
    public void Saving_the_choices_in_the_package_of_an_organ_loaded_on_demand_leaves_its_samples_readable()
    {
        // 11 Nov 2026: the choices and the picture are saved into the package while it is open for the samples read on
        // demand, and from the second save on the file is cut shorter after the new index
        string package = MakePackage();
        using var reference = WholeOrganPack.TryOpen(package)!;
        var whole = reference.Read("s24cue.wav", true, false)!;
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, true, false, 0);
        var sample = demand.ReadStart("s24cue.wav")!;
        Assert.NotNull(sample.Demand);
        long before = new FileInfo(package).Length;
        for (int i = 0; i < 6; i++)
            Assert.True(WholeOrganPack.SetMemory(package, new Dictionary<string, byte[]> { ["impostazioni.json"] = [(byte)i], ["anteprima.png"] = new byte[3000 - 400 * i] }));
        Assert.True(new FileInfo(package).Length < before + 3 * 3000 + 4000);

        using (sample.Hold())
        {
            Same(whole.Data, sample.Resident!.Data.ToArray(), "campioni dopo i salvataggi");
            Same(whole.Low, LowOf(sample.Resident!), "bit bassi dopo i salvataggi");
        }
        using var again = WholeOrganPack.TryOpen(package)!;
        Assert.Equal(new byte[] { 5 }, again.ReadMemory("impostazioni.json"));
    }

    [Fact]
    public void A_sample_that_cannot_be_decoded_for_an_analysis_is_not_held_for_good()
    {
        string package = MakePackage();
        var pack = WholeOrganPack.TryOpen(package)!;
        using var demand = new DemandSamples(pack, true, false, 0);
        var sample = demand.ReadStart("s24.wav")!;
        pack.Dispose();
        File.Delete(package);   // the package is gone: nothing can be decoded any more (the decoders open it by themselves)
        using (sample.Hold()) Assert.Null(sample.Resident);
        Assert.Equal(0, sample.Demand!.Holds);
    }

    [Fact]
    public void The_end_of_a_hold_waits_for_who_is_reading_the_sample_and_lets_no_new_reader_in()
    {
        // The memory is the decoders': they may give it back as soon as the hold is over, so nobody may be inside then
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, true, false, 0);
        var sample = demand.ReadStart("s24.wav")!;
        var hold = sample.Hold();
        var second = sample.Hold();
        var view = sample.Resident!;
        Assert.True(view.HasLow);
        Assert.Equal(sample.Frames * sample.Channels, view.Length);
        Assert.Equal(sample.Frames, sample.RawFrames);
        second.Dispose();
        Assert.Same(view, sample.Resident);   // still held by the first
        Assert.True(view.TryAcquire());       // a reader is inside

        // a thread of its own: on a busy machine (GitHub, 23 Dec 2026) the pool took more than 100 ms to begin
        var ended = Task.Factory.StartNew(hold.Dispose, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        // nobody new once the hold is ending
        Assert.True(SpinWait.SpinUntil(() =>
        {
            if (!view.TryAcquire()) return true;
            view.Release();
            return false;
        }, 10000), "la presa che finisce non lascia entrare nessuno");
        Assert.False(ended.Wait(100), "aspetta il lettore");
        view.Release();
        Assert.True(ended.Wait(5000));
        Assert.Null(sample.Resident);
        Assert.Equal(0, sample.Demand!.Holds);
        Assert.False(sample.Demand.Whole, "decodificato solo per la presa: restituito");
        Assert.Equal(sample.HeadData.Length / sample.Channels, sample.RawFrames);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void The_moments_of_a_release_recorded_after_an_attack_are_read_without_decoding_the_attack(bool full, bool mono)
    {
        // Format 6 (11 Nov 2026): the package knows where the block of the cue point starts
        string package = MakePackage();
        using var pack = WholeOrganPack.TryOpen(package)!;
        foreach (var (wav, cue) in new[] { ("s16cue.wav", 60000), ("m24cue.wav", 77000), ("s24cue.wav", 24000) })
        {
            string what = $"{wav} {(full ? 24 : 16)} bit {(mono ? "mono" : "stereo")}";
            var whole = pack.Read(wav, full, mono)!;
            foreach (int frames in new[] { 24000, 1, 100, 1000000 })
            {
                Assert.True(pack.ReadCueWindow(wav, full, mono, frames, out var data, out var low), what + " ha il punto");
                int ch = whole.Channels, to = Math.Min(whole.Frames, cue + frames);
                Same(whole.Data[(cue * ch)..(to * ch)], data, what + " rilascio " + frames);
                Same(whole.Low?[(cue * ch)..(to * ch)], low, what + " bit bassi del rilascio " + frames);
            }
        }
        // No cue point, or a layout that cannot start half way: read from the first frame as before
        Assert.False(pack.ReadCueWindow("m16.wav", full, mono, 24000, out _, out _));
        Assert.False(pack.ReadCueWindow("opposite16.wav", full, mono, 24000, out _, out _));
        Assert.False(pack.ReadCueWindow("assente.wav", full, mono, 24000, out _, out _));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void With_memory_to_spare_every_sample_is_decoded_ahead_of_play_by_several_decoders_bit_for_bit(bool full, bool mono)
    {
        string package = MakePackage();
        using var demand = new DemandSamples(WholeOrganPack.TryOpen(package)!, full, mono, reserve: 1);
        var samples = Wavs.Keys.Select(w => demand.ReadStart(w)!).Where(s => s.Demand != null).ToList();
        Assert.True(samples.Count >= 5);
        demand.Start(_ => 0, threads: 4);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (samples.Any(s => !s.Demand!.Whole) && clock.Elapsed.TotalSeconds < 20) Thread.Sleep(20);
        Assert.All(samples, s => Assert.True(s.Demand!.Whole));
        using var reference = WholeOrganPack.TryOpen(package)!;
        foreach (var s in samples)
        {
            // Decoded a piece at a time in the pauses of the audio: the same sample the package gives in one step
            string what = $"{s.Demand!.Key} {(full ? 24 : 16)} bit {(mono ? "mono" : "stereo")}";
            var whole = reference.Read(s.Demand.Key, full, mono)!;
            using (s.Hold())
            {
                Assert.Equal(whole.Channels, s.Channels);
                Same(whole.Data, s.Resident!.Data.ToArray(), what + " campioni");
                Same(whole.Low, LowOf(s.Resident!), what + " bit bassi");
            }
        }
    }

    [Fact]
    public void A_load_on_demand_goes_on_with_far_less_free_memory_than_a_whole_load_and_says_when_it_could_not_be_on_demand()
    {
        string package = MakePackage();
        string organ = Path.Combine(_dir, "organ", "D.organ");
        // A reserve no PC has free: a whole load stops at once, a load on demand only needs room for the starts
        var settings = new SampleCompression(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true, ReserveBytes = long.MaxValue / 8 };
        Assert.Throws<MemoryShortException>(() => OrganLoader.Load(organ, compression: settings));
        var loaded = OrganLoader.Load(organ, compression: settings with { OnDemand = true });
        try
        {
            Assert.NotNull(loaded.Demand);
            Assert.False(loaded.DemandUnavailable);
            Assert.Empty(loaded.MissingFiles);
        }
        finally { loaded.Demand?.Dispose(); }

        // Without a package there is nothing to read on demand from: loaded whole, and the organ says so
        File.Delete(package);
        var whole = OrganLoader.Load(organ, compression: new SampleCompression(CompressionMode.Off) { OnDemand = true });
        Assert.Null(whole.Demand);
        Assert.True(whole.DemandUnavailable);
    }
}
