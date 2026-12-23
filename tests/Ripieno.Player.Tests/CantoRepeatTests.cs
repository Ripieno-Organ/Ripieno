using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Tests;

/// <summary>A refrain between repeat barlines is played twice by a canto (14 Nov 2026, «Te lodiamo, Trinità»).</summary>
public class CantoRepeatTests
{
    private static string Measure(int n, string step, string? barline = null) =>
        $"<measure number=\"{n}\">" + (n == 1 ? "<attributes><divisions>1</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>" : "")
        + (barline == "forward" ? "<barline location=\"left\"><bar-style>heavy-light</bar-style><repeat direction=\"forward\"/></barline>" : "")
        + $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><type>half</type></note>"
        + (barline == "backward" ? "<barline location=\"right\"><bar-style>light-heavy</bar-style><repeat direction=\"backward\"/></barline>" : "")
        + "</measure>";

    [Fact]
    public void ARepeatedRefrainIsPlayedTwiceAndTheBarsStayAsWritten()
    {
        string xml = "<?xml version=\"1.0\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">"
            + Measure(1, "C") + Measure(2, "D") + Measure(3, "E", "forward") + Measure(4, "F", "backward") + "</part></score-partwise>";
        string file = Path.Combine(Path.GetTempPath(), $"repeat-{Guid.NewGuid():N}.musicxml");
        File.WriteAllText(file, xml);
        try
        {
            var song = MusicXmlSong.LoadAny(file);
            Assert.Single(song.Repeats);
            Assert.Equal(4, new BarMap(song).Count);   // the bars as written
            var canto = new Canto
            {
                Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 },
                            new CantoSection { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 3, ToBar = 4 }],
                Round = ["Strofa", "Ritornello"],
            };
            var played = CantoRender.Render(song, canto, 1).Song;
            var pitches = played.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).Select(e => e.Data1).ToList();
            Assert.Equal([60, 62, 64, 65, 64, 65], pitches);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TheSecondTimeLeavesOutTheFirstEnding()
    {
        // |: C D | 1. E :| 2. F |  ->  C D E  C D F
        string Ending(string number, string type, string step, bool back) =>
            $"<measure number=\"0\"><barline location=\"left\"><ending number=\"{number}\" type=\"start\"/></barline>"
            + $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><type>half</type></note>"
            + "<barline location=\"right\">" + (back ? "<bar-style>light-heavy</bar-style>" : "") + $"<ending number=\"{number}\" type=\"{type}\"/>"
            + (back ? "<repeat direction=\"backward\"/>" : "") + "</barline></measure>";
        string xml = "<?xml version=\"1.0\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">"
            + Measure(1, "C", "forward") + Measure(2, "D") + Ending("1", "stop", "E", true) + Ending("2", "discontinue", "F", false) + "</part></score-partwise>";
        string file = Path.Combine(Path.GetTempPath(), $"ending-{Guid.NewGuid():N}.musicxml");
        File.WriteAllText(file, xml);
        try
        {
            var song = MusicXmlSong.LoadAny(file);
            Assert.Single(song.FirstEndings);
            var canto = new Canto { Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 4 }], Round = ["Strofa"] };
            var played = CantoRender.Render(song, canto, 1).Song;
            var pitches = played.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).Select(e => e.Data1).ToList();
            Assert.Equal([60, 62, 64, 60, 62, 65], pitches);
        }
        finally { File.Delete(file); }
    }
}
