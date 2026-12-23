using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// A box of «label: field» rows over the page, in Ripieno's look (TouchBox), for the writer's dialogs (new score,
/// properties, key, time, text, lyrics). Ported from Score Creator's FormDialog (a WPF window).
/// </summary>
internal sealed class ScoreForm
{
    private readonly string _title;
    private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 14, 0, 14) };

    public ScoreForm(string title) => _title = title;

    private T Row<T>(string label, T control) where T : Control
    {
        int r = _grid.RowDefinitions.Count;
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var l = new TextBlock { Text = label, Foreground = Look.Ink, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 14, 5) };
        Grid.SetRow(l, r);
        Grid.SetRow(control, r);
        Grid.SetColumn(control, 1);
        control.Margin = new Thickness(0, 5, 0, 5);
        _grid.Children.Add(l);
        _grid.Children.Add(control);
        return control;
    }

    private static TextBox Box(string value) => new()
    {
        Text = value, FontSize = 15, MinHeight = 36, Background = Look.PanelHi, Foreground = Look.Ink, BorderBrush = Look.Line, CaretBrush = Look.Ink,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    public TextBox AddText(string label, string value) => Row(label, Box(value));

    public TextBox AddMultiline(string label, string value)
    {
        var box = Box(value);
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.Height = 110;
        box.VerticalContentAlignment = VerticalAlignment.Top;
        return Row(label, box);
    }

    /// <summary>A list to choose from; <paramref name="editable"/> = an editable text with the choices as suggestions.</summary>
    public ComboBox AddCombo(string label, IEnumerable<string> items, int selected, bool editable = false)
    {
        var c = new ComboBox { FontSize = 15, MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch, IsEditable = editable };
        foreach (var i in items) c.Items.Add(i);
        if (selected >= 0 && selected < c.Items.Count) c.SelectedIndex = selected;
        return Row(label, c);
    }

    public CheckBox AddCheck(string label, bool value) => Row(label, new CheckBox { IsChecked = value, Foreground = Look.Ink });

    public void AddNote(string text)
    {
        int r = _grid.RowDefinitions.Count;
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Look.Muted, FontSize = 13, Margin = new Thickness(0, 8, 0, 2) };
        Grid.SetRow(t, r);
        Grid.SetColumnSpan(t, 2);
        _grid.Children.Add(t);
    }

    /// <summary>Shows the box; true = «Va bene».</summary>
    public Task<bool> Ask(Window? owner) => TouchBox.Show<bool>(owner, done =>
    {
        var buttons = new UniformGrid { Columns = 2 };
        var ok = TouchBox.Row(L.T("Va bene"), primary: true, () => done(true));
        var cancel = TouchBox.Row(L.T("Annulla"), primary: false, () => done(false));
        ok.Margin = new Thickness(0, 0, 6, 0);
        cancel.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel { Children = { TouchBox.Title(_title), new ScrollViewer { Content = _grid, MaxHeight = 560 }, buttons } };
        return TouchBox.Frame(stack, 680);
    }, false);
}
