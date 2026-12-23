using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The progress bar of writing «a tempo» (1 Dec 2026, user: «facciamo scorrere una barra di avanzamento con delle tappe che
/// sono le note colorate … quando arriva alla seconda, la barra si colora … con il colore della nota»): one cell per value
/// of the group, from the shortest, each in its colour; while a key is held the bar fills from the left, inside each cell
/// as the time to the next value goes by, and takes the colour of the value reached. A red line marks where the bar of
/// music ends (held past it, the note goes on tied into the next bar). Drawn only; <see cref="TimedEntry"/> decides.
/// </summary>
internal sealed class TimedProgressView : Control
{
    private static readonly Dictionary<DurationType, Color> Colours = new()
    {
        [DurationType.ThirtySecond] = Color.Parse("#26A69A"), [DurationType.Sixteenth] = Color.Parse("#8E6FD8"),
        [DurationType.Eighth] = Color.Parse("#4A90E2"), [DurationType.Quarter] = Color.Parse("#3FBF6F"),
        [DurationType.Half] = Color.Parse("#F0A030"), [DurationType.Whole] = Color.Parse("#D9534F"),
    };

    private static readonly Dictionary<DurationType, int> Glyphs = new()
    {
        [DurationType.Whole] = 0x1D15D, [DurationType.Half] = 0x1D15E, [DurationType.Quarter] = 0x1D15F,
        [DurationType.Eighth] = 0x1D160, [DurationType.Sixteenth] = 0x1D161, [DurationType.ThirtySecond] = 0x1D162,
    };

    private static readonly IBrush BarEnd = new SolidColorBrush(Color.Parse("#E53935"));
    private readonly Typeface _music, _text, _bold;
    private IReadOnlyList<TimedStage> _stages = [];
    private double _held, _barEndMs = -1;
    private bool _holding, _rest;

    public TimedProgressView(FontFamily music)
    {
        Height = 62;
        _music = new Typeface(music);
        _text = new Typeface(Look.Body);
        _bold = new Typeface(Look.Body, FontStyle.Normal, FontWeight.Bold);
    }

    /// <summary>What to draw: the stages, how long the key has been held, whether it is a rest, where the bar ends (ms, -1 = none).</summary>
    public void Show(IReadOnlyList<TimedStage> stages, bool holding, double heldMs, bool rest, double barEndMs)
    {
        _stages = stages;
        _holding = holding;
        _held = heldMs;
        _rest = rest;
        _barEndMs = barEndMs;
        InvalidateVisual();
    }

    /// <summary>Where <paramref name="ms"/> held falls on the bar (0..1): each cell takes the time to the next value.</summary>
    private double FractionOf(double ms)
    {
        int n = _stages.Count;
        if (n == 0) return 0;
        for (int i = 0; i < n; i++)
        {
            double from = _stages[i].ReachMs;
            double to = i + 1 < n ? _stages[i + 1].ReachMs : _stages[i].ReachMs / Math.Max(TimedEntry.Reach, 0.01);
            if (ms < to || i == n - 1)
                return (i + Math.Clamp((ms - from) / Math.Max(1, to - from), 0, 1)) / n;
        }
        return 1;
    }

    public override void Render(DrawingContext dc)
    {
        var size = Bounds.Size;
        dc.FillRectangle(Look.Panel, new Rect(size));
        int n = _stages.Count;
        if (n == 0) return;
        double left = 12, top = 6, width = size.Width - 24, height = size.Height - 12, cell = width / n;
        int reached = -1;
        if (_holding)
            for (int i = 0; i < n && _held >= _stages[i].ReachMs; i++) reached = i;
        // The cells, faint in their colours
        for (int i = 0; i < n; i++)
        {
            var c = Colours[_stages[i].Type];
            var r = new Rect(left + i * cell + 2, top, cell - 4, height);
            dc.DrawRectangle(new SolidColorBrush(c, 0.18), new Pen(new SolidColorBrush(c), i == reached ? 3 : 1.5), r, 6, 6);
        }
        // The fill, in the colour of the value reached
        if (reached >= 0)
        {
            double w = FractionOf(_held) * width;
            var c = Colours[_stages[reached].Type];
            dc.DrawRectangle(new SolidColorBrush(c, 0.75), null, new Rect(left + 2, top, Math.Max(0, w - 4), height), 6, 6);
        }
        // The names on top
        for (int i = 0; i < n; i++)
        {
            var type = _stages[i].Type;
            bool on = i == reached;
            var ink = on ? Brushes.White : Look.Ink;
            var glyph = new FormattedText(char.ConvertFromUtf32(Glyphs[type]), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _music, 26, ink);
            string name = _rest ? L.F("Pausa di {0}", L.T(Dur.ItalianName(type)).ToLowerInvariant()) : L.T(Dur.ItalianName(type));
            var label = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, on ? _bold : _text, 15, ink);
            double total = glyph.Width + 8 + label.Width, x = left + i * cell + (cell - total) / 2;
            dc.DrawText(glyph, new Point(x, top + (height - glyph.Height) / 2));
            dc.DrawText(label, new Point(x + glyph.Width + 8, top + (height - label.Height) / 2));
        }
        // Where the bar of music ends
        if (_barEndMs >= 0 && _barEndMs <= _stages[^1].ReachMs / TimedEntry.Reach)
        {
            double x = left + FractionOf(_barEndMs) * width;
            dc.DrawLine(new Pen(BarEnd, 3), new Point(x, top - 4), new Point(x, top + height + 4));
            var t = new FormattedText(L.T("fine battuta"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _text, 11, BarEnd);
            dc.DrawText(t, new Point(Math.Min(x + 4, size.Width - t.Width - 2), top + height - t.Height));
        }
    }
}
