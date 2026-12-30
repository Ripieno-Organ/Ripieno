using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The «Disco» row of the loading page with the speed of the load (28 Dec 2026, user's request from the Xeon).</summary>
public class LoadingDiskRowTests
{
    private const string Disk = "Volume · Samsung SSD 990 EVO Plus 2TB · SSD NVMe";

    private static LoadProgress Reading(long readBytes, int done = 100, int total = 1000) => new(done, total, 0, "", ReadBytes: readBytes);

    [Fact]
    public void The_speed_is_the_bytes_taken_from_the_disk_over_the_time_gone()
    {
        string shown = LoadingSpecs.DiskWithSpeed(Disk, Reading(2_000_000_000), TimeSpan.FromSeconds(2), "");
        Assert.Equal(Disk + " · " + L.F("{0} MB/s di caricamento", "1000"), shown);
    }

    [Fact]
    public void Nothing_is_said_in_the_first_moment_nor_before_anything_is_read()
    {
        Assert.Equal(Disk, LoadingSpecs.DiskWithSpeed(Disk, null, TimeSpan.FromSeconds(5), ""));
        Assert.Equal(Disk, LoadingSpecs.DiskWithSpeed(Disk, Reading(0), TimeSpan.FromSeconds(5), ""));
        Assert.Equal(Disk, LoadingSpecs.DiskWithSpeed(Disk, Reading(500_000_000), TimeSpan.FromSeconds(0.4), ""));
    }

    [Fact]
    public void Once_the_files_are_read_the_last_speed_stays()
    {
        // the live stops being prepared, or the sound being built: the time goes on, the disk is no longer read
        string last = Disk + " · " + L.F("{0} MB/s di caricamento", "845");
        Assert.Equal(last, LoadingSpecs.DiskWithSpeed(Disk, Reading(4_000_000_000, 1000, 1000), TimeSpan.FromSeconds(30), last));
        var preparing = new LoadProgress(1000, 1000, 0, "", PrepDone: 3, PrepTotal: 40, ReadBytes: 4_000_000_000);
        Assert.Equal(last, LoadingSpecs.DiskWithSpeed(Disk, preparing, TimeSpan.FromSeconds(60), last));
    }
}
