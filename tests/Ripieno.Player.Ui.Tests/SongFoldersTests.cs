using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>Where the song dialog opens (6 Nov 2026): the moment's folder of the archive, else the archive, else the last folder.</summary>
public sealed class SongFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ripieno-songs-" + Guid.NewGuid().ToString("N"));

    public SongFoldersTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Santo", "Natale"));
        Directory.CreateDirectory(Path.Combine(_root, "Agnello di Dio"));
        Directory.CreateDirectory(Path.Combine(_root, "Altrove"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void The_system_mounts_of_Linux_are_no_disks()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.True(Ripieno.Player.Views.PieceFolders.IsUsersDisk("/"));
        Assert.True(Ripieno.Player.Views.PieceFolders.IsUsersDisk("/media/anna/CHIAVETTA"));
        Assert.False(Ripieno.Player.Views.PieceFolders.IsUsersDisk("/proc"));
        Assert.False(Ripieno.Player.Views.PieceFolders.IsUsersDisk("/snap/core22/1"));
    }

    [Fact]
    public void A_moment_opens_its_own_folder_whatever_the_case()
    {
        var s = new PlayerSettings { SongsFolder = _root };
        Assert.Equal(Path.Combine(_root, "Agnello di Dio"), SongFolders.StartFor(s, "agnello di dio"));
    }

    [Fact]
    public void A_moment_without_a_folder_opens_the_archive()
    {
        var s = new PlayerSettings { SongsFolder = _root, MidiFolder = Path.Combine(_root, "Altrove") };
        Assert.Equal(_root, SongFolders.StartFor(s, "Salmo"));
    }

    [Fact]
    public void The_last_folder_wins_only_inside_the_moment()
    {
        var s = new PlayerSettings { SongsFolder = _root, MidiFolder = Path.Combine(_root, "Santo", "Natale") };
        Assert.Equal(Path.Combine(_root, "Santo", "Natale"), SongFolders.StartFor(s, "Santo"));
        Assert.Equal(Path.Combine(_root, "Agnello di Dio"), SongFolders.StartFor(s, "Agnello di Dio"));
    }

    [Fact]
    public void Without_an_archive_the_last_folder_is_used()
    {
        var s = new PlayerSettings { MidiFolder = Path.Combine(_root, "Altrove") };
        Assert.Equal(Path.Combine(_root, "Altrove"), SongFolders.StartFor(s, "Santo"));
        s.SongsFolder = Path.Combine(_root, "non-esiste");
        Assert.Equal(Path.Combine(_root, "Altrove"), SongFolders.StartFor(s, "Santo"));
    }
}
