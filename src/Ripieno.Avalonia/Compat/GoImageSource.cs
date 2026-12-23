using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Layout;
using SkiaSharp;

namespace Ripieno.Player.Services;

/// <summary>
/// The Avalonia twin of the WPF GoImageSource (src/Ripieno.Player/Services/GoImageSource.cs, the same names): the
/// pictures of a GrandOrgue panel, GrandOrgue's own (GO:wood17, GO:drawstop06_on…) from the GoImages linked into this
/// program, everything else from the organ's folder, with GrandOrgue's masks (exact white = see-through,
/// <see cref="GoMaskRule"/>). Decoded with SkiaSharp (inside Avalonia) into pictures Avalonia owns; safe to call from a
/// worker thread (the panels are prepared while the loading page shows).
/// </summary>
public sealed class GoImageSource
{
    private readonly string _folder;
    private readonly ConcurrentDictionary<string, Bitmap?> _cache = new(StringComparer.OrdinalIgnoreCase);

    private GoImageSource(string folder) => _folder = folder;

    /// <summary>The pictures of the .organ at <paramref name="organPath"/> (its folder is where relative paths start).</summary>
    public static GoImageSource For(string? organPath) =>
        new(string.IsNullOrEmpty(organPath) ? "" : Path.GetDirectoryName(organPath) ?? "");

    /// <summary>A picture with its mask applied; null when it is missing or cannot be read.</summary>
    public Bitmap? Load(string? image, string? mask = null)
    {
        if (string.IsNullOrWhiteSpace(image)) return null;
        return _cache.GetOrAdd(image + "|" + (mask ?? ""), _ =>
        {
            try
            {
                using var picture = Decode(image);
                if (picture == null) return null;
                if (!string.IsNullOrWhiteSpace(mask) && Decode(mask) is { } m)
                    using (m) ApplyMask(picture, m);
                return Paint.Bitmap(picture.Width, picture.Height, picture.Bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                return null; // a broken picture: the panel leaves its place empty
            }
        });
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, FittedPicture> FittedCache = new();
    private sealed record FittedPicture(int Width, int Height, Bitmap Picture);

    /// <summary>
    /// The picture ready to be drawn at <paramref name="scale"/> device pixels per picture pixel. Shrunk by the window's
    /// own filter, baked lettering turns soft (user, 22 Nov 2026: «le scritte sono molto sgranate»): here it is
    /// resampled once, by halving steps then a sharp cubic, to the size it will have on screen. One size is kept for
    /// each picture (the last asked); a picture shown at 85 % or more of its size is left alone.
    /// </summary>
    public Bitmap Fitted(Bitmap source, double scale)
    {
        if (scale >= 0.85 || scale <= 0.02) return source;
        int w = Math.Max(1, (int)Math.Round(source.PixelSize.Width * scale)), h = Math.Max(1, (int)Math.Round(source.PixelSize.Height * scale));
        if (FittedCache.TryGetValue(source, out var kept) && kept.Width == w && kept.Height == h) return kept.Picture;
        try
        {
            int sw = source.PixelSize.Width, sh = source.PixelSize.Height;
            using var flat = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            source.CopyPixels(new global::Avalonia.PixelRect(0, 0, sw, sh), flat.GetPixels(), flat.ByteCount, flat.RowBytes);
            // averaged in premultiplied colour, or the see-through edges would grow dark fringes
            SKBitmap current = new(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(current)) canvas.DrawBitmap(flat, 0, 0);
            while (current.Width >= w * 4 && current.Height >= h * 4)
            {
                var half = current.Resize(new SKImageInfo(current.Width / 2, current.Height / 2, SKColorType.Bgra8888, SKAlphaType.Premul),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                if (half == null) break;
                current.Dispose();
                current = half;
            }
            using var result = current.Resize(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.CatmullRom));
            current.Dispose();
            if (result == null) return source;
            using var back = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(back)) canvas.DrawBitmap(result, 0, 0);
            var picture = Paint.Bitmap(w, h, back.Bytes);
            FittedCache.AddOrUpdate(source, new FittedPicture(w, h, picture));
            return picture;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return source;
        }
    }

    /// <summary>Pixel size of a picture, for the layout: read from the first bytes of the file, not decoded.</summary>
    public (int Width, int Height)? OdfSize(string path) =>
        GoBuiltInImages.IsBuiltIn(path) ? GoBuiltInImages.Size(path) : ImageFileSize.Of(OdfPath.Resolve(_folder, path));

    /// <summary>The picture as blue-green-red-alpha pixels, not premultiplied; GrandOrgue's own ones turned when they must be.</summary>
    private SKBitmap? Decode(string name)
    {
        if (GoBuiltInImages.IsBuiltIn(name))
        {
            if (GoBuiltInImages.FileFor(name) is not { } file) return null;
            using var resource = AssetLoader.Open(new Uri($"avares://Ripieno/GoImages/{file.File}"));
            var built = Decode(resource);
            return built == null || !file.Rotate ? built : Turned(built);
        }
        if (OdfPath.Resolve(_folder, name) is not { } path) return null;
        using var stream = File.OpenRead(path);
        return Decode(stream);
    }

    private static SKBitmap? Decode(Stream stream) => SkiaPictures.Decode(stream);   // TIFF panels too

    /// <summary>wxImage::Rotate90(): a quarter turn clockwise.</summary>
    private static SKBitmap Turned(SKBitmap source)
    {
        using (source)
        {
            var turned = new SKBitmap(new SKImageInfo(source.Height, source.Width, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                    turned.SetPixel(source.Height - 1 - y, x, source.GetPixel(x, y));
            return turned;
        }
    }

    /// <summary>GrandOrgue's mask: where it is exactly white the picture is see-through, elsewhere it keeps its pixel.</summary>
    private static void ApplyMask(SKBitmap picture, SKBitmap mask)
    {
        using var scaled = mask.Width == picture.Width && mask.Height == picture.Height ? null
            : mask.Resize(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear));
        var m = scaled ?? mask;
        byte[] pixels = picture.Bytes, cover = m.Bytes;
        for (int i = 0; i + 3 < pixels.Length && i + 3 < cover.Length; i += 4)
            if (GoMaskRule.IsTransparent(cover[i + 2], cover[i + 1], cover[i])) pixels[i + 3] = 0;
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, picture.GetPixels(), pixels.Length);
    }
}
