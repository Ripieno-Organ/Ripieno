using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Connecting a piece of the organ to MIDI by touch (the WPF MidiLearnWindow): the box waits for what arrives from the
/// real console and keeps it with «Usa questo». What it listens for, says and saves is <see cref="MidiLearning"/>,
/// shared with the WPF program. Opened by a right click (or a long press later) on a keyboard, shoe, stop or piston.
/// </summary>
internal static class MidiLearnBox
{
    /// <summary>Shows the box over <paramref name="owner"/> until a choice is made or it is left; nothing happens when <paramref name="learning"/> is null.</summary>
    public static async Task Ask(Window? owner, MidiLearning? learning)
    {
        if (learning == null) return;
        try
        {
            await TouchBox.Show<bool>(owner, done =>
            {
                bool pc = learning.ManualIndex >= 0 && learning.Organ is not null && learning.Settings.ComputerKeyboardOn;
                if (pc) ComputerKeyboard.StartLearning(learning.Settings, ComputerKeysChoice.NumberOf(learning.Organ!, learning.ManualIndex), () => done(true));
                var content = Content(learning, done);
                if (pc && content is Border { Child: StackPanel stack }) stack.Children.Insert(3, new TextBlock { Text = ComputerKeyboard.HintText, FontSize = 14, Foreground = Look.Brass, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                return content;
            }, false);
        }
        finally
        {
            learning.Stop();
            ComputerKeyboard.StopLearning();
        }
    }

    /// <param name="listen">False for the shots: the box is drawn without taking the MIDI.</param>
    internal static Control Content(MidiLearning learning, Action<bool> done, bool listen = true)
    {
        var heard = new TextBlock { Text = MidiLearning.Waiting, FontSize = 17, Foreground = Look.Brass, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
        var warning = new TextBlock { FontSize = 14, Foreground = Look.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var onlyDevice = Check(MidiLearning.OnlyDeviceText, learning.OnlyDevice);
        var onOff = Check(MidiLearning.OnOffText, learning.OnOff);
        var use = TouchBox.Row(MidiLearning.Use, primary: true, () => { learning.Save(learning.Learned()); done(true); });
        use.IsEnabled = false;

        void Show()
        {
            learning.OnlyDevice = onlyDevice.IsChecked == true;
            learning.OnOff = onOff.IsChecked == true;
            if (learning.HeardText() is not { } text) return;
            heard.Text = text;
            warning.Text = learning.Warning();
            use.IsEnabled = true;
        }
        onlyDevice.IsCheckedChanged += (_, _) => Show();
        onOff.IsCheckedChanged += (_, _) => Show();

        var stack = new StackPanel
        {
            Children =
            {
                TouchBox.Title(learning.Title),
                new TextBlock { Text = learning.Prompt, FontSize = 15, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) },
                new TextBlock { Text = learning.Current, FontSize = 14, Foreground = Look.Muted, Margin = new Thickness(0, 8, 0, 0) },
                heard, warning, onlyDevice,
            },
        };
        if (learning.OffersOnOff) stack.Children.Add(onOff);
        // A keyboard of the organ: also the choice of the one the computer's keys play (the same owner as the general MIDI settings)
        if (learning.ManualIndex >= 0 && learning.Organ is { } organ)
        {
            int number = ComputerKeysChoice.NumberOf(organ, learning.ManualIndex);
            var usePc = BarToggle.Make(ComputerKeysChoice.ButtonText, ComputerKeysChoice.IsChosen(learning.Settings, number));
            usePc.Margin = new Thickness(0, 12, 0, 0);
            ToolTip.SetTip(usePc, ComputerKeysChoice.Tip);
            usePc.Click += (_, _) => { ComputerKeysChoice.Choose(learning.Settings, number); BarToggle.Set(usePc, ComputerKeysChoice.IsChosen(learning.Settings, number)); };
            stack.Children.Add(usePc);
        }
        stack.Children.Add(new Border { Height = 16 });
        stack.Children.Add(use);
        stack.Children.Add(TouchBox.Row(learning.None, primary: false, () => { learning.Save(null); done(true); }));
        stack.Children.Add(TouchBox.Row(L.T("Annulla"), primary: false, () => done(false)));

        // What arrives on the MIDI thread is shown on the screen's
        if (listen) learning.Start(m => Dispatcher.UIThread.Post(() => { learning.Heard(m); Show(); }));
        return TouchBox.Frame(stack, 600);
    }

    private static CheckBox Check(string text, bool on) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, FontSize = 15, Foreground = Look.Ink,
        MinHeight = 40, Margin = new Thickness(0, 8, 0, 0),
    };
}
