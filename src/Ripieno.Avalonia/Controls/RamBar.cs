using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The memory the sample set may use, as one bar (the WPF program's Views/RamBar.cs, 2 Nov 2026): the whole bar is the
/// RAM left over by the system and the other programs, the organ fills it in brass (red when it does not fit), the rest
/// is still free. Under the quality squares and on the loading page. What it says is <see cref="RamFigures"/>.
/// </summary>
internal sealed class RamBar : StackPanel
{
    private readonly TextBlock _text = new() { FontSize = 13, Margin = new Thickness(0, 0, 0, 5), Foreground = Look.Muted };
    private readonly Grid _track = new() { Height = 14, ColumnDefinitions = new ColumnDefinitions("0*,1*") };
    private readonly Border _organ = new() { Background = Look.RamOrgan };

    public RamBar()
    {
        _track.Children.Add(_organ);
        Children.Add(_text);
        Children.Add(new Border
        {
            Child = _track, CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderThickness = new Thickness(1),
            BorderBrush = Look.Line, Background = Look.Track,
        });
    }

    /// <summary>
    /// <paramref name="others"/> = bytes other programs use; <paramref name="organ"/> = bytes of the organ;
    /// <paramref name="fitsBytes"/> = most the organ may take before it is red.
    /// </summary>
    public void Set(long total, long others, long organ, long fitsBytes) => Show(RamFigures.Of(total, others, organ, fitsBytes));

    public void Show(RamFigures? figures)
    {
        if (figures is not { } f) return;
        _track.ColumnDefinitions[0].Width = new GridLength(f.Organ, GridUnitType.Star);
        _track.ColumnDefinitions[1].Width = new GridLength(f.Usable - f.Organ, GridUnitType.Star);
        _organ.Background = f.Over ? Look.RamOver : Look.RamOrgan;
        _text.Text = f.Text;
    }
}
