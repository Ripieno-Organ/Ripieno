using System.Globalization;
using System.Xml.Linq;
using Ripieno.Player.Engine.Score.Omr;
using Ripieno.Reader;
using SkiaSharp;

namespace Ripieno.Player.Tests;

/// <summary>
/// Ripieno's own score reader (18 Nov 2026) on a page drawn here: the book the reader was tuned on cannot be in the
/// repository, so the tests draw their own staff, heads, stems and bar lines and ask for the notes back.
/// </summary>
public class OwnReaderTests
{
    private const int Inter = 20, Line = 3, Left = 150, Right = 1500, Top = 300;

    /// <summary>A staff with bar lines at <paramref name="bars"/> and the notes given as (column, half-interline step above the bottom line, hollow).</summary>
    private static SKBitmap Page(int[] bars, (int X, int Step, bool Void)[] notes)
    {
        var bitmap = new SKBitmap(1650, 800, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var ring = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        for (int k = 0; k < 5; k++) canvas.DrawRect(Left, Top + k * Inter - Line / 2f, Right - Left, Line, ink);
        foreach (int x in bars.Append(Left).Append(Right - Line)) canvas.DrawRect(x, Top - Line / 2f, Line, 4 * Inter + Line, ink);
        foreach (var (x, step, hollow) in notes)
        {
            float y = Top + 4 * Inter - step * Inter / 2f;
            canvas.Save();
            canvas.RotateDegrees(-20, x, y);
            if (hollow) canvas.DrawOval(x, y, Inter * 0.56f, Inter * 0.36f, ring);
            else canvas.DrawOval(x, y, Inter * 0.62f, Inter * 0.44f, ink);
            canvas.Restore();
            // stem up, on the right of the head
            canvas.DrawRect(x + Inter * 0.56f - Line, y - 3.5f * Inter, Line, 3.5f * Inter, ink);
        }
        return bitmap;
    }

    private static readonly int[] Bars = [820];
    private static readonly (int X, int Step, bool Void)[] Notes =
    [
        (330, 2, false), (450, 3, false), (570, 4, false), (690, 2, false),   // second line, second space, third line, second line
        (950, 4, true), (1220, 2, true),                                        // third and second line, half notes
    ];

    [Fact]
    public void ADrawnStaffIsReadNoteForNote()
    {
        using var bitmap = Page(Bars, Notes);
        var piece = Piece.From([PageReading.Read(bitmap)]);
        // (no clef is drawn: the reader names the notes as in the bass clef)
        string listing = piece.Describe();
        Assert.True(piece.Bars.Count == 2, listing);
        Assert.Equal(4, piece.BarLength);
        Assert.True(listing.Contains("B2:1 C3:1 D3:1 B2:1", StringComparison.Ordinal), listing);
        Assert.Contains("D3:2 B2:2", listing);
        Assert.DoesNotContain(piece.Bars, b => b.IsOdd);
    }

    [Fact]
    public void AHeadStandingOnItsLedgerLineIsNamedFromThatLine()
    {
        // As old engravings print it: the ledger line a little further from the staff than a staff line would be,
        // and a tall head standing on it. Measured from the staff alone the head lies nearer the next line up (E4).
        using var bitmap = Page([], [(330, 2, false), (450, 3, false)]);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill };
            float x = 700, ledger = Top - Inter - 3, y = ledger - 13;
            canvas.DrawRect(x - Inter, ledger - Line / 2f, 2 * Inter, Line, ink);
            canvas.Save();
            canvas.RotateDegrees(-20, x, y);
            canvas.DrawOval(x, y, Inter * 0.62f, Inter * 0.44f, ink);
            canvas.Restore();
            canvas.DrawRect(x + Inter * 0.56f - Line, y - 3.5f * Inter, Line, 3.5f * Inter, ink);
        }
        string listing = Piece.From([PageReading.Read(bitmap)]).Describe();
        Assert.True(listing.Contains("B2:1 C3:1 D4:1", StringComparison.Ordinal), listing);
    }

    [Fact]
    public void ABreveBetweenItsWallsAndASecondOfWholeNotesAreChords()
    {
        // Psalm tones: the reciting chord is a breve «|8|», two hollow heads a third apart between two walls that are
        // no stems (each head an interline from either wall); and two voices a second apart are two whole notes side
        // by side, one chord and not two notes one after the other
        using var bitmap = Page([820], [(330, 2, false), (450, 3, false), (570, 4, false), (690, 2, false)]);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill };
            using var ring = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5 };
            float Y(int step) => Top + 4 * Inter - step * Inter / 2f;
            foreach (int step in new[] { 5, 1 }) canvas.DrawOval(1000, Y(step), Inter * 0.7f, Inter * 0.38f, ring);
            foreach (int wall in new[] { -1, 1 }) canvas.DrawRect(1000 + wall * Inter - Line / 2f, Y(5) - Inter, Line, Y(1) - Y(5) + 2 * Inter, ink);
            canvas.DrawOval(1300, Y(3), Inter * 0.7f, Inter * 0.38f, ring);
            canvas.DrawOval(1300 + 1.55f * Inter, Y(2), Inter * 0.7f, Inter * 0.38f, ring);
        }
        string listing = Piece.From([PageReading.Read(bitmap)]).Describe();
        Assert.True(listing.Contains("E3+A2:4", StringComparison.Ordinal), listing);
        Assert.True(listing.Contains("C3+B2:4", StringComparison.Ordinal), listing);
    }

    [Fact]
    public void ABreveAloneBetweenItsShortWallsIsANote()
    {
        // «|o|»: the two walls are as short as the upright of a letter, but a letter has no such stroke on both sides of its hole
        using var bitmap = Page([820], [(330, 2, false), (450, 3, false), (570, 4, false), (690, 2, false)]);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill };
            using var ring = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5 };
            float y = Top + 4 * Inter - 3 * Inter / 2f;
            canvas.DrawOval(1100, y, Inter * 0.7f, Inter * 0.38f, ring);
            foreach (int wall in new[] { -1, 1 }) canvas.DrawRect(1100 + wall * Inter - Line / 2f, y - 0.8f * Inter, Line, 1.6f * Inter, ink);
        }
        string listing = Piece.From([PageReading.Read(bitmap)]).Describe();
        Assert.True(listing.Contains("C3:4", StringComparison.Ordinal), listing);
    }

    [Fact]
    public void WithoutATimeSignatureABarIsAsLongAsItsNotes()
    {
        // A hymn without metre: the middle bar holds six quarters, the others four. No note is cut to make it fit
        var notes = new[] { 230, 300, 370, 440, 580, 650, 720, 790, 860, 930, 1100, 1170, 1240, 1310 }.Select(x => (x, 2, false)).ToArray();
        using var bitmap = Page([520, 1040], notes);
        var piece = Piece.From([PageReading.Read(bitmap)]);
        string listing = piece.Describe();
        Assert.False(piece.Metered, listing);
        Assert.True(piece.Bars.Count == 3, listing);
        Assert.Equal(6, piece.Bars[1].Length);
        Assert.DoesNotContain(piece.Bars, b => b.IsOdd || b.Repairs.Count > 0);
        Assert.All(piece.Bars.SelectMany(b => b.Staves[0]), c => Assert.Equal(1, c.Quarters));
    }

    [Fact]
    public void ARepeatSignEndsTheRepeatInTheScore()
    {
        using var bitmap = Page(Bars, Notes);
        using (var canvas = new SKCanvas(bitmap))
        using (var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill })
        {
            // :| at the bar line: two dots in the middle spaces, a thin stroke, a thick one
            canvas.DrawCircle(786, Top + 1.5f * Inter, 4, ink);
            canvas.DrawCircle(786, Top + 2.5f * Inter, 4, ink);
            canvas.DrawRect(802, Top - Line / 2f, Line, 4 * Inter + Line, ink);
            canvas.DrawRect(812, Top - Line / 2f, 11, 4 * Inter + Line, ink);
        }
        var piece = Piece.From([PageReading.Read(bitmap)]);
        Assert.True(piece.Bars[0].RepeatEnd, piece.Describe());
        Assert.False(piece.Bars[1].RepeatEnd);
        var repeat = Assert.Single(piece.ToMusicXml("prova").Descendants("repeat"));
        Assert.Equal("backward", (string)repeat.Attribute("direction")!);
        Assert.Equal("1", (string)repeat.Parent!.Parent!.Attribute("number")!);
    }

    [Fact]
    public void TheTwoStavesOfAKeyboardAreOnePart()
    {
        // A voice over an organ: the brace joins the second staff to the third
        var piece = new Piece { Clefs = ['G', 'G', 'F'], Fifths = [0, 0, 0], Keyboards = [1] };
        Assert.Equal([(0, 1), (1, 2)], piece.Parts());
        // ...and a piece whose staves are all alone has a part each
        Assert.Equal(3, new Piece { Clefs = ['G', 'G', 'F'], Fifths = [0, 0, 0] }.Parts().Count);
    }

    [Fact]
    public void TheScoreSaysWhereEveryNoteIsPrinted()
    {
        using var bitmap = Page(Bars, Notes);
        var page = PageReading.Read(bitmap);
        var xml = Piece.From([page]).ToMusicXml("prova");
        var measures = xml.Descendants("measure").ToList();
        // The words are set under the notes by these: the bar as wide as on the page, each head at its place in it
        Assert.All(measures, m => Assert.True((double)m.Attribute("width")! > 20));
        var first = measures[0].Elements("note").Where(n => n.Element("rest") == null).Select(n => (double)n.Attribute("default-x")!).ToList();
        Assert.Equal(4, first.Count);
        // heads 120 px apart with a staff space of 20 px: 60 tenths
        for (int i = 1; i < first.Count; i++) Assert.InRange(first[i] - first[i - 1], 56, 64);
    }

    [Fact]
    public void TheReadingOfAFileGivesTheWordsItsPages()
    {
        string folder = Path.Combine(Path.GetTempPath(), "RipienoOwnReaderTests-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        try
        {
            string png = Path.Combine(folder, "pagina.png");
            using (var bitmap = Page(Bars, Notes))
            using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100))
                File.WriteAllBytes(png, data.ToArray());
            var reading = OwnReader.Read([png], Path.Combine(folder, "out"), "pagina");
            Assert.Equal(2, reading.Bars);
            Assert.Equal(0, reading.OddBars);
            // The pages as the words are read on them: one sheet, one system, as many bars as the file has, a head per note
            var system = Assert.Single(Assert.Single(reading.Sheets).Systems);
            Assert.Equal(XDocument.Load(reading.MusicXmlPath).Descendants("measure").Count(), system.Bars.Count);
            Assert.Equal(Notes.Length, system.Heads.Count);
            // ...and the file passes the check every reading goes through
            string target = Path.Combine(folder, "pagina.mxl");
            var report = OmrScoreCheck.CleanAndCheck(reading.MusicXmlPath, target);
            Assert.Empty(report.Doubts);
            Assert.Equal(6, report.Notes);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void APictureWithoutStavesIsRefused()
    {
        string png = Path.Combine(Path.GetTempPath(), "RipienoOwnReaderTests-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".png");
        try
        {
            using (var bitmap = new SKBitmap(600, 400, SKColorType.Bgra8888, SKAlphaType.Opaque))
            {
                bitmap.Erase(SKColors.White);
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(png, data.ToArray());
            }
            Assert.Throws<InvalidDataException>(() => OwnReader.Read([png], Path.GetTempPath(), "vuota"));
        }
        finally { File.Delete(png); }
    }

    [Fact]
    public void JoinedLettersOfAPdfAreLettersAgain()
    {
        // «Inno alla Madonna di Czestochowa» (18 Nov 2026): the PDF holds «af» + U+FB01 + «dare»
        Assert.Equal("affidare", Ripieno.Player.Engine.Score.Pdf.PdfScoreReader.Letters("afﬁdare"));
        Assert.Equal("figlio! e‿il", Ripieno.Player.Engine.Score.Pdf.PdfScoreReader.Letters("ﬁglio! e‿il"));
    }

    [Fact]
    public void AHalfRestWithADotLastsThreeQuarters()
    {
        using var bitmap = Page(Bars, [.. Notes.Take(4), (1300, 2, false)]);
        using (var canvas = new SKCanvas(bitmap))
        using (var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill })
        {
            // the block sits on the middle line, its dot in the same space just right of it
            canvas.DrawRect(950, Top + 1.5f * Inter, 1.3f * Inter, 0.5f * Inter, ink);
            canvas.DrawCircle(950 + 1.3f * Inter + 0.7f * Inter, Top + 1.5f * Inter, 0.24f * Inter, ink);
        }
        var piece = Piece.From([PageReading.Read(bitmap)]);
        string listing = piece.Describe();
        Assert.True(listing.Contains("p:3 B2:1", StringComparison.Ordinal), listing);
        Assert.DoesNotContain(piece.Bars, b => b.IsOdd || b.Repairs.Count > 0);
    }
}
