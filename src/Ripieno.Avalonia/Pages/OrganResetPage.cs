using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Impostazioni organo › «Memorie e ripristino» (WPF MainWindow.OrganSettings ResetTab): the settings of this organ back
/// to their starting values, all together or in groups, after a question. What each button puts back:
/// <see cref="OrganReset"/>, the same as the WPF; memories, loading and MIDI links load the organ again.
/// </summary>
internal static class OrganResetPage
{
    /// <param name="reload">Loads the organ at this path again (the settings page closes with it).</param>
    public static Control Create(OrganSession session, Action<string> reload)
    {
        // As the WPF tab (19 Nov 2026): a column of plain buttons; the frame has «Annulla», so the explanation says it
        var stack = new StackPanel { Margin = new Thickness(24, 16), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(new TextBlock { Text = OrganReset.Title, FontSize = 18, FontWeight = global::Avalonia.Media.FontWeight.SemiBold, Foreground = Look.Ink });
        var explanation = Look.Muted13(OrganReset.Explanation(withCancel: true));
        explanation.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap;
        explanation.Margin = new Thickness(0, 6, 0, 16);
        stack.Children.Add(explanation);
        var done = Look.Text("", 14, Look.Brass);
        var buttons = new StackPanel();
        foreach (var choice in OrganReset.Choices)
        {
            var button = Look.Classic(choice.Text);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Padding = new Thickness(18, 6);
            button.MinWidth = 260;
            button.Margin = new Thickness(0, 0, 0, 10);
            button.Click += async (_, _) =>
            {
                if (session.Loaded?.OrganPath is not { } path) return;
                var owner = TopLevel.GetTopLevel(button) as Window;
                var (title, warning) = OrganReset.Question(choice);
                if (!await TouchChoice.Confirm(owner, title, warning, L.T("Ripristina"), L.T("Annulla"))) return;
                var groups = choice.Groups;
                if (OrganReset.Apply(session.Settings, path, groups, session.ApplyOrganAudio) is { } error)
                    await TouchChoice.Tell(owner, L.T("Non riesco a cancellare le memorie salvate"), error);
                if (groups.NeedsReload) reload(path);
                else done.Text = L.F("Fatto: {0}", choice.What);
            };
            buttons.Children.Add(button);
        }
        stack.Children.Add(buttons);
        stack.Children.Add(done);
        return stack;
    }
}
