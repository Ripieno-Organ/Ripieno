using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score.Omr;

namespace Ripieno.Player.Tests;

/// <summary>What Audiveris writes from a scan is tidied and checked before the organist sees it.</summary>
public class OmrScoreCheckTests
{
    private static string Score(string parts, string list) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list>" + list + "</part-list>" + parts + "</score-partwise>";

    private static string Note(string step, int octave, int duration, string voice = "1", string? lyric = null, string verse = "1") =>
        $"<note><pitch><step>{step}</step><octave>{octave}</octave></pitch><duration>{duration}</duration><voice>{voice}</voice><type>quarter</type>"
        + (lyric == null ? "" : $"<lyric number=\"{verse}\"><syllabic>single</syllabic><text>{lyric}</text></lyric>") + "</note>";

    private const string ThreeFour = "<attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>";

    private static (OmrScoreReport Report, string Target) Run(string xml)
    {
        string dir = Path.Combine(Path.GetTempPath(), "RipienoOmrTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string source = Path.Combine(dir, "raw.musicxml"), target = Path.Combine(dir, "clean.mxl");
        File.WriteAllText(source, xml);
        return (OmrScoreCheck.CleanAndCheck(source, target), target);
    }

    [Fact]
    public void MeasuresThatDoNotAddUpAreDoubts()
    {
        string part = "<part id=\"P1\">"
            + "<measure number=\"1\">" + ThreeFour + Note("G", 4, 1, lyric: "Tu") + Note("A", 4, 1) + Note("B", 4, 1) + "</measure>"
            + "<measure number=\"2\">" + Note("G", 4, 1) + Note("A", 4, 2) + Note("B", 4, 1) + "</measure>"     // 4 beats in 3/4
            + "<measure number=\"3\">" + Note("G", 4, 1) + Note("A", 4, 1) + Note("B", 4, 1) + "</measure>"
            + "</part>";
        var (report, _) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));

        Assert.Equal([2], report.DoubtfulBars);
        Assert.Contains("Battuta 2", report.Doubts[0]);
        Assert.Contains("4 tempi invece di 3", report.Doubts[0]);
        Assert.Equal(3, report.Measures);
        Assert.Equal(9, report.Notes);
        Assert.Equal(1, report.Stanzas);
    }

    [Fact]
    public void ATimeSignatureReadWrongFollowsTheBars()
    {
        // 14 Nov 2026, Sequeri's «Ave Maria»: a printed 2/4 read as 3/4, every bar «2 tempi invece di 3»
        string bars = string.Concat(Enumerable.Range(2, 7).Select(m => $"<measure number=\"{m}\">" + Note("G", 4, 1) + Note("A", 4, 1) + "</measure>"));
        string part = "<part id=\"P1\"><measure number=\"1\">" + ThreeFour + Note("D", 4, 1) + "</measure>" + bars
            + "<measure number=\"9\">" + Note("G", 4, 2) + "</measure></part>";
        var (report, target) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Empty(report.Doubts);
        Assert.Contains(report.Repairs, r => r.Contains("3/4") && r.Contains("2/4"));
        var song = MusicXmlSong.LoadAny(target);
        Assert.Equal(2, song.TimeSignatures[0].Beats);
    }

    [Fact]
    public void ARealTimeSignatureWithOneWrongBarStays()
    {
        string bars = string.Concat(Enumerable.Range(2, 7).Select(m => $"<measure number=\"{m}\">" + Note("G", 4, 1) + Note("A", 4, 1) + (m == 4 ? "" : Note("B", 4, 1)) + "</measure>"));
        string part = "<part id=\"P1\"><measure number=\"1\">" + ThreeFour + Note("D", 4, 1) + "</measure>" + bars
            + "<measure number=\"9\">" + Note("G", 4, 2) + "</measure></part>";
        var (report, target) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Equal([4], report.DoubtfulBars);
        Assert.Equal(3, MusicXmlSong.LoadAny(target).TimeSignatures[0].Beats);
    }

    [Fact]
    public void PickupAndItsComplementAreNotDoubts()
    {
        string part = "<part id=\"P1\">"
            + "<measure number=\"1\">" + ThreeFour + Note("D", 4, 1) + "</measure>"
            + "<measure number=\"2\">" + Note("G", 4, 1) + Note("A", 4, 1) + Note("B", 4, 1) + "</measure>"
            + "<measure number=\"3\">" + Note("G", 4, 2) + "</measure>"
            + "</part>";
        var (report, _) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Empty(report.Doubts);
    }

    [Fact]
    public void VoicesAreSummedApart()
    {
        // Soprano and alto on one staff: each voice fills the bar, the backup goes to the start between them
        string part = "<part id=\"P1\"><measure number=\"1\">" + ThreeFour
            + Note("G", 4, 1) + Note("A", 4, 1) + Note("B", 4, 1) + "<backup><duration>3</duration></backup>"
            + Note("D", 4, 1, "2") + Note("E", 4, 1, "2") + Note("F", 4, 1, "2") + "</measure></part>";
        var (report, _) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Empty(report.Doubts);
        Assert.Equal(["Soprano e Contralto"], report.Parts);
    }

    [Fact]
    public void AKeyboardVoiceThatComesAndGoesIsNoDoubtWhileItsNotesSoundWithTheirColumn()
    {
        // 14 Nov 2026, «Symbolum '77»: the organ's inner voice is written for part of the bar only, without rests
        static string At(string step, int x, int duration, string voice, int staff) =>
            $"<note default-x=\"{x}\"><pitch><step>{step}</step><octave>4</octave></pitch><duration>{duration}</duration><voice>{voice}</voice><type>quarter</type><staff>{staff}</staff></note>";
        const string organ = "<attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time><staves>2</staves><clef number=\"1\"><sign>G</sign><line>2</line></clef></attributes>";
        string Part(string inner) => "<part id=\"P1\">"
            + "<measure number=\"1\">" + organ + At("G", 20, 1, "1", 1) + At("A", 80, 1, "1", 1) + At("B", 140, 1, "1", 1) + "</measure>"
            + "<measure number=\"2\">" + At("G", 20, 1, "1", 1) + At("A", 80, 1, "1", 1) + At("B", 140, 1, "1", 1) + "<backup><duration>3</duration></backup>" + inner + "</measure>"
            + "<measure number=\"3\">" + At("G", 20, 1, "1", 1) + At("A", 80, 1, "1", 1) + At("B", 140, 1, "1", 1) + "</measure>"
            + "<measure number=\"4\">" + At("G", 20, 1, "1", 1) + At("A", 80, 1, "1", 1) + At("B", 140, 1, "1", 1) + "</measure>"
            + "<measure number=\"5\">" + At("G", 20, 3, "1", 1) + "</measure></part>";
        const string list = "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>";

        // Two notes under the first two of the melody, then nothing: each sounds with the note over it
        var (inStep, _) = Run(Score(Part(At("D", 20, 1, "5", 2) + At("E", 80, 1, "5", 2)), list));
        Assert.Empty(inStep.Doubts);
        Assert.Equal(["Organo"], inStep.Parts);

        // The same voice when the file does not say where its notes are printed: nothing shows it is in step, a doubt
        var (unknown, _) = Run(Score(Part((At("D", 20, 1, "5", 2) + At("E", 80, 1, "5", 2)).Replace(" default-x=\"20\"", "").Replace(" default-x=\"80\"", "")), list));
        Assert.Equal([2], unknown.DoubtfulBars);
    }

    [Fact]
    public void AShortBarThatClosesASectionIsNoDoubt()
    {
        // 11 Nov 2026, «Dell'aurora tu sorgi»: the refrain begins on an upbeat and ends, before a double bar, on the beats that
        // complete it; then the stanza begins. In the middle of the piece that bar was «2 tempi invece di 3»
        string Full(int n) => $"<measure number=\"{n}\">" + Note("G", 4, 1) + Note("A", 4, 1) + Note("B", 4, 1) + "</measure>";
        string part = "<part id=\"P1\"><measure number=\"1\">" + ThreeFour + Note("D", 4, 1) + "</measure>" + Full(2) + Full(3)
            + "<measure number=\"4\">" + Note("G", 4, 2) + "<barline location=\"right\"><bar-style>light-light</bar-style></barline></measure>"
            + Full(5) + Full(6)
            // A bar cut in two by the page (no double bar): the halves add up to one measure
            + "<measure number=\"7\">" + Note("G", 4, 2) + "</measure><measure number=\"8\">" + Note("A", 4, 1) + "</measure>"
            + Full(9) + Full(10) + "</part>";
        var (report, _) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Empty(report.Doubts);

        // Without the double bar a bar one upbeat short is a half note read as a quarter: still a doubt
        var (plain, _) = Run(Score(part.Replace("<barline location=\"right\"><bar-style>light-light</bar-style></barline>", ""),
            "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Equal([4], plain.DoubtfulBars);
    }

    [Fact]
    public void ASecondVoiceThatGoesOnForSomeBarsIsNotAParkedNote()
    {
        // The refrain's hand in two voices for three bars of sixteen: a real voice, not a note put aside
        string Bar(int number, bool two) => $"<measure number=\"{number}\">" + (number == 1 ? ThreeFour : "")
            + Note("G", 4, 1) + Note("A", 4, 1) + Note("B", 4, 1)
            + (two ? "<backup><duration>3</duration></backup>" + Note("D", 4, 1, "2") + Note("E", 4, 1, "2") + Note("F", 4, 1, "2") : "") + "</measure>";
        string part = "<part id=\"P1\">" + string.Concat(Enumerable.Range(1, 16).Select(n => Bar(n, n <= 3))) + "</part>";
        var (report, _) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));
        Assert.Empty(report.Doubts);
    }

    [Fact]
    public void NoteParkedInAStrayVoiceIsADoubt()
    {
        // «Te Deum» bar 8: the alto's quarter was read as a half, its next note went to a voice of its own,
        // so every voice adds up and only the stray voice tells
        string Bar(int number, string alto) => $"<measure number=\"{number}\">" + (number == 1 ? ThreeFour : "")
            + Note("G", 4, 1) + Note("A", 4, 1) + Note("B", 4, 1) + "<backup><duration>3</duration></backup>" + alto + "</measure>";
        string twoFine = Note("D", 4, 1, "2") + Note("E", 4, 1, "2") + Note("F", 4, 1, "2");
        string parked = Note("D", 4, 1, "2") + "<note><pitch><step>B</step><octave>3</octave></pitch><duration>2</duration><voice>2</voice><type>half</type></note>"
            + "<backup><duration>3</duration></backup><forward><duration>2</duration></forward>" + Note("C", 4, 1, "3");
        string part = "<part id=\"P1\">" + Bar(1, twoFine) + Bar(2, parked) + Bar(3, twoFine) + Bar(4, twoFine) + Bar(5, twoFine) + "</part>";
        var (report, _) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));

        Assert.Equal([2], report.DoubtfulBars);
        Assert.Contains("voce 3", Assert.Single(report.Doubts));
    }

    [Fact]
    public void PublisherLineIsNotAStanzaAndPartsGetItalianNames()
    {
        string upper = "<part id=\"P1\"><measure number=\"1\">" + ThreeFour
            + Note("G", 4, 1, lyric: "Tu,") + Note("A", 4, 1, lyric: "quan") + Note("B", 4, 1, lyric: "do")
            + "</measure><measure number=\"2\">" + Note("G", 4, 1, lyric: "ver") + Note("A", 4, 1, lyric: "rai") + Note("B", 4, 1, lyric: "Si") + "</measure></part>";
        string lower = "<part id=\"P2\"><measure number=\"1\"><attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time><clef><sign>F</sign><line>4</line></clef></attributes>"
            + Note("G", 2, 1) + Note("A", 2, 1) + Note("B", 2, 1, lyric: "©")
            + "</measure><measure number=\"2\">" + Note("G", 2, 1) + Note("A", 2, 1) + Note("B", 2, 1) + "</measure></part>";
        var (report, target) = Run(Score(upper + lower,
            "<score-part id=\"P1\"><part-name>Voice</part-name></score-part><score-part id=\"P2\"><part-name>C</part-name></score-part>"));

        Assert.Equal(["Soprano", "Basso"], report.Parts);
        var song = MusicXmlSong.Load(target);
        var words = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Text!.Trim()).ToList();
        Assert.DoesNotContain("©", words);
        Assert.Equal(6, words.Count);
    }

    // «Magnificat» (9 Nov 2026): «Re. ’ Re» over «Fa♯. Fa♯»; Audiveris lost the alto's dot and parked the second Re in voice 3
    [Fact]
    public void ALostDotAndAParkedNoteAreRepaired()
    {
        const string fourFour = "<attributes><divisions>2</divisions><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>";
        string Full(string v) => Note("G", 4, 8, v);
        string bar = "<measure number=\"2\">"
            + "<note><pitch><step>D</step><octave>5</octave></pitch><duration>6</duration><voice>1</voice><type>half</type><dot/></note>"
            + "<backup><duration>6</duration></backup>"
            + "<note><pitch><step>F</step><octave>4</octave></pitch><duration>4</duration><voice>2</voice><type>half</type></note>"
            + "<note><pitch><step>F</step><octave>4</octave></pitch><duration>2</duration><voice>2</voice><type>quarter</type></note>"
            + "<backup><duration>6</duration></backup><forward><duration>4</duration></forward>"
            + "<note><pitch><step>D</step><octave>5</octave></pitch><duration>2</duration><voice>3</voice><type>quarter</type></note>"
            + "</measure>";
        string other(int n) => $"<measure number=\"{n}\">" + Full("1") + "<backup><duration>8</duration></backup>" + Full("2") + "</measure>";
        string part = "<part id=\"P1\"><measure number=\"1\">" + fourFour + Full("1") + "<backup><duration>8</duration></backup>" + Full("2") + "</measure>"
            + bar + other(3) + other(4) + other(5) + "</part>";
        var (report, target) = Run(Score(part, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));

        Assert.Empty(report.Doubts);
        Assert.Equal(2, report.Repairs.Count);
        var song = MusicXmlSong.Load(target);
        // The second Re now sounds on beat 4 (tick 1920 + 1440), after the dotted half
        Assert.Contains(song.Events, e => e.Kind == MidiSongEventKind.NoteOn && e.Data1 == 74 && e.Tick == 1920 + 1440);
    }

    private static string At(int x, string step, int duration, string voice) =>
        $"<note default-x=\"{x}\"><pitch><step>{step}</step><octave>4</octave></pitch><duration>{duration}</duration><voice>{voice}</voice><type>quarter</type></note>";

    [Fact]
    public void ANoteSoundsWhenItsColumnDoes()
    {
        // Soprano and alto share the head of the third note (a unison): the recognition gave it to the soprano alone, so
        // the alto's last note, printed under the soprano's fourth, sounded with the third. The bass keeps the beat.
        string upper = "<part id=\"P1\"><measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + At(30, "G", 1, "1") + At(80, "A", 1, "1") + At(130, "E", 1, "1") + At(180, "D", 1, "1")
            + "<backup><duration>4</duration></backup>"
            + At(30, "D", 1, "2") + At(80, "D", 1, "2") + At(181, "D", 1, "2") + "</measure></part>";
        string lower = "<part id=\"P2\"><measure number=\"1\"><attributes><divisions>1</divisions></attributes>"
            + At(30, "G", 1, "1") + At(80, "F", 1, "1") + At(130, "E", 1, "1") + At(180, "D", 1, "1") + "</measure></part>";
        var (report, target) = Run(Score(upper + lower, "<score-part id=\"P1\"><part-name>S</part-name></score-part><score-part id=\"P2\"><part-name>B</part-name></score-part>"));

        Assert.Contains(report.Repairs, r => r.Contains("Battuta 1") && r.Contains("colonna"));
        var song = MusicXmlSong.Load(target);
        var last = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).GroupBy(e => e.Tick).OrderBy(g => g.Key).Last();
        Assert.Equal(3 * song.Division, last.Key);
        Assert.Equal(3, last.Count());   // soprano, alto and bass strike the last beat together
    }

    private static string Pitched(string step, int octave, int duration, string voice = "1", string extra = "") =>
        $"<note><pitch><step>{step}</step>{(extra == "sharp" ? "<alter>1</alter>" : "")}<octave>{octave}</octave></pitch><duration>{duration}</duration><voice>{voice}</voice><type>quarter</type>"
        + (extra == "sharp" ? "<accidental>sharp</accidental>" : "") + "</note>";

    // «Nunc dimittis» (10 Nov 2026): the bass staff of the first system read in treble clef an octave up
    [Fact]
    public void AClefReadWrongAtASystemStartIsReadAgainWithTheClefOfTheOtherSystems()
    {
        string upper = "<part id=\"P1\">"
            + "<measure number=\"1\"><attributes><divisions>1</divisions><key><fifths>1</fifths></key><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>"
            + Pitched("G", 4, 1) + Pitched("G", 4, 1) + Pitched("A", 4, 1) + Pitched("B", 4, 1) + "</measure>"
            + "<measure number=\"2\">" + Pitched("B", 4, 1) + Pitched("A", 4, 1) + Pitched("G", 4, 2) + "</measure></part>";
        // Tenor on the page: B3, A3 (F sharp of the key on the fourth line: F#3), G#3 by an accidental, then G#3 again
        string lower = "<part id=\"P2\">"
            + "<measure number=\"1\"><attributes><divisions>1</divisions><clef><sign>G</sign><line>2</line><clef-octave-change>1</clef-octave-change></clef></attributes>"
            + Pitched("G", 6, 1) + Pitched("D", 6, 1) + Pitched("E", 6, 1, extra: "sharp") + Pitched("E", 6, 1) + "</measure>"
            + "<measure number=\"2\"><print><system-layout/></print><attributes><key><fifths>1</fifths></key><clef><sign>F</sign><line>4</line></clef></attributes>"
            + Pitched("G", 3, 1) + Pitched("A", 3, 1) + Pitched("B", 3, 2) + "</measure></part>";
        var (report, target) = Run(Score(upper + lower,
            "<score-part id=\"P1\"><part-name>QUI</part-name></score-part><score-part id=\"P2\"><part-name>Voice</part-name></score-part>"));

        Assert.Contains(report.Repairs, r => r.Contains("Battuta 1") && r.Contains("chiave di basso"));
        Assert.Equal(["Soprano", "Basso"], report.Parts);   // a word of the page is no name when the other staff has none
        var song = MusicXmlSong.Load(target);
        var low = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && e.Data1 < 62 && e.Tick < 4 * song.Division)
            .OrderBy(e => e.Tick).Select(e => e.Data1).ToList();
        Assert.Equal([59, 54, 56, 56], low);   // B3, F#3 (key), G#3 (accidental), G#3 (held to the end of the bar)
    }

    // The same page has no time signature: bars of 14 and 16 quarters, the end of the soprano parked in a third voice
    [Fact]
    public void BarsWithoutATimeSignatureAreAsLongAsTheirLongestVoice()
    {
        string Bar(int number, string attributes) => $"<measure number=\"{number}\">" + attributes
            + Pitched("G", 4, 2) + Pitched("A", 4, 2)                              // soprano: stops after 4 quarters
            + "<backup><duration>4</duration></backup>"
            + Pitched("D", 4, 2, "2") + Pitched("D", 4, 2, "2") + Pitched("D", 4, 2, "2")
            + "<backup><duration>6</duration></backup><forward><duration>4</duration></forward>"
            + Pitched("B", 4, 2, "3") + "</measure>";                              // …and goes on in voice 3
        string upper = "<part id=\"P1\">" + Bar(1, "<attributes><divisions>1</divisions><clef><sign>G</sign><line>2</line></clef></attributes>") + Bar(2, "") + "</part>";
        var (report, target) = Run(Score(upper, "<score-part id=\"P1\"><part-name>Voice</part-name></score-part>"));

        Assert.Equal(2, report.Repairs.Count(r => r.Contains("voce 3")));
        Assert.Empty(report.Doubts);
        var song = MusicXmlSong.Load(target);
        Assert.Equal((6, 4), (song.TimeSignatures[0].Beats, song.TimeSignatures[0].BeatUnit));
        // Bar 2 begins after six quarters, and the soprano's B sounds at the fifth quarter of each bar
        var bs = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && e.Data1 == 71).Select(e => e.Tick).ToList();
        Assert.Equal([4L * song.Division, 10L * song.Division], bs);
    }

    [Fact]
    public void StanzasPrintedUnderTheMusicAreNotWordsOfTheBass()
    {
        string upper = "<part id=\"P1\"><measure number=\"1\">" + ThreeFour
            + Note("G", 4, 1, lyric: "Tu,") + Note("A", 4, 1, lyric: "quan") + Note("B", 4, 1, lyric: "do") + "</measure></part>";
        // One note of the bass carries the first words of four stanzas printed below: as many syllables as the melody has
        string lower = "<part id=\"P2\"><measure number=\"1\"><attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time><clef><sign>F</sign><line>4</line></clef></attributes>"
            + Note("G", 2, 1) + Note("A", 2, 1) + Note("B", 2, 1) + "<backup><duration>3</duration></backup>"
            + "<note><pitch><step>G</step><octave>3</octave></pitch><duration>1</duration><voice>2</voice><type>quarter</type>"
            + "<lyric number=\"1\"><text>Cristo</text></lyric><lyric number=\"2\"><text>Manda,</text></lyric></note>"
            + Note("A", 3, 1, "2") + Note("B", 3, 1, "2") + "</measure></part>";
        var (report, _) = Run(Score(upper + lower,
            "<score-part id=\"P1\"><part-name>Voice</part-name></score-part><score-part id=\"P2\"><part-name>Voice</part-name></score-part>"));
        Assert.Equal(1, report.Stanzas);
    }
}
