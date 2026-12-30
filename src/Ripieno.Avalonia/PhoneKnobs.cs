using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Ripieno.Player.Controls;
using Ripieno.Player.Themes;
using SkiaSharp;

namespace Ripieno.Avalonia;

/// <summary>
/// The stops' looks of the light Android app (27 Dec 2026, user: «qualcosa di quelli già usati in ripieno», then «10,8,17»
/// beside the 16 and the 1), made from Ripieno's own themes by its own painters: a knob drawn and one pushed in with no name,
/// the jamb's wood, and «aspetti.json» with the lettering. The phone writes the names. To add a look: a line in
/// <see cref="Looks"/>, then <c>Ripieno --temi src\Ripieno.Android\Pomelli --pomelli-telefono</c>.
/// </summary>
internal static class PhoneKnobs
{
    private const int Side = 512;

    /// <summary>
    /// Only round knobs: they fill the phone's squares. Share = the piece in the picture's side (the rest is the room of its
    /// shadow); Face = the radius the name may fill and Down = how far under the middle its centre is, in sides of the piece.
    /// </summary>
    private static readonly (string Theme, string Id, double Share, double Face, double Down)[] Looks =
    [
        ("Novecento italiano (porcellana e ottone, noce)", "novecento", 0.88, 0.385, 0),
        ("Cavaillé (pomelli di porcellana)", "cavaille", 0.86, 0.42, 0),
        ("Catalina avorio e cromo", "catalina", 0.90, 0.38, 0),
        ("Pomelli dorati", "dorati", 0.98, 0.31, 0.04),
        ("Vittoriano inglese (avorio, iniziale gotica dorata)", "vittoriano", 0.88, 0.375, 0),
    ];

    public static void Make(string folder, Action<string> say)
    {
        var all = ConsoleTheme.All();
        var written = new List<object>();
        foreach (var (name, id, share, face, down) in Looks)
        {
            var theme = all.First(t => t.Name == name);
            double side = Side * share, at = (Side - side) * 0.25;   // the shadows fall to the lower right
            var piece = new Rect(at, at, side, side);
            string on = Knob(true), off = Knob(false);
            Save(Path.Combine(folder, id + "-legno.webp"), 540, 960, 82, dc => WoodSurface.Ground(dc, theme, new Rect(0, 0, 540, 960)));
            string font = RipienoFonts.FileOf(theme.Font, bold: true);
            // How the phone makes it bold: along the font's own axis, by itself, or not at all
            var type = RipienoFonts.Skia(theme.Font, bold: true);
            string bold = type.GetTableTags().Contains(0x66766172u) ? "asse" : type.FontWeight >= 600 ? "" : "finto";
            string? initial = theme.InitialFont is { } f ? RipienoFonts.FileOf(f) : null;
            written.Add(new
            {
                id, nome = name.Split(" (")[0], inchiostro = on, inchiostroSpento = off,
                carattere = font, grassetto = bold, maiuscolo = theme.SmallCaps, iniziale = theme.InitialColor, carattereIniziale = initial,
                x = (at + side / 2) / Side, y = (at + side * (0.5 + down)) / Side, raggio = side * face / Side,
            });
            say($"  {id}: {font} {bold} {initial}");

            string Knob(bool drawn)
            {
                Color ink = default;
                Save(Path.Combine(folder, $"{id}-{(drawn ? "inserito" : "spento")}.webp"), Side, Side, 90, dc =>
                {
                    var r = piece;
                    ink = StopPainter.Draw(dc, theme, ref r, drawn, number: 0, dip: 1);
                });
                return $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}";
            }
        }
        File.WriteAllText(Path.Combine(folder, "aspetti.json"), JsonSerializer.Serialize(written, new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
    }

    private static void Save(string file, int width, int height, int quality, Action<DrawingContext> draw)
    {
        using var picture = new RenderTargetBitmap(new PixelSize(width, height));
        using (var dc = picture.CreateDrawingContext()) draw(dc);
        using var png = new MemoryStream();
        picture.Save(png);
        using var again = SKBitmap.Decode(png.ToArray());
        using var data = again.Encode(SKEncodedImageFormat.Webp, quality);
        File.WriteAllBytes(file, data.ToArray());
    }
}
