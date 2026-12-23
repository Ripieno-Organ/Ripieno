using Ripieno.Conversion.Mapping;
using Xunit;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Hauptwerk describes the console font in pixels and the keyboard keys by physical shape;
/// GrandOrgue wants points and note names. Getting either wrong is immediately visible on the
/// console: oversized labels spilling out of the drawstops, or keyboards wider than the picture.
/// </summary>
public class KeyboardDisplayTests
{
    [Theory]
    [InlineData(8, 6)]    // the size used by the SP Modern drawstops
    [InlineData(12, 9)]
    [InlineData(16, 12)]
    [InlineData(10, 8)]   // 7.5 rounds away from zero
    public void FontPixelsBecomePoints(int pixels, int expectedPoints) =>
        Assert.Equal(expectedPoints, HwTextInfo.PixelsToPoints(pixels));

    [Fact]
    public void FontSizeStaysWithinTheRangeGrandOrgueAccepts()
    {
        Assert.Equal(1, HwTextInfo.PixelsToPoints(0));
        Assert.Equal(1, HwTextInfo.PixelsToPoints(-5));
        Assert.Equal(50, HwTextInfo.PixelsToPoints(1000));
    }

    [Fact]
    public void KeyShapesCoverTheWholeOctave()
    {
        Assert.Equal(12, HwDisplayResolver.KeyShapes.Count);
        Assert.Equal(
            new[] { "C", "Cis", "D", "Dis", "E", "F", "Fis", "G", "Gis", "A", "Ais", "B" },
            HwDisplayResolver.KeyShapes.Select(s => s.GoType));
    }

    [Theory]
    [InlineData(0, "CF", "CF", "WholeNatural")]        // C
    [InlineData(2, "D", "FirstKeyDA", "LastKeyDG")]    // D
    [InlineData(4, "EB", "WholeNatural", "EB")]        // E
    [InlineData(7, "G", "FirstKeyG", "LastKeyDG")]     // G
    [InlineData(9, "A", "FirstKeyDA", "LastKeyA")]     // A
    [InlineData(1, "Sharp", "Sharp", "Sharp")]         // C#
    public void KeyShapeMapsToTheHauptwerkImageSetName(
        int semitone, string hwType, string hwFirst, string hwLast)
    {
        var shape = HwDisplayResolver.KeyShapes[semitone];

        Assert.Equal(hwType, shape.HwType);
        Assert.Equal(hwFirst, shape.HwTypeFirst);
        Assert.Equal(hwLast, shape.HwTypeLast);
    }

    [Fact]
    public void FirstAndLastKeysGetTheirOwnGrandOrgueNames()
    {
        var c = HwDisplayResolver.KeyShapes[0];

        Assert.Equal("FirstC", c.GoTypeFirst);
        Assert.Equal("LastC", c.GoTypeLast);
    }

    [Fact]
    public void NaturalsWithNoSharpAboveAdvanceByTheNaturalSpacing()
    {
        // E and B are the only naturals not followed by a sharp, so they are the only ones
        // spaced by LeftOfNaturalFromLeftOfNatural
        var wholeNaturalSpacing = HwDisplayResolver.KeyShapes
            .Where(s => s.HwSpacing == "LeftOfNaturalFromLeftOfNatural")
            .Select(s => s.GoType);

        Assert.Equal(new[] { "E", "B" }, wholeNaturalSpacing);
    }
}
