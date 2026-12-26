using System.Text;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Engine.Score.Omr;
using SkiaSharp;

namespace Ripieno.Player.Tests;

/// <summary>
/// The words of a scan are read from the ink of the page (10 Nov 2026): rows of letters under a staff, hyphens,
/// extension lines and ties told by their shape, each chunk under the note it is printed under. The pages here are
/// drawn with plain blocks for letters: no word and no language is involved.
/// </summary>
public class PageLyricsTests
{
    private const int Interline = 20, Baseline = 240, LetterHeight = 20, LetterWidth = 12;

    /// <summary>A staff across the page: its last line at y = 140.</summary>
    private static PageStaff Staff() => new(1, 1, 20, 980, [(20, 60), (980, 60)], [(20, 140), (980, 140)]);

    private sealed class Page
    {
        private readonly SKBitmap _bitmap = new(new SKImageInfo(1000, 400, SKColorType.Gray8));
        private readonly SKCanvas _canvas;
        private readonly SKPaint _ink = new() { Color = SKColors.Black, IsAntialias = false };

        public Page()
        {
            _canvas = new SKCanvas(_bitmap);
            _canvas.Clear(SKColors.White);
            Box(20, 138, 960, 3);   // the staff's last line
        }

        public void Box(int x, int y, int width, int height) => _canvas.DrawRect(SKRect.Create(x, y, width, height), _ink);

        /// <summary>A run of letters standing on the baseline, 3 pixels apart; returns where the run ends.</summary>
        public int Letters(int x, int count, int baseline = Baseline)
        {
            for (int i = 0; i < count; i++, x += LetterWidth + 3) Box(x, baseline - LetterHeight, LetterWidth, LetterHeight);
            return x - 3;
        }

        public void Hyphen(int x, int baseline = Baseline) => Box(x, baseline - 11, 8, 3);
        public void Extension(int x, int width) => Box(x, Baseline - 2, width, 2);
        public void Tie(int x, int width) => Box(x, Baseline + 4, width, 5);

        public List<LyricRow> Rows()
        {
            _canvas.Flush();
            return LyricRows.Find(PageInk.From(_bitmap), Staff(), Interline, 4, _ => 399);
        }
    }

    [Fact]
    public void LettersCloseTogetherAreAChunkAndAWordSpacePartsThem()
    {
        var page = new Page();
        int x = page.Letters(100, 3);        // a word of three letters
        x = page.Letters(x + 16, 2);         // a blank: another word
        page.Letters(x + 60, 4);
        var row = Assert.Single(page.Rows());
        Assert.Equal([3, 2, 4], row.Chunks.Select(c => c.Letters));
        Assert.All(row.Chunks, c => Assert.Equal(ChunkLink.Space, c.After));
        Assert.Equal(LetterHeight, row.XHeight, 1f);
    }

    [Fact]
    public void TheInkAfterAChunkSaysHowItJoinsTheNext()
    {
        var page = new Page();
        int x = page.Letters(100, 2);
        page.Hyphen(x + 20);                 // «quan - do»: the word goes on
        x = page.Letters(x + 50, 2);
        page.Extension(x + 3, 60);           // «da___ ho»: the syllable is held, the word ends
        x = page.Letters(x + 80, 2);
        page.Tie(x - 8, 30);                 // «è‿il»: the next chunk is sung on the same note
        x = page.Letters(x + 14, 2);
        page.Letters(x + 60, 3);
        var row = Assert.Single(page.Rows());
        Assert.Equal([ChunkLink.Hyphen, ChunkLink.Extension, ChunkLink.Tie, ChunkLink.Space, ChunkLink.Space], row.Chunks.Select(c => c.After));
    }

    [Fact]
    public void ALineUnderTheBaselineThatStopsBeforeTheNextWordIsNoTie()
    {
        // 24 Dec 2026, «a-do-re-mus__ Do-mi-num»: the line only holds the syllable, «Do» has a note of its own
        var page = new Page();
        int x = page.Letters(100, 3);
        page.Tie(x + 1, 40);
        x = page.Letters(x + 100, 2);
        page.Letters(x + 60, 3);
        Assert.DoesNotContain(ChunkLink.Tie, Assert.Single(page.Rows()).Chunks.Select(c => c.After));
    }

    [Fact]
    public void ATieUnderLettersPrintedTogetherCutsThemInTwoWords()
    {
        var page = new Page();
        int x = page.Letters(100, 3);
        int second = x + 7;                  // closer than the row's word spaces: one chunk for the eye
        page.Letters(second, 2);
        page.Tie(x - 10, 34);
        x = page.Letters(second + 80, 3);
        page.Letters(x + 16, 3);
        page.Letters(x + 120, 3);
        var row = Assert.Single(page.Rows());
        Assert.Equal([3, 2, 3, 3, 3], row.Chunks.Select(c => c.Letters));
        Assert.Equal(ChunkLink.Tie, row.Chunks[0].After);
    }

    [Fact]
    public void DotsAccentsAndPunctuationBelongToTheirChunkAndStanzasAreRowsTopToBottom()
    {
        var page = new Page();
        int x = page.Letters(100, 3);
        page.Box(104, Baseline - 30, 5, 5);  // an accent over the first letter
        page.Box(x + 6, Baseline - 5, 5, 5); // a full stop after the word
        page.Letters(x + 70, 3);
        page.Letters(100, 3, Baseline + 50); // the second stanza
        page.Letters(210, 3, Baseline + 50);
        var rows = page.Rows();
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].Baseline < rows[1].Baseline);
        Assert.Equal(5, rows[0].Chunks[0].Blobs.Count);   // three letters, the accent, the stop
        Assert.Equal(3, rows[0].Chunks[0].Letters);
        Assert.Equal(2, rows[0].Chunks.Count);
    }

    [Fact]
    public void ALetterAStemComesDownOnIsStillALetter()
    {
        var page = new Page();
        int x = page.Letters(100, 3);
        page.Box(x - 6, 138, 3, Baseline - LetterHeight - 138);   // a stem from the staff down to the last letter
        page.Letters(x + 60, 3);
        var row = Assert.Single(page.Rows());
        Assert.Equal([3, 3], row.Chunks.Select(c => c.Letters));
        // ...without the stem: the chunk is as tall as its letters
        Assert.True(row.Chunks[0].Blobs.Min(b => b.Top) >= Baseline - LetterHeight - 1);
    }

    [Fact]
    public void AHyphenThatTouchesTheLettersBesideItStillPartsTwoSyllables()
    {
        // 14 Nov 2026, «cam-mi-ne-rò» in a narrow bar: the hyphen makes one piece of ink with the letters on both sides
        var page = new Page();
        int x = page.Letters(100, 2);
        page.Box(x, Baseline - 11, 8, 3);
        x = page.Letters(x + 8, 2);
        page.Letters(x + 60, 3);
        var row = Assert.Single(page.Rows());
        Assert.Equal([2, 2, 3], row.Chunks.Select(c => c.Letters));
        Assert.Equal([ChunkLink.Hyphen, ChunkLink.Space, ChunkLink.Space], row.Chunks.Select(c => c.After));
    }

    [Fact]
    public void ATiePushedDownByACommaIsStillATie()
    {
        // 14 Nov 2026, «Si-gno-re,‿il pa-ne»: the comma stands where the tie would hang, the tie is printed lower
        var page = new Page();
        int x = page.Letters(100, 2);
        page.Box(x + 2, Baseline - 5, 5, 9);     // the comma, its tail under the baseline
        page.Box(x - 8, Baseline + 12, 30, 5);   // the tie under it
        x = page.Letters(x + 14, 2);
        page.Letters(x + 60, 3);
        var row = Assert.Single(page.Rows());
        Assert.Equal([ChunkLink.Tie, ChunkLink.Space, ChunkLink.Space], row.Chunks.Select(c => c.After));

        // The same arc with no mark over it is a slur of the staff below: the two words stay apart
        var plain = new Page();
        x = plain.Letters(100, 2);
        plain.Box(x - 8, Baseline + 12, 30, 5);
        x = plain.Letters(x + 14, 2);
        plain.Letters(x + 60, 3);
        Assert.DoesNotContain(ChunkLink.Tie, Assert.Single(plain.Rows()).Chunks.Select(c => c.After));
    }

    [Fact]
    public void ARowWithMoreWordsThanTheStaffAboveHasNotesIsSungOnTheStaffBelow()
    {
        // 14 Nov 2026, «Symbolum '77»: the row of the melody is printed over the organ staff, under the rows of the voice above
        var page = new Page();
        var words = new List<float>();
        for (int i = 0; i < 8; i++) words.Add((100 + i * 100 + page.Letters(100 + i * 100, 2)) / 2f);
        var row = Assert.Single(page.Rows());
        float[] voice = [words[0], words[3], words[6]];
        Assert.True(PageLyrics.StandsOverTheStaffBelow(row, voice, words));
        // A row that has its notes on the staff above stays there, however many notes the keyboard has under it
        Assert.False(PageLyrics.StandsOverTheStaffBelow(row, words, words.SelectMany(w => new[] { w, w + 50 }).ToList()));
    }

    [Fact]
    public void SyllablesOfAPsalmToneAreSaidOnTheNoteBeforeThem()
    {
        // «Po-po-li | tut-ti, bat- | te-te le»: two notes; «Po» and «po» come before the first, the rest find none
        PageLyrics.Unit U(string text, bool continues) => new(0, text, continues, 1);
        var units = new[] { U("Po", true), U("po", true), U("li", false), U("tut", true), U("ti,", false), U("bat", true) };
        var (said, on) = PageLyrics.Recite(units, [-1, -1, 0, 1, -1, -1]);
        Assert.Equal(["Popoli", "tutti,‿bat"], said.Select(u => u.Text));
        Assert.Equal([false, true], said.Select(u => u.Continues));
        Assert.Equal([0, 1], on);
    }

    [Fact]
    public void ALineOfAPsalmIsCutAtItsAccents()
    {
        // «Per noi ha scElto la nOstra ereditÀ,»: the words before the first accent, then a piece from every accent
        string text = "Per noi ha scelto la nostra eredità,";
        var line = new PageLyrics.PoemLine(text, [text.IndexOf("elto", StringComparison.Ordinal), text.IndexOf("ostra", StringComparison.Ordinal), text.Length - 2]);
        var pieces = PageLyrics.Pieces(line, 4)!;
        Assert.Equal(["Per‿noi‿ha", "scelto‿la", "nostra‿eredi", "tà,"], pieces.Select(p => p.Text));
        Assert.Equal([false, false, true, false], pieces.Select(p => p.Continues));
        // A line that begins on its accent leaves the first note bare; one accent too few is not laid out at all
        var onAccent = new PageLyrics.PoemLine("siede sul trono", [2, 12]);
        Assert.Equal(["_", "siede‿sul", "trono"], PageLyrics.Pieces(onAccent, 3)!.Select(p => p.Text));
        Assert.Null(PageLyrics.Pieces(onAccent, 5));
        // The consonants go with their vowel; of two alike, or after l m n r, the first closes the syllable before
        Assert.Equal(8, PageLyrics.Onset("sottomette", 9));
        Assert.Equal(2, PageLyrics.Onset("Altissimo", 3));
        Assert.Equal(0, PageLyrics.Onset("gioia", 2));
    }

    [Fact]
    public void AStanzaTakesTheNumberPrintedBeforeItsRow()
    {
        // The voice staff (0) has two rows numbered 2 and 4 on the first system only; the keyboard staff (1) one row, unnumbered
        var stanzas = PageLyrics.StanzaNumbers([(0, 0, 2), (0, 1, 4), (1, 0, 0), (0, 0, 0), (0, 1, 0), (1, 0, 0)]);
        Assert.Equal(2, stanzas[(0, 0)]);
        Assert.Equal(4, stanzas[(0, 1)]);
        Assert.Equal(1, stanzas[(1, 0)]);
        // No number printed: the order; a number read twice counts once, the other row takes the first one free
        Assert.Equal([1, 2, 3], PageLyrics.StanzaNumbers([(0, 0, 0), (0, 1, 0), (0, 2, 0)]).Values);
        Assert.Equal([1, 2], PageLyrics.StanzaNumbers([(0, 0, 1), (0, 1, 1)]).Values);
    }

    [Fact]
    public void TwoWordsSetAsCloseAsLettersArePartedWhenEachStandsUnderItsOwnNote()
    {
        Assert.True(PageLyrics.UnderOwnNotes(102, 161, [40f, 100f, 160f, 220f], 20));
        // Both halves under the same note, or one of them between two notes: one syllable
        Assert.False(PageLyrics.UnderOwnNotes(92, 108, [40f, 100f, 160f], 20));
        Assert.False(PageLyrics.UnderOwnNotes(100, 130, [40f, 100f, 160f], 20));
    }

    [Fact]
    public void WordsAreWrittenOnMoreThanOneStaff()
    {
        static string N(string step, int x, int staff) =>
            $"<note default-x=\"{x}\"><pitch><step>{step}</step><octave>4</octave></pitch><duration>1</duration><voice>{staff}</voice><type>quarter</type><staff>1</staff></note>";
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part>"
            + "<score-part id=\"P2\"><part-name>O</part-name></score-part></part-list>"
            + "<part id=\"P1\"><measure number=\"1\" width=\"200\"><attributes><divisions>1</divisions></attributes>" + N("G", 30, 1) + N("A", 130, 1) + "</measure></part>"
            + "<part id=\"P2\"><measure number=\"1\" width=\"200\"><attributes><divisions>1</divisions></attributes>" + N("C", 30, 1) + N("D", 80, 1) + N("E", 130, 1) + "</measure></part></score-partwise>";
        var (written, unplaced) = StanzaWords.WritePage(Encoding.UTF8.GetBytes(xml),
        [
            (0, 1, [new(0, 0, 2, "Cre", true), new(0, 1, 2, "do", false)]),
            (1, 1, [new(0, 0, 1, "Tu", false), new(0, 1, 1, "sei", false), new(0, 2, 1, "la", false)]),
        ]);
        Assert.Equal(0, unplaced);
        var doc = StanzaWords.Parse(written);
        string Words(int part) => string.Join(" ", doc.Root!.Elements("part").ElementAt(part).Descendants("lyric").Select(l => l.Attribute("number")!.Value + ":" + l.Element("text")!.Value));
        Assert.Equal("2:Cre 2:do", Words(0));
        Assert.Equal("1:Tu 1:sei 1:la", Words(1));
    }

    [Fact]
    public void EachChunkGoesUnderItsNoteAndHeldNotesStayBare()
    {
        // Notes every 100 pixels; the third is the second note of a held syllable
        float[] notes = [100, 200, 300, 400, 500];
        Assert.Equal([0, 1, 3, 4], PageLyrics.Place([104f, 196f, 395f, 508f], notes, 20));
        // More chunks than notes: the one furthest from any note is left without
        Assert.Equal([0, 1, -1], PageLyrics.Place([100f, 205f, 290f], [100f, 200f], 20));
    }

    [Fact]
    public void TheBarsOfTheFileAreFoundOnThePageByTheirWidth()
    {
        // The page has five bars; the file lost the third (Audiveris could not write it)
        Assert.Equal([0, 1, 3, 4], PageLyrics.AlignBars([300, 180, 240, 200, 150], [300, 181, 199, 150]));
        // Two hymns on a page, the file is the second
        Assert.Equal([2, 3], PageLyrics.AlignBars([300, 180, 240, 200], [241, 200]));
    }

    private static string Note(string step, int x, string voice = "1") =>
        $"<note default-x=\"{x}\"><pitch><step>{step}</step><octave>4</octave></pitch><duration>1</duration><voice>{voice}</voice><type>quarter</type>"
        + "<lyric number=\"1\"><syllabic>single</syllabic><text>old</text></lyric></note>";

    [Fact]
    public void TheWordsOfThePageReplaceTheOldOnesOnTheirNotes()
    {
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
            + "<part id=\"P1\"><measure number=\"1\" width=\"200\"><attributes><divisions>1</divisions></attributes>"
            + Note("G", 30) + Note("A", 80) + Note("B", 130)
            + "<backup><duration>3</duration></backup>" + Note("D", 30, "2") + Note("E", 80, "2") + Note("F", 130, "2") + "</measure></part></score-partwise>";
        byte[] music = Encoding.UTF8.GetBytes(xml);

        Assert.Equal([200f], StanzaWords.MeasureWidths(music));
        var notes = StanzaWords.PageNotes(music, 0, 1);
        Assert.Equal([(0, 0, 30f), (0, 1, 80f), (0, 2, 130f)], notes.Select(n => (n.Measure, n.Column, n.X)));

        var (written, unplaced) = StanzaWords.WritePage(music, 0, 1,
        [
            new(0, 0, 1, "quan", true), new(0, 1, 1, "do", false), new(0, 2, 1, "è‿il", false),
            new(0, 0, 2, "Si", true), new(0, 2, 2, "gnor", false),
        ]);
        Assert.Equal(0, unplaced);
        Assert.Equal(["quan-do è‿il", "Si-_ gnor"], StanzaWords.Read(written));
    }
}
