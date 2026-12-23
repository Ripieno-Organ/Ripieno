using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// One row of a keyboard's connection: its name, the MIDI input, the channel, «Premi un tasto…» and «Usa la tastiera del
/// computer». The one owner of that row (30 Nov 2026): the general settings (the user's console) and the organ settings
/// (the keyboards of one organ) both build their rows here.
/// </summary>
internal sealed class KeyboardRows
{
    private readonly OrganSession _session;
    private readonly Func<Window?> _owner;
    private readonly List<(Button Toggle, int Number)> _pcToggles = [];

    public KeyboardRows(OrganSession session, Func<Window?> owner) => (_session, _owner) = (session, owner);

    /// <summary>The rows are made again: the computer's key toggles start afresh.</summary>
    public void Clear() => _pcToggles.Clear();

    /// <param name="number">The keyboard's number for the computer's keys (0 = pedal, 1.. = manuals from the bottom).</param>
    /// <param name="changed">Called with the binding chosen (by the boxes or by a key pressed).</param>
    /// <returns>The row, and the action of «Premi un tasto…» (the drawn keyboards call it when tapped).</returns>
    public (Control Row, Func<Task> Learn, Func<MidiBinding> Current) Row(string label, MidiBinding binding, int number, Action<MidiBinding> changed)
    {
        var s = _session.Settings;
        var items = GeneralSettings.MidiDeviceItems(MidiInput.Devices(), binding.Device);
        var device = Box(items, GeneralSettings.MidiDeviceIndex(items, binding.Device));
        var channel = Box(GeneralSettings.Channels(L.T("Nessuno")).ToList(), Math.Clamp(binding.Channel, 0, 16));
        MidiBinding Current() => new(GeneralSettings.MidiDeviceOf(device.SelectedItem as string), Math.Max(0, channel.SelectedIndex));
        bool quiet = false;
        device.SelectionChanged += (_, _) => { if (!quiet) changed(Current()); };
        channel.SelectionChanged += (_, _) => { if (!quiet) changed(Current()); };
        async Task Learn()
        {
            var asked = await MidiKeyLearnBox.Ask(_owner(), _session, label, number);
            foreach (var (t, n) in _pcToggles) BarToggle.Set(t, ComputerKeysChoice.IsChosen(s, n));   // a key of the computer may have chosen it
            if (asked is not { } learned) return;
            int at = GeneralSettings.MidiDeviceIndex(items, learned.Device);
            if (learned.Device != null && at == 0)
            {
                items.Add(learned.Device);
                device.Items.Add(learned.Device);
                at = items.Count - 1;
            }
            quiet = true;
            device.SelectedIndex = at;
            channel.SelectedIndex = Math.Clamp(learned.Channel, 0, 16);
            quiet = false;
            changed(Current());
        }
        var learn = Look.Classic(GeneralSettings.LearnKeyText, clicked: () => _ = Learn());
        var name = new TextBlock { Text = label, FontSize = 14, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var usePc = BarToggle.Make(ComputerKeysChoice.ButtonText, ComputerKeysChoice.IsChosen(s, number));
        ToolTip.SetTip(usePc, ComputerKeysChoice.Tip);
        _pcToggles.Add((usePc, number));
        usePc.Click += (_, _) =>
        {
            ComputerKeysChoice.Choose(s, number);
            foreach (var (t, n) in _pcToggles) BarToggle.Set(t, ComputerKeysChoice.IsChosen(s, n));
        };
        // The device takes the room left: the whole row stays inside its column at every size
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("96,*,118,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 4, 0, 6) };
        Control[] cells = [name, device, channel, learn, usePc];
        for (int c = 0; c < cells.Length; c++)
        {
            cells[c].VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cells[c], c);
            row.Children.Add(cells[c]);
        }
        return (row, Learn, Current);
    }

    private static ComboBox Box(IReadOnlyList<string> items, int selected)
    {
        var box = Look.ClassicCombo(double.NaN, 36);
        foreach (string item in items) box.Items.Add(item);
        box.SelectedIndex = Math.Clamp(selected, 0, Math.Max(0, items.Count - 1));
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        return box;
    }
}
