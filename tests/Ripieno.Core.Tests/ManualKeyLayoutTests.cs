using Ripieno.Core.Models.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// The layout editor draws keyboards with the same arithmetic as GOGUIManual::Load, otherwise
/// what the user arranges on screen is not what GrandOrgue shows.
/// </summary>
public class ManualKeyLayoutTests
{
    // Naturals 20x100, sharps 12x60
    private static (int, int)? Size(string path) => path.Contains("sharp") ? (12, 60) : (20, 100);

    private static GoPanelElement ThreeKeys()
    {
        var el = new GoPanelElement { ElementType = PanelElementType.Manual };
        el.ExtraSettings["DisplayKeys"] = "3";
        el.ExtraSettings["DisplayFirstNote"] = "36";
        el.ExtraSettings["ImageOff_FirstC"] = "natural.png";
        el.ExtraSettings["ImageOff_Cis"] = "sharp.png";
        el.ExtraSettings["ImageOff_LastD"] = "natural.png";
        return el;
    }

    [Fact]
    public void ManualSharpsTakeNoWidthAndSitOnTheBoundary()
    {
        var keys = ManualKeyLayout.Compute(ThreeKeys(), null, isPedal: false, Size);

        Assert.Equal(new[] { 0, 14, 20 }, keys.Select(k => k.X));
        Assert.Equal(new[] { false, true, false }, keys.Select(k => k.IsSharp));
    }

    [Fact]
    public void PedalSharpsTakeTheirWidth()
    {
        var keys = ManualKeyLayout.Compute(ThreeKeys(), null, isPedal: true, Size);
        Assert.Equal(new[] { 0, 20, 32 }, keys.Select(k => k.X));
    }

    [Fact]
    public void WidthAndOffsetSettingsOverrideTheBitmap()
    {
        var el = ThreeKeys();
        el.ExtraSettings["Width_FirstC"] = "8";
        el.ExtraSettings["Offset_Cis"] = "0";
        var keys = ManualKeyLayout.Compute(el, null, isPedal: false, Size);
        Assert.Equal(new[] { 0, 8, 8 }, keys.Select(k => k.X));
    }

    [Fact]
    public void EndKeysDoNotFallBackToThePlainNoteName()
    {
        // GrandOrgue reads ImageOff_FirstC for the first key, never ImageOff_C: without it the
        // key uses GrandOrgue's own bitmap, which the editor cannot draw.
        var el = ThreeKeys();
        el.ExtraSettings.Remove("ImageOff_FirstC");
        el.ExtraSettings["ImageOff_C"] = "natural.png";
        Assert.Empty(ManualKeyLayout.Compute(el, null, isPedal: false, Size));
    }
}
