using Avalonia.Input;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// Plays an organ keyboard with the computer's keys (tracker layout): the Z row is the lower octave and the Q row the
/// upper one, the number and S/D/G/H/J row above each are the black keys. Optional, chosen in the general settings.
/// </summary>
internal sealed class ComputerKeyboard(OrganSession session)
{
    /// <summary>Semitones above the base C for each key: two rows, an octave apart.</summary>
    private static readonly Dictionary<Key, int> Map = new()
    {
        [Key.Z] = 0, [Key.S] = 1, [Key.X] = 2, [Key.D] = 3, [Key.C] = 4, [Key.V] = 5, [Key.G] = 6, [Key.B] = 7,
        [Key.H] = 8, [Key.N] = 9, [Key.J] = 10, [Key.M] = 11, [Key.OemComma] = 12, [Key.L] = 13, [Key.OemPeriod] = 14,
        [Key.Q] = 12, [Key.D2] = 13, [Key.W] = 14, [Key.D3] = 15, [Key.E] = 16, [Key.R] = 17, [Key.D5] = 18, [Key.T] = 19,
        [Key.D6] = 20, [Key.Y] = 21, [Key.D7] = 22, [Key.U] = 23, [Key.I] = 24, [Key.D9] = 25, [Key.O] = 26, [Key.D0] = 27, [Key.P] = 28,
    };

    /// <summary>The lowest C of the lower row for each octave choice (-2..+2): 0 is C3, MIDI 48.</summary>
    public static int BaseNote(int octave) => 48 + 12 * Math.Clamp(octave, -2, 2);

    private readonly Dictionary<Key, (int Manual, int Note, int Number)> _down = new();

    /// <summary>
    /// A note of the computer's keys went on or off on the keyboard of the user's console numbered <c>Number</c> (see
    /// ComputerKeysChoice): the general MIDI settings light it on their drawn keyboards, as they do for a real keyboard.
    /// </summary>
    public static event Action<int, int, bool>? Played;

    /// <summary>
    /// While a «Premi un tasto…» box waits, a key of the computer (when its keyboard is on) is not played: it chooses the keyboard
    /// the box is about (21 Nov 2026). Returns true when the key was taken.
    /// </summary>
    public static Func<Key, bool>? Learner { get; private set; }

    public static void StartLearning(PlayerSettings settings, int number, Action chosen) =>
        Learner = key =>
        {
            if (!settings.ComputerKeyboardOn || !Map.ContainsKey(key)) return false;
            Ripieno.Player.Views.ComputerKeysChoice.Select(settings, number);
            chosen();
            return true;
        };

    public static void StopLearning() => Learner = null;

    public static string HintText => L.T("Oppure premi un tasto della tastiera del computer: suonerà questa tastiera.");

    /// <summary>What the last key went to (for the audio log).</summary>
    public string Info { get; private set; } = "";


    /// <summary>True when the key was taken as a note (the caller then marks the event handled).</summary>
    public bool KeyDown(Key key)
    {
        var settings = session.Settings;
        if (!settings.ComputerKeyboardOn || !Map.TryGetValue(key, out int semitones)) return false;
        if (_down.ContainsKey(key)) return true; // auto-repeat of a key already down
        int note = BaseNote(settings.ComputerKeyboardOctave) + semitones + settings.TransposeSemitones;
        if (note is < 0 or > 127) return true;
        int manual = -1, number = -1;
        session.Do(o =>
        {
            if (o.Manuals.Count == 0) return;
            manual = Ripieno.Player.Views.ComputerKeysChoice.ManualFor(settings, o);
            number = Ripieno.Player.Views.ComputerKeysChoice.NumberOf(o, manual);
            var m = o.Manuals[manual];
            m.SetMidiNoteState(note, 100);
            Info = $"scelta n.{settings.ComputerKeyboardNumber}, pedaliera nell'organo {o.Odf.HasPedals}, nomi [{string.Join(", ", o.Manuals.Select(x => x.Name))}], suona {manual} «{m.Name}», nota {note}, prima nota accessibile {m.FirstAccessibleMidiNote}, tasti {m.AccessibleKeyCount}, tastiere dell'organo {o.Manuals.Count}";
        });
        if (manual >= 0) { _down[key] = (manual, note, number); Played?.Invoke(number, note, true); }
        return true;
    }

    public bool KeyUp(Key key)
    {
        if (!_down.Remove(key, out var played)) return Map.ContainsKey(key) && session.Settings.ComputerKeyboardOn;
        session.Do(o =>
        {
            if (played.Manual < o.Manuals.Count) o.Manuals[played.Manual].SetMidiNoteState(played.Note, 0);
        });
        Played?.Invoke(played.Number, played.Note, false);
        return true;
    }

    /// <summary>Lets go of every note still held (window deactivated, setting switched off).</summary>
    public void ReleaseAll()
    {
        if (_down.Count == 0) return;
        var held = _down.Values.ToList();
        _down.Clear();
        session.Do(o =>
        {
            foreach (var (manual, note, _) in held)
                if (manual < o.Manuals.Count) o.Manuals[manual].SetMidiNoteState(note, 0);
        });
        foreach (var (_, note, number) in held) Played?.Invoke(number, note, false);
    }
}
