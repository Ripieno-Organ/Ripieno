using System.IO;
using System.Security.Cryptography;
using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

/// <summary>The pieces of the repository's Canti, put into the archive of whoever installs Ripieno: none is there twice (28 Dec 2026).</summary>
public class ShippedPiecesTests
{
    [Fact]
    public void No_piece_is_shipped_twice_under_two_names()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Canti"))) dir = dir.Parent;
        var pieces = Directory.GetFiles(Path.Combine(dir!.FullName, "Canti"), "*" + CantoPackage.Extension);
        Assert.NotEmpty(pieces);
        // The music itself, not the file: the same MIDI with another title or other tags is still the same piece
        var twice = pieces.GroupBy(p => Convert.ToHexString(SHA256.HashData(CantoPackage.Music(p).Bytes)))
            .Where(g => g.Count() > 1).Select(g => string.Join(" = ", g.Select(Path.GetFileNameWithoutExtension)));
        Assert.Empty(twice);
    }
}
