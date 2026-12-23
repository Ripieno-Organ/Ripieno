using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Premi un tasto…» of the general keyboards (WPF MidiKeyLearnWindow) as a box over the settings page: the next note
/// played on a real keyboard gives the device and channel of that keyboard. What it listens for and says is
/// <see cref="MidiKeyLearning"/>, shared with the WPF window.
/// </summary>
internal static class MidiKeyLearnBox
{
    /// <summary>The device and channel chosen, <see cref="MidiBinding.None"/> for «Nessun MIDI», null when given up.</summary>
    public static async Task<MidiBinding?> Ask(Window? owner, OrganSession session, string keyboardName, int? computerNumber = null)
    {
        var learning = new MidiKeyLearning(session, keyboardName);
        try
        {
            return await TouchBox.Show<MidiBinding?>(owner, done =>
            {
                // A key of the computer chooses this keyboard for them (same owner as the right click on the console)
                bool pc = computerNumber is int && session.Settings.ComputerKeyboardOn;
                if (pc) ComputerKeyboard.StartLearning(session.Settings, computerNumber!.Value, () => done(null));
                var content = Content(learning, done);
                if (pc && content is Border { Child: StackPanel stack }) stack.Children.Insert(2, new TextBlock { Text = ComputerKeyboard.HintText, FontSize = 14, Foreground = Look.Brass, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                return content;
            }, null);
        }
        finally
        {
            learning.Stop();
            ComputerKeyboard.StopLearning();
        }
    }

    /// <param name="listen">False for the shots: the box is drawn without taking the MIDI.</param>
    internal static Control Content(MidiKeyLearning learning, Action<MidiBinding?> done, bool listen = true)
    {
        var heard = new TextBlock { Text = MidiKeyLearning.Waiting, FontSize = 17, Foreground = Look.Brass, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
        var onlyDevice = new CheckBox
        {
            Content = new TextBlock { Text = MidiKeyLearning.OnlyDeviceText, TextWrapping = TextWrapping.Wrap }, IsChecked = learning.OnlyDevice,
            FontSize = 15, Foreground = Look.Ink, MinHeight = 40, Margin = new Thickness(0, 8, 0, 0),
        };
        var use = TouchBox.Row(MidiKeyLearning.Use, primary: true, () => done(learning.Learned()));
        use.IsEnabled = false;
        void Show()
        {
            learning.OnlyDevice = onlyDevice.IsChecked == true;
            if (learning.HeardText() is not { } text) return;
            heard.Text = text;
            use.IsEnabled = true;
        }
        onlyDevice.IsCheckedChanged += (_, _) => Show();
        var stack = new StackPanel
        {
            Children =
            {
                TouchBox.Title(learning.Title),
                new TextBlock { Text = MidiKeyLearning.Prompt, FontSize = 15, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) },
                heard, onlyDevice, new Border { Height = 16 },
                use,
                TouchBox.Row(MidiKeyLearning.None, primary: false, () => done(MidiBinding.None)),
                TouchBox.Row(L.T("Annulla"), primary: false, () => done(null)),
            },
        };
        // What arrives on the MIDI thread is shown on the screen's
        if (listen) learning.Start(m => Dispatcher.UIThread.Post(() => { learning.Heard(m); Show(); }));
        return TouchBox.Frame(stack, 600);
    }
}
