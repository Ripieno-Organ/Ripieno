namespace Ripieno.Core.Models.Go;

/// <summary>
/// GrandOrgue's image mask (GOGuiImageCache::LoadImage: wxImage::SetMaskFromImage(mask, 0xFF, 0xFF, 0xFF)):
/// a pixel is transparent only where the mask is exactly white. Any other colour, a light grey
/// from an anti-aliased edge included, keeps the picture's pixel opaque.
/// </summary>
public static class GoMaskRule
{
    public static bool IsTransparent(byte maskR, byte maskG, byte maskB) => maskR == 255 && maskG == 255 && maskB == 255;
}
