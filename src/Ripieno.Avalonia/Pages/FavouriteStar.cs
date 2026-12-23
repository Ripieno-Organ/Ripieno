using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The star beside a canto or a piece (11 Dec 2026): touched, it goes in or out of the favourites. The one drawing of
/// it, for the «Canti» page and the picker of the song bar; which pieces are starred is <see cref="FavouriteCanti"/>'s.
/// </summary>
internal static class FavouriteStar
{
    /// <summary><paramref name="changed"/>: told the new state after a touch; when it returns true the caller has redrawn its list.</summary>
    public static Button Button(PlayerSettings settings, string path, Func<bool, bool>? changed = null)
    {
        var glyph = new TextBlock { FontSize = 22 };
        var star = Look.Classic(glyph);
        void Paint(bool lit)
        {
            glyph.Text = FavouriteCanti.Star(lit);
            glyph.Foreground = lit ? Look.Brass : Look.Muted;
            ToolTip.SetTip(star, FavouriteCanti.StarTip(lit));
        }
        Paint(FavouriteCanti.Is(settings, path));
        star.Click += (_, _) =>
        {
            bool now = FavouriteCanti.Toggle(settings, path);
            if (changed?.Invoke(now) != true) Paint(now);
        };
        star.MinWidth = 52;
        star.MinHeight = 52;
        star.Padding = new Thickness(0);
        return star;
    }

    /// <summary>
    /// A tile of a picker with its star inside, at the right, always there (user, 11 Dec 2026: «deve essere sempre presente su
    /// ogni canto che posso attivare e disattivare»; 11 Dec: inside the tile, a star outside it confused); with «Solo
    /// preferiti» on, one taken out leaves the list (<paramref name="redraw"/>).
    /// </summary>
    public static Control Beside(Button tile, PlayerSettings settings, string path, Action redraw)
    {
        var star = Button(settings, path, now =>
        {
            if (!FavouriteCanti.OnlyFavourites || now) return false;
            redraw();
            return true;
        });
        // Laid over the tile's right end, borderless: one rectangle per piece; the tile's text keeps clear of it
        star.BorderThickness = new Thickness(0);
        star.MinWidth = 44;
        star.MinHeight = 44;
        star.HorizontalAlignment = HorizontalAlignment.Right;
        star.VerticalAlignment = VerticalAlignment.Center;
        star.Margin = new Thickness(0, 0, 4, 0);
        // The pair keeps the tile's own margin, so it lines up with the folder tiles of the same grid
        var cell = new Grid { Margin = tile.Margin, Children = { tile, star } };
        tile.Margin = new Thickness(0);
        tile.Padding = new Thickness(tile.Padding.Left, tile.Padding.Top, 52, tile.Padding.Bottom);
        return cell;
    }
}
