using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// A short text asked with a finger (the name of a repertoire, of a canto), as the WPF program asks it
/// (Views/TouchText.cs): a big text box and two big buttons. Enter confirms, Esc leaves; the text starts selected.
/// </summary>
internal static class TouchText
{
    /// <summary>The text typed, or null when the box was left without confirming.</summary>
    public static Task<string?> Ask(Window? owner, string title, string message, string initial) =>
        TouchBox.Show<string?>(owner, done => Content(title, message, initial, done), null);

    /// <summary>The box itself: what the shots draw.</summary>
    public static Control Content(string title, string message, string initial, Action<string?> done)
    {
        var box = new TextBox
        {
            Text = initial, FontSize = 22, MinHeight = 56, Padding = new Thickness(12, 0), VerticalContentAlignment = VerticalAlignment.Center,
            Background = Look.PanelHi, Foreground = Look.Ink, BorderBrush = Look.Line, CaretBrush = Look.Ink, Margin = new Thickness(0, 0, 0, 22),
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            done(box.Text ?? "");
        };
        box.AttachedToVisualTree += (_, _) => box.SelectAll();
        var stack = new StackPanel
        {
            Children =
            {
                TouchBox.Title(title),
                new TextBlock { Text = message, FontSize = 15, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 18) },
                Controls.TouchKeyboard.With(box, () => done(box.Text ?? "")),
                TouchBox.Row(L.T("Va bene"), primary: true, () => done(box.Text ?? "")),
                TouchBox.Row(L.T("Annulla"), primary: false, () => done(null)),
            },
        };
        return TouchBox.Frame(stack, 560);
    }
}
