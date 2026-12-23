using Xunit;

namespace Ripieno.Core.Tests;

public class ScoreWriterLyricsTests
{
    [Fact]
    public void Elision_survives_the_score_editor()
    {
        // 3 Dec 2026, user: «mi‿ap» typed in the canto came back «miap» after the Score Editor
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise version=\"4.0\"><part-list><score-part id=\"P1\"><part-name>Soprano</part-name></score-part></part-list>"
            + "<part id=\"P1\"><measure number=\"1\"><attributes><divisions>1</divisions><time><beats>2</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>"
            + "<note><pitch><step>E</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type><lyric number=\"1\"><syllabic>single</syllabic><text>mi</text><elision>‿</elision><syllabic>begin</syllabic><text>ap</text></lyric></note>"
            + "<note><pitch><step>F</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type><lyric number=\"1\"><syllabic>end</syllabic><text>pre</text></lyric></note>"
            + "</measure></part></score-partwise>";
        string dir = Path.Combine(Path.GetTempPath(), "RipienoElision-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string a = Path.Combine(dir, "a.musicxml"), b = Path.Combine(dir, "b.musicxml");
            File.WriteAllText(a, xml);
            var sc = Ripieno.ScoreWriter.IO.MusicXmlReader.Load(a);
            Assert.Equal("mi‿ap-", sc.Measures[0].Staves[0].V1[0].LyricAt(0));
            Ripieno.ScoreWriter.IO.MusicXmlWriter.Save(sc, b);
            Assert.Equal("mi‿ap-", Ripieno.ScoreWriter.IO.MusicXmlReader.Load(b).Measures[0].Staves[0].V1[0].LyricAt(0));
            Assert.Contains("<elision>", File.ReadAllText(b));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Double_bar_at_the_start_of_a_bar_is_kept()
    {
        // 3 Dec 2026, user: the start of a stanza on the first bar of a line, marked with a double bar line before it
        var sc = Ripieno.ScoreWriter.Model.Score.Create(0, "t", "", 0, new Ripieno.ScoreWriter.Model.TimeSig(), 4);
        sc.Measures[2].DoubleBefore = true;
        string file = Path.Combine(Path.GetTempPath(), "RipienoDoppia-" + Guid.NewGuid().ToString("N") + ".musicxml");
        try
        {
            Ripieno.ScoreWriter.IO.MusicXmlWriter.Save(sc, file);
            var back = Ripieno.ScoreWriter.IO.MusicXmlReader.Load(file);
            Assert.Equal([false, false, true, false], back.Measures.Select(m => m.DoubleBefore).ToArray());
        }
        finally { File.Delete(file); }
    }
}