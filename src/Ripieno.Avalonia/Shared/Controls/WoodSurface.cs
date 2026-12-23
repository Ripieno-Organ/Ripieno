using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// The one place that paints a theme's wood, marble or plaster (25 Nov 2026): the ground behind the stops and the
/// jambs, and the casework (centre, desk, kneeboard). The old woods are stretched over the area as before; the oak
/// finishes are laid as tiles at one pixel per pixel, so their fine grain is never blown up or squeezed.
/// It also owns which pictures a background needs: <see cref="Make"/> makes them ahead, off the screen's thread
/// (6 Dec 2026, user: «quando si preme su sfondo … lo sfondo ci impiega a caricare»), called through
/// <c>Pages.GroundsReady</c> with a bar.
/// </summary>
internal static class WoodSurface
{
    /// <summary>The ground behind the pieces / the jambs, in the jamb colour.</summary>
    public static void Ground(DrawingContext dc, ConsoleTheme theme, Rect area)
    {
        var picture = GroundPicture(theme);
        if (theme.Ground == GroundStyle.Oak) Tiles(dc, picture, area);
        else Paint.Image(dc, picture, area);
    }

    /// <summary>Casework in <paramref name="wood"/> (the centre wood, maybe shaded): oak when the ground is oak.</summary>
    public static void Case(DrawingContext dc, ConsoleTheme theme, Color wood, Rect area, bool vertical = false)
    {
        var picture = CasePicture(theme, wood, vertical);
        if (theme.Ground == GroundStyle.Oak) Tiles(dc, picture, area);
        else Paint.Image(dc, picture, area);
    }

    private static Bitmap GroundPicture(ConsoleTheme theme)
    {
        var tint = ConsoleTheme.ParseColor(theme.JambWood, Colors.SaddleBrown);
        return theme.Ground switch
        {
            GroundStyle.Marble => ThemeTextures.MarbleOf(tint),
            GroundStyle.Plaster => ThemeTextures.PlasterOf(tint),
            GroundStyle.Oak => ThemeTextures.OakOf(tint, theme.GrainContrast, vertical: true),
            _ => ThemeTextures.WoodOf(tint, vertical: true),
        };
    }

    private static Bitmap CasePicture(ConsoleTheme theme, Color wood, bool vertical) =>
        theme.Ground == GroundStyle.Oak ? ThemeTextures.OakOf(wood, theme.GrainContrast, vertical) : ThemeTextures.WoodOf(wood, vertical);

    private static readonly HashSet<string> _made = [];

    /// <summary>What decides a background's pictures: two themes with the same key are painted with the same pictures.</summary>
    private static string KeyOf(ConsoleTheme theme) =>
        string.Join('|', theme.GroundFolder, theme.Background, theme.Ground, theme.JambWood, theme.CentreWood, theme.GrainContrast, theme.Style);

    /// <summary>Whether every picture of this background is already in memory (then it is drawn at once).</summary>
    public static bool Made(ConsoleTheme theme)
    {
        lock (_made) return _made.Contains(KeyOf(theme));
    }

    /// <summary>
    /// Makes now every picture this background is painted with, on any thread: its own picture, the ground, the
    /// casework in the shades <see cref="ConsoleFurniture"/> paints and the centre band of the «Sfondo» card, and the
    /// parchment of the paper-card style. Afterwards drawing it only lays pictures already made.
    /// </summary>
    public static void Make(ConsoleTheme theme)
    {
        if (Made(theme)) return;
        _ = theme.BackgroundImage;
        _ = GroundPicture(theme);
        var wood = ConsoleTheme.ParseColor(theme.CentreWood, Colors.SaddleBrown);
        foreach (double shade in ConsoleFurniture.CaseShades)
            _ = CasePicture(theme, shade == 1 ? wood : KeyboardPainter.Shade(wood, shade), vertical: false);
        _ = CasePicture(theme, wood, vertical: true);   // the centre band of GroundSample
        if (theme.Style == PieceStyle.PaperCard) _ = ThemeTextures.Parchment;
        lock (_made) _made.Add(KeyOf(theme));
    }

    /// <summary>
    /// At the start of Ripieno (27 Nov 2026): every tile the oak themes are painted with is made in the background, at low
    /// priority, where this PC has not got it yet (about 40 tiles, some tenths of a second each, once). Before, they
    /// were made while the theme was being drawn: the page of the looks stood still for seconds the first time.
    /// The tiles of a theme: its ground, and its casework in the three shades ConsoleFurniture paints (the centre wood,
    /// the desk, the kneeboard).
    /// </summary>
    public static Thread PrepareOaks()
    {
        var thread = new Thread(() =>
        {
            foreach (var theme in ConsoleTheme.OakGrounds)
            {
                ThemeTextures.PrepareOak(ConsoleTheme.ParseColor(theme.JambWood, Colors.SaddleBrown), theme.GrainContrast, vertical: true);
                var wood = Paint.ParseColor(theme.CentreWood, Colors.Gray);
                foreach (double shade in ConsoleFurniture.CaseShades)
                    ThemeTextures.PrepareOak(shade == 1 ? wood : KeyboardPainter.Shade(wood, shade), theme.GrainContrast);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Ripieno oak tiles" };
        thread.Start();
        return thread;
    }

    private static void Tiles(DrawingContext dc, Bitmap tile, Rect area) =>
        dc.DrawRectangle(Paint.Tiled(tile, Paint.Pixels(tile).Width), null, area);
}
