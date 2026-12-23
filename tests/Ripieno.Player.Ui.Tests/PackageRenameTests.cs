using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>14 Nov 2026: .ripieno / .suoni become the cache names; the saved paths follow the file and nothing else.</summary>
public class PackageRenameTests
{
    [Fact]
    public void OldNamesMapToTheCacheNames()
    {
        Assert.Equal(@"E:\Organi\Pibrac.ripienoCache", WholeOrganPack.RenamedPath(@"E:\Organi\Pibrac.ripieno"));
        Assert.Equal(@"E:\Organi\Set.ripienoSuoniCache", WholeOrganPack.RenamedPath(@"E:\Organi\Set.suoni"));
        Assert.Equal(@"E:\Organi\Pibrac.ripienoCache", WholeOrganPack.RenamedPath(@"E:\Organi\Pibrac.ripienoCache"));
        Assert.Equal(@"E:\Organi\Pibrac.organ", WholeOrganPack.RenamedPath(@"E:\Organi\Pibrac.organ"));
    }

    [Fact]
    public void SavedPathOfTheRenamedPackageIsRewrittenAlone()
    {
        string json = """
            { "a": "E:\Organi\Pibrac.ripieno",
              "b": "E:\Organi\Pibrac.ripieno-parziale",
              "c": "E:\Organi\Pibrac.ripieno 2.ripieno" }
            """;
        string done = DataFolderMove.Replace(json, @"E:\Organi\Pibrac.ripieno", @"E:\Organi\Pibrac.ripienoCache");
        Assert.Contains(@"""E:\Organi\Pibrac.ripienoCache""", done);
        Assert.Contains(@"""E:\Organi\Pibrac.ripieno-parziale""", done);
        Assert.Contains(@"""E:\Organi\Pibrac.ripieno 2.ripieno""", done);
    }
}
