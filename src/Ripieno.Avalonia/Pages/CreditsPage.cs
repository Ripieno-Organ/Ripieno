using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Ripieno.Player;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Who made what Ripieno contains: the page of the WPF program (Views/CreditsView), three columns that scroll down
/// together, with one button under them that is always on the screen. What it says is <see cref="CreditsText"/>.
/// </summary>
internal static class CreditsPage
{
    /// <summary>The credits as a whole page: an optional title on top, one button at the bottom right (WPF CreditsView.Page).</summary>
    public static Control Create(string? title, string button, bool primary, Action clicked)
    {
        var text = CreditsText.Columns();
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Margin = new Thickness(0, 0, 16, 24) };
        for (int i = 0; i < text.Length; i++)
        {
            var column = new StackPanel { Margin = new Thickness(0, 0, 36, 0) };
            if (i == 0)
            {
                column.Children.Add(new TextBlock { Text = AppInfo.Name, FontSize = 40, FontFamily = Look.Display, Foreground = Look.Brass });
                column.Children.Add(Line(CreditsText.ProgramLine, 18, Look.Ink));
                column.Children.Add(Line(CreditsText.Licence, 17, Look.Muted));
            }
            foreach (var section in text[i])
            {
                column.Children.Add(new TextBlock
                {
                    Text = section.Title, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass,
                    Margin = new Thickness(0, 24, 0, 8), TextWrapping = TextWrapping.Wrap,
                });
                foreach (string line in section.Lines) column.Children.Add(Line(line, 17, Look.Ink));
            }
            Grid.SetColumn(column, i);
            columns.Children.Add(column);
        }
        var scroll = new ScrollViewer
        {
            Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AllowAutoHide = false,
        };
        var page = new DockPanel { Margin = new Thickness(40, 28, 40, 24), Background = Look.Ground };
        if (title != null)
        {
            var heading = new TextBlock { Text = title, FontSize = 34, FontFamily = Look.Display, Foreground = Look.Ink, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(heading, Dock.Top);
            page.Children.Add(heading);
        }
        var action = Look.Classic(button, primary, clicked);
        action.FontSize = 22;
        action.Padding = new Thickness(36, 12);
        action.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right;
        action.Margin = new Thickness(0, 16, 0, 0);
        DockPanel.SetDock(action, Dock.Bottom);
        page.Children.Add(action);
        page.Children.Add(scroll);
        // drawn at its real size like the WPF page (19 Nov 2026, user: too big when scaled from 1280x720)
        page.Classes.Add(PageHost.Unscaled);
        return page;
    }

    private static TextBlock Line(string text, double size, IBrush brush) => new()
    {
        Text = text, FontSize = size, Foreground = brush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 5),
    };
}

/// <summary>The credits on their own, from the home page.</summary>
internal sealed class CreditsWindow : Window
{
    public CreditsWindow()
    {
        Title = CreditsText.Title;
        Icon = Look.AppIcon;
        Width = 1320;
        Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowState = WindowState.Maximized;
        Background = Look.Ground;
        Content = new PageHost(CreditsPage.Create(null, L.Pick("Chiudi", "Close"), primary: false, Close));
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
