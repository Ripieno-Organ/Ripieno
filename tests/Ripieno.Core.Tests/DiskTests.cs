using Ripieno.Core.Io;

namespace Ripieno.Core.Tests;

/// <summary>The disk of a folder (28 Dec 2026, clean Ubuntu: the room was read on «/» whatever the folder).</summary>
public class DiskTests
{
    private static readonly string[] Mounts = ["/", "/proc", "/run/media/utente/Volume", "/run/media/utente/Volume 2", "/home"];

    [Theory]
    [InlineData("/run/media/utente/Volume/RipienoCache/Azzio.ripienoCache", "/run/media/utente/Volume")]
    [InlineData("/run/media/utente/Volume", "/run/media/utente/Volume")]
    [InlineData("/run/media/utente/Volume 2/x", "/run/media/utente/Volume 2")]
    [InlineData("/run/media/utente/Volumetto/x", "/")]   // a name that only begins the same is another folder
    [InlineData("/home/utente/Documenti", "/home")]
    [InlineData("/opt/x", "/")]
    public void A_folder_is_on_the_longest_mount_it_is_inside_of(string folder, string mount) =>
        Assert.Equal(mount, Disk.MountOf(folder, Mounts));

    [Fact]
    public void A_disk_is_called_as_a_person_calls_it()
    {
        Assert.Equal("C:", Disk.NameOfRoot(@"C:\"));
        Assert.Equal(@"\\server\organi", Disk.NameOfRoot(@"\\server\organi\"));
        Assert.Equal("Volume", Disk.NameOfRoot("/run/media/utente/Volume"));
        Assert.Equal("Volume", Disk.NameOfRoot("/run/media/utente/Volume/"));
        Assert.Equal(L.T("di sistema"), Disk.NameOfRoot("/"));
    }

    [Fact]
    public void The_room_is_told_for_a_folder_not_made_yet()
    {
        string notYet = Path.Combine(Path.GetTempPath(), "ripieno-" + Guid.NewGuid().ToString("N"), "a", "b");
        Assert.False(Directory.Exists(notYet));
        Assert.True(Disk.FreeBytes(notYet) > 0);
        // the same disk, but other programs write on it between the two readings
        Assert.True(Math.Abs(Disk.FreeBytes(Path.GetTempPath())!.Value - Disk.FreeBytes(notYet)!.Value) < 1L << 30);
        Assert.True(Directory.Exists(Disk.Existing(notYet)));
    }

    [Fact]
    public void The_disk_of_a_real_folder_has_a_name()
    {
        string root = Disk.RootOf(Path.GetTempPath());
        Assert.True(Path.GetFullPath(Path.GetTempPath()).StartsWith(root, StringComparison.OrdinalIgnoreCase), root);
        Assert.NotEmpty(Disk.NameOf(Path.GetTempPath()));
    }
}
