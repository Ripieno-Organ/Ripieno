using Ripieno.Core.Io;

namespace Ripieno.Core.Tests;

public class UserFoldersTests
{
    [Fact]
    public void A_folder_is_always_a_whole_path() // "" joined to a name was a folder inside the program's (27 Dec 2026)
    {
        foreach (string path in new[] { UserFolders.Documents, UserFolders.LocalData, UserFolders.Downloads })
            Assert.True(Path.IsPathFullyQualified(path), path);
    }

    [Fact]
    public void The_downloads_have_the_name_the_system_gave_them()
    {
        Assert.Equal("/home/a/Scaricati", UserFolders.DownloadsIn(["# x", "XDG_DOWNLOAD_DIR=\"$HOME/Scaricati\""], "/home/a"));
        Assert.Equal("/dati/giu", UserFolders.DownloadsIn(["XDG_DOWNLOAD_DIR=\"/dati/giu\""], "/home/a"));
        Assert.Null(UserFolders.DownloadsIn(["XDG_MUSIC_DIR=\"$HOME/Musica\""], "/home/a"));
    }
}
