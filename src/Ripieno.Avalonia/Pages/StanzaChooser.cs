using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Every stanza of a hymn in full, side by side (WPF Views/StanzaChooser.cs, 5 Nov 2026): each one a big button, lit
/// when it is sung; touching it leaves it out. Columns instead of a long list, so it fits without scrolling. Columns,
/// texts and the result are <see cref="StanzaChoice"/>, the same as the WPF box. Used by the canto editor and the
/// Liturgia stand.
/// </summary>
internal static class StanzaChooser
{
    /// <summary>The stanzas (1-based) left out, or null when the box was left without «Fatto».</summary>
    public static Task<List<int>?> Ask(Window? owner, string title, IReadOnlyList<string> stanzas, IReadOnlyCollection<int> skipped) =>
        TouchBox.Show<List<int>?>(owner, done => Content(title, stanzas, skipped, done), null);

    /// <summary>The box: the title, what lit means, a button per stanza, «Fatto» and «Annulla».</summary>
    public static Control Content(string title, IReadOnlyList<string> stanzas, IReadOnlyCollection<int> skipped, Action<List<int>?> done)
    {
        int columns = Math.Max(1, StanzaChoice.Columns(stanzas.Count));
        double width = Math.Min(1180, StanzaChoice.ColumnWidth * columns);
        var sung = Enumerable.Range(1, stanzas.Count).Select(k => !skipped.Contains(k)).ToList();
        var grid = new UniformGrid { Columns = columns };
        for (int i = 0; i < stanzas.Count; i++)
        {
            int index = i;
            var button = Look.Button(new TextBlock { Text = StanzaChoice.Label(i, stanzas[i]), TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 21 });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.VerticalContentAlignment = VerticalAlignment.Top;
            button.Padding = new Thickness(14, 10);
            button.Margin = new Thickness(0, 0, 10, 10);
            Look.Lit(button, sung[i]);
            button.FontWeight = FontWeight.Normal;
            button.Click += (_, _) =>
            {
                sung[index] = !sung[index];
                Look.Lit(button, sung[index]);
                button.FontWeight = FontWeight.Normal;
            };
            grid.Children.Add(button);
        }
        var stack = new StackPanel();
        stack.Children.Add(TouchBox.Title(StanzaChoice.Title(title)));
        stack.Children.Add(new TextBlock { Text = StanzaChoice.Explanation, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
        // Many long stanzas on a small screen: the stanzas scroll, «Fatto» and «Annulla» stay
        stack.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 440 });
        var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
        var ok = TouchBox.Row(L.T("Fatto"), primary: true, () => done(StanzaChoice.Skipped(sung)));
        ok.Margin = new Thickness(0, 0, 6, 0);
        var cancel = TouchBox.Row(L.T("Annulla"), primary: false, () => done(null));
        cancel.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        stack.Children.Add(buttons);
        return TouchBox.Frame(stack, width + 54);
    }
}
