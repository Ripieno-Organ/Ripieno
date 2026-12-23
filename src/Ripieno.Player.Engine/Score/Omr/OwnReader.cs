using Ripieno.Reader;
using SkiaSharp;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>What Ripieno's own reader made of the pages of a scan: the score it wrote, how sure it is, and the pages as it saw them.</summary>
public sealed class OwnReading
{
    /// <summary>The MusicXML as read (to be cleaned and checked by <see cref="OmrScoreCheck"/>).</summary>
    public required string MusicXmlPath { get; init; }
    public required int Bars { get; init; }
    /// <summary>Bars where a voice does not fill its bar: the sign of a note read wrong.</summary>
    public required int OddBars { get; init; }
    /// <summary>Lengths the bar put right (a flag lost, a letter taken for one).</summary>
    public required int Repairs { get; init; }
    public required double Seconds { get; init; }
    internal IReadOnlyList<PageSheet> Sheets { get; init; } = [];
    internal IReadOnlyList<PageInk> Inks { get; init; } = [];
}

/// <summary>
/// A scan read by Ripieno's own reader (src/Ripieno.Reader, 17-18 Nov 2026; Audiveris left the program on 18 Nov): a
/// second a page, and the bars checked as a musician reads them. The words are then read from the same pages by
/// <see cref="PageLyrics"/>, on the reader's own staves, bars and note heads.
/// </summary>
public static class OwnReader
{
    /// <summary>
    /// Reads <paramref name="images"/> (the pages of one piece, in order) and writes «<paramref name="title"/>.musicxml» in
    /// <paramref name="outputDir"/>. Throws <see cref="InvalidDataException"/> when a picture cannot be opened or shows no staff.
    /// </summary>
    public static OwnReading Read(IReadOnlyList<string> images, string outputDir, string title, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var pages = new List<PageReading>();
        for (int i = 0; i < images.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            using var bitmap = SKBitmap.Decode(images[i]) ?? throw new InvalidDataException(L.F("Non riesco ad aprire l'immagine {0}", Path.GetFileName(images[i])));
            pages.Add(BestOf(bitmap));
            progress?.Report((i + 1.0) / images.Count);
        }
        if (pages.All(p => p.Systems.Count == 0)) throw new InvalidDataException(L.T("Nella pagina non trovo pentagrammi."));
        var piece = Piece.From(pages);
        Directory.CreateDirectory(outputDir);
        string path = Path.Combine(outputDir, title + ".musicxml");
        piece.ToMusicXml(title).Save(path);
        return new OwnReading
        {
            MusicXmlPath = path, Bars = piece.Bars.Count, OddBars = piece.Bars.Count(b => b.IsOdd), Repairs = piece.Bars.Sum(b => b.Repairs.Count),
            Seconds = clock.Elapsed.TotalSeconds,
            Sheets = pages.Select((p, i) => Sheet(p, i, piece)).ToList(),
            Inks = pages.Select(p => PageInk.From(p.Ink.Width, p.Ink.Height, p.Ink.Bits)).ToList(),
        };
    }

    /// <summary>Staff lines this close or closer (pixels) are a small print: the page is read enlarged as well.</summary>
    private const int SmallPrint = 10;

    /// <summary>
    /// The page read from the picture as it is and, when the print is small (a screen capture) or shows no staff, from
    /// copies twice as large: the reading with more staves wins, then the one with fewer bars that do not add up, then
    /// the enlarged one. Measured 7 Dec 2026 on captures shrunk to interlines of 5-12 px: at 7-9 px the copy as it is
    /// loses or adds three times the notes of the enlarged one, though its staves are found; at 11 px and more it reads better.
    /// </summary>
    private static PageReading BestOf(SKBitmap bitmap)
    {
        var page = PageReading.Read(bitmap);
        if (page.Systems.Count > 0 && page.Interline > SmallPrint) return page;
        var best = (Page: page, Score: Score(page));
        foreach (bool faint in (bool[])[false, true])
        {
            using var large = Enlarged(bitmap, faint);
            var again = PageReading.Read(large);
            var score = Score(again);
            // (the copy for faint lines only when it finds more staves: its hard threshold thickens the signs)
            if (faint ? score.Staves > best.Score.Staves : score.Staves > best.Score.Staves || score.Staves == best.Score.Staves && score.Odd <= best.Score.Odd)
                best = (again, score);
        }
        return best.Page;
    }

    private static (int Staves, int Odd) Score(PageReading page) =>
        (page.Systems.Sum(s => s.Staves.Count), page.Systems.Count == 0 ? 0 : Piece.From([page]).Bars.Count(b => b.IsOdd));

    /// <summary>
    /// The picture twice as large. <paramref name="faint"/>: every pixel darker than light grey is ink - a screen capture
    /// of a small score (6 Dec 2026, «Pastori della montagna» from Firefox, interline ~10 px) has staff lines one pixel
    /// spread grey over two rows, lighter than the reader's ink threshold, so no staff is found.
    /// </summary>
    private static SKBitmap Enlarged(SKBitmap bitmap, bool faint)
    {
        var info = new SKImageInfo(bitmap.Width * 2, bitmap.Height * 2, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var large = bitmap.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (!faint) return large;
        var pixels = large.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            pixels[i] = c.Red + c.Green + c.Blue < 3 * 200 ? SKColors.Black : SKColors.White;
        }
        large.Pixels = pixels;
        return large;
    }

    /// <summary>
    /// The words of <paramref name="target"/> (the reading cleaned) read from the pages; null when the Paddle models are
    /// missing. The score is written again only when words were found.
    /// </summary>
    public static LyricRefinement? ReadWords(OwnReading reading, string target, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (!PaddleOcr.IsAvailable) return null;
        var result = PageLyrics.Read(reading.Sheets, n => n >= 1 && n <= reading.Inks.Count ? reading.Inks[n - 1] : null,
            StanzaWords.LoadMusic(target), PaddleOcr.Shared, progress, cancel);
        cancel.ThrowIfCancellationRequested();
        if (result.SyllablesChanged + result.SyllablesAdded > 0) StanzaWords.SaveMusic(target, result.Music);
        return result;
    }

    /// <summary>A page as <see cref="PageLyrics"/> wants it: every staff is a part of the file, the bars are those of the piece.</summary>
    private static PageSheet Sheet(PageReading page, int index, Piece piece)
    {
        int inter = page.Interline, id = 0;
        var parts = piece.Parts();   // (the two staves of a keyboard are one part of the file)
        var systems = new List<PageSystem>();
        for (int s = 0; s < page.Systems.Count; s++)
        {
            var staves = new List<PageStaff>();
            var heads = new List<(int Staff, float X)>();
            int[] map = piece.StavesOf(page.Systems[s]);   // staff of the system -> staff of the piece
            for (int n = 0; n < page.Systems[s].Staves.Count; n++)
            {
                var read = page.Systems[s].Staves[n];
                var staff = read.Staff;
                var columns = Enumerable.Range(0, Math.Max(2, (staff.Right - staff.Left) / inter + 1)).Select(k => Math.Min(staff.Right, staff.Left + k * inter))
                    .Append(staff.Right).Distinct().ToList();
                int staffId = ++id;
                staves.Add(new PageStaff(staffId, parts.FindIndex(g => map[n] >= g.First && map[n] < g.First + g.Count), staff.Left, staff.Right,
                    columns.Select(x => ((float)x, (float)staff.Top(x))).ToArray(), columns.Select(x => ((float)x, (float)staff.Bottom(x))).ToArray()));
                heads.AddRange(read.Heads.Select(h => (staffId, (float)h.X)));
            }
            var bars = piece.Bars.Where(b => b.Page == index && b.System == s).Select(b => ((int)Math.Round(b.Left), (int)Math.Round(b.Right))).ToList();
            // (a psalm tone, a reciting note: more syllables than notes, see PageLyrics.Recite)
            bool recited = page.Systems[s].Chant || piece.Bars.Any(b => b.Page == index && b.System == s && b.Free);
            systems.Add(new PageSystem(s + 1, staves, bars, heads, recited));
        }
        return new PageSheet(index + 1, inter, Math.Max(2, page.Line + 2), systems);
    }
}
