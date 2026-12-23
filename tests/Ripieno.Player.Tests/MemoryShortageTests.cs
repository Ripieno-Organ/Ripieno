using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

/// <summary>
/// Friesach (15 GB, 44 GB of RAM) was loaded compressed: the automatic mode decided up front from the
/// memory free at that moment. Now it loads raw and compresses only once the memory really runs out,
/// every tail, without asking (17 Nov 2026).
/// </summary>
public sealed class MemoryShortageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-short-" + Guid.NewGuid().ToString("N"));
    private readonly string _organ;

    public MemoryShortageTests()
    {
        Directory.CreateDirectory(_dir);
        var organ = new GoOrgan { ChurchName = "T", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 1 };
        var pipe = new GoPipe { PipeNumber = 1, SamplePath = "a.wav" };
        pipe.Releases.Add(new GoPipeRelease { SamplePath = "r.wav" });
        rank.Pipes.Add(pipe);
        organ.Ranks.Add(rank);
        var manual = new GoManual { Name = "G" };
        var stop = new GoStop { Name = "R 8", NumberOfAccessiblePipes = 1 };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        _organ = Path.Combine(_dir, "T.organ");
        new OdfWriter().Write(organ, _organ);
        File.WriteAllBytes(Path.Combine(_dir, "a.wav"), TestWav.Sine(220, 0.3));
        File.WriteAllBytes(Path.Combine(_dir, "r.wav"), TestWav.Sine(220, 3, 44100, 16, 2));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Enough_memory_loads_raw_and_says_nothing()
    {
        int told = 0;
        var loaded = OrganLoader.Load(_organ, compression: new SampleCompression(BudgetBytes: long.MaxValue / 2)
        {
            OnMemoryShort = _ => told++,
        });

        Assert.Equal(0, told);
        Assert.Equal(0, loaded.CompressedFiles);
    }

    [Fact]
    public void Running_out_says_it_once_and_compresses_without_asking()
    {
        int told = 0;
        var loaded = OrganLoader.Load(_organ, compression: new SampleCompression(BudgetBytes: 1)
        {
            OnMemoryShort = s => { told++; Assert.True(s.EstimatedBytes > 0); },
        });

        Assert.Equal(1, told);
        Assert.Equal(1, loaded.CompressedFiles); // the release; the attack has no loop to keep
    }

    [Fact]
    public void A_tail_loaded_raw_before_the_memory_ran_out_is_compressed_too()
    {
        // The budget holds the release raw but not the attack after it: whichever comes first, the release ends compressed
        var whole = OrganLoader.Load(_organ, compression: new SampleCompression(BudgetBytes: long.MaxValue / 2));
        long release = whole.Sound.Pipes[0]!.Releases[0].Sample.MemoryBytes;
        var loaded = OrganLoader.Load(_organ, compression: new SampleCompression(BudgetBytes: release + 1));

        Assert.Equal(1, loaded.CompressedFiles);
        Assert.NotNull(loaded.Sound.Pipes[0]!.Releases[0].Sample.Tail);
        Assert.True(loaded.SampleBytes < whole.SampleBytes);
    }

    [Theory]
    [InlineData(CompressionMode.Off)]
    [InlineData(CompressionMode.On)]
    [InlineData(CompressionMode.Auto)]
    public void A_pc_about_to_fill_up_stops_the_loading_in_every_mode(CompressionMode mode)
    {
        // 9 Nov 2026: Litomysl froze a 16 GB PC; the free RAM is now watched whatever the mode
        var ex = Assert.Throws<MemoryShortException>(() => OrganLoader.Load(_organ,
            compression: new SampleCompression(mode, BudgetBytes: long.MaxValue / 2) { ReserveBytes = long.MaxValue }));
        Assert.True(ex.Shortage.PcFull);
        Assert.Contains("RAM del PC", ex.Message);
    }
}

public class LoadProgressTests
{
    [Fact]
    public void Remaining_time_follows_the_bytes_read_not_the_files()
    {
        // 90 of 100 files done but only a quarter of the bytes (the long releases are still to come)
        var p = new LoadProgress(90, 100, 0, "R", DiskBytesDone: 250, DiskBytesTotal: 1000);
        Assert.Equal(0.25, p.Fraction, 3);
        Assert.Equal(30, p.Remaining(TimeSpan.FromSeconds(10))!.Value.TotalSeconds, 3);
        Assert.Null(new LoadProgress(1, 100, 0, "R", 1, 1000).Remaining(TimeSpan.FromSeconds(5)));
    }
}

public sealed class WholeOrganCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-whole-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void The_second_load_reads_the_organ_pack_and_gets_the_same_samples()
    {
        Directory.CreateDirectory(_dir);
        var organ = new Ripieno.Core.Models.Go.GoOrgan { ChurchName = "T", HasPedals = false };
        organ.WindchestGroups.Add(new Ripieno.Core.Models.Go.GoWindchestGroup { Name = "Main" });
        var rank = new Ripieno.Core.Models.Go.GoRank { Name = "R", NumberOfLogicalPipes = 1 };
        rank.Pipes.Add(new Ripieno.Core.Models.Go.GoPipe { PipeNumber = 1, SamplePath = "a.wav" });
        organ.Ranks.Add(rank);
        var manual = new Ripieno.Core.Models.Go.GoManual { Name = "G" };
        var stop = new Ripieno.Core.Models.Go.GoStop { Name = "R 8", NumberOfAccessiblePipes = 1 };
        stop.RankRefs.Add(new Ripieno.Core.Models.Go.GoStopRankRef { RankNumber = 1 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        string path = Path.Combine(_dir, "T.organ"), cache = Path.Combine(_dir, "cache");
        new Ripieno.Core.Parsing.Go.OdfWriter().Write(organ, path);
        File.WriteAllBytes(Path.Combine(_dir, "a.wav"), TestWav.Sine(220, 2, 44100, 16, 2));
        var settings = new SampleCompression(CompressionMode.Off) { CacheFolder = cache, WholeOrganCache = true };

        var first = OrganLoader.Load(path, compression: settings);
        Assert.True(first.PackWritten!.Result);
        Assert.Single(Directory.GetFiles(cache, "*.ripienoCache", SearchOption.AllDirectories));
        Assert.True(SampleCache.SizeOnDisk(cache) > 0);
        var second = OrganLoader.Load(path, compression: settings);

        Assert.Null(second.PackWritten);

        var a = first.Sound.Pipes[0]!.Attacks[0].Sample;
        var b = second.Sound.Pipes[0]!.Attacks[0].Sample;
        Assert.NotSame(a.Data, b.Data);
        Assert.Equal(a.Data, b.Data);
        Assert.Equal(a.Loops, b.Loops);

        // The pack is trusted without looking at the WAVs (5 Nov 2026, user's choice: on a server checking them cost ~25 s)
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "a.wav"), DateTime.UtcNow.AddHours(-3));
        var third = OrganLoader.Load(path, compression: settings);
        Assert.Null(third.PackWritten);
        Assert.Equal(a.Data, third.Sound.Pipes[0]!.Attacks[0].Sample.Data);

        // A damaged pack is a miss, not an error
        var file = Directory.GetFiles(cache, "*.ripienoCache", SearchOption.AllDirectories)[0];
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^3]);
        var fourth = OrganLoader.Load(path, compression: settings);
        Assert.Equal(a.Data, fourth.Sound.Pipes[0]!.Attacks[0].Sample.Data);
        Assert.True(fourth.PackWritten!.Result);

        SampleCache.Clear(cache);
        // Emptying the measures keeps the package: making it again takes the reading of the whole organ
        Assert.Single(Directory.GetFiles(cache, "*.ripienoCache"));
    }
}
