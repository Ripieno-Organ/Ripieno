using System.Runtime.InteropServices;
using SkiaSharp;

namespace Ripieno.Player.Views;

/// <summary>
/// A scanned page as the shared cut (src/Ripieno.Player/Views/ScanCut.cs) sees it, on SkiaSharp: the Avalonia twin of the
/// WPF program's WpfScanPicture (ScanCropper.Cut.cs). Kept as blue-green-red-alpha pixels.
/// </summary>
internal sealed class SkiaScanPicture : IScanPicture, IDisposable
{
    private readonly SKBitmap _bitmap;

    private SkiaScanPicture(SKBitmap bitmap) => _bitmap = bitmap;

    /// <summary>The picture at <paramref name="path"/>; throws <see cref="NotSupportedException"/> when it cannot be read (a broken file).</summary>
    public static SkiaScanPicture Load(string path)
    {
        using var decoded = Ripieno.Player.Services.SkiaPictures.Decode(path) ?? throw new NotSupportedException(Path.GetFileName(path));
        return new SkiaScanPicture(Bgra(decoded));
    }

    private static SKBitmap Bgra(SKBitmap source)
    {
        var info = new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var copy = new SKBitmap(info);
        using (var canvas = new SKCanvas(copy))
        {
            canvas.Clear(SKColors.White);   // see-through parts as paper
            canvas.DrawBitmap(source, 0, 0);
        }
        return copy;
    }

    public int Width => _bitmap.Width;
    public int Height => _bitmap.Height;

    public IScanPicture Crop(int x, int y, int width, int height)
    {
        var part = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(part))
            canvas.DrawBitmap(_bitmap, new SKRect(x, y, x + width, y + height), new SKRect(0, 0, width, height));
        return new SkiaScanPicture(part);
    }

    public byte[] Gray()
    {
        int w = _bitmap.Width, h = _bitmap.Height, stride = _bitmap.RowBytes;
        var bgra = new byte[stride * h];
        Marshal.Copy(_bitmap.GetPixels(), bgra, 0, bgra.Length);
        if (stride == w * 4) return GrayOf(bgra, w, h);
        var packed = new byte[w * 4 * h];
        for (int y = 0; y < h; y++) Buffer.BlockCopy(bgra, y * stride, packed, y * w * 4, w * 4);
        return GrayOf(packed, w, h);
    }

    /// <summary>Opaque blue-green-red-alpha pixels as one gray byte each (the luma of ITU-R BT.601, as WPF's Gray8).</summary>
    public static byte[] GrayOf(byte[] bgra, int width, int height)
    {
        var gray = new byte[width * height];
        for (int i = 0, p = 0; i < gray.Length; i++, p += 4)
            gray[i] = (byte)((bgra[p] * 114 + bgra[p + 1] * 587 + bgra[p + 2] * 299 + 500) / 1000);
        return gray;
    }

    public IScanPicture Scaled(double factor)
    {
        var info = new SKImageInfo((int)Math.Round(Width * factor), (int)Math.Round(Height * factor), SKColorType.Bgra8888, SKAlphaType.Premul);
        return new SkiaScanPicture(_bitmap.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)));
    }

    public byte[] Png()
    {
        using var image = SKImage.FromBitmap(_bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public void Dispose() => _bitmap.Dispose();
}
