using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using BitMiracle.LibTiff.Classic;
using Ripieno.Player.Controls;
using SkiaSharp;

namespace Ripieno.Player.Services;

/// <summary>
/// Picture files as the Avalonia program reads them (20 Nov 2026, user: «sistema il tiff»): SkiaSharp and Avalonia read
/// PNG, JPEG, BMP, GIF and WebP but not TIFF, which scanners often write and which the WPF program read through Windows.
/// A TIFF goes through LibTiff.NET (managed, BSD licence: the same on every system); the first page only, as WPF's
/// Frames[0]. Every place of the Avalonia program that opens a picture file comes here.
/// </summary>
internal static class SkiaPictures
{
    static SkiaPictures() => Tiff.SetErrorHandler(new Quiet());

    /// <summary>True when the file starts as a TIFF («II*\0» or «MM\0*»), whatever its extension.</summary>
    public static bool IsTiff(Stream stream)
    {
        Span<byte> head = stackalloc byte[4];
        long start = stream.Position;
        int read = stream.ReadAtLeast(head, 4, throwOnEndOfStream: false);
        stream.Position = start;
        return read == 4 && Ripieno.Player.Engine.Layout.ImageFileSize.IsTiff(head);
    }

    /// <summary>The picture as blue-green-red-alpha pixels, not premultiplied; null when it cannot be read.</summary>
    public static SKBitmap? Decode(string path)
    {
        using var stream = File.OpenRead(path);
        return Decode(stream);
    }

    /// <inheritdoc cref="Decode(string)"/>
    public static SKBitmap? Decode(Stream stream)
    {
        if (!stream.CanSeek)
        {
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            copy.Position = 0;
            stream = copy;
        }
        if (IsTiff(stream)) return DecodeTiff(stream);
        using var codec = SKCodec.Create(stream);
        if (codec == null) return null;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        return SKBitmap.Decode(codec, info);
    }

    /// <summary>The picture file as a picture Avalonia shows. Throws IOException when it cannot be read.</summary>
    public static Bitmap Open(string path)
    {
        using var stream = File.OpenRead(path);
        return Open(stream);
    }

    /// <inheritdoc cref="Open(string)"/>
    public static Bitmap Open(Stream stream)
    {
        if (!stream.CanSeek || !IsTiff(stream))
        {
            try { return new Bitmap(stream); }
            catch (Exception ex) when (ex is not (IOException or ArgumentException)) { throw new IOException(ex.Message, ex); }
        }
        using var picture = DecodeTiff(stream) ?? throw new IOException("TIFF non leggibile");
        return Paint.Bitmap(picture.Width, picture.Height, picture.Bytes);
    }

    /// <summary>The first page of a TIFF, any colour layout LibTiff knows (bilevel, gray, palette, RGB, CMYK, YCbCr).</summary>
    private static SKBitmap? DecodeTiff(Stream stream)
    {
        using var tiff = Tiff.ClientOpen("tiff", "r", stream, new TiffStream());
        if (tiff == null) return null;
        int width = tiff.GetField(TiffTag.IMAGEWIDTH)?[0].ToInt() ?? 0;
        int height = tiff.GetField(TiffTag.IMAGELENGTH)?[0].ToInt() ?? 0;
        if (width <= 0 || height <= 0) return null;
        var raster = new int[width * height];
        if (!tiff.ReadRGBAImageOriented(width, height, raster, Orientation.TOPLEFT)) return null;
        // LibTiff packs each pixel as A B G R from the high byte down: the bytes in memory are R G B A
        var pixels = new byte[raster.Length * 4];
        for (int i = 0, p = 0; i < raster.Length; i++, p += 4)
        {
            int c = raster[i];
            pixels[p] = (byte)(c >> 16);       // blue
            pixels[p + 1] = (byte)(c >> 8);    // green
            pixels[p + 2] = (byte)c;           // red
            pixels[p + 3] = (byte)(c >> 24);   // alpha
        }
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        return bitmap;
    }

    /// <summary>LibTiff writes its warnings (unknown tags…) on the console: kept quiet, a failure is seen as a null picture.</summary>
    private sealed class Quiet : TiffErrorHandler
    {
        public override void WarningHandler(Tiff tif, string method, string format, params object[] args) { }
        public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
        public override void ErrorHandler(Tiff tif, string method, string format, params object[] args) { }
        public override void ErrorHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
    }
}
