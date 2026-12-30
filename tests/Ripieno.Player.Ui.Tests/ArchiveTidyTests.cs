using System.IO;
using Ripieno.Core.Io;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// «Sistema l'archivio» (19 Dec 2026): the cantos of the moment folders get their moments and season as tags and move to
/// the archive's one folder; names stay unique, so doubles are left and told; the dry run changes nothing.
/// </summary>
public sealed class ArchiveTidyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RipienoArchiveTidy-" + Guid.NewGuid().ToString("N"));

    public ArchiveTidyTests()
    {
        foreach (string folder in new[] { @"Ingresso\Natale", "Comunione", "Mariani", "Offertorio", "Musica", "_Cestino" })
            Directory.CreateDirectory(Path.Combine(_root, OrganPath.Local(folder)));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Package(string folder, string name, Action<Canto>? set = null)
    {
        var canto = new Canto { Round = [] };
        set?.Invoke(canto);
        string path = Path.Combine(_root, OrganPath.Local(folder), name + CantoPackage.Extension);
        CantoPackage.Save(path, [1, 2, 3], ".mid", canto);
        return path;
    }

    [Fact]
    public void TheDryRunSaysEverythingAndTouchesNothingThenTheCantosMoveWithTheirTags()
    {
        string adeste = Package(@"Ingresso\Natale", "Adeste fideles");
        File.WriteAllText(Path.Combine(_root, "Ingresso", "Natale", "Adeste fideles.pdf"), "stampa");
        string mira = Package("Mariani", "Mira il tuo popolo", c => c.AlsoFor = ["Comunione"]);
        string gloriaA = Package("Comunione", "Gloria");
        string gloriaB = Package("Offertorio", "Gloria");
        string taken = Package("Comunione", "Già in cima");
        Package("", "Già in cima");
        string broken = Path.Combine(_root, "Comunione", "Rotto" + CantoPackage.Extension);
        File.WriteAllText(broken, "non è uno zip");
        string loose = Path.Combine(_root, "Comunione", "Da sistemare.mxl");
        File.WriteAllText(loose, "");
        string bach = Package("Musica", "Bach BWV 565", c => c.MusicOnly = true);
        string organNatale = Package(@"Ingresso\Natale", "Pastorale", c => c.MusicOnly = true);
        string binned = Package("_Cestino", "Buttato");

        var plan = ArchiveTidy.Plan(_root);
        Assert.Equal([adeste, organNatale, mira, bach], plan.Moves.Select(m => m.Package));
        Assert.Equal(["Ingresso"], plan.Moves[0].Moments);
        Assert.Equal("Natale", plan.Moves[0].Season);
        Assert.Equal(["Ingresso"], plan.Moves[1].Moments);
        Assert.Null(plan.Moves[1].Season);                                                  // an organ piece has no season
        Assert.Equal(["Canto mariano", "Comunione"], plan.Moves[2].Moments);
        Assert.Null(plan.Moves[2].Season);
        Assert.Empty(plan.Moves[3].Moments);                                                // «Musica» is no moment: moved, with none
        Assert.Equal(new[] { gloriaA, taken, gloriaB }.Order(), plan.Clashes.Order());
        Assert.Equal([broken], plan.Unread);
        Assert.Equal([loose], plan.Loose);
        Assert.True(File.Exists(adeste));                                                   // the dry run moved nothing
        Assert.Contains("Nomi doppi", ArchiveTidy.Describe(plan));

        var outcome = ArchiveTidy.Apply(plan);
        Assert.Equal(4, outcome.Moved);
        Assert.Empty(outcome.Failed);
        Assert.Equal([Path.Combine(_root, "Ingresso"), Path.Combine(_root, "Mariani"), Path.Combine(_root, "Musica")], outcome.FoldersRemoved);
        Assert.True(File.Exists(Path.Combine(_root, "Adeste fideles.pdf")));               // the files that go with it
        Assert.True(File.Exists(gloriaA) && File.Exists(gloriaB) && File.Exists(broken) && File.Exists(loose) && File.Exists(binned));
        Assert.True(File.Exists(Path.Combine(_root, Path.GetFileName(bach))));

        var settings = new PlayerSettings { SongsFolder = _root };
        string moved = Path.Combine(_root, "Mira il tuo popolo" + CantoPackage.Extension);
        Assert.Equal(["Canto mariano", "Comunione"], CantoLibrary.MomentsOf(settings, moved));
        Assert.Empty(CantoPackage.TagsOf(moved).AlsoFor);
        Assert.Equal("Natale", CantoLibrary.SeasonOf(settings, Path.Combine(_root, "Adeste fideles" + CantoPackage.Extension)));
        // The Liturgia finds them where they are now, each under its moments
        Assert.Equal(["Adeste fideles", "Pastorale"], CantoLibrary.For(settings, "Ingresso").Select(c => c.Title).Order());
        Assert.Contains("Mira il tuo popolo", CantoLibrary.For(settings, "Comunione").Select(c => c.Title));

        // Run again: nothing left to move but the doubles, still told
        var again = ArchiveTidy.Plan(_root);
        Assert.Empty(again.Moves);
        Assert.Equal(3, again.Clashes.Count);
    }
}
