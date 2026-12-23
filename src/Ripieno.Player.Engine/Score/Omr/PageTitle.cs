using System.Globalization;
using SkiaSharp;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// The title of a hymn read from the top of its scanned page (8 Nov 2026, user: the canto must be named by what the page says, not by the
/// file «zx-80»): the biggest line of text above the staves, made of capitals in the books («MAGNIFICAT *»), written
/// «Magnificat».
/// </summary>
public static class PageTitle
{
    /// <summary>The title in the picture (a PNG of the part of the page above the staves), or null when none is found or PaddleOCR is not installed.</summary>
    public static string? Read(byte[] header)
    {
        if (!PaddleOcr.IsAvailable) return null;
        using var bitmap = SKBitmap.Decode(header);
        if (bitmap == null) return null;
        var lines = PaddleOcr.Shared.Read(bitmap).Where(l => l.Confidence >= 0.5f && l.Text.Count(char.IsLetter) >= 4).ToList();
        if (lines.Count == 0) return null;
        // The title is the tallest text of the header (the credits and the tempo are smaller)
        var biggest = lines.OrderByDescending(l => l.Box.Height * Math.Min(1.0, l.Text.Length / 8.0)).First();
        return Format(biggest.Text);
    }

    /// <summary>«  MAGNIFICAT * » -> «Magnificat»; a title already in lower case is kept as it is.</summary>
    public static string Format(string text)
    {
        string t = text.Trim().Trim('*', '.', ',', ':', ';', '-', '–', '—', '«', '»', '"', '\'', ' ');
        if (t.Length == 0) return "";
        bool allCaps = t.Where(char.IsLetter).All(char.IsUpper);
        if (allCaps)
        {
            t = CultureInfo.GetCultureInfo("it-IT").TextInfo.ToLower(t);
            t = char.ToUpper(t[0], CultureInfo.GetCultureInfo("it-IT")) + t[1..];
        }
        return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ");
    }
}
