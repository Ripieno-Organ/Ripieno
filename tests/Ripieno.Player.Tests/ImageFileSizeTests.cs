using Ripieno.Player.Engine.Layout;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>The size of a picture read from its first bytes (the panels of an organ laid out without decoding its pictures).</summary>
public class ImageFileSizeTests
{
    private static (int, int)? Of(byte[] bytes) => ImageFileSize.Of(new MemoryStream(bytes));

    [Fact]
    public void Png()
    {
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 1, 44, 0, 0, 0, 90, 8, 6, 0, 0, 0];
        Assert.Equal((300, 90), Of(png));
    }

    [Fact]
    public void BmpWithRowsTopDown()
    {
        var bmp = new byte[54];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(64).CopyTo(bmp, 18);
        BitConverter.GetBytes(-32).CopyTo(bmp, 22);
        Assert.Equal((64, 32), Of(bmp));
    }

    [Fact]
    public void Gif() => Assert.Equal((17, 5), Of([(byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 17, 0, 5, 0, 0, 0]));

    [Fact]
    public void JpegAfterAnotherSegment()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 6, (byte)'J', (byte)'F', 0, 0, 0xFF, 0xC0, 0, 11, 8, 0, 120, 0, 200, 3, 0, 0, 0];
        Assert.Equal((200, 120), Of(jpeg));
    }

    [Fact]
    public void TiffLittleEndianWithShortAndLongTags()
    {
        // header, directory at 8 with 3 entries: NewSubfileType, ImageWidth SHORT 2480, ImageLength LONG 3508
        byte[] tiff = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 3, 0,
            254, 0, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0,
            0, 1, 3, 0, 1, 0, 0, 0, 0xB0, 0x09, 0, 0,
            1, 1, 4, 0, 1, 0, 0, 0, 0xB4, 0x0D, 0, 0];
        Assert.Equal((2480, 3508), Of(tiff));
    }

    [Fact]
    public void TiffBigEndian()
    {
        byte[] tiff = [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 2,
            1, 0, 0, 3, 0, 0, 0, 1, 0x02, 0x58, 0, 0,
            1, 1, 0, 4, 0, 0, 0, 1, 0, 0, 0x01, 0x90];
        Assert.Equal((600, 400), Of(tiff));
    }

    [Fact]
    public void AnythingElseIsUnknown()
    {
        Assert.Null(Of([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]));
        Assert.Null(ImageFileSize.Of(Path.Combine(Path.GetTempPath(), "non-esiste-" + Guid.NewGuid() + ".png")));
    }
}
