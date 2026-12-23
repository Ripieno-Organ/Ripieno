using Ripieno.Core.Imaging;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// Hauptwerk ImageSets usually omit ImageWidthPixels/ImageHeightPixels, so the size of a
/// drawstop has to come from the bitmap itself.
/// </summary>
public class ImageSizeReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gos-imgsize-" + Guid.NewGuid().ToString("N"));

    public ImageSizeReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void ReadsBmpSize()
    {
        string path = Path.Combine(_dir, "drawstop.bmp");
        File.WriteAllBytes(path, MakeBmp(47, 47));

        Assert.Equal((47, 47), ImageSizeReader.TryGetSize(path));
    }

    [Fact]
    public void ReadsBmpWithBottomUpHeight()
    {
        // A bottom-up BMP stores a negative height; the size is still 47 pixels
        string path = Path.Combine(_dir, "flipped.bmp");
        File.WriteAllBytes(path, MakeBmp(54, -80));

        Assert.Equal((54, 80), ImageSizeReader.TryGetSize(path));
    }

    [Fact]
    public void ReadsPngSize()
    {
        string path = Path.Combine(_dir, "key.png");
        File.WriteAllBytes(path, MakePng(9, 120));

        Assert.Equal((9, 120), ImageSizeReader.TryGetSize(path));
    }

    [Fact]
    public void ReturnsNullForMissingFile() =>
        Assert.Null(ImageSizeReader.TryGetSize(Path.Combine(_dir, "nope.bmp")));

    [Fact]
    public void ReturnsNullForNullPath() => Assert.Null(ImageSizeReader.TryGetSize(null));

    [Fact]
    public void ReturnsNullForUnknownFormat()
    {
        string path = Path.Combine(_dir, "notanimage.bmp");
        File.WriteAllText(path, "this is not a bitmap");

        Assert.Null(ImageSizeReader.TryGetSize(path));
    }

    private static byte[] MakeBmp(int width, int height)
    {
        var bytes = new byte[54];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BitConverter.GetBytes(40).CopyTo(bytes, 14);      // BITMAPINFOHEADER
        BitConverter.GetBytes(width).CopyTo(bytes, 18);
        BitConverter.GetBytes(height).CopyTo(bytes, 22);
        return bytes;
    }

    private static byte[] MakePng(int width, int height)
    {
        var bytes = new byte[24];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        // IHDR at offset 16: big-endian width then height
        BitConverter.GetBytes(width).Reverse().ToArray().CopyTo(bytes, 16);
        BitConverter.GetBytes(height).Reverse().ToArray().CopyTo(bytes, 20);
        return bytes;
    }
}
