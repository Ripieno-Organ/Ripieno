using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Ripieno.Avalonia;

/// <summary>
/// A small flag beside a language name, drawn from the words its file gives («@flag», see Lingue\LEGGIMI.txt): no picture
/// files; 3:2. «vertical», «horizontal» = stripes in the colours that follow (a colour said twice makes a stripe twice as
/// wide), «cross» = the northern cross on its ground, «union-jack» = the British one. None, or not understood: the code.
/// </summary>
public sealed class LanguageFlag : Control
{
    public required LanguageInfo Language { get; init; }

    private static readonly IBrush White = Solid(0xF1, 0xF2, 0xF1), Navy = Solid(0x01, 0x21, 0x69), UkRed = Solid(0xC8, 0x10, 0x2E);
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
        string[] words = Language.Flag.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var colours = words.Skip(1).Select(c => Color.TryParse(c, out var colour) ? (IBrush)new SolidColorBrush(colour).ToImmutable() : null).OfType<IBrush>().ToArray();
        using (dc.PushClip(new Rect(0, 0, w, h)))
        {
            switch (words.FirstOrDefault())
            {
                case "union-jack": UnionJack(dc, w, h); break;
                case "vertical" when colours.Length > 0: Stripes(dc, w, h, colours, vertical: true); break;
                case "horizontal" when colours.Length > 0: Stripes(dc, w, h, colours, vertical: false); break;
                case "cross" when colours.Length > 1: Cross(dc, w, h, colours); break;
                default: Code(dc, w, h); break;
            }
        }
        dc.DrawRectangle(null, Edge, new Rect(0.5, 0.5, w - 1, h - 1));
    }

    private static void Stripes(DrawingContext dc, double w, double h, IBrush[] colours, bool vertical)
    {
        // each one down to the edge, the next over it: no hair of the ground between two stripes
        for (int i = 0; i < colours.Length; i++)
        {
            double from = (double)i / colours.Length;
            dc.DrawRectangle(colours[i], null, vertical ? new Rect(w * from, 0, w - w * from, h) : new Rect(0, h * from, w, h - h * from));
        }
    }

    private static void Cross(DrawingContext dc, double w, double h, IBrush[] colours)
    {
        dc.DrawRectangle(colours[0], null, new Rect(0, 0, w, h));
        double wide = h / 4;
        foreach (var arm in colours.Skip(1).Take(2))
        {
            dc.DrawRectangle(arm, null, new Rect(w * 0.36 - wide / 2, 0, wide, h));
            dc.DrawRectangle(arm, null, new Rect(0, h / 2 - wide / 2, w, wide));
            wide /= 2;
        }
    }

    private static void UnionJack(DrawingContext dc, double w, double h)
    {
        dc.DrawRectangle(Navy, null, new Rect(0, 0, w, h));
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

    private void Code(DrawingContext dc, double w, double h)
    {
        dc.DrawRectangle(Look.PanelHi, null, new Rect(0, 0, w, h));
        var text = new FormattedText(Language.Code.ToUpperInvariant(), L.Culture, FlowDirection.LeftToRight, new Typeface(Look.Body), h * 0.6, Look.Ink);
        dc.DrawText(text, new Point((w - text.Width) / 2, (h - text.Height) / 2));
    }

    private static IBrush Solid(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b)).ToImmutable();
}
