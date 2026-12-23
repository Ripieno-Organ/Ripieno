using SkiaSharp;

namespace Ripieno.Player.Services;

/// <summary>
/// The Avalonia twin of src/Ripieno.Player/Services/PdfPages.Wpf.cs: the pages of a PDF (drawn by the shared PdfPages.cs)
/// written as gray PNGs with SkiaSharp, the drawing library inside Avalonia.
/// </summary>
internal static partial class PdfPages
{
    private static partial void WriteGrayPng(byte[] bgra, int width, int height, double dpi, string path)
    {
        using var gray = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque));
        var pixels = Ripieno.Player.Views.SkiaScanPicture.GrayOf(bgra, width, height);
        nint rows = gray.GetPixels();
        for (int y = 0; y < height; y++)
            System.Runtime.InteropServices.Marshal.Copy(pixels, y * width, rows + y * gray.RowBytes, width);
        using var stream = File.Create(path);
        gray.Encode(stream, SKEncodedImageFormat.Png, 100);
    }
}
