using System.Text;
using Ripieno.Player.Engine.Score;
using Xunit;

namespace Ripieno.Player.Tests;

public sealed class MusicXmlEditTests
{
    // One part, key of G (one sharp), a bar of four quarters: C4 + E4 chord, a rest, F4 with a syllable, A4 tied
    private const string Xml = """
        <?xml version="1.0"?>
        <score-partwise version="3.1"><part-list><score-part id="P1"><part-name>Solo</part-name></score-part></part-list>
        <part id="P1"><measure number="1">
        <attributes><divisions>1</divisions><key><fifths>1</fifths></key><time><beats>4</beats><beat-type>4</beat-type></time></attributes>
        <note><pitch><step>C</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type></note>
        <note><chord/><pitch><step>E</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type></note>
        <note><rest/><duration>1</duration><voice>1</voice><type>quarter</type></note>
        <note><pitch><step>F</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type><lyric number="1"><syllabic>single</syllabic><text>Be</text></lyric></note>
        <note><pitch><step>A</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type></note>
        </measure></part></score-partwise>
        """;

    private static byte[] Music => Encoding.UTF8.GetBytes(Xml);

    // The organ part comes second in the file, the voice first: the voice stays on top of the organ in the score
    [Fact]
    public void SungLine_IsDrawnAboveTheOrgan()
    {
        const string xml = """
            <?xml version="1.0"?>
            <score-partwise version="3.1"><part-list><score-part id="P1"><part-name>Solo</part-name></score-part><score-part id="P2"><part-name>Organo</part-name></score-part></part-list>
            <part id="P1"><measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>
            <note><pitch><step>E</step><octave>5</octave></pitch><duration>4</duration><type>whole</type><lyric number="1"><syllabic>single</syllabic><text>San</text></lyric></note></measure></part>
            <part id="P2"><measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>
            <note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration><type>whole</type></note></measure></part></score-partwise>
            """;
        var song = Ripieno.Player.Engine.Midi.MusicXmlSong.Read(Encoding.UTF8.GetBytes(xml));
        var score = Ripieno.Player.Engine.Score.MidiScore.Build(song, (track, _) => track == 1 ? 0 : -1, ["Organo"], pedalManual: null);
        Assert.Equal("Solo", score.Parts[0].Name);
        Assert.Equal(0, score.Lyrics.Single().Part);
    }

    // «_» in the Editor partiture writes <extend type="start"/>: the Canti page must know the syllable is held to draw its line
    // (20 Dec 2026, user: «discendi», the line seen in the Editor, not in Ripieno)
    [Fact]
    public void HeldSyllable_ReachesTheScore()
    {
        static string Note(string step, string lyric = "") =>
            $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice><type>quarter</type>{lyric}</note>";
        string xml = "<?xml version=\"1.0\"?><score-partwise version=\"3.1\"><part-list><score-part id=\"P1\"><part-name>Solo</part-name></score-part></part-list>"
            + "<part id=\"P1\"><measure number=\"1\"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>"
            + Note("C", "<lyric number=\"1\"><syllabic>single</syllabic><text>di</text><extend type=\"start\"/></lyric>")
            + Note("D") + Note("E")
            + Note("F", "<lyric number=\"1\"><syllabic>begin</syllabic><text>scen</text></lyric>")
            + "</measure></part></score-partwise>";
        var song = Ripieno.Player.Engine.Midi.MusicXmlSong.Read(Encoding.UTF8.GetBytes(xml));
        var score = Ripieno.Player.Engine.Score.MidiScore.Build(song, (_, _) => -1, ["Solo"], pedalManual: null);
        Assert.Equal(new[] { ("di", true), ("scen", false) }, score.Lyrics.Select(l => (l.Text, l.Held)));
    }

    // An organ canto written by hand carries its words on the left-hand staff: that staff stays with the right hand
    // (one organ part), it is not lifted above the organ as a sung line
    [Fact]
    public void WordsOnTheOrgansLowerStaff_StayInTheOrganPart()
    {
        const string xml = """
            <?xml version="1.0"?>
            <score-partwise version="3.1"><part-list><score-part id="P1"><part-name>Organo</part-name></score-part></part-list>
            <part id="P1"><measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><staves>2</staves>
            <clef number="1"><sign>G</sign><line>2</line></clef><clef number="2"><sign>F</sign><line>4</line></clef></attributes>
            <note><pitch><step>E</step><octave>5</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type><staff>1</staff></note>
            <backup><duration>4</duration></backup>
            <note><pitch><step>C</step><octave>3</octave></pitch><duration>4</duration><voice>2</voice><type>whole</type><staff>2</staff><lyric number="1"><syllabic>single</syllabic><text>San</text></lyric></note>
            </measure></part></score-partwise>
            """;
        var song = Ripieno.Player.Engine.Midi.MusicXmlSong.Read(Encoding.UTF8.GetBytes(xml));
        var score = Ripieno.Player.Engine.Score.MidiScore.Build(song, (_, _) => -1, ["Organo"], pedalManual: null);
        Assert.Single(score.Parts);
        Assert.Equal(0, score.Lyrics.Single().Part);
    }

    // The editor finds the note a touch on the score means by the time it sounds: the tick must be the one the song reader gives
    [Fact]
    public void Notes_TickMatchesTheSongMadeFromTheSameFile()
    {
        const string xml = """
            <?xml version="1.0"?>
            <score-partwise version="3.1"><part-list><score-part id="P1"><part-name>Solo</part-name></score-part></part-list>
            <part id="P1">
            <measure number="1"><attributes><divisions>2</divisions><time><beats>3</beats><beat-type>4</beat-type></time></attributes>
            <note><pitch><step>C</step><octave>4</octave></pitch><duration>2</duration></note>
            <note><pitch><step>E</step><octave>4</octave></pitch><duration>1</duration></note>
            <note><pitch><step>G</step><octave>4</octave></pitch><duration>3</duration></note></measure>
            <measure number="2"><note><rest/><duration>2</duration></note>
            <note><pitch><step>A</step><octave>4</octave></pitch><duration>4</duration></note></measure>
            </part></score-partwise>
            """;
        var bytes = Encoding.UTF8.GetBytes(xml);
        var fromSong = Ripieno.Player.Engine.Midi.MusicXmlSong.Read(bytes).Events
            .Where(e => e.Kind == Ripieno.Player.Engine.Midi.MidiSongEventKind.NoteOn).Select(e => (e.Tick, e.Data1)).ToList();
        var fromEdit = MusicXmlEdit.Notes(bytes).Where(n => !n.Rest).Select(n => (n.Tick, n.Midi)).ToList();
        Assert.Equal(fromSong, fromEdit);
        Assert.Equal(1440 + 480, fromEdit[^1].Tick);   // bar 2 starts after three quarters; the rest takes one quarter
    }

    // ---- PutNote: a note written into a voice takes the place of what was there

    [Fact]
    public void PutNote_OnARest_GivesThatRestAPitchAndFollowsTheKeySignature()
    {
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.PutNote(Music, 0, 1, 1, 480, 480, "F", 4));   // the rest on beat 2, in G major: F is F sharp
        Assert.Equal([60, 64, 66, 65, 69], edited.Select(n => n.Midi));
        Assert.Equal([0, 0, 480, 960, 1440], edited.Select(n => n.Tick));
    }

    [Fact]
    public void PutNote_ShorterThanTheNoteThere_LeavesARestForTheRest()
    {
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.PutNote(Music, 0, 1, 1, 960, 240, "G", 4));   // an eighth on the quarter F4: a rest of an eighth follows
        Assert.Equal([60, 64, -1, 67, -1, 69], edited.Select(n => n.Midi));
        Assert.Equal([0, 0, 480, 960, 1200, 1440], edited.Select(n => n.Tick));
        Assert.Equal("", edited[3].Lyric);                                                          // the word of the replaced note went with it
        Assert.Equal(edited.Count, MusicXmlEdit.Notes(MusicXmlEdit.PutNote(Music, 0, 1, 1, 960, 240, "G", 4)).Count);
        var song = Ripieno.Player.Engine.Midi.MusicXmlSong.Read(MusicXmlEdit.PutNote(Music, 0, 1, 1, 960, 240, "G", 4));
        Assert.Contains(song.Events, e => e.Kind == Ripieno.Player.Engine.Midi.MidiSongEventKind.NoteOn && e.Data1 == 67 && e.Tick == 960);
    }

    [Fact]
    public void PutNote_LongerThanTheNoteThere_CoversTheNextOnes()
    {
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.PutNote(Music, 0, 1, 1, 480, 960, "D", 5));   // a half note over the rest and F4
        Assert.Equal([60, 64, 74, 69], edited.Select(n => n.Midi));
        Assert.Equal([0, 0, 480, 1440], edited.Select(n => n.Tick));
        Assert.All(edited, n => Assert.Equal("", n.Lyric));
    }

    [Fact]
    public void PutNote_InTheMiddleOfALongNote_ShortensIt()
    {
        const string xml = """
            <?xml version="1.0"?>
            <score-partwise version="3.1"><part-list><score-part id="P1"><part-name>Solo</part-name></score-part></part-list>
            <part id="P1"><measure number="1"><attributes><divisions>2</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>
            <note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration><voice>1</voice><type>half</type></note>
            <note><pitch><step>E</step><octave>4</octave></pitch><duration>4</duration><voice>1</voice><type>half</type></note>
            </measure></part></score-partwise>
            """;
        var bytes = Encoding.UTF8.GetBytes(xml);
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.PutNote(bytes, 0, 1, 1, 480, 480, "G", 4));
        Assert.Equal([60, 67, 64], edited.Select(n => n.Midi));
        Assert.Equal([0, 480, 960], edited.Select(n => n.Tick));
        Assert.Equal([480, 480, 960], edited.Select(n => n.Duration * 60));   // divisions went from 2 to 8: 60 ticks a unit
    }

    [Fact]
    public void PutNote_OutsideTheBarOrWithNoVoice_ChangesNothing()
    {
        Assert.Equal(Music, MusicXmlEdit.PutNote(Music, 0, 1, 1, 1440, 960, "C", 4));   // runs past the bar line
        Assert.Equal(Music, MusicXmlEdit.PutNote(Music, 0, 1, 1, 1920, 480, "C", 4));   // after the last bar
        Assert.Equal(Music, MusicXmlEdit.PutNote(Music, 0, 2, 1, 0, 480, "C", 4));      // a staff with nothing
        Assert.Equal(Music, MusicXmlEdit.PutNote(Music, 0, 1, 1, 0, 480, "H", 4));      // not a note name
    }

    [Fact]
    public void Notes_HavePositionPitchAndWords()
    {
        var notes = MusicXmlEdit.Notes(Music);
        Assert.Equal(5, notes.Count);
        Assert.Equal([60, 64, -1, 65, 69], notes.Select(n => n.Midi));
        Assert.Equal([0, 0, 1, 2, 3], notes.Select(n => n.Onset));   // the chord note starts with its first note
        Assert.True(notes[2].Rest);
        Assert.Equal("Be", notes[3].Lyric);
    }

    [Fact]
    public void Shift_MovesAnOctaveAndSpellsSharpsInSharpKeys()
    {
        var up = MusicXmlEdit.Notes(MusicXmlEdit.Shift(Music, 3, 1));   // F4 + 1 = F#4 in G major
        Assert.Equal(66, up[3].Midi);
        string xml = Encoding.UTF8.GetString(MusicXmlEdit.Shift(Music, 3, 1));
        Assert.Contains("<alter>1</alter>", xml);
        Assert.Equal(72 + 0, MusicXmlEdit.Notes(MusicXmlEdit.Shift(Music, 3, 7))[3].Midi);   // F4 + 7 = C5
    }

    [Fact]
    public void SetPitch_TurnsARestIntoANoteOfTheSameLength()
    {
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.SetPitch(Music, 2, 67));
        Assert.False(edited[2].Rest);
        Assert.Equal(67, edited[2].Midi);
        Assert.Equal(1, edited[2].Duration);
        Assert.Equal(5, edited.Count);
    }

    [Fact]
    public void ToRest_KeepsTheBarWholeAndTakesTheWordsOut()
    {
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.ToRest(Music, 3));
        Assert.True(edited[3].Rest);
        Assert.Equal("", edited[3].Lyric);
        Assert.Equal(1, edited[3].Duration);
        Assert.Equal(5, edited.Count);
    }

    [Fact]
    public void ToRest_OfAChordNote_RemovesItAndTheChordGoesOn()
    {
        var edited = MusicXmlEdit.Notes(MusicXmlEdit.ToRest(Music, 1));
        Assert.Equal(4, edited.Count);
        Assert.Equal([60, -1, 65, 69], edited.Select(n => n.Midi));
        // The first note of a chord taken out: the second one now begins it
        var first = MusicXmlEdit.Notes(MusicXmlEdit.ToRest(Music, 0));
        Assert.Equal([64, -1, 65, 69], first.Select(n => n.Midi));
        Assert.Equal(0, first[0].Onset);
    }
}
