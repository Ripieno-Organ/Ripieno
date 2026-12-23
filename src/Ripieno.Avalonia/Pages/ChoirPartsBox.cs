using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The box of «Coro…» in the canto editor (WPF ChoirPartsChooser): one row per voice of the choir with the line of the
/// score it sings; a touch on a row asks which line. What it offers and keeps is <see cref="ChoirPartsChoice"/>.
/// </summary>
internal static class ChoirPartsBox
{
    /// <summary>The parts chosen with «Fatto»; null = cancelled.</summary>
    public static Task<Dictionary<ChoirVoice, string>?> Ask(Window? owner, ChoirPartsChoice choice) =>
        TouchBox.Show<Dictionary<ChoirVoice, string>?>(owner, done => Content(owner, choice, done), null);

    public static Control Content(Window? owner, ChoirPartsChoice choice, Action<Dictionary<ChoirVoice, string>?> done)
    {
        var stack = new StackPanel();
        stack.Children.Add(TouchBox.Title(choice.Title));
        stack.Children.Add(new TextBlock { Text = ChoirPartsChoice.Text, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
        var rows = new List<(ChoirVoice Voice, Button Pick)>();
        void ShowAll() { foreach (var (voice, pick) in rows) pick.Content = choice.Describe(voice); }
        foreach (var voice in ChoirPartsChoice.Voices)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var name = new TextBlock { Text = ChoirPartsChoice.VoiceName(voice), FontSize = 18, FontWeight = FontWeight.SemiBold, Width = 140, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Ink };
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            var pick = Look.Button(choice.Describe(voice));
            pick.HorizontalAlignment = HorizontalAlignment.Stretch;
            pick.HorizontalContentAlignment = HorizontalAlignment.Left;
            pick.FontSize = 16;
            pick.Click += async (_, _) =>
            {
                int answer = await TouchChoice.Ask(owner, ChoirPartsChoice.VoiceName(voice), ChoirPartsChoice.Question, choice.Answers);
                if (choice.Answer(voice, answer)) ShowAll();
            };
            rows.Add((voice, pick));
            row.Children.Add(pick);
            stack.Children.Add(row);
        }
        // «Come le riconosce Ripieno» is the longest: it gets the widest column, so no word is cut at any resolution
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.7*,*"), Margin = new Thickness(0, 8, 0, 0) };
        var ok = TouchBox.Row(ChoirPartsChoice.DoneText, primary: true, () => done(choice.Chosen));
        ok.Margin = new Thickness(0, 0, 6, 0);
        var guess = TouchBox.Row(ChoirPartsChoice.GuessText, primary: false, () => { choice.UseGuess(); ShowAll(); });
        guess.Margin = new Thickness(6, 0, 6, 0);
        var cancel = TouchBox.Row(ChoirPartsChoice.CancelText, primary: false, () => done(null));
        cancel.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(guess, 1);
        Grid.SetColumn(cancel, 2);
        buttons.Children.Add(ok);
        buttons.Children.Add(guess);
        buttons.Children.Add(cancel);
        stack.Children.Add(buttons);
        return TouchBox.Frame(stack, 1100);
    }
}
