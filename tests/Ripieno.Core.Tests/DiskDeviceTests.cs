using System.Text;
using Ripieno.Core.Io;

namespace Ripieno.Core.Tests;

/// <summary>What a disk is, for the loading page (28 Dec 2026: «disco, modello, tipo e velocità»).</summary>
public class DiskDeviceTests
{
    [Theory]
    [InlineData(false, "nvme", DiskKind.Nvme)]
    [InlineData(null, "nvme", DiskKind.Nvme)]
    [InlineData(false, "sata", DiskKind.SataSsd)]
    [InlineData(false, "usb", DiskKind.UsbSsd)]
    [InlineData(false, "", DiskKind.Ssd)]
    [InlineData(true, "sata", DiskKind.Spinning)]
    [InlineData(true, "usb", DiskKind.UsbSpinning)]
    [InlineData(null, "sata", DiskKind.Unknown)]   // not said whether it turns: nothing is claimed
    public void The_kind_comes_from_whether_it_turns_and_how_it_is_connected(bool? spinning, string bus, DiskKind kind) =>
        Assert.Equal(kind, DiskDevice.KindOf(spinning, bus));

    [Fact]
    public void The_row_says_the_name_then_what_is_known()
    {
        Assert.Equal("Volume · Samsung SSD 990 EVO Plus 2TB · " + L.T("SSD NVMe"), DiskDevice.Text("Volume", new DiskDevice("Samsung SSD 990 EVO Plus 2TB", DiskKind.Nvme)));
        Assert.Equal(@"\\server\organi · " + L.T("cartella di rete"), DiskDevice.Text(@"\\server\organi", new DiskDevice("", DiskKind.Network)));
        Assert.Equal("C:", DiskDevice.Text("C:", DiskDevice.Unknown));
    }

    [Fact]
    public void The_device_of_a_mount_is_read_from_the_kernels_list()
    {
        string[] mounts =
        [
            "sysfs /sys sysfs rw,nosuid 0 0",
            "/dev/sda2 / ext4 rw,relatime 0 0",
            "/dev/nvme0n1p2 /run/media/utente/Volume ntfs3 rw 0 0",
            @"/dev/sdb1 /run/media/utente/Volume\0402 exfat rw 0 0",
            "//server/data /mnt/server cifs rw 0 0",
        ];
        Assert.Equal("/dev/nvme0n1p2", DiskDevice.MountedAt(mounts, "/run/media/utente/Volume"));
        Assert.Equal("/dev/sdb1", DiskDevice.MountedAt(mounts, "/run/media/utente/Volume 2"));
        Assert.Equal("/dev/sda2", DiskDevice.MountedAt(mounts, "/"));
        Assert.Null(DiskDevice.MountedAt(mounts, "/altro"));
        Assert.True(DiskDevice.IsNetworkSource("//server/data"));
        Assert.True(DiskDevice.IsNetworkSource("nas:/volume1/organi"));
        Assert.False(DiskDevice.IsNetworkSource("/dev/nvme0n1p2"));
    }

    [Fact]
    public void Windows_answer_gives_the_makers_name_and_the_connection()
    {
        // a STORAGE_DEVICE_DESCRIPTOR as Windows fills it: offsets of the texts at 12 and 16, the bus at 28
        byte[] Descriptor(string vendor, string product, int bus)
        {
            var d = new byte[128];
            if (vendor.Length > 0) { BitConverter.TryWriteBytes(d.AsSpan(12), 40); Encoding.ASCII.GetBytes(vendor + "\0").CopyTo(d, 40); }
            BitConverter.TryWriteBytes(d.AsSpan(16), 60);
            Encoding.ASCII.GetBytes(product + "\0").CopyTo(d, 60);
            BitConverter.TryWriteBytes(d.AsSpan(28), bus);
            return d;
        }
        Assert.Equal(("Samsung SSD 990 EVO Plus 2TB", "nvme"), DiskDevice.Described(Descriptor("", "Samsung SSD 990 EVO Plus 2TB  ", 17)));
        Assert.Equal(("WDC WD40EZRZ", "sata"), DiskDevice.Described(Descriptor("WDC ", "WD40EZRZ", 11)));
        Assert.Equal(("SanDisk Extreme", "usb"), DiskDevice.Described(Descriptor("SanDisk", "SanDisk Extreme", 7)));
        Assert.Equal(("KINGSTON SNV2S", "nvme"), DiskDevice.Described(Descriptor("NVMe", "KINGSTON SNV2S", 17)));
        Assert.Equal(("", ""), DiskDevice.Described(new byte[8]));
        // the office PC's own answer, 28 Dec 2026 (the first 60 bytes and the text)
        var real = new byte[396];
        Convert.FromHexString("280000008C01000000000001000000003900000 07A0000008B00000011000000".Replace(" ", "")).CopyTo(real, 0);
        Encoding.ASCII.GetBytes("SSSTC CL4-8D256-HP\0").CopyTo(real, 0x39);
        Assert.Equal(("SSSTC CL4-8D256-HP", "nvme"), DiskDevice.Described(real));
    }

    [Fact]
    public void The_disk_of_this_PC_is_asked_without_a_fault()
    {
        // whatever this PC answers (a model or nothing), never an exception, and the row always starts with the disk's name
        var device = DiskDevice.Of(Path.GetTempPath());
        Assert.NotNull(device);
        Assert.StartsWith(Disk.NameOf(Path.GetTempPath()), DiskDevice.Text(Path.GetTempPath()));
    }
}
