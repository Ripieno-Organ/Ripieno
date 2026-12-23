using System.Text;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Tests;

/// <summary>MusicXML scores (typed in, exported or recognised from a PDF) play like MIDI files, words included.</summary>
public class MusicXmlSongTests
{
    private static byte[] Xml(string body) => Encoding.UTF8.GetBytes(
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>Organo</part-name></score-part></part-list>"
        + "<part id=\"P1\">" + body + "</part></score-partwise>");

    // 13 Nov 2026, user («Dell'aurora tu sorgi», bar 6-7: «non lega ma slega»): a tie started and never closed still holds
    // into the same note right after it; a repeated note without a tie is struck again
    [Fact]
    public void A_tie_without_its_stop_still_holds()
    {
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>2</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>"
            + "<note><pitch><step>E</step><alter>-1</alter><octave>4</octave></pitch><duration>2</duration><tie type=\"start\"/><voice>1</voice></note>"
            + "<note><pitch><step>E</step><alter>-1</alter><octave>4</octave></pitch><duration>1</duration><voice>1</voice></note>"
            + "<note><pitch><step>E</step><alter>-1</alter><octave>4</octave></pitch><duration>1</duration><voice>1</voice></note></measure>"));
        var on = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).Select(e => e.Tick).ToList();
        Assert.Equal(2, on.Count);   // the tied quarter + eighth once, the last eighth again
    }

    [Fact]
    public void NotesTiesChordsAndTempo()
    {
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>2</divisions><time><beats>3</beats><beat-type>4</beat-type></time><key><fifths>1</fifths></key></attributes>"
            + "<direction><sound tempo=\"120\"/></direction>"
            + "<note><pitch><step>G</step><octave>4</octave></pitch><duration>2</duration><tie type=\"start\"/></note>"
            + "<note><chord/><pitch><step>B</step><octave>4</octave></pitch><duration>2</duration></note>"
            + "<note><rest/><duration>2</duration></note></measure>"
            + "<measure number=\"2\"><note><pitch><step>G</step><octave>4</octave></pitch><duration>4</duration><tie type=\"stop\"/></note></measure>"));

        var on = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).ToList();
        Assert.Equal([67, 71], on.Select(e => e.Data1).OrderBy(x => x));          // the tied G sounds once
        var g = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOff && e.Data1 == 67).Single();
        Assert.Equal(Division(song) * 4, g.Tick);                                  // bar 2 starts after 2 quarters (G + rest) and holds 2 more
        Assert.Single(song.TimeSignatures);
        Assert.Equal(1, song.KeySignatures[0].Fifths);
        Assert.Equal(500_000, song.Tempos[0].MicrosPerQuarter);
    }

    [Fact]
    public void A_misread_tempo_is_ignored()
    {
        // 10 Nov 2026, «zx-801»: Audiveris read «♩=80-90» as «1=so-s4» and wrote tempo="2": a 57-minute canto
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + "<direction><direction-type><metronome><beat-unit>quarter</beat-unit><per-minute>1=so-s4</per-minute></metronome></direction-type><sound tempo=\"2\"/></direction>"
            + "<note><pitch><step>G</step><octave>4</octave></pitch><duration>4</duration></note></measure>"));
        Assert.All(song.Tempos, t => Assert.InRange(60_000_000.0 / t.MicrosPerQuarter, 30, 300));
        Assert.InRange(song.DurationSeconds, 1, 5);
    }

    [Fact]
    public void A_misread_metronome_mark_gives_the_tempo_from_the_numbers_it_kept()
    {
        // 11 Nov 2026, «zx-801» as Audiveris really wrote it: «𝅗𝅥 = 1 = 80-84» -> half, «1=so-84», tempo="2".
        // The only number that can be beats a minute is 84, for a half note: 168 quarters a minute
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + "<direction><direction-type><metronome parentheses=\"yes\"><beat-unit>half</beat-unit><per-minute>1=so-84</per-minute></metronome></direction-type><sound tempo=\"2\"/></direction>"
            + "<note><pitch><step>G</step><octave>4</octave></pitch><duration>4</duration></note></measure>"));
        Assert.InRange(60_000_000.0 / song.Tempos[0].MicrosPerQuarter, 167.9, 168.1);
    }

    [Theory]
    [InlineData("<beat-unit>half</beat-unit><per-minute>80-84</per-minute>", 164.0)]                        // a range: its middle
    [InlineData("<beat-unit>quarter</beat-unit><beat-unit-dot/><per-minute>60</per-minute>", 90.0)]         // dotted quarter
    [InlineData("<beat-unit>eighth</beat-unit><per-minute>ca. 120</per-minute>", 60.0)]
    [InlineData("<beat-unit>quarter</beat-unit><per-minute>so-s4</per-minute>", null)]                       // no number left
    [InlineData("<beat-unit>quarter</beat-unit><beat-unit>eighth</beat-unit>", null)]                        // «♩ = ♪», no rate
    public void MetronomeBpm_reads_the_printed_numbers(string mark, double? quarters)
    {
        var bpm = MusicXmlSong.MetronomeBpm(System.Xml.Linq.XElement.Parse("<metronome>" + mark + "</metronome>"));
        Assert.Equal(quarters, bpm);
    }

    private static int Division(MidiSong s) => s.Division;

    [Fact]
    public void SyllablesFollowTheKaraokeConvention()
    {
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + "<note><pitch><step>C</step><octave>4</octave></pitch><duration>1</duration><lyric number=\"1\"><syllabic>begin</syllabic><text>Ve</text></lyric><lyric number=\"2\"><syllabic>single</syllabic><text>Can</text></lyric></note>"
            + "<note><pitch><step>D</step><octave>4</octave></pitch><duration>1</duration><lyric number=\"1\"><syllabic>end</syllabic><text>ni</text></lyric></note></measure>"));

        var words = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).ToList();
        Assert.Equal(new[] { " Ve", "ni" }, words.Where(w => w.Data1 == 1).Select(w => w.Text));
        Assert.Equal(new[] { " Can" }, words.Where(w => w.Data1 == 2).Select(w => w.Text));
    }

    [Fact]
    public void A_syllable_on_the_bass_inside_a_melody_word_is_sung_on_the_melody_line()
    {
        // 18 Nov 2026, a hymn of the user's book: the melody holds «Ac-» two beats, «cla» typed on the bass note of beat 2 was
        // dropped as a page credit and the score showed «Ac - ma - te»
        static string Note(string step, int octave, int dur, int voice, int staff, string lyric = "") =>
            $"<note><pitch><step>{step}</step><octave>{octave}</octave></pitch><duration>{dur}</duration><voice>{voice}</voice><staff>{staff}</staff>{lyric}</note>";
        static string Ly(string syllabic, string text) => $"<lyric number=\"1\"><syllabic>{syllabic}</syllabic><text>{text}</text></lyric>";
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>1</divisions><staves>2</staves></attributes>"
            + Note("A", 4, 2, 1, 1, Ly("begin", "Ac")) + Note("D", 5, 1, 1, 1, Ly("middle", "ma")) + Note("C", 5, 1, 1, 1, Ly("end", "te"))
            + Note("B", 4, 4, 1, 1, Ly("single", "al")) + Note("A", 4, 4, 1, 1, Ly("single", "Si"))
            + "<backup><duration>12</duration></backup>"
            + Note("D", 3, 1, 5, 2) + Note("C", 3, 1, 5, 2, Ly("middle", "cla")) + Note("B", 2, 10, 5, 2)
            + "</measure>"));
        var words = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).OrderBy(e => e.Tick).ToList();
        Assert.Equal(new[] { " Ac", "cla", "ma", "te", " al", " Si" }, words.Select(w => w.Text));
        Assert.Single(words.Select(w => w.Track).Distinct());   // one line of words
    }

    [Fact]
    public void PdfRecognisedHymnKeepsNotesAndThreeVerses()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Data", "adeste-omr.mxl");
        if (!File.Exists(path)) return;   // read from a scan of the user's book: kept out of the public copy (tools/public)
        var song = MusicXmlSong.Load(path);
        Assert.True(song.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn) >= 200);
        var verses = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Data1).Distinct().OrderBy(v => v).ToList();
        Assert.Equal([1, 2, 3], verses);
        // the licence line on the bass staff is not sung
        Assert.DoesNotContain(song.Events, e => e.Kind == MidiSongEventKind.Lyric && (e.Text ?? "").Contains("Mutopia"));
        Assert.True(song.DurationSeconds > 20);
    }

    [Fact]
    public void A_closing_rest_keeps_the_last_bar_whole()
    {
        // 12 Nov 2026, «Nunc dimittis»: bars of 14 and 16 quarters, the last ending on a half rest. The bar
        // was cut at its last note, the score lost the rest and the next stanza came in at once
        var song = MusicXmlSong.Read(Xml(
            "<measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + "<note><pitch><step>G</step><octave>4</octave></pitch><duration>12</duration></note><note><rest/><duration>2</duration></note></measure>"
            + "<measure number=\"2\"><attributes><time><beats>16</beats><beat-type>4</beat-type></time></attributes>"
            + "<note><pitch><step>G</step><octave>4</octave></pitch><duration>14</duration></note><note><rest/><duration>2</duration></note></measure>"));
        var bars = new Ripieno.Player.Engine.Liturgy.BarMap(song);
        Assert.Equal(2, bars.Count);
        Assert.Equal(song.Division * 30L, bars.TickAt(3));     // 14 + 16 quarters: the closing half rest is in bar 2
        Assert.Equal(song.Division * 30L, song.Events[^1].Tick);
    }

    [Fact]
    public void NotAScoreIsRefused() =>
        Assert.Throws<InvalidDataException>(() => MusicXmlSong.Read(Encoding.UTF8.GetBytes("<score-timewise/>")));
}
