using System.Globalization;

namespace Ripieno.Core.Models.Go;

/// <summary>
/// Gives a panel element or image a new size the way GrandOrgue needs it. GrandOrgue never
/// stretches a bitmap: an element larger than its image shows the image repeated as tiles
/// (GOBitmap::BuildTileBitmap). So every bitmap and mask is replaced by a copy scaled to the new
/// size, and the click area, the text area and the text follow the same scale.
/// </summary>
public static class PanelItemResize
{
    /// <summary>Scales an image file to width x height; returns the new ODF path, or null if it cannot.</summary>
    public delegate string? ImageScaler(string odfPath, int width, int height);

    /// <summary>Everything a resize may touch on an element, to restore it on undo.</summary>
    public sealed record ElementState(
        int X, int Y, int Width, int Height,
        string? ImageOn, string? ImageOff, string? MaskOn, string? MaskOff, IReadOnlyList<string> Bitmaps,
        int MouseLeft, int MouseTop, int MouseWidth, int MouseHeight,
        int TextLeft, int TextTop, int TextWidth, int TextHeight,
        int FontSize, string? MouseRadius, string? TextBreakWidth)
    {
        public static ElementState Of(GoPanelElement e) => new(
            e.PositionX, e.PositionY, e.Width, e.Height,
            e.ImageOn, e.ImageOff, e.MaskOn, e.MaskOff, e.Bitmaps.ToList(),
            e.MouseRectLeft, e.MouseRectTop, e.MouseRectWidth, e.MouseRectHeight,
            e.TextRectLeft, e.TextRectTop, e.TextRectWidth, e.TextRectHeight,
            e.LabelFontSize, e.ExtraSettings.GetValueOrDefault(MouseRadiusKey), e.ExtraSettings.GetValueOrDefault(TextBreakWidthKey));

        public void RestoreTo(GoPanelElement e)
        {
            e.PositionX = X; e.PositionY = Y; e.Width = Width; e.Height = Height;
            e.ImageOn = ImageOn; e.ImageOff = ImageOff; e.MaskOn = MaskOn; e.MaskOff = MaskOff;
            e.Bitmaps.Clear(); e.Bitmaps.AddRange(Bitmaps);
            e.MouseRectLeft = MouseLeft; e.MouseRectTop = MouseTop; e.MouseRectWidth = MouseWidth; e.MouseRectHeight = MouseHeight;
            e.TextRectLeft = TextLeft; e.TextRectTop = TextTop; e.TextRectWidth = TextWidth; e.TextRectHeight = TextHeight;
            e.LabelFontSize = FontSize;
            SetExtra(e, MouseRadiusKey, MouseRadius);
            SetExtra(e, TextBreakWidthKey, TextBreakWidth);
        }
    }

    public sealed record ImageState(int X, int Y, int Width, int Height, string ImagePath, string? MaskPath)
    {
        public static ImageState Of(GoPanelImage i) => new(i.PositionX, i.PositionY, i.Width, i.Height, i.ImagePath, i.MaskPath);

        public void RestoreTo(GoPanelImage i)
        {
            i.PositionX = X; i.PositionY = Y; i.Width = Width; i.Height = Height;
            i.ImagePath = ImagePath; i.MaskPath = MaskPath;
        }
    }

    private const string MouseRadiusKey = "MouseRadius";
    private const string TextBreakWidthKey = "TextBreakWidth";

    /// <summary>Keyboards are drawn key by key from their own bitmaps: they only move.</summary>
    public static bool CanResize(GoPanelElement e) => e.ElementType != PanelElementType.Manual;

    /// <summary>
    /// Moves and resizes an element. oldWidth/oldHeight are its size as drawn (the bitmap size
    /// when Width/Height are not written). Returns the bitmaps that could not be scaled.
    /// </summary>
    public static List<string> Apply(GoPanelElement e, LayoutRect target, int oldWidth, int oldHeight,
        bool scaleText, ImageScaler? scaleImage)
    {
        var failed = new List<string>();
        e.PositionX = target.X;
        e.PositionY = target.Y;
        if (!CanResize(e) || oldWidth <= 0 || oldHeight <= 0) return failed;
        if (target.W == oldWidth && target.H == oldHeight) return failed;

        double sx = target.W / (double)oldWidth, sy = target.H / (double)oldHeight;
        e.Width = target.W;
        e.Height = target.H;

        if (scaleImage != null)
        {
            e.ImageOn = Scaled(e.ImageOn, target, scaleImage, failed);
            e.ImageOff = Scaled(e.ImageOff, target, scaleImage, failed);
            e.MaskOn = Scaled(e.MaskOn, target, scaleImage, failed);
            e.MaskOff = Scaled(e.MaskOff, target, scaleImage, failed);
            for (int i = 0; i < e.Bitmaps.Count; i++)
                e.Bitmaps[i] = Scaled(e.Bitmaps[i], target, scaleImage, failed)!;
        }

        if (e.HasMouseRect)
        {
            (e.MouseRectLeft, e.MouseRectWidth) = ScaleSpan(e.MouseRectLeft, e.MouseRectWidth, sx, target.W);
            (e.MouseRectTop, e.MouseRectHeight) = ScaleSpan(e.MouseRectTop, e.MouseRectHeight, sy, target.H);
        }
        if (e.HasTextRect)
        {
            (e.TextRectLeft, e.TextRectWidth) = ScaleSpan(e.TextRectLeft, e.TextRectWidth, sx, target.W);
            (e.TextRectTop, e.TextRectHeight) = ScaleSpan(e.TextRectTop, e.TextRectHeight, sy, target.H);
        }
        ScaleExtra(e, MouseRadiusKey, Math.Min(sx, sy));
        ScaleExtra(e, TextBreakWidthKey, sx);

        // The smaller factor: the text must still fit when only one side grew
        if (scaleText)
            e.LabelFontSize = Math.Max(1, (int)Math.Round(e.LabelFontSize * Math.Min(sx, sy)));
        return failed;
    }

    /// <summary>Moves and resizes a panel image ([PanelXXXImageYYY]); same rules as elements.</summary>
    public static List<string> Apply(GoPanelImage img, LayoutRect target, int oldWidth, int oldHeight, ImageScaler? scaleImage)
    {
        var failed = new List<string>();
        img.PositionX = target.X;
        img.PositionY = target.Y;
        if (oldWidth <= 0 || oldHeight <= 0 || (target.W == oldWidth && target.H == oldHeight)) return failed;
        img.Width = target.W;
        img.Height = target.H;
        if (scaleImage != null)
        {
            img.ImagePath = Scaled(img.ImagePath, target, scaleImage, failed)!;
            img.MaskPath = Scaled(img.MaskPath, target, scaleImage, failed);
        }
        return failed;
    }

    private static string? Scaled(string? path, LayoutRect target, ImageScaler scale, List<string> failed)
    {
        if (string.IsNullOrEmpty(path)) return path;
        string? result = scale(path, target.W, target.H);
        if (result != null) return result;
        failed.Add(path);
        return path;
    }

    private static (int Start, int Length) ScaleSpan(int start, int length, double factor, int limit)
    {
        int s = Math.Clamp((int)Math.Round(start * factor), 0, Math.Max(0, limit - 1));
        int l = Math.Clamp((int)Math.Round(length * factor), 1, limit - s);
        return (s, l);
    }

    private static void ScaleExtra(GoPanelElement e, string key, double factor)
    {
        if (e.ExtraSettings.TryGetValue(key, out var v)
            && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0)
            e.ExtraSettings[key] = Math.Max(1, (int)Math.Round(n * factor)).ToString(CultureInfo.InvariantCulture);
    }

    private static void SetExtra(GoPanelElement e, string key, string? value)
    {
        if (value == null) e.ExtraSettings.Remove(key);
        else e.ExtraSettings[key] = value;
    }
}
