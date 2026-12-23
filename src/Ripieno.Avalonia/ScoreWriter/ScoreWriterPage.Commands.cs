using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Editing;
using Command = Ripieno.ScoreWriter.Editing.KeyboardCommands.Command;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// «Tasti comando» (<see cref="KeyboardCommands"/>): the lowest keys of the top keyboard choose rest, dot, slur and the
/// value, the notes are played on the other keys. A strip on the page shows each command key in its colour, lit while
/// it is on; the keys taken as commands do not sound.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private readonly KeyboardCommands _commands = new();
    private bool _commandsOn;
    private readonly Dictionary<Command, Border> _commandCells = new();
    private Control? _commandStrip;

    private static readonly IBrush RestColour = Look.Brush("#D9534F"), DotColour = Look.Brush("#F0A030"),
        TieColour = Look.Brush("#3FBF6F"), ValueColour = Look.Brush("#4A90E2");

    private void SetUpCommands() => _commands.Changed += () => { UpdateChrome(); };

    /// <summary>The strip of the command keys, from the lowest key up, as they lie under the hand.</summary>
    private Control CommandStrip()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(8, 0, 8, 6) };
        row.Children.Add(new TextBlock { Text = L.T("Tasti comando (i primi tasti in basso della tastiera superiore):"), Foreground = Look.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        foreach (var c in Enum.GetValues<Command>())
        {
            var cell = new Border
            {
                MinWidth = 64, Height = 30, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2), BorderBrush = ColourOf(c),
                Child = new TextBlock { Text = NameOf(c), FontSize = 12, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) },
            };
            _commandCells[c] = cell;
            row.Children.Add(cell);
        }
        _commandStrip = row;
        row.IsVisible = false;
        return row;
    }

    private static IBrush ColourOf(Command c) => c switch
    {
        Command.Rest => RestColour,
        Command.Dot => DotColour,
        Command.Tie => TieColour,
        _ => ValueColour,
    };

    private static string NameOf(Command c) => c switch
    {
        Command.Rest => L.T("1 Pausa"),
        Command.Dot => L.T("2 Punto"),
        Command.Tie => L.T("3 Legatura"),
        Command.Whole => L.T("Semibreve"),
        Command.Half => L.T("Minima"),
        Command.Quarter => L.T("Semiminima"),
        Command.Eighth => L.T("Croma"),
        Command.Sixteenth => L.T("Semicroma"),
        _ => L.T("Biscroma"),
    };

    private void UpdateCommandStrip()
    {
        if (_commandStrip == null) return;
        _commandStrip.IsVisible = _commandsOn;
        foreach (var (c, cell) in _commandCells)
        {
            bool on = c switch
            {
                Command.Rest => _commands.RestArmed,
                Command.Dot => _commands.DotArmed || _ed.CurDots > 0,
                Command.Tie => _commands.TieOn,
                _ => KeyboardCommands.ValueOf(c) == _ed.CurDur,
            };
            cell.Background = on ? ColourOf(c) : Brushes.Transparent;
        }
    }

    private void ToggleCommands()
    {
        _commandsOn = !_commandsOn;
        if (_commandsOn)
        {
            if (_timedOn) ToggleTimed();
            if (!_ed.InputMode) _ed.ToggleInputMode();
        }
        UpdateChrome();
    }

    /// <summary>A command key of the top keyboard (MIDI thread): true = taken, not sounded.</summary>
    private bool CommandKey(MidiMessage m, int manual)
    {
        if (!_commandsOn || m.Kind is not (MidiKind.NoteOn or MidiKind.NoteOff)) return false;
        int top = _session.KeyboardsTopDown().FirstOrDefault(k => !_session.IsPedal(k), -1);
        if (top < 0 || manual != top) return false;
        int first = _session.FirstKey(top);
        if (first < 0 || KeyboardCommands.Of(m.Data1 + _session.Settings.TransposeSemitones - first) is not Command c) return false;
        if (m.Kind == MidiKind.NoteOn && m.Data2 > 0) Dispatcher.UIThread.Post(() => _commands.Press(c, _ed));
        return true;
    }
}
