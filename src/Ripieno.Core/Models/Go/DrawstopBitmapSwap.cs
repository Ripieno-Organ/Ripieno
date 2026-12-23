namespace Ripieno.Core.Models.Go;

/// <summary>
/// Puts a new on/off bitmap on a drawstop-like element and keeps its geometry consistent with it.
///
/// GrandOrgue 3.16 is strict: a click or text area wider than the element is refused, and the
/// on/off bitmaps (and their masks) must have the same size. So the element takes the size of
/// the new image, a click/text area that covered the whole old element keeps covering the whole
/// new one, and whatever still does not match is reported for the user to fix.
/// </summary>
public static class DrawstopBitmapSwap
{
    /// <summary>The fields a swap may touch, to restore them on undo.</summary>
    public readonly record struct Snapshot(
        string? ImageOn, string? ImageOff, int Width, int Height,
        int MouseLeft, int MouseTop, int MouseWidth, int MouseHeight,
        int TextLeft, int TextTop, int TextWidth, int TextHeight)
    {
        public static Snapshot Of(GoPanelElement e) => new(
            e.ImageOn, e.ImageOff, e.Width, e.Height,
            e.MouseRectLeft, e.MouseRectTop, e.MouseRectWidth, e.MouseRectHeight,
            e.TextRectLeft, e.TextRectTop, e.TextRectWidth, e.TextRectHeight);

        public void RestoreTo(GoPanelElement e)
        {
            e.ImageOn = ImageOn; e.ImageOff = ImageOff; e.Width = Width; e.Height = Height;
            e.MouseRectLeft = MouseLeft; e.MouseRectTop = MouseTop;
            e.MouseRectWidth = MouseWidth; e.MouseRectHeight = MouseHeight;
            e.TextRectLeft = TextLeft; e.TextRectTop = TextTop;
            e.TextRectWidth = TextWidth; e.TextRectHeight = TextHeight;
        }
    }

    /// <summary>
    /// Sets the on or off bitmap. With the image size known the element is resized to it; with
    /// it unknown (unreadable header) only the path changes.
    /// </summary>
    public static void Apply(GoPanelElement el, bool offState, string odfPath, (int Width, int Height)? imageSize)
    {
        if (offState) el.ImageOff = odfPath; else el.ImageOn = odfPath;
        if (imageSize is not { } size || size.Width <= 0 || size.Height <= 0) return;
        if (el.Width == size.Width && el.Height == size.Height) return;

        bool mouseWasFull = el.HasMouseRect && CoversWhole(el, el.MouseRectLeft, el.MouseRectTop, el.MouseRectWidth, el.MouseRectHeight);
        bool textWasFull = el.HasTextRect && CoversWhole(el, el.TextRectLeft, el.TextRectTop, el.TextRectWidth, el.TextRectHeight);

        el.Width = size.Width;
        el.Height = size.Height;

        if (mouseWasFull) { el.MouseRectLeft = 0; el.MouseRectTop = 0; el.MouseRectWidth = size.Width; el.MouseRectHeight = size.Height; }
        else if (el.HasMouseRect) ClipMouse(el);
        if (textWasFull) { el.TextRectLeft = 0; el.TextRectTop = 0; el.TextRectWidth = size.Width; el.TextRectHeight = size.Height; }
        else if (el.HasTextRect) ClipText(el);
    }

    /// <summary>
    /// What GrandOrgue would still complain about after the swap, or null: the other state's
    /// bitmap or a mask with a size different from the new image.
    /// </summary>
    public static string? SizeProblem((int Width, int Height)? newImage,
        (int Width, int Height)? otherStateImage, (int Width, int Height)? maskOn, (int Width, int Height)? maskOff)
    {
        if (newImage is not { } n) return null;
        if (otherStateImage is { } o && o != n)
            return $"l'altra immagine (on/off) è {o.Width}x{o.Height}, la nuova {n.Width}x{n.Height}";
        if (maskOn is { } a && a != n || maskOff is { } b && b != n)
            return $"la maschera ha una dimensione diversa dalla nuova immagine {n.Width}x{n.Height} (usa Clear mask)";
        return null;
    }

    private static bool CoversWhole(GoPanelElement el, int left, int top, int width, int height) =>
        left <= 0 && top <= 0 && left + width >= el.Width && top + height >= el.Height;

    private static void ClipMouse(GoPanelElement el)
    {
        el.MouseRectLeft = Math.Clamp(el.MouseRectLeft, 0, el.Width - 1);
        el.MouseRectTop = Math.Clamp(el.MouseRectTop, 0, el.Height - 1);
        el.MouseRectWidth = Math.Min(el.MouseRectWidth, el.Width - el.MouseRectLeft);
        el.MouseRectHeight = Math.Min(el.MouseRectHeight, el.Height - el.MouseRectTop);
    }

    private static void ClipText(GoPanelElement el)
    {
        el.TextRectLeft = Math.Clamp(el.TextRectLeft, 0, el.Width - 1);
        el.TextRectTop = Math.Clamp(el.TextRectTop, 0, el.Height - 1);
        el.TextRectWidth = Math.Min(el.TextRectWidth, el.Width - el.TextRectLeft);
        el.TextRectHeight = Math.Min(el.TextRectHeight, el.Height - el.TextRectTop);
    }
}
