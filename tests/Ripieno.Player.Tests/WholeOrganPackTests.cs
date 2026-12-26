using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

/// <summary>
/// The «pacchetto Ripieno» (6 Nov 2026): one package per organ, full quality, every microphone, read at any quality,
/// never made again by itself, kept when the organ folder moves.
/// </summary>
public sealed class WholeOrganPackTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-package-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "cache");
    private SampleCompression Settings => new(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true };

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static readonly (bool Full, bool Mono)[] Qualities = [(true, false), (true, true), (false, false), (false, true)];

    /// <summary>WAVs of every kind: 16/24 bit, mono/stereo, and two that cannot be split (rounding and side out of 16 bits).</summary>
    private static readonly Dictionary<string, Func<byte[]>> Wavs = new()
    {
        ["m16.wav"] = () => Noise(16, 1, 0.6, 1),
        ["s16.wav"] = () => Noise(16, 2, 0.45, 2),
        ["m24.wav"] = () => Noise(24, 1, 0.6, 3),
        ["s24.wav"] = () => TestWav.Build(Samples(2, 0.45, 4), 48000, 24, 2, loops: [(100, 3000)], unityNote: 60),
        ["full-scale24.wav"] = () => TestWav.Sine(220, 0.2, 48000, 24, 2, amplitude: 1.0),
        ["opposite16.wav"] = () => TestWav.Sine(220, 0.2, 48000, 16, 2, amplitude: 1.0),
    };

    private static double[] Samples(int channels, double amplitude, int seed)
    {
        var random = new Random(seed);
        var s = new double[9000 * channels];
        for (int i = 0; i < s.Length; i++) s[i] = amplitude * (random.NextDouble() * 2 - 1);
        return s;
    }

    private static byte[] Noise(int bits, int channels, double amplitude, int seed) =>
        TestWav.Build(Samples(channels, amplitude, seed), 48000, bits, channels);

    /// <summary>An organ with one rank per WAV, in <paramref name="folder"/>.</summary>
    private static string MakeOrgan(string folder, string name = "T", string church = "T", IEnumerable<string>? wavs = null)
    {
        Directory.CreateDirectory(folder);
        var organ = new GoOrgan { ChurchName = church, HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "G" };
        int n = 0;
        foreach (string wav in wavs ?? Wavs.Keys)
        {
            File.WriteAllBytes(Path.Combine(folder, wav), Wavs[wav]());
            var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
            rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = wav });
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = ++n });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        string path = Path.Combine(folder, name + ".organ");
        new OdfWriter().Write(organ, path);
        return path;
    }

    private static void AssertSame(SampleData wav, SampleData packed, string what)
    {
        Assert.True(wav.Channels == packed.Channels, what + " canali");
        Assert.True(wav.Data.AsSpan().SequenceEqual(packed.Data), what + " campioni");
        Assert.True((wav.Low == null) == (packed.Low == null), what + " bit bassi presenti");
        if (wav.Low != null) Assert.True(wav.Low.AsSpan().SequenceEqual(packed.Low!), what + " bit bassi");
        Assert.Equal(wav.Levels, packed.Levels);
        Assert.Equal(wav.Loops, packed.Loops);
        Assert.Equal(wav.MidiUnityNote, packed.MidiUnityNote);
    }

    /// <summary>The levels as GrandOrgue measures them, written out plainly: the fast loops of one and two channels must give the same.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Levels_of_an_array_are_the_plain_measure(int channels)
    {
        var random = new Random(channels);
        var data = new short[1001 * channels];
        for (int i = 0; i < data.Length; i++) data[i] = (short)random.Next(short.MinValue, short.MaxValue + 1);
        data[7 * channels] = short.MinValue;
        int amplitude = 0, derivative = 0, peak = 0, prev = 0;
        for (int f = 0; f < data.Length / channels; f++)
        {
            int sum = 0;
            for (int c = 0; c < channels; c++)
            {
                sum += data[f * channels + c];
                peak = Math.Max(peak, Math.Abs((int)data[f * channels + c]));
            }
            amplitude = Math.Max(amplitude, Math.Abs(sum));
            if (f != 0) derivative = Math.Max(derivative, Math.Abs(sum - prev));
            prev = sum;
        }
        Assert.Equal((amplitude, derivative, peak), SampleData.LevelsOf(data, channels));
        Assert.Equal((amplitude, derivative, peak), new SampleData { Data = data, Channels = channels, SampleRate = 48000 }.Levels);
    }

    [Theory]
    [InlineData(false, true)]  // made from the WAVs (the load was 16-bit mono)
    [InlineData(true, false)]  // made from the samples the load holds at full quality
    public void Every_quality_read_from_the_package_is_what_the_wav_gives(bool fullResolution, bool mono)
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"));
        var first = OrganLoader.Load(organ, fullResolution: fullResolution, mono: mono, compression: Settings);
        Assert.True(first.PackWritten!.Result);

        using var pack = WholeOrganPack.Find(Cache, organ, "T", out string path);
        Assert.NotNull(pack);
        Assert.Equal(Path.Combine(Cache, "T.ripienoCache"), path);
        Assert.Equal(Wavs.Count, pack!.Count);
        foreach (string wav in Wavs.Keys)
            foreach (var (full, m) in Qualities)
            {
                var expected = WavLoader.Load(Path.Combine(_dir, "organ", wav), full, m);
                AssertSame(expected, pack.Read(wav, full, m)!, $"{wav} {(full ? 24 : 16)} bit {(m ? "mono" : "stereo")}");
            }
    }

    [Fact]
    public void Bytes_read_count_only_what_the_quality_needs()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"));
        Assert.True(OrganLoader.Load(organ, fullResolution: true, mono: false, compression: Settings).PackWritten!.Result);
        long Read(bool full, bool mono)
        {
            using var pack = WholeOrganPack.Find(Cache, organ, "T", out _)!;
            foreach (string wav in Wavs.Keys) pack.Read(wav, full, mono);
            return pack.BytesRead;
        }
        long whole = Read(true, false), small = Read(false, true);
        Assert.True(whole > 0 && whole <= new FileInfo(Path.Combine(Cache, "T.ripienoCache")).Length, $"letti {whole}");
        Assert.True(small < whole, $"16 bit mono {small}, 24 bit stereo {whole}");
    }

    [Fact]
    public void Once_made_every_quality_loads_from_the_package_and_none_makes_it_again()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"));
        Assert.True(OrganLoader.Load(organ, fullResolution: false, mono: true, compression: Settings).PackWritten!.Result);
        foreach (var (full, mono) in Qualities)
        {
            var loaded = OrganLoader.Load(organ, fullResolution: full, mono: mono, compression: Settings);
            Assert.Null(loaded.PackWritten);
            var expected = WavLoader.Load(Path.Combine(_dir, "organ", "s24.wav"), full, mono);
            var got = loaded.Sound.Pipes.First(p => p?.Attacks[0].Sample.MidiUnityNote == 60)!.Attacks[0].Sample;
            AssertSame(expected, got, $"{(full ? 24 : 16)} bit {(mono ? "mono" : "stereo")}");
        }
        Assert.Single(Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension));
    }

    [Fact]
    public void Every_new_cache_starts_with_the_personal_use_notice()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"));
        Assert.True(OrganLoader.Load(organ, fullResolution: true, mono: false, compression: Settings).PackWritten!.Result);
        string written = Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension).Single();
        Assert.Equal(WholeOrganPack.Notice, File.ReadAllBytes(written).AsSpan(0, WholeOrganPack.Notice.Length).ToArray());

        // The import's way of making one (a file at a time from an archive), committed and read back
        string imported = Path.Combine(_dir, "imported" + WholeOrganPack.Extension);
        using (var builder = WholeOrganPack.Builder.Open(imported))
        {
            builder.AddAttachment("a.txt", [1, 2, 3], 0);
            builder.Commit();
        }
        Assert.Equal(WholeOrganPack.Notice, File.ReadAllBytes(imported).AsSpan(0, WholeOrganPack.Notice.Length).ToArray());
        using (var again = WholeOrganPack.Builder.Open(imported)) Assert.True(again.HasAttachment("a.txt"));
        Assert.Contains("Non distribuire", System.Text.Encoding.ASCII.GetString(WholeOrganPack.Notice));
    }

    /// <summary>
    /// 7 Dec 2026, review: what is added to a cache opened again went over the index in use, so a commit that failed (disk
    /// full) left a file nothing could read. Now it goes after it, and every commit leaves a whole index at the end.
    /// </summary>
    [Fact]
    public void A_cache_opened_again_keeps_its_index_whole_until_the_next_one_is_written()
    {
        string cache = Path.Combine(_dir, "ripresa" + WholeOrganPack.Extension);
        using (var builder = WholeOrganPack.Builder.Open(cache))
        {
            builder.AddAttachment("a.txt", [1, 2, 3], 0);
            builder.Commit();
        }
        byte[] first = File.ReadAllBytes(cache);
        using (var again = WholeOrganPack.Builder.Open(cache))
        {
            again.AddAttachment("b.txt", new byte[5000], 0);
            // Not committed yet: the bytes of the first save, index included, are all still there
            using (var read = new FileStream(cache, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var now = new byte[first.Length];
                read.ReadExactly(now);
                Assert.Equal(first, now);
            }
            again.Commit();
            // A second commit in the same run goes after the first, never over it
            again.AddAttachment("c.txt", [7], 0);
            again.Commit();
        }
        using var last = WholeOrganPack.Builder.Open(cache);
        Assert.Equal([1, 2, 3], last.ReadAttachment("a.txt"));
        Assert.Equal(5000, last.ReadAttachment("b.txt").Length);
        Assert.Equal([7], last.ReadAttachment("c.txt"));
    }

    [Fact]
    public void A_file_of_sounds_that_cannot_be_read_is_never_started_again()
    {
        string sounds = Path.Combine(_dir, "set" + WholeOrganPack.SoundsExtension);
        byte[] damaged = new byte[3000];
        new Random(4).NextBytes(damaged);
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(sounds, damaged);
        Assert.Throws<InvalidDataException>(() => WholeOrganPack.Builder.Open(sounds));
        Assert.Equal(damaged, File.ReadAllBytes(sounds));
        // (a half-made cache of one organ is started again, as before)
        string partial = Path.Combine(_dir, "mezzo" + WholeOrganPack.Extension + "-parziale");
        File.WriteAllBytes(partial, damaged);
        using var builder = WholeOrganPack.Builder.Open(partial);
        Assert.Equal(0, builder.SampleCount);
    }

    [Fact]
    public void The_microphones_left_out_by_the_load_are_in_the_package_too()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"));
        var odf = OrganLoader.ReadOdf(organ);
        // What a microphone choice leaves out
        while (odf.Ranks.Count > 2) odf.Ranks.RemoveAt(odf.Ranks.Count - 1);
        foreach (var m in odf.Manuals)
            foreach (var s in m.Stops.Where(s => s.RankRefs.Any(r => r.RankNumber > 2)).ToList()) m.Stops.Remove(s);
        var loaded = OrganLoader.Load(organ, odf, fullResolution: true, mono: false, compression: Settings);
        Assert.True(loaded.PackWritten!.Result);

        using var pack = WholeOrganPack.Find(Cache, organ, "T", out _);
        Assert.Equal(Wavs.Count, pack!.Count);
        AssertSame(WavLoader.Load(Path.Combine(_dir, "organ", "opposite16.wav")), pack.Read("opposite16.wav", true, false)!, "microfono escluso");
    }

    [Fact]
    public void Moving_the_organ_keeps_its_package()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"));
        Assert.True(OrganLoader.Load(organ, compression: Settings).PackWritten!.Result);
        string moved = Path.Combine(_dir, "elsewhere", "organ");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(Path.Combine(_dir, "organ"), moved);

        var loaded = OrganLoader.Load(Path.Combine(moved, "T.organ"), compression: Settings);
        Assert.Null(loaded.PackWritten);
        Assert.Empty(loaded.MissingFiles);
    }

    [Fact]
    public void Another_organ_with_the_same_file_name_gets_its_own_package()
    {
        string a = MakeOrgan(Path.Combine(_dir, "a"), church: "Chiesa A", wavs: ["m16.wav"]);
        string b = MakeOrgan(Path.Combine(_dir, "b"), church: "Chiesa B", wavs: ["m24.wav"]);
        Assert.True(OrganLoader.Load(a, compression: Settings).PackWritten!.Result);
        Assert.True(OrganLoader.Load(b, compression: Settings).PackWritten!.Result);
        Assert.Equal(2, Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension).Length);

        Assert.Null(OrganLoader.Load(a, compression: Settings).PackWritten);
        Assert.Null(OrganLoader.Load(b, compression: Settings).PackWritten);
    }

    [Fact]
    public void A_damaged_package_is_made_again_in_its_place()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"), wavs: ["s24.wav"]);
        Assert.True(OrganLoader.Load(organ, compression: Settings).PackWritten!.Result);
        string file = Path.Combine(Cache, "T.ripienoCache");
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^3]);

        var again = OrganLoader.Load(organ, compression: Settings);
        Assert.True(again.PackWritten!.Result);
        Assert.Single(Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension));
        Assert.Null(OrganLoader.Load(organ, compression: Settings).PackWritten);
    }

    /// <summary>An organ whose .organ names a panel image (and one beside its folder, as Hauptwerk conversions have them: it comes back beside the unpacked folder).</summary>
    private string MakeOrganWithImage(string folder)
    {
        string organ = MakeOrgan(folder, wavs: ["s24.wav", "m16.wav"]);
        Directory.CreateDirectory(Path.Combine(folder, "images"));
        File.WriteAllBytes(Path.Combine(folder, "images", "wood.bmp"), Enumerable.Range(0, 5000).Select(i => (byte)(i % 7)).ToArray());
        File.WriteAllBytes(Path.Combine(_dir, "outside.bmp"), [1, 2, 3]);
        File.AppendAllText(organ, "\r\n[Panel000Image001]\r\nImage=images\\wood.bmp\r\n[Panel000Image002]\r\nImage=..\\outside.bmp\r\n");
        return organ;
    }

    [Fact]
    public void A_picture_far_from_the_organ_is_inside_the_package_and_comes_back_with_the_organ_pointing_at_it()
    {
        string folder = Path.Combine(_dir, "a", "b", "organ");
        string organ = MakeOrgan(folder, wavs: ["m16.wav"]);
        File.WriteAllBytes(Path.Combine(_dir, "far.bmp"), [9, 8, 7, 6]);
        File.AppendAllText(organ, "\r\n[Panel000Image001]\r\nImage=..\\..\\..\\far.bmp\r\n");
        Assert.True(OrganLoader.Load(organ, fullResolution: false, mono: true, compression: Settings).PackWritten!.Result);
        string package = Path.Combine(Cache, "T.ripienoCache");
        File.Delete(Path.Combine(_dir, "far.bmp")); // the original is gone

        string unpacked = WholeOrganPack.Unpack(package, Cache);
        string image = Ripieno.Core.Parsing.Go.OdfReader.ParseSections(unpacked)["Panel000Image001"].Values.First(v => v.Key == "Image").Value;
        string resolved = OrganLoader.Resolve(Path.GetDirectoryName(unpacked)! + Path.DirectorySeparatorChar, image);
        Assert.Equal(4, new FileInfo(resolved).Length);
        Assert.StartsWith(Path.GetFullPath(Path.GetDirectoryName(unpacked)!), resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_package_alone_is_the_whole_organ()
    {
        string folder = Path.Combine(_dir, "organ");
        string organ = MakeOrganWithImage(folder);
        Assert.True(OrganLoader.Load(organ, fullResolution: false, mono: true, compression: Settings).PackWritten!.Result);
        string package = Path.Combine(_dir, "archivio", "T.ripienoCache");
        Directory.CreateDirectory(Path.GetDirectoryName(package)!);
        File.Move(Path.Combine(Cache, "T.ripienoCache"), package);
        Directory.Move(folder, folder + "-via"); // the original set is gone

        string unpacked = WholeOrganPack.Unpack(package, Cache);
        Assert.Equal("T.organ", Path.GetFileName(unpacked));
        Assert.Equal(package, WholeOrganPack.PackageNextTo(unpacked));
        Assert.Equal(5000, new FileInfo(Path.Combine(Path.GetDirectoryName(unpacked)!, "images", "wood.bmp")).Length);
        Assert.Equal(3, new FileInfo(Path.Combine(Path.GetDirectoryName(unpacked)!, "..", "outside.bmp")).Length);   // beside the folder, still inside Aperti

        var loaded = OrganLoader.Load(unpacked, fullResolution: true, mono: false, compression: Settings);
        Assert.Null(loaded.PackWritten);
        Assert.Empty(loaded.MissingFiles);
        Assert.Empty(loaded.Warnings);
        var expected = WavLoader.Load(Path.Combine(folder + "-via", "s24.wav"));
        AssertSame(expected, loaded.Sound.Pipes.First(p => p?.Attacks[0].Sample.MidiUnityNote == 60)!.Attacks[0].Sample, "dal pacchetto da solo");

        // Moved again: the same folder is used (the organ's settings stay), the marker follows the package
        string moved = Path.Combine(_dir, "altrove.ripienoCache");
        File.Move(package, moved);
        Assert.Equal(unpacked, WholeOrganPack.Unpack(moved, Cache));
        Assert.Equal(moved, WholeOrganPack.PackageNextTo(unpacked));
    }

    /// <summary>
    /// 22 Dec 2026: the first touch of an organ just imported said «Impossibile leggere il file… being used by another
    /// process»: the card's picture and the column of the chosen organ unpacked the same package together.
    /// </summary>
    [Fact]
    public void A_package_never_opened_is_unpacked_by_many_at_once()
    {
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        Assert.True(WholeOrganPack.StartFor(organ, Cache, cores: 2)!.Finished.Result);
        string package = Path.Combine(Cache, "T.ripienoCache");
        for (int round = 0; round < 20; round++)
        {
            string work = Path.Combine(_dir, "work" + round);
            var opened = AllAtOnce(8, () => new OdfReader().Read(WholeOrganPack.Unpack(package, work)).ChurchName);
            Assert.All(opened, name => Assert.Equal("T", name));
        }
    }

    /// <summary>The same work started together on <paramref name="count"/> threads of their own; the first error is thrown.</summary>
    internal static T[] AllAtOnce<T>(int count, Func<T> work)
    {
        using var start = new Barrier(count);
        var tasks = Enumerable.Range(0, count).Select(_ => Task.Factory.StartNew(() => { start.SignalAndWait(); return work(); },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        return Task.WhenAll(tasks).GetAwaiter().GetResult();
    }

    [Fact]
    public void The_evening_batch_makes_the_package_without_loading_the_organ_and_skips_it_after()
    {
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        var writer = WholeOrganPack.StartFor(organ, Cache, cores: 2);
        Assert.True(writer!.Finished.Result);
        Assert.Null(WholeOrganPack.StartFor(organ, Cache));

        using var pack = WholeOrganPack.Find(Cache, organ, "T", out _);
        Assert.Equal(2, pack!.Count);
        Assert.Equal(3, pack.Attachments.Count); // the .organ, its image and the one beside its folder
        Assert.Null(OrganLoader.Load(organ, compression: Settings).PackWritten);
    }

    [Fact]
    public void A_package_without_its_organ_says_so()
    {
        string organ = MakeOrgan(Path.Combine(_dir, "organ"), wavs: ["m16.wav"]);
        Assert.True(OrganLoader.Load(organ, compression: Settings).PackWritten!.Result);
        string package = Path.Combine(Cache, "T.ripienoCache");
        File.WriteAllBytes(package, [1, 2, 3, 4]);
        Assert.Throws<InvalidDataException>(() => WholeOrganPack.Unpack(package, Cache));
    }

    [Fact]
    public void Choices_and_pictures_kept_in_the_package_survive_a_move_and_never_unpack_as_organ_files()
    {
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        Assert.True(WholeOrganPack.StartFor(organ, Cache, cores: 2)!.Finished.Result);
        string package = Directory.GetFiles(Cache, "*.ripienoCache").Single();
        long before = new FileInfo(package).Length;

        var items = new Dictionary<string, byte[]> { ["impostazioni.json"] = "{\"a\":1}"u8.ToArray(), ["anteprima.png"] = [1, 2, 3, 4, 5] };
        Assert.True(WholeOrganPack.SetMemory(package, items));
        Assert.False(WholeOrganPack.SetMemory(package, items)); // same content: the file is left alone
        items["impostazioni.json"] = "{\"a\":2}"u8.ToArray();
        Assert.True(WholeOrganPack.SetMemory(package, items));

        string moved = Path.Combine(_dir, "su-un-altro-pc.ripienoCache");
        File.Move(package, moved);
        using (var pack = WholeOrganPack.TryOpen(moved))
        {
            Assert.NotNull(pack);
            Assert.Equal("{\"a\":2}", System.Text.Encoding.UTF8.GetString(pack!.ReadMemory("impostazioni.json")!));
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, pack.ReadMemory("anteprima.png"));
            Assert.Null(pack.ReadMemory("assente"));
            Assert.Equal(3, pack.Attachments.Count); // still only the .organ and its two images
            Assert.Equal(2, pack.Count);
        }
        Assert.True(new FileInfo(moved).Length > before);

        // The organ still loads and unpacks without the remembered items
        string unpacked = WholeOrganPack.Unpack(moved, Cache);
        Assert.Equal("T.organ", Path.GetFileName(unpacked));
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(unpacked)!, "$ripieno")));
        Assert.Equal(unpacked, WholeOrganPack.UnpackedOrganOf(moved, Cache));
    }

    [Fact]
    public void Saving_the_choices_in_the_package_leaves_the_unpacked_organ_and_its_measures_alone()
    {
        // 11 Nov 2026: the picture of the console is saved into the package at the end of nearly every session; the package
        // then had a new date, the organ was unpacked again with a new date too, and its measures (stamped with the size and
        // date of the .organ) were thrown away and taken again at the next load, walking every sample
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        Assert.True(WholeOrganPack.StartFor(organ, Cache, cores: 2)!.Finished.Result);
        string package = Directory.GetFiles(Cache, "*.ripienoCache").Single();
        string unpacked = WholeOrganPack.Unpack(package, Cache);
        var first = new FileInfo(unpacked);
        var (size, time) = (first.Length, first.LastWriteTimeUtc);
        Assert.Equal(new FileInfo(organ).LastWriteTimeUtc, time);   // the date of the original, not of the unpacking
        string image = Path.Combine(Path.GetDirectoryName(unpacked)!, "images", "wood.bmp");
        var imageTime = File.GetLastWriteTimeUtc(image);
        string measures = PerspectiveCache.PathFor(Cache, unpacked)!;
        PerspectiveCache.Write(measures, unpacked, new Ripieno.Player.Engine.Sound.PerspectiveProfile("A", ["A"], 1, null!, []));
        Assert.NotNull(PerspectiveCache.Read(measures, unpacked));

        File.SetLastWriteTimeUtc(package, DateTime.UtcNow.AddMinutes(-5));
        Assert.True(WholeOrganPack.SetMemory(package, new Dictionary<string, byte[]> { ["anteprima.png"] = [1, 2, 3] }));
        Assert.Equal(unpacked, WholeOrganPack.Unpack(package, Cache));

        var again = new FileInfo(unpacked);
        Assert.Equal((size, time), (again.Length, again.LastWriteTimeUtc));
        Assert.Equal(imageTime, File.GetLastWriteTimeUtc(image));
        Assert.NotNull(PerspectiveCache.Read(measures, unpacked));
        Assert.Equal(package, WholeOrganPack.PackageNextTo(unpacked));
    }

    [Fact]
    public void Saving_the_choices_again_and_again_does_not_make_the_package_grow()
    {
        // Each save used to add a whole new index and the pictures at the end, leaving the old ones as dead bytes for good
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        Assert.True(WholeOrganPack.StartFor(organ, Cache, cores: 2)!.Finished.Result);
        string package = Directory.GetFiles(Cache, "*.ripienoCache").Single();
        long before = new FileInfo(package).Length;
        var random = new Random(5);
        long biggest = 0;
        byte[] picture = [], settings = [];
        for (int i = 0; i < 40; i++)
        {
            picture = new byte[2000 + random.Next(3000)];
            random.NextBytes(picture);
            settings = System.Text.Encoding.UTF8.GetBytes("{\"a\":" + i + "}");
            Assert.True(WholeOrganPack.SetMemory(package, new Dictionary<string, byte[]> { ["impostazioni.json"] = settings, ["anteprima.png"] = picture }));
            biggest = Math.Max(biggest, new FileInfo(package).Length);
            using var pack = WholeOrganPack.TryOpen(package);
            Assert.Equal(picture, pack!.ReadMemory("anteprima.png"));
            Assert.Equal(settings, pack.ReadMemory("impostazioni.json"));
        }
        // Never more than a few copies of what is remembered and of the index, however many times it is saved
        Assert.True(biggest - before < 40_000, $"il pacchetto è cresciuto di {biggest - before} byte");

        // The samples and the organ are untouched
        using (var pack = WholeOrganPack.TryOpen(package))
        {
            Assert.Equal(3, pack!.Attachments.Count);
            foreach (var (full, mono) in Qualities)
                AssertSame(WavLoader.Load(Path.Combine(_dir, "organ", "s24.wav"), full, mono), pack.Read("s24.wav", full, mono)!, $"dopo i salvataggi {full} {mono}");
        }
        // One kept, one changed: the kept one is still there
        Assert.True(WholeOrganPack.SetMemory(package, new Dictionary<string, byte[]> { ["impostazioni.json"] = [7] }));
        using (var pack = WholeOrganPack.TryOpen(package))
        {
            Assert.Equal(picture, pack!.ReadMemory("anteprima.png"));
            Assert.Equal(new byte[] { 7 }, pack.ReadMemory("impostazioni.json"));
        }
    }

    [Fact]
    public void The_measures_of_an_organ_opened_from_a_package_travel_inside_it()
    {
        // 11 Nov 2026: taken once in all, not once per PC; on demand they cost decoding every sample in the background
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        Assert.True(WholeOrganPack.StartFor(organ, Cache, cores: 2)!.Finished.Result);
        string package = Directory.GetFiles(Cache, "*.ripienoCache").Single();
        string unpacked = WholeOrganPack.Unpack(package, Cache);

        var first = OrganLoader.Load(unpacked, compression: Settings);
        Assert.Equal(0, first.AnalysesFromCache);
        string measures = AnalysisCache.PathFor(Cache, unpacked)!;
        Assert.True(File.Exists(measures));

        // Another PC: the package alone, nothing unpacked or measured yet
        string elsewhere = Path.Combine(_dir, "altro-pc");
        string there = WholeOrganPack.Unpack(package, elsewhere);
        Assert.False(File.Exists(AnalysisCache.PathFor(elsewhere, there)!));
        var second = OrganLoader.Load(there, compression: Settings with { CacheFolder = elsewhere });
        Assert.True(second.AnalysesFromCache > 0);
        Assert.Equal(File.ReadAllBytes(measures), File.ReadAllBytes(AnalysisCache.PathFor(elsewhere, there)!));
        // 7 Dec 2026: the analysis of the set too (taken again at every load it decoded 128 samples on demand)
        Assert.Equal(File.ReadAllBytes(AnalysisCache.SetPathFor(Cache, unpacked)!), File.ReadAllBytes(AnalysisCache.SetPathFor(elsewhere, there)!));
        Assert.Equal(first.Analysis, second.Analysis);

        // Nothing new measured: the package is not written again
        var written = File.GetLastWriteTimeUtc(package);
        OrganLoader.Load(unpacked, compression: Settings);
        Assert.Equal(written, File.GetLastWriteTimeUtc(package));
        using var pack = WholeOrganPack.TryOpen(package)!;
        Assert.Equal(3, pack.Attachments.Count);   // the measures never unpack as organ files
    }

    [Fact]
    public void A_cache_Ripieno_was_closed_on_while_adding_to_it_is_read_from_its_last_whole_index()
    {
        // 7 Dec 2026: half an addition after the index (what is remembered, a resumed import) left a cache nobody could read
        string organ = MakeOrganWithImage(Path.Combine(_dir, "organ"));
        Assert.True(WholeOrganPack.StartFor(organ, Cache, cores: 2)!.Finished.Result);
        string package = Directory.GetFiles(Cache, "*.ripienoCache").Single();
        long whole = new FileInfo(package).Length;
        var half = new byte[70_000];
        new Random(3).NextBytes(half);
        using (var file = new FileStream(package, FileMode.Append)) file.Write(half);

        using (var pack = WholeOrganPack.TryOpen(package))
        {
            Assert.NotNull(pack);
            foreach (var (full, mono) in Qualities)
                AssertSame(WavLoader.Load(Path.Combine(_dir, "organ", "s24.wav"), full, mono), pack!.Read("s24.wav", full, mono)!, $"dopo l'aggiunta a metà {full} {mono}");
        }

        // The next save writes over the broken addition and the file ends with a whole index again
        Assert.True(WholeOrganPack.SetMemory(package, new Dictionary<string, byte[]> { ["impostazioni.json"] = [1, 2, 3] }));
        Assert.True(new FileInfo(package).Length < whole + half.Length);
        using (var pack = WholeOrganPack.TryOpen(package))
            Assert.Equal(new byte[] { 1, 2, 3 }, pack!.ReadMemory("impostazioni.json"));

        // Nothing whole inside = still not a cache
        string junk = Path.Combine(_dir, "rotto.ripienoCache");
        File.WriteAllBytes(junk, half);
        Assert.Null(WholeOrganPack.TryOpen(junk));
    }
}
