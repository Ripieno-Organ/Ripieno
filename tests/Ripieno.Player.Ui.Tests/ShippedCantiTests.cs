using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The pieces shipped with Ripieno reach the user's archive at the first start, once, and touch nothing of theirs (27 Dec 2026).</summary>
public sealed class ShippedCantiTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ripieno-shipped-" + Guid.NewGuid().ToString("N"));
    private string Shipped => Path.Combine(_root, "programma", "Canti");
    private string Archive => Path.Combine(_root, "Documenti", "Canti");

    public ShippedCantiTests()
    {
        Directory.CreateDirectory(Shipped);
        Directory.CreateDirectory(Archive);
        File.WriteAllText(Path.Combine(Shipped, "Bach.cantoRipieno"), "bach");
        File.WriteAllText(Path.Combine(Shipped, "licenze.txt"), "licenze");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private int Run(PlayerSettings s) => ShippedCanti.Run(s, Shipped, Archive);
    private string[] Names => Directory.GetFiles(Archive).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void An_empty_archive_is_filled_once_and_a_deleted_piece_does_not_come_back()
    {
        File.WriteAllText(Path.Combine(Archive, ".DS_Store"), "");
        File.WriteAllText(Path.Combine(Archive, ".ripieno-copia-vecchia"), "a me");
        var s = new PlayerSettings { SongsFolder = Archive };
        Assert.Equal(2, Run(s));
        Assert.Equal([".DS_Store", "Bach.cantoRipieno", "licenze.txt"], Names);
        Assert.True(s.ShippedCantiDone);
        File.Delete(Path.Combine(Archive, "Bach.cantoRipieno"));
        Assert.Equal(0, Run(s));
        Assert.DoesNotContain("Bach.cantoRipieno", Names);
    }

    [Fact]
    public void A_copy_cut_short_goes_on_and_replaces_nothing()
    {
        File.WriteAllText(Path.Combine(Archive, "Bach.cantoRipieno"), "cambiato");
        Assert.Equal(1, Run(new PlayerSettings { SongsFolder = Archive }));
        Assert.Equal("cambiato", File.ReadAllText(Path.Combine(Archive, "Bach.cantoRipieno")));
    }

    [Fact]
    public void The_users_own_archive_is_left_as_it_is()
    {
        string sub = Path.Combine(Archive, "Ingresso");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "Mio.cantoRipieno"), "mio");
        Assert.Equal(0, Run(new PlayerSettings { SongsFolder = Archive }));
        Assert.Empty(Names);
        string elsewhere = Path.Combine(_root, "Altrove");
        Directory.CreateDirectory(elsewhere);
        Assert.Equal(0, Run(new PlayerSettings { SongsFolder = elsewhere }));
        Assert.Empty(Directory.GetFiles(elsewhere));
    }
}
