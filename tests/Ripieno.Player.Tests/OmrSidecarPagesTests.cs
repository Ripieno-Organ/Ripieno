using System.Text;
using Ripieno.Player.Engine.Score.Omr;

namespace Ripieno.Player.Tests;

/// <summary>
/// A score read from several scanned pages keeps every page beside it (11 Nov 2026): the editor leafs through them and opens the
/// page a touched bar is printed on.
/// </summary>
public class OmrSidecarPagesTests
{
    private static string Folder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "RipienoSidecarTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Picture(string dir, string name, string content)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void FirstPageKeepsTheOldNameTheNextOnesAreNumbered()
    {
        string music = Path.Combine("C:\\canti", "Nunc dimittis.mxl");
        Assert.Equal(OmrSidecar.ScanFor(music), OmrSidecar.ScanFor(music, 1));
        Assert.Equal(Path.Combine("C:\\canti", "Nunc dimittis.scansione-2.png"), OmrSidecar.ScanFor(music, 2));
        // A second piece of the same reading («nome.2.mxl») never meets the pages of the first
        Assert.NotEqual(OmrSidecar.ScanFor(music, 2), OmrSidecar.ScanFor(Path.Combine("C:\\canti", "Nunc dimittis.2.mxl")));
    }

    [Fact]
    public void SavedPagesAreFoundInOrderAndOldExtraPagesGo()
    {
        string dir = Folder();
        string music = Path.Combine(dir, "canto.mxl");
        var three = new[] { Picture(dir, "a.png", "1"), Picture(dir, "b.png", "2"), Picture(dir, "c.png", "3") };
        OmrSidecar.SaveScans(music, three);
        var found = OmrSidecar.FindScans(music);
        Assert.Equal(3, found.Count);
        Assert.Equal(["1", "2", "3"], found.Select(File.ReadAllText));
        Assert.Equal(OmrSidecar.FindScan(music), found[0]);

        // Read again from one page: the two pages of before are not left behind
        OmrSidecar.SaveScans(music, [three[2]]);
        Assert.Equal(["3"], OmrSidecar.FindScans(music).Select(File.ReadAllText));
        // No pages: nothing beside it
        OmrSidecar.SaveScans(music, []);
        Assert.Null(OmrSidecar.FindScan(music));
    }

    [Fact]
    public void SidecarsCarryEveryPageWithTheDoubtsAndTheTitle()
    {
        string dir = Folder();
        string music = Path.Combine(dir, "canto.mxl"), package = Path.Combine(dir, "Canto bello.cantoRipieno");
        OmrSidecar.SaveScans(music, [Picture(dir, "a.png", "1"), Picture(dir, "b.png", "2")]);
        File.WriteAllText(OmrSidecar.TitleFor(music), "Canto bello");
        // Since 3 Dec 2026 they go INSIDE the package, which keeps them through its later saves
        Ripieno.Player.Engine.Liturgy.CantoPackage.Save(package, [1], ".mid", new Ripieno.Player.Engine.Liturgy.Canto { Round = [] });
        OmrSidecar.CopyInto(music, package);
        Ripieno.Player.Engine.Liturgy.CantoPackage.SaveCanto(package, new Ripieno.Player.Engine.Liturgy.Canto { Round = ["Strofa"] });
        Assert.Equal(["1", "2"], OmrSidecar.FindScans(package).Select(File.ReadAllText));
        Assert.Equal("Canto bello", OmrSidecar.LoadTitle(package));
        Assert.False(File.Exists(OmrSidecar.ScanFor(package, 2)));
    }

    private static byte[] Score(params bool[] newPage)
    {
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"/><score-part id=\"P2\"/></part-list>");
        foreach (string part in new[] { "P1", "P2" })
        {
            xml.Append($"<part id=\"{part}\">");
            for (int i = 0; i < newPage.Length; i++)
                xml.Append($"<measure number=\"{i + 1}\">").Append(newPage[i] ? "<print new-page=\"yes\"/>" : i > 0 ? "<print new-system=\"yes\"/>" : "").Append("</measure>");
            xml.Append("</part>");
        }
        return Encoding.UTF8.GetBytes(xml.Append("</score-partwise>").ToString());
    }

    [Fact]
    public void PagesBeginWhereAudiverisTurnedThePage()
    {
        // Bars 1-4 on the first page, 5-7 on the second, 8 on the third; a new system is not a new page
        var starts = OmrSidecar.PageStartBars(Score(false, false, false, false, true, false, false, true));
        Assert.Equal([1, 5, 8], starts);
        Assert.Equal(1, OmrSidecar.PageOfBar(starts, 1));
        Assert.Equal(1, OmrSidecar.PageOfBar(starts, 4));
        Assert.Equal(2, OmrSidecar.PageOfBar(starts, 5));
        Assert.Equal(2, OmrSidecar.PageOfBar(starts, 7));
        Assert.Equal(3, OmrSidecar.PageOfBar(starts, 8));
        Assert.Equal([1], OmrSidecar.PageStartBars(Score(false, false)));
    }
}
