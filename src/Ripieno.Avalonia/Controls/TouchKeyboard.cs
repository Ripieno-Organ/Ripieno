using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The on-screen keyboard of Ripieno, made for the touch screen (30 Nov 2026, user: «nel nome fa anche vicino un'icona
/// della tastiera che se la premi appare la tastiera virtuale sotto il nome per poter scrivere il nome e dare invio»).
/// The one owner: every text box that wants it is wrapped with <see cref="With"/>; the keys type into that box,
/// «Invio» closes the keyboard and calls the box's own Enter action.
/// </summary>
internal static class TouchKeyboard
{
    private static readonly string[][] Rows =
    [
        ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "'"],
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p", "è"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l", "ò", "à"],
        ["z", "x", "c", "v", "b", "n", "m", ",", ".", "-", "ù"],
    ];

    /// <summary>
    /// <paramref name="box"/> with the keyboard icon at its right; the keyboard opens under the box.
    /// <paramref name="enter"/> = what «Invio» does after closing the keyboard (null = only close).
    /// </summary>
    public static Control With(TextBox box, Action? enter = null)
    {
        var popup = new Popup { PlacementTarget = box, Placement = PlacementMode.Bottom, IsLightDismissEnabled = true };
        bool shift = false;
        var letters = new List<Button>();

        void Type(string text)
        {
            string now = box.Text ?? "";
            int at = Math.Clamp(box.CaretIndex, 0, now.Length);
            int from = Math.Min(box.SelectionStart, box.SelectionEnd), to = Math.Max(box.SelectionStart, box.SelectionEnd);
            if (to > from && to <= now.Length) { now = now.Remove(from, to - from); at = from; }
            box.Text = now.Insert(at, text);
            box.CaretIndex = at + text.Length;
            if (shift) SetShift(false);
        }
        void Back()
        {
            string now = box.Text ?? "";
            int at = Math.Clamp(box.CaretIndex, 0, now.Length);
            if (at == 0) return;
            box.Text = now.Remove(at - 1, 1);
            box.CaretIndex = at - 1;
        }
        void SetShift(bool on)
        {
            shift = on;
            foreach (var b in letters) b.Content = on ? ((string)b.Tag!).ToUpperInvariant() : (string)b.Tag!;
        }
        Button Key(string text, Action pressed, double width = 58)
        {
            var b = Look.Classic(text, clicked: pressed);
            b.Width = width;
            b.Height = 54;
            b.Margin = new Thickness(3);
            b.FontSize = 20;
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.Focusable = false;   // the box keeps the caret
            return b;
        }

        var keys = new StackPanel { Spacing = 0 };
        foreach (var row in Rows)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (string k in row)
            {
                string key = k;
                var b = Key(key, () => Type(shift ? key.ToUpperInvariant() : key));
                b.Tag = key;
                letters.Add(b);
                line.Children.Add(b);
            }
            keys.Children.Add(line);
        }
        var last = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        last.Children.Add(Key("⇧", () => SetShift(!shift), 90));
        last.Children.Add(Key(L.T("spazio"), () => Type(" "), 330));
        last.Children.Add(Key("⌫", Back, 90));
        var ok = Key(L.T("Invio"), () => { popup.IsOpen = false; enter?.Invoke(); }, 130);
        ok.Classes.Add("primary");
        last.Children.Add(ok);
        keys.Children.Add(last);
        popup.Child = new Border
        {
            Background = Look.Panel, BorderBrush = Look.Brass, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8), Child = keys,
        };

        var icon = Look.Classic(new TextBlock { Text = "", FontFamily = Look.Icons, FontSize = 20 }, clicked: () =>
        {
            popup.IsOpen = !popup.IsOpen;
            box.Focus();
            box.CaretIndex = (box.Text ?? "").Length;
        });
        icon.Width = 48;
        icon.Margin = new Thickness(6, 0, 0, 0);
        ToolTip.SetTip(icon, L.T("Tastiera sullo schermo"));
        // the box fills what is left of the row, the icon at its right (a wide box in a page, a fixed one in a bar)
        var holder = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Right);
        holder.Children.Add(icon);
        holder.Children.Add(popup);
        holder.Children.Add(box);
        return holder;
    }
}
