using Ripieno.Core.Models.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// Swapping a drawstop bitmap in the layout editor: GrandOrgue 3.16 refuses click areas wider
/// than the element and on/off bitmaps of different sizes, so the geometry follows the image.
/// </summary>
public class DrawstopBitmapSwapTests
{
    private static GoPanelElement Drawstop() => new()
    {
        ElementType = PanelElementType.Switch,
        Width = 60, Height = 80,
        ImageOn = "old-on.bmp", ImageOff = "old-off.bmp",
        MouseRectLeft = 0, MouseRectTop = 0, MouseRectWidth = 60, MouseRectHeight = 80,
    };

    [Fact]
    public void ElementTakesTheSizeOfTheNewImage_AndAFullClickAreaFollows()
    {
        var el = Drawstop();
        DrawstopBitmapSwap.Apply(el, offState: true, "new-off.png", (45, 70));

        Assert.Equal("new-off.png", el.ImageOff);
        Assert.Equal("old-on.bmp", el.ImageOn);
        Assert.Equal((45, 70), (el.Width, el.Height));
        Assert.Equal((0, 0, 45, 70), (el.MouseRectLeft, el.MouseRectTop, el.MouseRectWidth, el.MouseRectHeight));
    }

    [Fact]
    public void AnInnerClickArea_IsClippedToTheSmallerImage()
    {
        var el = Drawstop();
        el.MouseRectLeft = 10; el.MouseRectTop = 5; el.MouseRectWidth = 45; el.MouseRectHeight = 70;
        DrawstopBitmapSwap.Apply(el, offState: false, "new-on.png", (40, 60));

        Assert.Equal((10, 5, 30, 55), (el.MouseRectLeft, el.MouseRectTop, el.MouseRectWidth, el.MouseRectHeight));
    }

    [Fact]
    public void UnknownImageSize_ChangesOnlyThePath()
    {
        var el = Drawstop();
        DrawstopBitmapSwap.Apply(el, offState: true, "new-off.png", null);

        Assert.Equal("new-off.png", el.ImageOff);
        Assert.Equal((60, 80), (el.Width, el.Height));
    }

    [Fact]
    public void Snapshot_RestoresEverythingTheSwapTouched()
    {
        var el = Drawstop();
        var before = DrawstopBitmapSwap.Snapshot.Of(el);
        DrawstopBitmapSwap.Apply(el, offState: true, "new-off.png", (45, 70));
        before.RestoreTo(el);

        Assert.Equal(before, DrawstopBitmapSwap.Snapshot.Of(el));
        Assert.Equal("old-off.bmp", el.ImageOff);
    }

    [Fact]
    public void SizeProblem_ReportsADifferentOtherStateOrMask()
    {
        Assert.Null(DrawstopBitmapSwap.SizeProblem((45, 70), (45, 70), null, null));
        Assert.Null(DrawstopBitmapSwap.SizeProblem(null, (60, 80), null, null));
        Assert.Contains("60x80", DrawstopBitmapSwap.SizeProblem((45, 70), (60, 80), null, null));
        Assert.Contains("maschera", DrawstopBitmapSwap.SizeProblem((45, 70), (45, 70), (60, 80), null));
    }
}
