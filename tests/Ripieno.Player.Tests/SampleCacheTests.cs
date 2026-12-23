using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

public sealed class SampleCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-cache-" + Guid.NewGuid().ToString("N"));
    private readonly string _wav, _root, _organ;
    private static readonly SampleCache.Settings Opts = new(192, false, true, true);

    public SampleCacheTests()
    {
        Directory.CreateDirectory(_dir);
        _wav = Path.Combine(_dir, "a.wav");
        _root = Path.Combine(_dir, "cache");
        _organ = Path.Combine(_dir, "x.organ");
        File.WriteAllBytes(_wav, TestWav.Sine(220, 3, 44100, 24, 2, loops: [(1000, 5000)], cues: [20000]));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void A_sample_without_a_file_on_disk_is_cached_by_the_stamp_it_is_given()
    {
        // An organ opened from a package has no WAVs: the package's stamp is the key (9 Nov 2026, the cache never worked for them)
        string ghost = Path.Combine(_dir, "nowhere", "p.wav");
        var stamp = new FileStamp(1234, 5678);
        var cache = new SampleCache(_root, _organ);
        cache.Store(ghost, stamp, Opts, Encoded());
        Assert.NotNull(cache.TryLoad(ghost, stamp, Opts));
        Assert.Null(cache.TryLoad(ghost, new FileStamp(1234, 9999), Opts));
        Assert.Null(cache.TryLoad(ghost, Opts));
    }

    private SampleData Encoded()
    {
        var data = WavLoader.Load(_wav);
        return data.Compressed(OrganLoader.RawFramesToKeep(data, true), 192);
    }

    private static short[] Decode(SampleData s)
    {
        var buffer = new short[s.Tail!.BufferLength];
        s.Tail.DecodeInto(OpusTail.CreateDecoder(s.Channels), s.Data, buffer, _ => { }, () => false);
        return buffer;
    }

    [Fact]
    public void A_hit_decodes_to_the_same_audio_as_a_fresh_encode()
    {
        var fresh = Encoded();
        var cache = new SampleCache(_root, _organ);
        cache.Store(_wav, Opts, fresh);

        var hit = new SampleCache(_root, _organ).TryLoad(_wav, Opts);

        Assert.NotNull(hit);
        Assert.Equal(fresh.Data, hit.Data);
        Assert.Equal(fresh.Low, hit.Low);
        Assert.Equal(fresh.Loops, hit.Loops);
        Assert.Equal(fresh.CuePoint, hit.CuePoint);
        Assert.Equal(fresh.Levels, hit.Levels);
        Assert.Equal(fresh.Frames, hit.Frames);
        Assert.Equal(Decode(fresh), Decode(hit));
    }

    [Fact]
    public void The_checksum_is_the_standard_crc32_at_every_length()
    {
        Assert.Equal(0xCBF43926u, SampleCache.Crc32("123456789"u8));
        var bytes = new byte[40];
        new Random(5).NextBytes(bytes);
        for (int n = 0; n <= bytes.Length; n++)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in bytes.AsSpan(0, n))
            {
                c ^= b;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            Assert.Equal(~c, SampleCache.Crc32(bytes.AsSpan(0, n)));
        }
    }

    [Fact]
    public void A_changed_file_or_other_settings_miss()
    {
        var cache = new SampleCache(_root, _organ);
        cache.Store(_wav, Opts, Encoded());

        // A mismatching entry is dropped (it gets rewritten with the new settings)
        foreach (var other in new[] { Opts with { BitrateKbps = 128 }, Opts with { Mono = true }, Opts with { FullResolution = false }, Opts with { ReleaseOnly = false } })
        {
            Assert.Null(cache.TryLoad(_wav, other));
            cache.Store(_wav, Opts, Encoded());
        }
        Assert.NotNull(cache.TryLoad(_wav, Opts));

        File.SetLastWriteTimeUtc(_wav, File.GetLastWriteTimeUtc(_wav).AddSeconds(5));
        Assert.Null(cache.TryLoad(_wav, Opts));

        cache.Store(_wav, Opts, Encoded());
        Assert.NotNull(cache.TryLoad(_wav, Opts));
        File.AppendAllText(_wav, "x");   // size changes
        Assert.Null(cache.TryLoad(_wav, Opts));
    }

    [Fact]
    public void A_corrupt_or_truncated_entry_is_a_miss_and_can_be_rewritten()
    {
        var cache = new SampleCache(_root, _organ);
        cache.Store(_wav, Opts, Encoded());
        string entry = Directory.GetFiles(_root, "*.rpc", SearchOption.AllDirectories).Single();

        var bytes = File.ReadAllBytes(entry);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(entry, bytes);
        Assert.Null(cache.TryLoad(_wav, Opts));

        cache.Store(_wav, Opts, Encoded());
        Assert.NotNull(cache.TryLoad(_wav, Opts));

        File.WriteAllBytes(entry, File.ReadAllBytes(entry)[..100]);
        Assert.Null(cache.TryLoad(_wav, Opts));
        File.WriteAllBytes(entry, []);
        Assert.Null(cache.TryLoad(_wav, Opts));
    }

    [Fact]
    public void Organs_not_loaded_for_60_days_are_deleted()
    {
        var old = new SampleCache(_root, Path.Combine(_dir, "old.organ"));
        old.Store(_wav, Opts, Encoded());
        var current = new SampleCache(_root, _organ);
        current.Store(_wav, Opts, Encoded());

        SampleCache.DeleteStale(_root, TimeSpan.FromDays(60), DateTime.UtcNow.AddDays(61));
        Assert.Empty(Directory.GetDirectories(_root));

        current = new SampleCache(_root, _organ);
        current.Store(_wav, Opts, Encoded());
        SampleCache.DeleteStale(_root, TimeSpan.FromDays(60));
        Assert.Single(Directory.GetDirectories(_root));
    }

    [Fact]
    public void The_loader_fills_the_cache_on_the_first_load_and_reuses_it_on_the_second()
    {
        var organ = new Ripieno.Core.Models.Go.GoOrgan { ChurchName = "T", HasPedals = false };
        organ.WindchestGroups.Add(new Ripieno.Core.Models.Go.GoWindchestGroup { Name = "Main" });
        var rank = new Ripieno.Core.Models.Go.GoRank { Name = "R", NumberOfLogicalPipes = 1 };
        var pipe = new Ripieno.Core.Models.Go.GoPipe { PipeNumber = 1, SamplePath = "a.wav" };
        File.WriteAllBytes(Path.Combine(_dir, "a.wav"), TestWav.Sine(220, 0.3));
        pipe.Releases.Add(new Ripieno.Core.Models.Go.GoPipeRelease { SamplePath = "r.wav" });
        rank.Pipes.Add(pipe);
        organ.Ranks.Add(rank);
        var manual = new Ripieno.Core.Models.Go.GoManual { Name = "G" };
        var stop = new Ripieno.Core.Models.Go.GoStop { Name = "R 8", NumberOfAccessiblePipes = 1 };
        stop.RankRefs.Add(new Ripieno.Core.Models.Go.GoStopRankRef { RankNumber = 1 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        string path = Path.Combine(_dir, "T.organ");
        new Ripieno.Core.Parsing.Go.OdfWriter().Write(organ, path);
        File.WriteAllBytes(Path.Combine(_dir, "r.wav"), TestWav.Sine(220, 3, 44100, 16, 2));

        var c = new SampleCompression(CompressionMode.On, 192) { CacheFolder = _root };
        var first = OrganLoader.Load(path, compression: c);
        Assert.Single(Directory.GetFiles(_root, "*.rpc", SearchOption.AllDirectories));
        var second = OrganLoader.Load(path, compression: c);

        Assert.Equal(1, first.CompressedFiles);
        Assert.Equal(first.CompressedFiles, second.CompressedFiles);
        Assert.Equal(first.SampleBytes, second.SampleBytes);
        Assert.Empty(second.BrokenFiles);
    }
}
