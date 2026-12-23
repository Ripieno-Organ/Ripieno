using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Tests;

/// <summary>GOGuiImageCache::LoadImage masks with SetMaskFromImage(mask, 0xFF, 0xFF, 0xFF): exact white only.</summary>
public class GoMaskRuleTests
{
    [Theory]
    [InlineData(255, 255, 255, true)]
    [InlineData(0, 0, 0, false)]
    [InlineData(254, 254, 254, false)]   // anti-aliased edge: still opaque in GrandOrgue
    [InlineData(200, 200, 200, false)]
    [InlineData(255, 255, 254, false)]
    [InlineData(255, 0, 255, false)]
    public void OnlyExactWhiteIsTransparent(byte r, byte g, byte b, bool transparent) =>
        Assert.Equal(transparent, GoMaskRule.IsTransparent(r, g, b));
}
