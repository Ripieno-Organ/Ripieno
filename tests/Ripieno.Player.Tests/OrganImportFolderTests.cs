using System.IO.Compression;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Tests;

/// <summary>
/// 12 Nov 2026, user: with more than one folder of packages, «Importa organo» asks where the package goes. Asked once the
/// organ is known; never for an import that goes on; an organ imported again into another folder is moved, not copied.
/// </summary>
public sealed class OrganImportFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-import-cartelle-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "cache");
    private string A => Path.Combine(_dir, "A");
    private string B => Path.Combine(_dir, "B");

    public OrganImportFolderTests()
    {
        Directory.CreateDirectory(A);
        Directory.CreateDirectory(B);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Zip()
    {
        string folder = OrganImportTests.MakeOrgan(Path.Combine(_dir, "src"));
        string zip = Path.Combine(_dir, "organo.zip");
        if (!File.Exists(zip)) ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Optimal, includeBaseDirectory: true);
        return zip;
    }

    private OrganImporter Importer(Func<FolderQuestion, string?>? choose) =>
        new(Cache, null) { Destination = A, Libraries = [A, B], ChooseFolder = choose };

    private static string[] Packages(string folder) => Directory.GetFiles(folder, "*" + WholeOrganPack.Extension);

    [Fact]
    public async Task ANewOrgan_GoesToTheFolderChosen_AndNothingElseIsLeftThere()
    {
        var asked = new List<FolderQuestion>();
        var result = await Importer(q => { asked.Add(q); return B; }).ImportAsync([Zip()], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        var question = Assert.Single(asked);
        Assert.Null(question.Current);
        Assert.True(question.NeededBytes > 0, "a zip tells how big its samples are");
        Assert.Equal(B, Path.GetDirectoryName(result.Package));
        Assert.Equal([result.Package!], Directory.GetFiles(B));
        Assert.Empty(Packages(A));
    }

    [Fact]
    public async Task Cancelled_MakesNothing()
    {
        var result = await Importer(_ => null).ImportAsync([Zip()], null, null, CancellationToken.None);

        Assert.Equal(ImportOutcome.Failed, result.Outcome);
        Assert.Empty(Directory.GetFiles(A));
        Assert.Empty(Directory.GetFiles(B));
    }

    [Fact]
    public async Task AnOrganImportedAgainIntoAnotherFolder_IsMovedThere()
    {
        var first = await Importer(_ => A).ImportAsync([Zip()], null, null, CancellationToken.None);
        Assert.Equal(A, Path.GetDirectoryName(first.Package));

        FolderQuestion? asked = null;
        var again = await Importer(q => { asked = q; return B; }).ImportAsync([Zip()], null, null, CancellationToken.None);

        Assert.True(again.Outcome == ImportOutcome.Done, again.Message);
        Assert.Equal(A, asked!.Current);
        Assert.Equal(B, Path.GetDirectoryName(again.Package));
        Assert.Empty(Packages(A));
        Assert.Single(Packages(B));
    }

    [Fact]
    public async Task AnOrganImportedAgainIntoItsFolder_TakesThePlaceOfItsPackage()
    {
        var first = await Importer(_ => B).ImportAsync([Zip()], null, null, CancellationToken.None);
        var again = await Importer(q => q.Current).ImportAsync([Zip()], null, null, CancellationToken.None);

        Assert.True(again.Outcome == ImportOutcome.Done, again.Message);
        Assert.Equal(first.Package, again.Package);
        Assert.Single(Packages(B));
        Assert.Empty(Packages(A));
    }

    [Fact]
    public async Task AnImportThatGoesOn_StaysWhereItBegan_WithoutAsking()
    {
        string folder = OrganImportTests.MakeOrgan(Path.Combine(_dir, "src"));
        string part1 = Path.Combine(_dir, "parte1.zip"), part2 = Path.Combine(_dir, "parte2.zip");
        string[] wavs = Directory.GetFiles(Path.Combine(folder, "Pipes"));
        using (var z = ZipFile.Open(part1, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Path.Combine(folder, "T.organ"), "Foo/T.organ");
            foreach (string w in wavs.Take(2)) z.CreateEntryFromFile(w, "Foo/Pipes/" + Path.GetFileName(w));
        }
        using (var z = ZipFile.Open(part2, ZipArchiveMode.Create))
            foreach (string w in wavs.Skip(2)) z.CreateEntryFromFile(w, "Foo/Pipes/" + Path.GetFileName(w));

        var half = await Importer(_ => B).ImportAsync([part1], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Incomplete, half.Outcome);

        int asked = 0;
        var whole = await Importer(_ => { asked++; return A; }).ImportAsync([part2], null, null, CancellationToken.None);

        Assert.True(whole.Outcome == ImportOutcome.Done, whole.Message);
        Assert.Equal(0, asked);
        Assert.Equal(B, Path.GetDirectoryName(whole.Package));
        Assert.Empty(Directory.GetFiles(A));
    }

    [Fact]
    public async Task FindIn_FindsThePackageInAnyFolder_ElseMakesItInTheFirst()
    {
        var made = await Importer(_ => B).ImportAsync([Zip()], null, null, CancellationToken.None);
        string organ = Path.Combine(_dir, "src", "Foo", "T.organ");
        // A package made after a load is named after the .organ file
        string afterLoad = Path.Combine(B, "T" + WholeOrganPack.Extension);
        File.Move(made.Package!, afterLoad);

        using (var found = WholeOrganPack.FindIn([A, B], organ, "Organo di prova", out string path))
        {
            Assert.NotNull(found);
            Assert.Equal(afterLoad, path);
        }
        using var none = WholeOrganPack.FindIn([A, Cache], organ, "Organo di prova", out string where);
        Assert.Null(none);
        Assert.Equal(A, Path.GetDirectoryName(where));
    }
}
