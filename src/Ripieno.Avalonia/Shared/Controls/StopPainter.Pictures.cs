using Avalonia;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

internal static partial class StopPainter
{
    /// <summary>
    /// A piece drawn from the theme's own pictures (<see cref="ConsoleTheme.StopOn"/>, <see cref="ConsoleTheme.StopOff"/>):
    /// the one owner for the console and the look samples. Returns where the name is written.
    /// A turned knob (<see cref="ConsoleTheme.KnobHead"/>, 12 Dec 2026, user: «registri a sinistra che guardano a
    /// sinistra e a destra che guardano a destra, si vede un po' di gambo e quando lo attivi si allunga»): StopOn is the
    /// rosette with the shank, the head lies on the same canvas where it is when the stop is drawn; pushed in, it slides
    /// <see cref="ConsoleTheme.KnobTravel"/> of the width towards the rosette and only a little shank shows.
    /// </summary>
    /// <param name="mirrored">On the right jamb: the knob looks to the right (the pictures look to the left).</param>
    public static Rect Picture(DrawingContext dc, ConsoleTheme theme, Bitmap onPicture, Rect r, bool on, bool mirrored)
    {
        var a = theme.TextArea;
        if (theme.Image(theme.KnobHead) is not { } head)
        {
            Paint.Image(dc, on ? onPicture : theme.Image(theme.StopOff) ?? onPicture, r);
            if (!on && theme.StopOff == null && theme.OffDimming > 0)
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(theme.OffDimming * 255), 40, 24, 10)), null, r);
            return new Rect(r.X + a[0] * r.Width, r.Y + a[1] * r.Height, a[2] * r.Width, a[3] * r.Height);
        }

        double slide = on ? 0 : theme.KnobTravel * r.Width;
        double cx = r.X + r.Width / 2;
        using (dc.PushTransform(mirrored ? Matrix.CreateTranslation(-cx, 0) * Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(cx, 0) : Matrix.Identity))
        {
            Paint.Image(dc, onPicture, r);
            // the shade the head throws on the rosette and the wood under it: longer when it stands out
            var face = new Rect(r.X + slide, r.Y, r.Width, r.Height);
            double reach = on ? 0.07 : 0.03;
            dc.DrawEllipse(Paint.Radial(Color.FromArgb(on ? (byte)120 : (byte)80, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)), null,
                new Rect(face.X + face.Width * (a[0] - 0.08), face.Y + face.Height * (0.06 + reach), face.Width * (a[2] + 0.3), face.Height * 0.92));
            Paint.Image(dc, head, face);
        }
        double x = mirrored ? 1 - a[0] - a[2] : a[0];
        return new Rect(r.X + x * r.Width + (mirrored ? -slide : slide), r.Y + a[1] * r.Height, a[2] * r.Width, a[3] * r.Height);
    }
}
