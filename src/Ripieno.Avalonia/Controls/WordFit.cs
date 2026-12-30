using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// A wrapped title that never breaks a word: in a narrow column the lettering gets smaller, just enough for the longest word
/// (29 Dec 2026, «Generalkombinationen» over one column of the plain list). With room enough it is the plain text block.
/// </summary>
internal sealed class WordFit : Decorator
{
    private const double Smallest = 11;
    private readonly TextBlock _title;
    private readonly double _size;
    private double _longest = -1;

    public WordFit(TextBlock title)
    {
        _title = title;
        _size = title.FontSize;
        Child = title;
    }

    /// <summary>The widest piece that cannot be divided, at full size (a hyphen is a place to go on a new line).</summary>
    private double Longest()
    {
        if (_longest >= 0) return _longest;
        var typeface = new Typeface(_title.FontFamily, _title.FontStyle, _title.FontWeight);
        return _longest = (_title.Text ?? "").Replace("-", "- ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new FormattedText(w, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, _size, Brushes.Black).Width).DefaultIfEmpty(0).Max();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double room = availableSize.Width - _title.Margin.Left - _title.Margin.Right - 1, longest = Longest();
        double size = longest <= room || longest <= 0 ? _size : Math.Max(Math.Min(Smallest, _size), Math.Floor(_size * room / longest * 2) / 2);
        if (_title.FontSize != size) _title.FontSize = size;
        return base.MeasureOverride(availableSize);
    }
}
