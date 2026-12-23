using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Services;

/// <summary>
/// MIDI for drawstops and pistons (GrandOrgue's MIDI receiver of a button): each element of the
/// organ listens to at most one message, learnt with a right click and kept per organ file.
/// </summary>
public sealed partial class OrganSession
{
    private ControlMidiBinding[] _controlMidi = [];

    public IReadOnlyList<ControlMidiBinding> ControlMidiBindings => _controlMidi;

    /// <summary>What the element listens to, or null.</summary>
    public ControlMidiBinding? ControlMidiFor(ControlTarget target)
    {
        var organ = Organ;
        if (organ == null) return null;
        lock (organ.Sync) return _controlMidi.FirstOrDefault(b => SameElement(organ, b.Target, target));
    }

    /// <summary>Connects the element to a message (replacing what it listened to), or disconnects it with null.</summary>
    public void SetControlMidi(ControlTarget target, ControlMidiBinding? binding)
    {
        var organ = Organ;
        if (Loaded == null || organ == null) return;
        lock (organ.Sync)
        {
            var list = _controlMidi.Where(b => !SameElement(organ, b.Target, target)).ToList();
            if (binding != null) list.Add(binding);
            _controlMidi = list.ToArray();
        }
        Settings.ControlMidi[Loaded.OrganPath] = _controlMidi.ToList();
        Settings.Save();
    }

    /// <summary>The other elements that listen to the same message (they would move together).</summary>
    public IReadOnlyList<ControlTarget> ControlsListeningTo(ControlMidiBinding binding) =>
        _controlMidi.Where(b => b.Trigger == binding.Trigger && b.Number == binding.Number
                && (b.Channel == 0 || binding.Channel == 0 || b.Channel == binding.Channel)
                && (b.Device == null || binding.Device == null || string.Equals(b.Device, binding.Device, StringComparison.OrdinalIgnoreCase)))
            .Select(b => b.Target).ToList();

    private void LoadControlMidi(string organPath) =>
        _controlMidi = Settings.ControlMidi.TryGetValue(organPath, out var saved) ? saved.ToArray() : [];

    private static bool SameElement(OrganController organ, ControlTarget a, ControlTarget b) =>
        a == b || (ControlMidi.Locate(organ, a) is { } at && at == ControlMidi.Locate(organ, b));

    /// <summary>
    /// On the MIDI thread under the organ's lock. The note number is the one the device sent:
    /// the transposer moves the keyboards, not the stop tabs and pistons.
    /// </summary>
    private void DispatchControls(OrganController organ, MidiMessage m)
    {
        var bindings = _controlMidi;
        if (bindings.Length == 0) return;
        (MidiTrigger trigger, int value) = m.Kind switch
        {
            MidiKind.NoteOn or MidiKind.NoteOff => (MidiTrigger.Note, m.Data2),
            MidiKind.Controller => (MidiTrigger.Controller, m.Data2),
            _ => (MidiTrigger.Program, 0),
        };
        if (trigger == MidiTrigger.Controller && m.Data1 is 120 or 123) return;
        bool changed = false;
        foreach (var b in bindings)
        {
            var action = b.Match(m.Device, m.Channel, trigger, m.Data1, value);
            if (action is ControlAction.None) continue;
            if (b.Target.Kind is ControlKind.PageNext or ControlKind.PagePrevious)
            {
                if (action != ControlAction.Off) Interlocked.Add(ref _pageTurns, b.Target.Kind == ControlKind.PageNext ? 1 : -1);
                continue;
            }
            changed |= ControlMidi.Apply(organ, b.Target, action);
        }
        if (changed) RaiseStateChanged();
    }

    private int _pageTurns;

    /// <summary>
    /// The page turns asked from the console since the last call (a piston or a toe stud connected to «gira pagina»,
    /// 19 Dec 2026): more than 0 forward, less back. Taken by the score read while playing at its next frame.
    /// </summary>
    public int TakePageTurns() => Interlocked.Exchange(ref _pageTurns, 0);
}
