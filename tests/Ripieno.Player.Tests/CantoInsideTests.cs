using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Score.Omr;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>
/// Everything of a canto lives inside its .cantoRipieno (3 Dec 2026, user: «meglio che i file di un canto siano dentro il
/// canto»): the loose pages, doubts and title beside it are taken in, survive every later save, and are read from inside.
/// </summary>
public class CantoInsideTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RipienoCantoInside-" + Guid.NewGuid().ToString("N"));

    public CantoInsideTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void LooseFilesGoInsideAndStayThroughSaves()
    {
        string package = Path.Combine(_dir, "1" + CantoPackage.Extension);
        CantoPackage.Save(package, [1, 2, 3], ".mid", new Canto { Round = [] });
        File.WriteAllBytes(Path.Combine(_dir, "1.scansione.png"), [10, 11]);
        File.WriteAllBytes(Path.Combine(_dir, "1.scansione-2.png"), [20, 21]);
        File.WriteAllBytes(Path.Combine(_dir, "1.scansione-3.png"), [30, 31]);
        File.WriteAllText(Path.Combine(_dir, "1.scansione.txt"), "4 7\nBattuta 4, troppo lunga\nBattuta 7, corta\n");
        File.WriteAllText(Path.Combine(_dir, "1.titolo.txt"), "Al tuo santo altar");

        OmrSidecar.Absorb(package);

        Assert.Equal(["1.cantoRipieno"], Directory.GetFiles(_dir).Select(f => Path.GetFileName(f)!).ToArray());
        CantoPackage.SaveCanto(package, new Canto { Round = ["Strofa"] });   // a later save keeps them
        CantoPackage.ReplaceMusic(package, [4, 5, 6]);
        var pages = OmrSidecar.FindScans(package);
        Assert.Equal(3, pages.Count);
        Assert.Equal(new byte[] { 30, 31 }, File.ReadAllBytes(pages[2]));
        Assert.DoesNotContain(pages, p => p.StartsWith(_dir, StringComparison.OrdinalIgnoreCase));   // drawn out to the work folder
        Assert.Equal("Al tuo santo altar", OmrSidecar.LoadTitle(package));
        var (bars, doubts) = OmrSidecar.LoadDoubts(package);
        Assert.Equal([4, 7], bars);
        Assert.Equal(2, doubts.Count);

        OmrSidecar.SaveAccepted(package, [7]);
        Assert.Equal([4], OmrSidecar.LoadDoubts(package).Bars);
        Assert.Equal(new byte[] { 4, 5, 6 }, CantoPackage.Music(package).Bytes);
        Assert.Single(Directory.GetFiles(_dir));
    }
}
