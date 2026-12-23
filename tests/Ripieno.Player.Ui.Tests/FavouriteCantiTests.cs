using System.IO;
using System.Text.Json;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The favourite cantos (11 Dec 2026): one owner, kept in this PC's settings by file name, the identity the archive
/// already follows when a canto is moved; a rename carries the star. None of these save the settings file.
/// </summary>
public sealed class FavouriteCantiTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RipienoFavourites-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void AStarredCantoIsAFavouriteByItsFileName()
    {
        var settings = new PlayerSettings();
        string canto = Path.Combine("C:", "Canti", "Comunione", "Pange lingua.cantoRipieno");
        Assert.False(FavouriteCanti.Is(settings, canto));
        Assert.True(FavouriteCanti.Set(settings, canto, true));
        Assert.True(FavouriteCanti.Is(settings, canto));
        Assert.Equal(["Pange lingua.cantoRipieno"], settings.FavouriteCanti);
        Assert.False(FavouriteCanti.Set(settings, canto, true));            // already: nothing changes, no double
        Assert.Single(settings.FavouriteCanti);
    }

    [Fact]
    public void AMovedCantoKeepsItsStarAndCaseDoesNotMatter()
    {
        var settings = new PlayerSettings();
        FavouriteCanti.Set(settings, Path.Combine("C:", "Canti", "Ingresso", "Adeste.cantoRipieno"), true);
        // «Sposta…» to another moment, the same file name: still a favourite
        Assert.True(FavouriteCanti.Is(settings, Path.Combine("C:", "Canti", "Comunione", "Natale", "ADESTE.cantoRipieno")));
    }

    [Fact]
    public void UnstarringRemovesIt()
    {
        var settings = new PlayerSettings();
        string canto = Path.Combine("C:", "Canti", "Santo", "Santo.cantoRipieno");
        FavouriteCanti.Set(settings, canto, true);
        Assert.True(FavouriteCanti.Set(settings, canto.ToUpperInvariant(), false));
        Assert.False(FavouriteCanti.Is(settings, canto));
        Assert.Empty(settings.FavouriteCanti);
        Assert.False(FavouriteCanti.Set(settings, canto, false));
    }

    [Fact]
    public void ARenameCarriesTheStarAndOnlyAFavouritesOne()
    {
        var settings = new PlayerSettings();
        string dir = Path.Combine("C:", "Canti", "Comunione");
        FavouriteCanti.Set(settings, Path.Combine(dir, "scan_0012.cantoRipieno"), true);
        Assert.True(FavouriteCanti.FollowRename(settings, Path.Combine(dir, "scan_0012.cantoRipieno"), Path.Combine(dir, "Ubi caritas.cantoRipieno")));
        Assert.Equal(["Ubi caritas.cantoRipieno"], settings.FavouriteCanti);
        Assert.False(FavouriteCanti.FollowRename(settings, Path.Combine(dir, "Altro.cantoRipieno"), Path.Combine(dir, "Nuovo.cantoRipieno")));
        Assert.Equal(["Ubi caritas.cantoRipieno"], settings.FavouriteCanti);
    }

    [Fact]
    public void TheFavouritesAreKeptInTheSettingsFile()
    {
        var settings = new PlayerSettings();
        FavouriteCanti.Set(settings, Path.Combine("C:", "Canti", "Finale", "Salve Regina.cantoRipieno"), true);
        var read = JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(settings))!;
        Assert.True(FavouriteCanti.Is(read, Path.Combine("D:", "Altrove", "Salve Regina.cantoRipieno")));
    }

    [Fact]
    public void OnlyTheFavouritesOfTheWholeMomentUnderTheirSubfolder()
    {
        string comunione = Path.Combine(_root, "Comunione");
        Directory.CreateDirectory(Path.Combine(comunione, "Natale"));
        File.WriteAllText(Path.Combine(comunione, "Pange lingua.cantoRipieno"), "");
        File.WriteAllText(Path.Combine(comunione, "Ubi caritas.cantoRipieno"), "");
        File.WriteAllText(Path.Combine(comunione, "Natale", "Adeste.cantoRipieno"), "");
        var settings = new PlayerSettings { SongsFolder = _root };
        FavouriteCanti.Set(settings, Path.Combine(comunione, "Natale", "Adeste.cantoRipieno"), true);
        FavouriteCanti.Set(settings, Path.Combine(comunione, "Ubi caritas.cantoRipieno"), true);

        // The page's own filter: the cantos of the moment (CantiFolders.ListFor) that are starred
        var favourites = CantiFolders.ListFor(CantoLibrary.All(settings), _root, "Comunione").Confirmed.Where(c => FavouriteCanti.Is(settings, c.Path)).ToList();
        Assert.Equal([("", "Ubi caritas"), ("Natale", "Adeste")], favourites.Select(f => (f.Group, f.Title)));
        Assert.All(favourites, f => Assert.True(f.Confirmed));
    }
}
