using System.Text;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

/// <summary>The words of a scanned hymn are fixed by hand, one stanza at a time, without touching the notes.</summary>
public class StanzaWordsTests
{
    private static string Note(string step, string? stanza1, string syllabic1 = "single", string? stanza2 = null, string syllabic2 = "single", string voice = "1") =>
        $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>1</duration><voice>{voice}</voice><type>quarter</type>"
        + (stanza1 == null ? "" : $"<lyric number=\"1\"><syllabic>{syllabic1}</syllabic><text>{stanza1}</text></lyric>")
        + (stanza2 == null ? "" : $"<lyric number=\"2\"><syllabic>{syllabic2}</syllabic><text>{stanza2}</text></lyric>") + "</note>";

    /// <summary>«Tu, quan-do ver-rai» / «E tu, glo-ria‿e-ter-na» with stanza 1 badly read: «verral», a lost «do».</summary>
    private static byte[] Hymn()
    {
        string measure1 = "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time></attributes>"
            + Note("G", "Tu,", stanza2: "Il") + Note("A", "quan", "begin", "tuo", "single") + Note("B", null, stanza2: "pa", syllabic2: "begin")
            + "<backup><duration>3</duration></backup>" + Note("D", null, voice: "2") + Note("E", null, voice: "2") + Note("F", null, voice: "2") + "</measure>";
        string measure2 = "<measure number=\"2\">"
            + Note("G", "verral", "begin", "ne", "end") + Note("A", null) + Note("B", "Si", "single", "è", "single") + "</measure>";
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
            + "<part id=\"P1\">" + measure1 + measure2 + "</part></score-partwise>";
        return Encoding.UTF8.GetBytes(xml);
    }

    [Fact]
    public void StanzasReadLikeAHymnBook()
    {
        var stanzas = StanzaWords.Read(Hymn());
        Assert.Equal(["Tu, quan-_ verral-Si", "Il tuo pa-ne è"], stanzas);
    }

    [Fact]
    public void FixedStanzaGoesBackOnTheSameNotes()
    {
        byte[] fixedMusic = StanzaWords.Write(Hymn(), 1, "Tu, quan-do ver-rai");
        Assert.Equal("Tu, quan-do ver-rai", StanzaWords.Read(fixedMusic)[0]);
        Assert.Equal("Il tuo pa-ne è", StanzaWords.Read(fixedMusic)[1]);   // the other stanza untouched

        var song = MusicXmlSong.Read(fixedMusic);
        var words = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric && e.Data1 == 1).Select(e => e.Text).ToList();
        Assert.Equal([" Tu,", " quan", "do", " ver", "rai"], words);
        Assert.Equal(MusicXmlSong.Read(Hymn()).Events.Count(e => e.Kind == MidiSongEventKind.NoteOn), song.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn));
    }

    [Fact]
    public void BlankTakesTheSyllableAway()
    {
        byte[] music = StanzaWords.Write(Hymn(), 2, "Il _ pa-ne è");
        Assert.Equal("Il _ pa-ne è", StanzaWords.Read(music)[1]);
    }

    [Fact]
    public void WrongNumberOfSyllablesIsRefusedWithTheCounts()
    {
        var ex = Assert.Throws<StanzaWordsException>(() => StanzaWords.Write(Hymn(), 1, "Tu, quan-do ver-rai Si"));
        Assert.Contains("sono 5", ex.Message);
        Assert.Contains("6 sillabe", ex.Message);
    }

    [Fact]
    public void ElisionStaysOnOneNote()
    {
        byte[] music = StanzaWords.Write(Hymn(), 2, "Il tuo glo-ria‿e-ter");
        Assert.Equal("Il tuo glo-ria‿e-ter", StanzaWords.Read(music)[1]);
    }

    [Fact]
    public void SyllablesOnAnotherVoiceAreSungInTheirPlace()
    {
        // «Te Deum» bar 8: the upbeat «Un» was put on voice 2, between voice 1's «per» and the next bar
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
            + "<part id=\"P1\"><measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + Note("G", "per") + Note("A", "noi.") + "<backup><duration>2</duration></backup>"
            + "<forward><duration>2</duration></forward>" + Note("B", "Un", voice: "2")
            + "</measure><measure number=\"2\">" + Note("C", "li", "begin") + Note("D", "be", "end") + "</measure></part></score-partwise>";
        byte[] music = Encoding.UTF8.GetBytes(xml);

        Assert.Equal(["per noi. Un li-be"], StanzaWords.Read(music));
        Assert.Equal(["per noi. E li-be"], StanzaWords.Read(StanzaWords.Write(music, 1, "per noi. E li-be")));
    }

    [Fact]
    public void TwoVoicesSingingAtOnceAreOneElidedSyllable()
    {
        // «Te Deum» stanza 3: «che» on the melody (voice 2, with the other stanzas) and «il» alone on voice 1 at
        // the same moment, «che‿il» in the book
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
            + "<part id=\"P1\"><measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + Note("G", null) + Note("A", "il") + "<backup><duration>2</duration></backup>"
            + Note("D", "mo", stanza2: "x", voice: "2") + Note("F", "che", stanza2: "y", voice: "2") + Note("E", "Re", "begin", voice: "2")
            + "</measure></part></score-partwise>";
        byte[] music = Encoding.UTF8.GetBytes(xml);

        Assert.Equal("mo che‿il Re", StanzaWords.Read(music)[0]);
        byte[] fixedMusic = StanzaWords.Write(music, 1, "mo che‿il Re-");
        Assert.Equal("mo che‿il Re", StanzaWords.Read(fixedMusic)[0]);
        var words = MusicXmlSong.Read(fixedMusic).Events.Where(e => e.Kind == MidiSongEventKind.Lyric && e.Data1 == 1).Select(e => e.Text).ToList();
        Assert.Equal([" mo", " che‿il", " Re"], words);   // one note, shown with the tie on the stand
    }

    [Fact]
    public void AllMelodyNotesGivesASlotToNotesTheRecognitionLeftBare()
    {
        // «Terra promessa»: the book sings «“Il Re-gno è qui!”», Audiveris attached only «“Il» and «qui!”»; «gno» is held
        // over the bar (tied), there is a rest, and the alto (voice 2) has no words
        string tiedStart = "<note><pitch><step>A</step><octave>4</octave></pitch><duration>1</duration><tie type=\"start\"/><voice>1</voice></note>";
        string tiedStop = "<note><pitch><step>A</step><octave>4</octave></pitch><duration>1</duration><tie type=\"stop\"/><voice>1</voice></note>";
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"/></part-list><part id=\"P1\">"
            + "<measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + Note("G", "“Il") + Note("F", null) + tiedStart + "<backup><duration>3</duration></backup>"
            + Note("D", null, voice: "2") + Note("D", null, voice: "2") + Note("D", null, voice: "2")
            + "</measure><measure number=\"2\">" + tiedStop + Note("B", null) + "<note><rest/><duration>1</duration><voice>1</voice></note>"
            + "</measure><measure number=\"3\">" + Note("C", "qui!”") + "</measure></part></score-partwise>";
        byte[] music = Encoding.UTF8.GetBytes(xml);

        Assert.Equal(2, StanzaWords.NoteCount(music));   // the editor's slots stay as they were
        Assert.Equal(5, StanzaWords.NoteCount(music, allMelodyNotes: true));
        Assert.Equal(["“Il _ _ _ qui!”"], StanzaWords.Read(music, allMelodyNotes: true));

        byte[] fixedMusic = StanzaWords.Write(music, 1, "“Il Re-gno è qui!”", allMelodyNotes: true);
        Assert.Equal(["“Il Re-gno è qui!”"], StanzaWords.Read(fixedMusic));
        var words = MusicXmlSong.Read(fixedMusic).Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Text).ToList();
        Assert.Equal([" “Il", " Re", "gno", " è", " qui!”"], words);
    }

    [Fact]
    public void PackageKeepsItsCantoWhenTheWordsChange()
    {
        string dir = Path.Combine(Path.GetTempPath(), "RipienoStanzaWords", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string loose = Path.Combine(dir, "inno.musicxml");
        File.WriteAllBytes(loose, Hymn());
        var canto = new Canto { Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 }], Speed = 0.9 };
        string package = CantoPackage.FromLooseFile(loose, canto);

        Assert.True(StanzaWords.CanEdit(package));
        StanzaWords.Write(package, 1, "Tu, quan-do ver-rai");

        Assert.Equal("Tu, quan-do ver-rai", StanzaWords.Read(package)[0]);
        Assert.Equal(0.9, CantoPackage.LoadCanto(package)!.Speed);
    }

    [Fact]
    public void RealScanRoundTripsUnchanged()
    {
        // Audiveris' output of «Te Deum» from the evening of 5 Nov 2026, when it is on this PC
        string scan = Path.Combine(Path.GetTempPath(), "RipienoOmr", "te-deum-scan", "te-deum-scan.mxl");
        if (!File.Exists(scan)) return;
        byte[] music = File.ReadAllBytes(scan);
        var stanzas = StanzaWords.Read(music);
        Assert.Equal(3, stanzas.Count);
        byte[] again = StanzaWords.Write(music, 2, stanzas[1]);
        Assert.Equal(stanzas, StanzaWords.Read(again));
    }

    // 9 Nov 2026: the words edited on the score, one syllable at a time
    [Fact]
    public void OneSyllableIsWrittenAndTheDashesAroundItStayRight()
    {
        var music = Hymn();
        var slots = StanzaWords.SlotNotes(music);
        Assert.True(slots.Count >= 5);
        Assert.Equal(2, StanzaWords.StanzaCount(music));
        Assert.Equal("quan-", StanzaWords.SyllableAt(music, 1, 1));
        // The bare melody note after «quan» gets «do», which ends the word
        int bare = Enumerable.Range(0, slots.Count).First(k => StanzaWords.SyllableAt(music, k, 1) == "" && k > 1);
        music = StanzaWords.SetSyllable(music, bare, 1, "do");
        Assert.Equal("do", StanzaWords.SyllableAt(music, bare, 1));
        music = StanzaWords.SetSyllable(music, 3, 1, "ver-");
        Assert.Equal("ver-", StanzaWords.SyllableAt(music, 3, 1));
        Assert.StartsWith("Tu, quan-do ver-", StanzaWords.Read(music)[0]);
        // Emptied: no syllable on that note in stanza 1, stanza 2 untouched
        string before2 = StanzaWords.Read(music)[1];
        music = StanzaWords.SetSyllable(music, bare, 1, "");
        Assert.Equal("", StanzaWords.SyllableAt(music, bare, 1));
        Assert.Equal(before2, StanzaWords.Read(music)[1]);
        // 3 Dec 2026: «_» between letters is the elision tie, the tie itself is kept, «_» alone is a note without words
        music = StanzaWords.SetSyllable(music, bare, 1, "ta_im");
        Assert.Equal("ta‿im", StanzaWords.SyllableAt(music, bare, 1));
        music = StanzaWords.SetSyllable(music, bare, 1, "ta‿im");
        Assert.Equal("ta‿im", StanzaWords.SyllableAt(music, bare, 1));
        music = StanzaWords.SetSyllable(music, bare, 1, "_");
        Assert.Equal("", StanzaWords.SyllableAt(music, bare, 1));
    }
}
