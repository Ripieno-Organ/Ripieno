using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The check box and the radio button as Windows draws them in the WPF program (Aero2: a 13 px white box with a grey
/// edge and a dark tick, a 13 px white ring with a dark dot, the words 4 px after it), instead of Fluent's 20 px box
/// in a 32 px row (20 Nov 2026, user: Avalonia must look the same as WPF). Applied to every page by <see cref="App"/>;
/// a control with its own template (the top bar's tabs) keeps it.
/// </summary>
internal static class ClassicToggles
{
    private static readonly IBrush Fill = Look.Brush("#FFFFFF"), Edge = Look.Brush("#707070"), EdgeOver = Look.Brush("#3C77DD"),
        FillOver = Look.Brush("#F3F9FF"), Glyph = Look.Brush("#212121"), DisabledEdge = Look.Brush("#BCBCBC"), DisabledFill = Look.Brush("#E6E6E6");

    private static readonly Geometry Tick = Geometry.Parse(
        "F1 M 9.97498,1.22334L 4.6983,9.09834L 4.52164,9.09834L 0,5.19331L 1.27664,3.52165L 4.255,6.08833L 8.33331,1.52588e-005L 9.97498,1.22334 Z");

    /// <summary>The global styles: the WPF App.xaml CheckBox (13 type, 4 above and below) and RadioButton (14 type).</summary>
    public static void AddTo(Styles styles)
    {
        styles.Add(new Style(x => x.OfType<CheckBox>())
        {
            Setters =
            {
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<CheckBox>((box, _) => Build(box, round: false))),
                new Setter(Layoutable.MinHeightProperty, 0.0),
                new Setter(TemplatedControl.FontSizeProperty, 13.0),
                new Setter(TemplatedControl.ForegroundProperty, Look.Ink),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(4, -1, 0, 0)),
            },
        });
        styles.Add(new Style(x => x.OfType<RadioButton>())
        {
            Setters =
            {
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<RadioButton>((button, _) => Build(button, round: true))),
                new Setter(Layoutable.MinHeightProperty, 0.0),
                new Setter(TemplatedControl.FontSizeProperty, 14.0),
                new Setter(TemplatedControl.ForegroundProperty, Look.Ink),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(4, -1, 0, 0)),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            },
        });
    }

    private static Control Build(ToggleButton toggle, bool round)
    {
        var mark = new global::Avalonia.Controls.Shapes.Path
        {
            Data = Tick, Fill = Glyph, Stretch = Stretch.None, Margin = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Glyph, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var box = new Border
        {
            Width = 13, Height = 13, Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(round ? 7 : 0), Margin = new Thickness(0, 1, 0, 0), Child = round ? dot : mark,
        };
        var content = new ContentPresenter
        {
            Name = "PART_ContentPresenter",
            [!ContentPresenter.ContentProperty] = toggle[!ContentControl.ContentProperty],
            [!ContentPresenter.ContentTemplateProperty] = toggle[!ContentControl.ContentTemplateProperty],
            [!ContentPresenter.MarginProperty] = toggle[!TemplatedControl.PaddingProperty],
            [!ContentPresenter.VerticalAlignmentProperty] = toggle[!ContentControl.VerticalContentAlignmentProperty],
            [!ContentPresenter.HorizontalAlignmentProperty] = toggle[!ContentControl.HorizontalContentAlignmentProperty],
        };
        Grid.SetColumn(content, 1);
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Background = Brushes.Transparent, Children = { box, content } };
        void Sync()
        {
            bool on = toggle.IsChecked == true;
            mark.IsVisible = on;
            dot.IsVisible = on;
            bool enabled = toggle.IsEffectivelyEnabled;
            box.Background = !enabled ? DisabledFill : toggle.IsPointerOver ? FillOver : Fill;
            box.BorderBrush = !enabled ? DisabledEdge : toggle.IsPointerOver ? EdgeOver : Edge;
            content.Opacity = enabled ? 1 : 0.45;
        }
        Sync();
        toggle.PropertyChanged += (_, e) =>
        {
            if (e.Property == ToggleButton.IsCheckedProperty || e.Property == global::Avalonia.Input.InputElement.IsPointerOverProperty
                || e.Property == global::Avalonia.Input.InputElement.IsEffectivelyEnabledProperty) Sync();
        };
        return root;
    }
}
