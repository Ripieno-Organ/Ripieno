using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The «Cerca» box, the same everywhere a piece is chosen (song bar's picker, «Canti», «Scegli canto…» of the Liturgia and
/// of «Prove»): what it says and how a name matches are <see cref="PieceSearch"/>'s. <c>changed</c> is called with the
/// text after a short pause in the typing, so a long list is not rebuilt at every letter.
/// </summary>
internal static class SearchBox
{
    public static TextBox Create(string text, Action<string> changed, bool focus, bool music = true, double width = 380)
    {
        var box = Look.ClassicTextBox(width, 44);
        box.FontSize = 17;
        box.Text = text;
        box.PlaceholderText = PieceSearch.Placeholder(music);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(box, PieceSearch.Tip);
        string last = text;
        var pause = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        pause.Tick += (_, _) =>
        {
            pause.Stop();
            string now = box.Text ?? "";
            if (now == last) return;
            last = now;
            changed(now);
        };
        box.TextChanged += (_, _) => { pause.Stop(); pause.Start(); };
        box.DetachedFromVisualTree += (_, _) => pause.Stop();
        // Typing starts at once: the box has the keyboard when its page opens (or the picker changes folder)
        if (focus)
            box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.CaretIndex = box.Text?.Length ?? 0; });
        return box;
    }
}
