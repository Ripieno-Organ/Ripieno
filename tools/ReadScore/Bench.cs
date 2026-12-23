using System.Globalization;
using System.Text;
using Ripieno.Reader;
using SkiaSharp;

/// <summary>
/// The bench: every page picture of a folder read, with its check picture and listing written to <c>letture\</c> and a
/// table of how the reading went. A page whose reading was checked by eye has its right listing in <c>attese\</c>
/// (same name, .txt): from then on every chord that differs from it is counted, so a change to the reader shows at once
/// what it broke and what it mended.
/// </summary>
internal static class Bench
{
    public static int Run(string folder)
    {
        string outDir = Path.Combine(folder, "letture"), expectedDir = Path.Combine(folder, "attese");
        Directory.CreateDirectory(outDir);
        var table = new StringBuilder();
        table.AppendLine("pagina   s    sistemi righi battute accordi  non tornano  corretti  diversi dall'atteso");
        int wrongTotal = 0, checkedPages = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(folder, "pagine"), "*.png").Order())
        {
            string name = Path.GetFileNameWithoutExtension(file);
            using var bitmap = SKBitmap.Decode(file);
            var page = PageReading.Read(bitmap);
            var piece = Piece.From([page]);
            string listing = piece.Describe();
            File.WriteAllText(Path.Combine(outDir, name + ".txt"), page.Describe() + listing);
            piece.ToMusicXml(name).Save(Path.Combine(outDir, name + ".musicxml"));
            using (var picture = page.Picture())
            {
                Save(picture, Path.Combine(outDir, name + ".png"));
                // One picture per system too, large enough to check every note by eye
                for (int s = 0; s < page.Systems.Count; s++)
                {
                    var staves = page.Systems[s].Staves;
                    int x = (staves[0].Staff.Left + staves[0].Staff.Right) / 2, margin = 9 * page.Interline;
                    int top = Math.Max(0, (int)staves[0].Staff.Top(x) - margin), bottom = Math.Min(picture.Height, (int)staves[^1].Staff.Bottom(x) + margin);
                    using var crop = new SKBitmap(picture.Width, bottom - top);
                    using (var canvas = new SKCanvas(crop)) canvas.DrawBitmap(picture, 0, -top);
                    Save(crop, Path.Combine(outDir, string.Create(CultureInfo.InvariantCulture, $"{name}-s{s + 1}.png")));
                }
            }
            int chords = piece.Bars.Sum(b => b.Staves.Sum(s => s.Count));
            // A bar does not add up when one of its voices does not fill it from its first chord to the end
            int odd = piece.Bars.Count(b => b.IsOdd);
            string expected = Path.Combine(expectedDir, name + ".txt");
            string differ = "-";
            if (File.Exists(expected))
            {
                int wrong = Differences(File.ReadAllLines(expected), listing.Split('\n'));
                differ = wrong.ToString(CultureInfo.InvariantCulture);
                wrongTotal += wrong;
                checkedPages++;
            }
            table.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{name,-8} {page.Seconds,4:0.0} {page.Systems.Count,6} {string.Join("+", page.Systems.Select(s => s.Staves.Count)),-7} {piece.Bars.Count,5} {chords,7} {odd,10} {piece.Bars.Sum(b => b.Repairs.Count),10}  {differ,8}"));
        }
        table.AppendLine(string.Create(CultureInfo.InvariantCulture, $"pagine verificate {checkedPages}, accordi diversi dall'atteso {wrongTotal}"));
        File.WriteAllText(Path.Combine(folder, "banco.txt"), table.ToString());
        Console.Write(table);
        return 0;
    }

    private static void Save(SKBitmap picture, string path)
    {
        using var data = picture.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    /// <summary>
    /// Chords of the reading that are not in the expected listing plus expected ones that were not read, voice line by
    /// voice line (a line is "  rigo N voce V: chord chord ..." under its "battuta N").
    /// </summary>
    private static int Differences(string[] expected, string[] read)
    {
        var a = Lines(expected);
        var b = Lines(read);
        int wrong = 0;
        foreach (string key in a.Keys.Union(b.Keys))
        {
            var want = a.GetValueOrDefault(key, []).ToList();
            var got = b.GetValueOrDefault(key, []).ToList();
            foreach (string chord in got.ToList())
                if (want.Remove(chord)) got.Remove(chord);
            // A chord read wrong is one mistake, not a missing one plus a stray one
            wrong += Math.Max(want.Count, got.Count);
        }
        return wrong;

        static Dictionary<string, string[]> Lines(string[] text)
        {
            var lines = new Dictionary<string, string[]>();
            string bar = "";
            foreach (string raw in text)
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("battuta ", StringComparison.Ordinal)) bar = line.Split(' ')[1];
                else if (line.StartsWith("  rigo ", StringComparison.Ordinal) && line.Contains(':'))
                    lines[bar + "/" + line[..line.IndexOf(':')].Trim()] = line[(line.IndexOf(':') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            }
            return lines;
        }
    }
}
