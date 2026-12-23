using System.Globalization;
using System.Text;
using Ripieno.Reader;
using SkiaSharp;

/// <summary>
/// The light bench for a whole book: every page picture of <c>&lt;folder&gt;\pagine</c> read one at a time, only its
/// listing written to <c>letture\</c> and one line of the table <c>libro.txt</c> (written after every page, so a crash
/// loses nothing). A page that makes the reader throw is a line with the message, the round goes on. A page with no
/// system is not music (index, text, blank) and is kept out of the totals.
/// With <c>--figure p032,p051</c> only those pages are read again and their check pictures (page + one per system)
/// written to <c>letture\</c>; the table is not touched.
/// </summary>
internal static class Book
{
    private const string Header = "pagina   s    sistemi righi        battute accordi  non tornano  corretti  battute che non tornano / eccezione";

    public static int Run(string folder, string[] args)
    {
        string outDir = Path.Combine(folder, "letture");
        Directory.CreateDirectory(outDir);
        var files = Directory.EnumerateFiles(Path.Combine(folder, "pagine"), "*.png").Order().ToList();
        int figures = Array.IndexOf(args, "--figure");
        if (figures >= 0 && figures + 1 < args.Length)
        {
            var wanted = args[figures + 1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files.Where(f => wanted.Contains(Path.GetFileNameWithoutExtension(f))))
                Figures(file, outDir);
            return 0;
        }

        string tablePath = Path.Combine(folder, "libro.txt");
        File.WriteAllText(tablePath, Header + Environment.NewLine);
        Console.WriteLine(Header);
        int music = 0, clean = 0, bars = 0, oddBars = 0, crashed = 0, keys = 0, counts = 0;
        double seconds = 0;
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file), line;
            try
            {
                using var bitmap = SKBitmap.Decode(file) ?? throw new InvalidDataException("immagine illeggibile");
                var page = PageReading.Read(bitmap);
                var piece = Piece.From([page]);
                Times(page, name, Path.Combine(folder, "tempi"));
                File.WriteAllText(Path.Combine(outDir, name + ".txt"), page.Describe() + piece.Describe(places: true));
                int chords = piece.Bars.Sum(b => b.Staves.Sum(s => s.Count));
                var odd = Enumerable.Range(0, piece.Bars.Count).Where(m => piece.Bars[m].IsOdd).Select(m => m + 1).ToList();
                if (page.Systems.Count > 0)
                {
                    music++;
                    bars += piece.Bars.Count;
                    oddBars += odd.Count;
                    seconds += page.Seconds;
                    if (odd.Count == 0 && piece.Bars.Count > 0) clean++;
                }
                line = string.Create(CultureInfo.InvariantCulture,
                    $"{name,-8} {page.Seconds,4:0.0} {page.Systems.Count,6} {string.Join("+", page.Systems.Select(s => s.Staves.Count)),-12} {piece.Bars.Count,7} {chords,7} {odd.Count,10} {piece.Bars.Sum(b => b.Repairs.Count),10}  {string.Join(",", odd)}");
                // What the bars that add up do not show: a false staff, a key signature read wrong on one staff
                if (page.Systems.Any(s => s.Staves.Select(f => f.Fifths).Distinct().Count() > 1)) { line += "  ARMATURE DIVERSE"; keys++; }
                if (page.Systems.Select(s => s.Staves.Count).Distinct().Count() > 1) { line += "  RIGHI DIVERSI"; counts++; }
            }
            catch (Exception e)
            {
                crashed++;
                line = $"{name,-8} ECCEZIONE {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")} @ {e.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}";
            }
            File.AppendAllText(tablePath, line + Environment.NewLine);
            Console.WriteLine(line);
            // One page at a time on a PC short of RAM: give the page's arrays back before the next one
            GC.Collect();
        }
        string total = string.Create(CultureInfo.InvariantCulture,
            $"pagine {files.Count}, di musica {music}, con tutte le battute a posto {clean}, battute {bars}, che non tornano {oddBars}, eccezioni {crashed}, secondi di lettura {seconds:0}, pagine con armature diverse tra i righi {keys}, con sistemi di righi diversi {counts}");
        File.AppendAllText(tablePath, total + Environment.NewLine);
        Console.WriteLine(total);
        return 0;
    }

    /// <summary>The check picture of the page and one per system, as the bench writes them.</summary>
    private static void Figures(string file, string outDir)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        using var bitmap = SKBitmap.Decode(file);
        var page = PageReading.Read(bitmap);
        var piece = Piece.From([page]);
        Times(page, name, Path.Combine(Path.GetDirectoryName(outDir)!, "tempi"));
        File.WriteAllText(Path.Combine(outDir, name + ".txt"), page.Describe() + piece.Describe(places: true));
        using var picture = page.Picture();
        Save(picture, Path.Combine(outDir, name + ".png"));
        for (int s = 0; s < page.Systems.Count; s++)
        {
            var staves = page.Systems[s].Staves;
            int x = (staves[0].Staff.Left + staves[0].Staff.Right) / 2, margin = 9 * page.Interline;
            int top = Math.Max(0, (int)staves[0].Staff.Top(x) - margin), bottom = Math.Min(picture.Height, (int)staves[^1].Staff.Bottom(x) + margin);
            using var crop = new SKBitmap(picture.Width, bottom - top);
            using (var canvas = new SKCanvas(crop)) canvas.DrawBitmap(picture, 0, -top);
            Save(crop, Path.Combine(outDir, string.Create(CultureInfo.InvariantCulture, $"{name}-s{s + 1}.png")));
        }
        Console.WriteLine(name);
    }

    /// <summary>Every time signature found on the page, cut out as a small picture (to see what the figures look like).</summary>
    private static void Times(PageReading page, string name, string outDir)
    {
        Directory.CreateDirectory(outDir);
        for (int s = 0; s < page.Systems.Count; s++)
            for (int n = 0; n < page.Systems[s].Staves.Count; n++)
            {
                var staff = page.Systems[s].Staves[n];
                if (staff.Time is not { } time) continue;
                int inter = page.Interline, left = Math.Max(0, (int)time.Left - inter), right = Math.Min(page.Ink.Width - 1, (int)time.Right + inter);
                int top = Math.Max(0, (int)staff.Staff.Top(time.Left) - inter), bottom = Math.Min(page.Ink.Height - 1, (int)staff.Staff.Bottom(time.Left) + inter);
                using var crop = new SKBitmap(right - left + 1, bottom - top + 1, SKColorType.Bgra8888, SKAlphaType.Opaque);
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++)
                        crop.SetPixel(x - left, y - top, page.Clean[x, y] ? SKColors.Black : page.Ink[x, y] ? SKColors.LightGray : SKColors.White);
                Save(crop, Path.Combine(outDir, string.Create(CultureInfo.InvariantCulture, $"{name}-s{s + 1}-r{n + 1}-b{staff.BeatType}.png")));
            }
    }

    private static void Save(SKBitmap picture, string path)
    {
        using var data = picture.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
