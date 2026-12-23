using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Controls;

/// <summary>
/// The ink of a caption on a panel: the ODF's colour when it reads on the picture under it, otherwise black (or white on a
/// dark picture). 11 Dec 2026, user on SP Modern: the stop names were nearly the colour of the stops, «fai sempre contrasto
/// su queste cose semplici». The one owner of that choice: the view draws with it, RipienoCheck's console check measures it.
/// </summary>
public sealed partial class GoPanelView
{
    /// <summary>Under this contrast ratio (WCAG, 1..21) a caption does not read: it takes black or white.</summary>
    /// 12 Dec 2026: 4.5 (WCAG AA for text) instead of 3, SP Modern's light grey names on the brown knobs still passed at 3.
    public const double LeastContrast = 4.5;

    /// <summary>Captions of this size in points or smaller are small print.</summary>
    public const int SmallPrint = 8;

    /// <summary>The contrast small print needs.</summary>
    public const double SmallPrintContrast = 7.0;

    /// <summary>Black is the ink the user asked for («le scritte falle sempre nere»): taken whenever it reads at least this well.</summary>
    public const double BlackEnough = 2.0;

    /// <summary>The ink chosen for a caption, the contrast of the ODF's colour and of the ink on the picture's mean under the text.</summary>
    public readonly record struct Ink(global::Avalonia.Media.Color Colour, double OdfContrast, double InkContrast, bool Changed);

    /// <summary>
    /// The ink of <paramref name="text"/> drawn over <paramref name="background"/>, a picture tiled over <paramref name="item"/>
    /// from the tile offsets (as <see cref="MakeTile"/> lays it): only the pixels under the text's rectangle are weighed,
    /// see-through ones left out. No picture, or nothing opaque under the text: the ODF's colour, untouched.
    /// </summary>
    public static Ink InkOf(GoText text, Bitmap? background, Ripieno.Player.Engine.Layout.PixelRect item, int tileX, int tileY)
    {
        var odf = Ripieno.Core.Models.Go.GoColours.ResolveAsGrandOrgue(text.Colour) ?? new Ripieno.Core.Models.Go.GoRgb(0, 0, 0);
        var colour = global::Avalonia.Media.Color.FromRgb(odf.R, odf.G, odf.B);
        double? under = background == null ? null : MeanLuminance(background, text.Rect, item, tileX, tileY);
        if (under is not { } bg) return new Ink(colour, 0, 0, false);
        double odfContrast = Contrast(Luminance(odf.R, odf.G, odf.B), bg);
        // Small print needs more (WCAG AAA 7:1): SP Modern's 6 pt #C8C8C8 on the brown knobs passed 4.5 and did not read
        double least = text.FontPoints <= SmallPrint ? SmallPrintContrast : LeastContrast;
        if (odfContrast >= least) return new Ink(colour, odfContrast, odfContrast, false);
        // black reads on anything but a dark picture; white there
        double black = Contrast(0, bg), white = Contrast(1, bg);
        return black >= BlackEnough || black >= white ? new Ink(global::Avalonia.Media.Colors.Black, odfContrast, black, true) : new Ink(global::Avalonia.Media.Colors.White, odfContrast, white, true);
    }

    private static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    private static double Channel(byte c)
    {
        double v = c / 255.0;
        return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(byte r, byte g, byte b) => 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);

    /// <summary>The mean relative luminance of the opaque pixels of the tiled picture under <paramref name="area"/>; null when none is opaque.</summary>
    private static double? MeanLuminance(Bitmap picture, Ripieno.Player.Engine.Layout.PixelRect area,
        Ripieno.Player.Engine.Layout.PixelRect item, int tileX, int tileY)
    {
        int w = picture.PixelSize.Width, h = picture.PixelSize.Height;
        if (w <= 0 || h <= 0) return null;
        // the text's rectangle clipped to the item: that is where the picture is
        int x0 = Math.Max(area.X, item.X), y0 = Math.Max(area.Y, item.Y);
        int x1 = Math.Min(area.X + area.Width, item.X + item.Width), y1 = Math.Min(area.Y + area.Height, item.Y + item.Height);
        if (x1 <= x0 || y1 <= y0) return null;
        var pixels = new byte[w * h * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { picture.CopyPixels(new global::Avalonia.PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), pixels.Length, w * 4); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException) { return null; }
        finally { handle.Free(); }
        double sum = 0;
        int count = 0;
        int step = Math.Max(1, (int)Math.Sqrt((double)(x1 - x0) * (y1 - y0) / 4000));   // a few thousand samples are plenty
        for (int y = y0; y < y1; y += step)
            for (int x = x0; x < x1; x += step)
            {
                int px = Mod(x - item.X + tileX, w), py = Mod(y - item.Y + tileY, h);
                int i = (py * w + px) * 4;
                if (pixels[i + 3] < 128) continue;   // see-through: the wood under it, not this picture
                sum += Luminance(pixels[i + 2], pixels[i + 1], pixels[i]);
                count++;
            }
        return count == 0 ? null : sum / count;
    }

    private static int Mod(int a, int m) => ((a % m) + m) % m;
}
