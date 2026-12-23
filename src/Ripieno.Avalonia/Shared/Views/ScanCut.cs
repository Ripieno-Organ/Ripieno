using System.IO;
using Ripieno.Player.Engine.Score.Omr;

namespace Ripieno.Player.Views;

/// <summary>
/// A page picture as the cut needs it, whatever draws it: WPF's Bitmap in the WPF program, SkiaSharp in the Avalonia
/// one (19 Nov 2026). Only what <see cref="ScanCut"/> asks of a picture.
/// </summary>
internal interface IScanPicture
{
    int Width { get; }
    int Height { get; }
    /// <summary>The part <paramref name="x"/>,<paramref name="y"/>,<paramref name="width"/>,<paramref name="height"/> (inside the picture).</summary>
    IScanPicture Crop(int x, int y, int width, int height);
    /// <summary>One byte a pixel, rows of <see cref="Width"/> bytes: what the staff finder reads.</summary>
    byte[] Gray();
    /// <summary>The picture <paramref name="factor"/> times as big.</summary>
    IScanPicture Scaled(double factor);
    /// <summary>The picture as a PNG file's bytes.</summary>
    byte[] Png();
}

/// <summary>
/// What is done with the part of a page the organist chose (ScanCropper.Cut.cs until 19 Nov 2026, now shared with the
/// Avalonia program): cut, trimmed to the staves, its title read and kept beside the cut.
/// </summary>
internal static class ScanCut
{
    /// <summary>
    /// Two facing pages side by side: wider than tall AND no staff runs across the middle. 3 Dec 2026: a screen capture of one
    /// wide page (1695 x 788, systems from edge to edge) was taken for two pages, halved to 847 px and refused as too small.
    /// </summary>
    public static bool LooksTwoPages(IScanPicture picture) =>
        ScanChoice.LooksTwoPages(picture.Width, picture.Height) && !StaffCrossesMiddle(picture.Gray(), picture.Width, picture.Height);

    /// <summary>
    /// Thin dark rows (staff lines) running unbroken through a band in the middle of the picture: at least one staff's five.
    /// The gutter of a book is a dark band from top to bottom, one long run, not thin lines, so it does not count.
    /// </summary>
    internal static bool StaffCrossesMiddle(byte[] gray, int width, int height)
    {
        int half = Math.Max(4, width / 40), from = width / 2 - half, to = width / 2 + half;
        int lines = 0, run = 0;
        for (int y = 0; y <= height; y++)
        {
            bool dark = false;
            if (y < height)
            {
                int count = 0, row = y * width;
                for (int x = from; x < to; x++) if (gray[row + x] < 128) count++;
                dark = count >= (to - from) * 9 / 10;
            }
            if (dark) { run++; continue; }
            if (run is > 0 and <= 6) lines++;
            run = 0;
        }
        return lines >= 5;
    }

    /// <summary><paramref name="box"/> as whole pixels inside a picture of <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static (int X, int Y, int Width, int Height) Inside(PixelBox box, int width, int height)
    {
        int x = (int)box.X, y = (int)box.Y;
        int w = Math.Max(1, Math.Min(Math.Max(1, (int)box.Width), width - x));
        int h = Math.Max(1, Math.Min(Math.Max(1, (int)box.Height), height - y));
        return (x, y, w, h);
    }

    private static IScanPicture Part(IScanPicture source, PixelBox? chosen)
    {
        if (chosen is not { } c) return source;
        var (x, y, w, h) = Inside(c, source.Width, source.Height);
        return source.Crop(x, y, w, h);
    }

    /// <summary>The chosen part (or the whole page), cut down to the music itself.</summary>
    public static IScanPicture Chosen(IScanPicture source, PixelBox? chosen, bool handDrawn)
    {
        var cut = Part(source, chosen);
        // 8 Nov 2026, user: «quando ritaglio fa solo quello»: what the organist drew is used as drawn. Only a half page or a single
        // whole page is cut down to the staves; a two-page picture read whole stays whole (the two pages slope the other way
        // round and the music of one would be cut)
        bool single = chosen != null || !LooksTwoPages(source);
        return handDrawn || !single ? cut : Trimmed(cut);
    }

    /// <summary>
    /// The picture cut to the staves and the room round them (8 Nov 2026: the same hymn gave 36 doubtful bars from the whole page and 1 from
    /// the staves alone). The title, credits, page number and the dark edge of the book go; unchanged when no staves are found.
    /// </summary>
    public static IScanPicture Trimmed(IScanPicture picture)
    {
        try
        {
            int w = picture.Width, h = picture.Height;
            if (StaffRegion.Find(picture.Gray(), w, h) is { } box && (box.Width < w || box.Height < h))
                return picture.Crop(box.X, box.Y, box.Width, box.Height);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or OverflowException or InvalidOperationException)
        {
            Services.AudioLoadLog.AppendError("ritaglio automatico della musica", ex);
        }
        return picture;
    }

    /// <summary>
    /// The title above the staves of the part, read now (the cut may drop it) and kept as «nome.titolo.txt» beside the cut: the canto editor
    /// offers it as the canto's name. Nothing is written when no title is found or the OCR is not installed.
    /// </summary>
    private static void WriteTitle(IScanPicture source, PixelBox? chosen, string cutPng)
    {
        try
        {
            if (!PaddleOcr.IsAvailable) return;
            var part = Part(source, chosen);
            int w = part.Width, h = part.Height;
            // The header: everything above the first staff (a quarter of the part when no staff is found)
            int headerHeight = StaffRegion.Find(part.Gray(), w, h) is { } box ? box.Y : h / 4;
            if (headerHeight < 60) return;
            string? title = PageTitle.Read(part.Crop(0, 0, w, Math.Min(h, headerHeight)).Png());
            if (string.IsNullOrWhiteSpace(title)) return;
            File.WriteAllText(Path.ChangeExtension(cutPng, ".titolo.txt"), title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
        {
            Services.AudioLoadLog.AppendError("titolo della pagina non letto", ex);
        }
    }

    /// <summary>
    /// The chosen part (or the whole page) of <paramref name="imagePath"/> as a PNG in <paramref name="outputFolder"/>, at its own size
    /// (3 Dec 2026: the enlargement Audiveris needed made the thick lines of screen captures too thick for Ripieno's reader,
    /// and the organ's right-hand staff was lost); its title beside it. Returns the PNG's path.
    /// </summary>
    public static string Cut(IScanPicture source, PixelBox? chosen, bool handDrawn, string imagePath, string outputFolder)
    {
        var cut = Chosen(source, chosen, handDrawn);
        string target = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(imagePath) + ".png");
        // The folder first: the title was written before it existed and never kept («titolo della pagina non letto», 10 Nov 2026)
        Directory.CreateDirectory(outputFolder);
        WriteTitle(source, chosen, target);
        File.WriteAllBytes(target, cut.Png());
        return target;
    }
}
