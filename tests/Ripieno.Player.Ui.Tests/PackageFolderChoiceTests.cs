using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>«Dove metto il pacchetto?» (12 Nov 2026): which folder comes first and what each button says.</summary>
public sealed class PackageFolderChoiceTests
{
    private const string Organi = @"C:\Documenti\Organi", E = @"E:\Organi Ripieno", F = @"F:\Altri";

    [Fact]
    public void ANewOrgan_OffersThePackagesFolderFirst()
    {
        Assert.Equal([E, Organi, F], PackageFolderChoice.Order([Organi, E, F], null, E));
    }

    [Fact]
    public void AnOrganImportedAgain_OffersTheFolderItIsInFirst()
    {
        Assert.Equal([F, Organi, E], PackageFolderChoice.Order([Organi, E, F], F, Organi));
        // Its folder is offered even when it holds no other package any more
        Assert.Equal([@"G:\Vecchi", Organi, E], PackageFolderChoice.Order([Organi, E], @"G:\Vecchi", Organi));
    }

    [Fact]
    public void TheButton_SaysWhereTheOrganIsNowAndTheFreeSpace()
    {
        string here = Path.GetTempPath();
        string label = PackageFolderChoice.Label(here, here, 0);
        Assert.Contains("è qui adesso", label);
        Assert.Contains("liberi", label);
        Assert.Contains("forse non basta", PackageFolderChoice.Label(here, null, long.MaxValue));
        Assert.Contains("non raggiungibile", PackageFolderChoice.Label(@"Q:\non\esiste\" + Guid.NewGuid().ToString("N"), null, 0));
    }
}
