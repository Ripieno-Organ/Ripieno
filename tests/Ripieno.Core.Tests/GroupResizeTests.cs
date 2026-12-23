using Ripieno.Core.Models.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// Enlarging a block of drawstops: they grow together and keep the chosen gap instead of
/// overlapping; the bitmaps are replaced by scaled copies because GrandOrgue tiles, never stretches.
/// </summary>
public class GroupResizeTests
{
    /// <summary>2 rows x 3 columns of 60x60 drawstops, 10 px apart.</summary>
    private static List<LayoutRect> Grid() => new()
    {
        new(100, 100, 60, 60), new(170, 100, 60, 60), new(240, 100, 60, 60),
        new(100, 170, 60, 60), new(170, 170, 60, 60), new(240, 170, 60, 60),
    };

    private static void AssertNoOverlap(IReadOnlyList<LayoutRect> rects)
    {
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
            {
                var a = rects[i]; var b = rects[j];
                bool overlap = a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
                Assert.False(overlap, $"{a} overlaps {b}");
            }
    }

    [Fact]
    public void CurrentGaps_AreProposed()
    {
        Assert.Equal((10, 10), GroupResizeLayout.CurrentGaps(Grid()));
        Assert.Equal(3, GroupResizeLayout.CountBands(Grid(), horizontal: true));
        Assert.Equal(2, GroupResizeLayout.CountBands(Grid(), horizontal: false));
    }

    [Fact]
    public void Enlarged_KeepTheChosenGap_AndDoNotOverlap()
    {
        var r = GroupResizeLayout.Compute(Grid(), 1.5, 10, 10, GroupResizeAnchor.TopLeft);
        Assert.All(r, x => Assert.Equal((90, 90), (x.W, x.H)));
        Assert.Equal(new LayoutRect(100, 100, 90, 90), r[0]);
        Assert.Equal(200, r[1].X); // 100 + 90 + 10
        Assert.Equal(300, r[2].X);
        Assert.Equal(200, r[3].Y);
        AssertNoOverlap(r);
    }

    [Fact]
    public void GapCanBeChanged()
    {
        var r = GroupResizeLayout.Compute(Grid(), 1.0, 25, 4, GroupResizeAnchor.TopLeft);
        Assert.Equal(185, r[1].X); // 100 + 60 + 25
        Assert.Equal(164, r[3].Y); // 100 + 60 + 4
    }

    [Fact]
    public void FromCentre_KeepsTheGroupCentre()
    {
        var r = GroupResizeLayout.Compute(Grid(), 2.0, 10, 10, GroupResizeAnchor.Centre);
        double oldCx = (100 + 300) / 2.0, oldCy = (100 + 230) / 2.0;
        double newCx = (r.Min(x => x.X) + r.Max(x => x.Right)) / 2.0;
        double newCy = (r.Min(x => x.Y) + r.Max(x => x.Bottom)) / 2.0;
        Assert.InRange(newCx - oldCx, -1, 1);
        Assert.InRange(newCy - oldCy, -1, 1);
        AssertNoOverlap(r);
    }

    [Fact]
    public void NeverPastThePanelEdge()
    {
        var r = GroupResizeLayout.Compute(new List<LayoutRect> { new(5, 5, 60, 60), new(75, 5, 60, 60) },
            3.0, 10, 10, GroupResizeAnchor.Centre);
        Assert.True(r.Min(x => x.X) >= 0 && r.Min(x => x.Y) >= 0);
    }

    [Fact]
    public void StaggeredColumns_KeepTheirOffset()
    {
        // Second column half a button lower, as on many drawstop jambs
        var rects = new List<LayoutRect> { new(0, 0, 40, 40), new(0, 50, 40, 40), new(50, 20, 40, 40), new(50, 70, 40, 40) };
        var r = GroupResizeLayout.Compute(rects, 2.0, 10, 10, GroupResizeAnchor.TopLeft);
        AssertNoOverlap(r);
        Assert.True(r[2].Y > r[0].Y && r[2].Y < r[1].Y);
    }

    [Fact]
    public void Element_TakesScaledBitmaps_ClickArea_AndText()
    {
        var el = new GoPanelElement
        {
            ElementType = PanelElementType.Stop, PositionX = 100, PositionY = 100, Width = 60, Height = 60,
            ImageOn = @"img\on.bmp", ImageOff = @"img\off.bmp", MaskOn = @"img\mask.bmp",
            MouseRectLeft = 5, MouseRectTop = 5, MouseRectWidth = 50, MouseRectHeight = 50,
            TextRectLeft = 0, TextRectTop = 20, TextRectWidth = 60, TextRectHeight = 20,
            LabelFontSize = 8,
        };
        var before = PanelItemResize.ElementState.Of(el);
        var calls = new List<string>();
        var failed = PanelItemResize.Apply(el, new LayoutRect(80, 90, 90, 90), 60, 60, scaleText: true,
            (path, w, h) => { calls.Add($"{path} {w}x{h}"); return path.Replace(".bmp", $"_{w}x{h}.bmp"); });

        Assert.Empty(failed);
        Assert.Equal((80, 90, 90, 90), (el.PositionX, el.PositionY, el.Width, el.Height));
        Assert.Equal(@"img\on_90x90.bmp", el.ImageOn);
        Assert.Equal(@"img\off_90x90.bmp", el.ImageOff);
        Assert.Equal(@"img\mask_90x90.bmp", el.MaskOn);
        Assert.Equal(3, calls.Count);
        Assert.Equal((8, 8, 75, 75), (el.MouseRectLeft, el.MouseRectTop, el.MouseRectWidth, el.MouseRectHeight));
        Assert.Equal((0, 30, 90, 30), (el.TextRectLeft, el.TextRectTop, el.TextRectWidth, el.TextRectHeight));
        Assert.Equal(12, el.LabelFontSize);

        before.RestoreTo(el);
        Assert.Equal(@"img\on.bmp", el.ImageOn);
        Assert.Equal((100, 60, 8), (el.PositionX, el.Width, el.LabelFontSize));
    }

    [Fact]
    public void Keyboard_OnlyMoves()
    {
        var el = new GoPanelElement { ElementType = PanelElementType.Manual, PositionX = 10, PositionY = 10 };
        PanelItemResize.Apply(el, new LayoutRect(20, 30, 500, 100), 400, 80, true, (p, w, h) => throw new InvalidOperationException());
        Assert.Equal((20, 30, 0, 0), (el.PositionX, el.PositionY, el.Width, el.Height));
    }

    [Fact]
    public void UnscalableBitmap_IsReported()
    {
        var el = new GoPanelElement { ElementType = PanelElementType.Stop, Width = 60, Height = 60, ImageOff = "missing.bmp" };
        var failed = PanelItemResize.Apply(el, new LayoutRect(0, 0, 90, 90), 60, 60, false, (p, w, h) => null);
        Assert.Equal(new[] { "missing.bmp" }, failed);
        Assert.Equal("missing.bmp", el.ImageOff);
    }
}
