using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Ripieno.Avalonia;

/// <summary>
/// A blurred still picture of a part of the window, made once. A live BlurEffect over the console is worked out again
/// every time anything under it moves (keys pressed by a canto, the voices count): 5 Dec 2026, user: the score in «Canti»
/// went in jerks, audio-log said 12 frames a second against 60 in «Partitura», each frame drawn in 4 ms.
/// </summary>
internal static class FrozenBlur
{
    /// <summary>The picture of <paramref name="part"/> blurred by <paramref name="radius"/> (as BlurEffect.Radius), null when it has no size or cannot be drawn.</summary>
    public static Bitmap? Of(Control part, double radius)
    {
        double scale = TopLevel.GetTopLevel(part)?.RenderScaling ?? 1;
        int w = (int)Math.Ceiling(part.Bounds.Width * scale), h = (int)Math.Ceiling(part.Bounds.Height * scale);
        if (w <= 0 || h <= 0) return null;
        var dpi = new Vector(96 * scale, 96 * scale);
        try
        {
            using var shot = new RenderTargetBitmap(new PixelSize(w, h), dpi);
            shot.Render(part);
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var source = new SKBitmap(info);
            shot.CopyPixels(new PixelRect(0, 0, w, h), source.GetPixels(), source.ByteCount, source.RowBytes);
            var blurred = new WriteableBitmap(new PixelSize(w, h), dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var frame = blurred.Lock())
            using (var surface = SKSurface.Create(info, frame.Address, frame.RowBytes))
            {
                // Skia's sigma for the radius Avalonia's BlurEffect is given (radius x 1/sqrt 3 + 0.5, in device pixels)
                float sigma = (float)(radius * scale * 0.57735 + 0.5);
                using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp) };
                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.DrawBitmap(source, 0, 0, paint);
                surface.Canvas.Flush();
            }
            return blurred;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
