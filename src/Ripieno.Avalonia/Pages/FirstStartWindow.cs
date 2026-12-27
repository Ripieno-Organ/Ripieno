using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The first start, as in the WPF program (Views/FirstStartWindow): the language first, one of <see cref="Languages.All"/>, then what
/// Ripieno is and is not (open source, not a professional product: <see cref="CreditsText.NoticeText"/>), then the
/// credits, then Ripieno opens on its guided first setup (MainWindow.FirstSetup). The language the system speaks is the one already lit; closing the window keeps it.
/// Shown once: the choice is saved in the settings.
/// </summary>
internal sealed class FirstStartWindow : Window
{
    /// <summary>The code of the language chosen: the computer's until a button is touched.</summary>
    public string Language { get; private set; }

    public FirstStartWindow()
    {
        Language = Languages.OfSystem(CultureInfo.CurrentUICulture);
        Title = AppInfo.Name;
        Icon = Look.AppIcon;
        Width = 1320;
        Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowState = WindowState.Maximized;
        Background = Look.Ground;
        ShowLanguage();
    }

    private void Show(Control page) => Content = new PageHost(page);

    private void ShowLanguage()
    {
        var page = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        page.Children.Add(new TextBlock { Text = AppInfo.Name, FontSize = 54, FontFamily = Look.Display, Foreground = Look.Brass, HorizontalAlignment = HorizontalAlignment.Center });
        var languages = Languages.All;
        // One line for each while they are few; then Italian and English stand for all
        foreach (var language in languages.Take(languages.Count <= 4 ? 4 : 2)) page.Children.Add(Centered(language.Subtitle, 16, muted: true));
        var ask = Centered(string.Join(" · ", languages.Select(l => l.Choose).Where(c => c.Length > 0)), 20, muted: false);
        ask.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap;
        ask.TextAlignment = global::Avalonia.Media.TextAlignment.Center;
        ask.MaxWidth = 1160;
        ask.Margin = new Thickness(0, 48, 0, 20);
        page.Children.Add(ask);
        // Four in a row, the rows in the middle
        foreach (var four in languages.Chunk(4))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 28, Margin = new Thickness(0, 0, 0, 20) };
            row.Children.AddRange(four.Select(LanguageButton));
            page.Children.Add(row);
        }
        // drawn at its real size and in the middle, like the WPF page (19 Nov 2026, user)
        page.Classes.Add(PageHost.Unscaled);
        Show(page);
    }

    private Button LanguageButton(LanguageInfo language)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 14,
            Children =
            {
                new LanguageFlag { Language = language, Width = 45, Height = 30, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = language.Name, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        // 12 Dec 2026, user: all languages drawn the same, none picked out in brass (it was the last one used)
        var button = Look.Classic(content, clicked: () =>
        {
            Language = language.Code;
            L.Use(language.Code);
            ShowNotice();
        });
        button.FontSize = 24;
        button.Width = 260;
        button.Height = 86;
        return button;
    }

    /// <summary>Open source, given as it is, not a professional product: read before the credits.</summary>
    internal void ShowNotice()
    {
        var page = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 960 };
        page.Children.Add(new TextBlock { Text = CreditsText.NoticeTitle, FontSize = 40, FontFamily = Look.Display, Foreground = Look.Brass, HorizontalAlignment = HorizontalAlignment.Center });
        page.Children.Add(new TextBlock
        {
            Text = CreditsText.NoticeText, FontSize = 20, Foreground = Look.Ink, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 28, 0, 36),
        });
        var go = Look.Classic(CreditsText.NoticeContinue, primary: true, clicked: ShowCredits);
        go.FontSize = 24;
        go.MinWidth = 320;
        go.Height = 86;
        go.HorizontalAlignment = HorizontalAlignment.Center;
        page.Children.Add(go);
        page.Classes.Add(PageHost.Unscaled);
        Show(page);
    }

    private void ShowCredits() =>
        Show(CreditsPage.Create(CreditsText.Title, L.Pick("Apri Ripieno", "Open Ripieno"), primary: true, Close));

    /// <summary>
    /// The pages of the first start, each taken out of a window never shown, for the comparison with the WPF
    /// program (--confronto, MainWindow.Comparison.Ingresso.cs).
    /// </summary>
    internal static (string Name, Func<Control> Make)[] ComparisonPages() =>
    [
        ("primo avvio - lingua", () => Take(_ => { })),
        ("primo avvio - open source", () => Take(w => w.ShowNotice())),
        ("primo avvio - riconoscimenti", () => Take(w => w.ShowCredits())),
    ];

    private static Control Take(Action<FirstStartWindow> show)
    {
        var window = new FirstStartWindow();
        show(window);
        var page = (Control)window.Content!;
        window.Content = null;
        return page;
    }

    private static TextBlock Centered(string text, double size, bool muted) => new()
    {
        Text = text, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
        Foreground = muted ? Look.Muted : Look.Ink,
    };
}
