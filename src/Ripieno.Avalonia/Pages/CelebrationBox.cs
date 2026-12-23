using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Shared = Ripieno.Player.Views.CelebrationChooser;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Nuovo repertorio: per quale celebrazione?» (the WPF CelebrationChooser): one column per group (Sundays, seasons, Holy
/// Week, sacraments), one big button per celebration with its hint under the name; everything visible, nothing to
/// scroll. «Annulla» stands beside the title so the tallest column (the seasons) keeps buttons of touch size at 720.
/// </summary>
internal static class CelebrationBox
{
    /// <summary>The celebration touched, or null when the box was left.</summary>
    public static Task<Celebration?> Ask(Window? owner, string? title = null, string? hint = null) =>
        TouchBox.Show<Celebration?>(owner, done => Create(done, title, hint), null);

    /// <summary>The box: what the shots draw.</summary>
    public static Control Create(Action<Celebration?> done, string? title = null, string? hint = null)
    {
        var columns = new UniformGrid { Rows = 1, Columns = Celebrations.Groups.Count };
        foreach (var (group, celebrations) in Shared.ByGroup())
        {
            var column = new StackPanel { Margin = new Thickness(6, 0), Spacing = 8 };
            column.Children.Add(new TextBlock { Text = group, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass, Margin = new Thickness(0, 0, 0, 2) });
            foreach (var c in celebrations)
            {
                var text = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = L.T(c.Name), FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = L.T(c.Hint), FontSize = 12, Foreground = Look.Muted, TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                };
                var button = Look.Button(text, clicked: () => done(c));
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.MinWidth = 0;
                button.MinHeight = 58;
                button.Padding = new Thickness(12, 4);
                ToolTip.SetTip(button, L.T(c.Hint) + "\n" + Shared.MomentsOf(c));
                column.Children.Add(button);
            }
            columns.Children.Add(column);
        }
        var cancel = Look.Button(L.T("Annulla"), clicked: () => done(null));
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(cancel, Dock.Right);
        head.Children.Add(cancel);
        head.Children.Add(TouchBox.Title(title ?? Shared.DefaultTitle));
        var page = new DockPanel();
        var top = new StackPanel
        {
            Children = { head, new TextBlock { Text = hint ?? Shared.DefaultHint, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) } },
        };
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        page.Children.Add(columns);
        var frame = TouchBox.Frame(page, 1200);
        frame.Height = 700;
        frame.Padding = new Thickness(24, 18, 24, 16);
        return frame;
    }
}
