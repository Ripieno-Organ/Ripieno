using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ripieno.Avalonia;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// The small pictures of the «Aspetto» cards, as the WPF ones (Views/LookSamples.cs, 19 Nov 2026): one stop of a theme
/// lettered «Ripieno», a background with its centre band, a pedalboard alone. Drawn by the shared painters (StopPainter,
/// ThemeTextures, KeyboardPainter): the choice of a theme is made on a single stop, not on a whole console.
/// </summary>
internal sealed class StopSample(ConsoleTheme theme) : Control
{
    public override void Render(DrawingContext dc)
    {
        double dip = PageHost.PixelsPerUnit(this);
        var area = new Rect(Bounds.Size);
        dc.FillRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x1A, 0x12)), area);
        if (theme.Style == PieceStyle.List)
        {
            LookSampleText.Write(dc, L.T("Elenco semplice"), Colors.White, area.Width * 0.5, area.Height / 2, area.Width * 0.9, area.Height * 0.4, RipienoFonts.Ui);
            return;
        }
        // The piece at its own proportions, as large as the room allows
        double aspect = Math.Max(0.4, theme.Aspect);
        double h = Math.Min(area.Height * 0.86, area.Width * 0.86 / aspect), w = h * aspect;
        var r = new Rect((area.Width - w) / 2, (area.Height - h) / 2, w, h);
        Color text = ConsoleTheme.ParseColor(theme.TextColor, Colors.Black);
        var t = theme.Image(theme.StopOn) is { } picture ? StopPainter.Picture(dc, theme, picture, r, on: true, mirrored: false) : (Rect?)null;
        if (t == null) text = StopPainter.Draw(dc, theme, ref r, on: true, number: 1, dip);
        var a = theme.TextArea;
        if (t is { } at) a = [(at.X - r.X) / r.Width, (at.Y - r.Y) / r.Height, at.Width / r.Width, at.Height / r.Height];
        string label = theme.FootageOnOwnLine ? "Ripieno\n" + RipienoKnob.Sigla : "Ripieno " + RipienoKnob.Sigla;
        if (theme.SmallCaps) label = label.ToUpperInvariant();
        LookSampleText.Write(dc, label, text, r.X + (a[0] + a[2] / 2) * r.Width, r.Y + (a[1] + a[3] / 2) * r.Height, a[2] * r.Width, a[3] * r.Height, theme.Font,
            theme.Bold ? FontWeight.Bold : FontWeight.SemiBold, theme.Italic ? FontStyle.Italic : FontStyle.Normal,
            theme.InitialColor == null ? null : ConsoleTheme.ParseColor(theme.InitialColor, text), theme.InitialFont);
    }
}

/// <summary>The background of a theme with the centre band in its own wood and a division title (WPF GroundSample).</summary>
internal sealed class GroundSample(ConsoleTheme theme) : Control
{
    public override void Render(DrawingContext dc)
    {
        var area = new Rect(Bounds.Size);
        if (area.Width < 4 || area.Height < 4) return;
        if (theme.BackgroundImage is { } picture) dc.DrawImage(picture, area);
        else WoodSurface.Ground(dc, theme, area);
        var centre = new Rect(area.Width * 0.38, 0, area.Width * 0.24, area.Height);
        WoodSurface.Case(dc, theme, ConsoleTheme.ParseColor(theme.CentreWood, Colors.SaddleBrown), centre, vertical: true);
        var shade = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
        dc.FillRectangle(shade, new Rect(centre.X - 2, 0, 2, area.Height));
        dc.FillRectangle(shade, new Rect(centre.Right, 0, 2, area.Height));
        string colour = theme.HeaderColor ?? (theme.BackgroundImage == null ? "#EAD9AE" : theme.TitleColor);
        var ft = new FormattedText("Grand-Orgue", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, RipienoFonts.Typeface(theme.Font, false, 600),
            Math.Max(6, area.Height * 0.16), new SolidColorBrush(ConsoleTheme.ParseColor(colour, Colors.Ivory)))
        { MaxTextWidth = area.Width * 0.36, TextAlignment = TextAlignment.Center, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(ft, new Point(area.Width * 0.01, area.Height * 0.2));
    }
}

/// <summary>The organ's pedalboard alone in a pedalboard theme (WPF PedalSample).</summary>
internal sealed class PedalSample : Control
{
    private readonly KeyboardPainter _painter;
    private readonly ManualControl? _pedal;
    private readonly double _aspect;

    public PedalSample(ManualControl? pedal, KeyboardTheme keys, PedalboardTheme? pedals)
    {
        _pedal = pedal;
        _painter = new KeyboardPainter(keys) { Pedals = pedals };
        _aspect = pedals?.Aspect ?? 0.47;
    }

    public override void Render(DrawingContext dc)
    {
        var area = new Rect(Bounds.Size);
        dc.FillRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x10, 0x0C)), area);
        if (_pedal == null || area.Width < 10) return;
        _painter.Dip = PageHost.PixelsPerUnit(this);
        double w = Math.Min(area.Width * 0.96, area.Height * 0.96 / _aspect), h = w * _aspect;
        _painter.Clear();
        _painter.DrawPedalboard(dc, _pedal, new Rect((area.Width - w) / 2, (area.Height - h) / 2, w, h));
    }
}

internal static class LookSampleText
{
    /// <summary>The text at the largest size that fits the box, centred on the point given.</summary>
    public static void Write(DrawingContext dc, string text, Color colour, double cx, double cy, double width, double height, string font,
        FontWeight weight = FontWeight.Normal, FontStyle style = FontStyle.Normal, Color? initial = null, string? initialFont = null)
    {
        var typeface = RipienoFonts.Typeface(font, style == FontStyle.Italic, (int)weight);
        var brush = new SolidColorBrush(colour);
        FormattedText Plain(string s, double em) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, em, brush);
        // Lines break only between words, never inside one (Avalonia breaks «XIX-XXII» at its hyphen): when the text is too
        // wide for one line, each word goes on a line of its own
        FormattedText Make(double em)
        {
            string shown = text.Contains('\n') || Plain(text, em).Width <= width ? text : text.Replace(' ', '\n');
            return new FormattedText(shown, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, em, brush)
                { TextAlignment = TextAlignment.Center, MaxTextWidth = Math.Max(1, width) };
        }
        var words = text.Split(' ', '\n');
        double Widest(double em) => words.Max(w => Plain(w, em).Width);
        double size = Math.Max(4, height);
        var ft = Make(size);
        while (size > 4 && (ft.Height > height || ft.Width > width || Widest(size) > width)) ft = Make(size *= 0.92);
        if (initial is { } first) ft.SetForegroundBrush(new SolidColorBrush(first), 0, 1);
        if (initialFont != null)
        {
            ft.SetFontFamily(RipienoFonts.Family(initialFont), 0, 1);
            ft.SetFontSize(size * 1.2, 0, 1);
        }
        dc.DrawText(ft, new Point(cx - width / 2, cy - ft.Height / 2));
    }
}
