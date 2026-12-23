using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// «Tasti comando» (30 Nov 2026, user, a second way to write by playing, chosen in the options): the lowest keys of the
/// top keyboard are commands, the notes are played on the other keyboards (and on the keys above the commands).
/// Key 1 = rest, key 2 = dot, key 3 = tie («legatura di valore», user 30 Nov 2026), then the values from the semibreve to
/// the biscroma. Rest and dot hold for one value only ("le pause durano solo per una nota"); the tie, once on, ties each
/// note written to the next one of the same pitch until pressed again, and with notes selected it ties (or unties) them.
/// Each command has its colour on the screen while it is on.
/// </summary>
public sealed class KeyboardCommands
{
    public enum Command { Rest, Dot, Tie, Whole, Half, Quarter, Eighth, Sixteenth, ThirtySecond }

    /// <summary>How many keys the commands take at the bottom of the top keyboard.</summary>
    public static readonly int Count = Enum.GetValues<Command>().Length;

    private EventRef? _tieFrom;

    /// <summary>The next value key writes a rest.</summary>
    public bool RestArmed { get; private set; }

    /// <summary>The next value (or note) is dotted.</summary>
    public bool DotArmed { get; private set; }

    /// <summary>Each note written is tied to the next one of the same pitch.</summary>
    public bool TieOn { get; private set; }

    /// <summary>Something changed (for the strip on the screen).</summary>
    public event Action? Changed;

    /// <summary>The command of a key <paramref name="index"/> keys up from the bottom of the top keyboard, null when it is a note.</summary>
    public static Command? Of(int index) => index >= 0 && index < Count ? (Command)index : null;

    public static DurationType? ValueOf(Command c) => c >= Command.Whole ? (DurationType)(c - Command.Whole) : null;

    public void Press(Command c, Editor ed)
    {
        switch (c)
        {
            case Command.Rest: RestArmed = !RestArmed; break;
            case Command.Dot: DotArmed = !DotArmed; ApplyDot(ed); break;
            case Command.Tie: Tie(ed); break;
            default:
                ed.SetDuration(ValueOf(c)!.Value);
                ApplyDot(ed);
                if (RestArmed)
                {
                    RestArmed = false;
                    ed.EnterRest();
                    Written(ed);
                }
                break;
        }
        Changed?.Invoke();
    }

    private void ApplyDot(Editor ed)
    {
        if (DotArmed != ed.CurDots > 0) ed.ToggleDot();
    }

    /// <summary>A note or chord has just been written (the page calls it after the editor wrote it).</summary>
    public void Written(Editor ed)
    {
        if (TieOn && ed.Selected is EventRef r)
        {
            if (_tieFrom is EventRef from) ed.TieSamePitches(from, r);
            _tieFrom = r;
        }
        if (DotArmed)
        {
            DotArmed = false;
            ApplyDot(ed);
            Changed?.Invoke();
        }
    }

    private void Tie(Editor ed)
    {
        // Notes chosen on the screen: tied (or untied) at once
        if (!ed.InputMode && ed.Selected != null) { ed.ToggleTie(); return; }
        TieOn = !TieOn;
        // From the note just written on: pressed after a note, that note is tied to the next one
        _tieFrom = TieOn ? ed.Selected : null;
    }
}
