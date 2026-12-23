using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

/// <summary>The canto's music written to a work folder for the «Editor partiture» and put back: the file's name and title, the canto kept.</summary>
public sealed class ScoreWorkFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RipienoWorkFileTest-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static void Touch(string path, DateTime utc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, utc);
    }

    [Fact]
    public void Export_EmptiesTheFolderAndNamesTheFileAfterTheTitle()
    {
        string folder = Path.Combine(_root, "work");
        Touch(Path.Combine(folder, "vecchio.mscz"), DateTime.UtcNow);
        string file = ScoreWorkFile.Export(folder, "Santo: «Schubert»?", [1, 2, 3], ".MXL");
        Assert.Equal("Santo  «Schubert».mxl", Path.GetFileName(file));
        Assert.Equal([file], Directory.GetFiles(folder));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
    }

    [Theory]
    [InlineData("<work><work-title>14 e 15</work-title></work>", "Veni, veni")]
    [InlineData("<movement-title>14 e 15</movement-title>", "Veni, veni")]
    [InlineData("<credit page=\"1\"><credit-type>title</credit-type><credit-words>14 e 15</credit-words></credit>", "Veni, veni")]
    [InlineData("", "Veni, veni")]
    [InlineData("<work><work-title>Veni, veni?</work-title></work>", "Veni, veni?")]   // the same words: kept as written
    public void Export_TheScoreIsTitledAsTheCanto(string head, string expected)
    {
        byte[] music = System.Text.Encoding.UTF8.GetBytes($"<score-partwise version=\"4.0\">{head}<part-list/></score-partwise>");
        string file = ScoreWorkFile.Export(Path.Combine(_root, "work"), "Veni, veni", music, ".musicxml");
        var root = System.Xml.Linq.XDocument.Load(file).Root!;
        Assert.Equal(expected, root.Element("work")!.Element("work-title")!.Value);
        Assert.DoesNotContain("14 e 15", root.ToString());
    }

    [Fact]
    public void ReplaceMusic_WithNewKind_KeepsTheCanto()
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, "Canto" + CantoPackage.Extension);
        var canto = new Canto { Round = [], Speed = 0.9 };
        canto.Sections.Add(new CantoSection { Name = "Strofa", FromBar = 1, ToBar = 4 });
        CantoPackage.Save(path, [7, 7], ".mid", canto);
        string before = canto.ToJson();
        StanzaWords.SaveMusic(path, [8, 8, 8], ".mxl");
        var (bytes, ext) = CantoPackage.Music(path);
        Assert.Equal(".mxl", ext);
        Assert.Equal([8, 8, 8], bytes);
        Assert.Equal(before, CantoPackage.LoadCanto(path)!.ToJson());
    }
}
