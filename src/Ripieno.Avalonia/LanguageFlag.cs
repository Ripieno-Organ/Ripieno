using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ripieno.Player;

namespace Ripieno.Avalonia;

/// <summary>
/// A small flag beside a language name, as in the WPF program (Controls/LanguageFlag): the Italian tricolour for
/// «it», the Union Jack for «en», the Hungarian tricolour for «hu». Drawn, no picture files; 3:2.
/// </summary>
public sealed class LanguageFlag : Control
{
    public string LanguageCode { get; init; } = L.Italian;

    private static readonly IBrush Green = Solid(0x00, 0x92, 0x46), White = Solid(0xF1, 0xF2, 0xF1), Red = Solid(0xCE, 0x2B, 0x37);
    private static readonly IBrush Navy = Solid(0x01, 0x21, 0x69), UkRed = Solid(0xC8, 0x10, 0x2E);
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), 1).ToImmutable();

    public LanguageFlag()
    {
        Width = 30;
        Height = 20;
    }

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var all = new Rect(0, 0, w, h);
        using (dc.PushClip(all))
        {
            if (LanguageCode == L.English)
            {
                dc.DrawRectangle(Navy, null, all);
                // White diagonals, red diagonals, white cross, red cross
                double unit = h / 30;
                dc.DrawLine(new Pen(White, 6 * unit), new Point(0, 0), new Point(w, h));
                dc.DrawLine(new Pen(White, 6 * unit), new Point(w, 0), new Point(0, h));
                dc.DrawLine(new Pen(UkRed, 2 * unit), new Point(0, 0), new Point(w, h));
                dc.DrawLine(new Pen(UkRed, 2 * unit), new Point(w, 0), new Point(0, h));
                dc.DrawRectangle(White, null, new Rect(w / 2 - 5 * unit, 0, 10 * unit, h));
                dc.DrawRectangle(White, null, new Rect(0, h / 2 - 5 * unit, w, 10 * unit));
                dc.DrawRectangle(UkRed, null, new Rect(w / 2 - 3 * unit, 0, 6 * unit, h));
                dc.DrawRectangle(UkRed, null, new Rect(0, h / 2 - 3 * unit, w, 6 * unit));
            }
            else if (LanguageCode == L.Hungarian)
            {
                dc.DrawRectangle(Red, null, new Rect(0, 0, w, h / 3));
                dc.DrawRectangle(White, null, new Rect(0, h / 3, w, h / 3));
                dc.DrawRectangle(Green, null, new Rect(0, 2 * h / 3, w, h - 2 * h / 3));
            }
            else
            {
                dc.DrawRectangle(Green, null, new Rect(0, 0, w / 3, h));
                dc.DrawRectangle(White, null, new Rect(w / 3, 0, w / 3, h));
                dc.DrawRectangle(Red, null, new Rect(2 * w / 3, 0, w - 2 * w / 3, h));
            }
        }
        dc.DrawRectangle(null, Edge, new Rect(0.5, 0.5, w - 1, h - 1));
    }

    private static IBrush Solid(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b)).ToImmutable();
}
