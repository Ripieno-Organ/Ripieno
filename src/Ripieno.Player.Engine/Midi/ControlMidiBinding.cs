using System.Text.Json.Serialization;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Midi;

/// <summary>What a MIDI control drives: a drawstop (stop, coupler, tremulant, switch) or a piston.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ControlKind>))]
public enum ControlKind
{
    Stop, Coupler, Tremulant, Switch, General, Divisional, GeneralCancel, Set,
    /// <summary>Button n (1..50) of the current bank of setter generals.</summary>
    SetterGeneral,
    SequencerNext, SequencerPrevious, SequencerCurrent, SequencerHome,
    /// <summary>The score read while playing turned forward or back (19 Dec 2026); carried out by the session, not by the organ.</summary>
    PageNext, PagePrevious,
}

/// <summary>The kind of MIDI message a control listens to (GrandOrgue's Note, ControlChange, ProgramChange).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MidiTrigger>))]
public enum MidiTrigger { Note, Controller, Program }

/// <summary>
/// Toggle = GrandOrgue's default for drawstops: every note-on / CC above 0 flips the stop.
/// OnOff = a console with real stop tabs: note on / CC > 0 pulls it, note off / CC 0 pushes it in.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ControlMidiMode>))]
public enum ControlMidiMode { Toggle, OnOff }

/// <summary>What a matched message asks: GrandOrgue's MIDI_MATCH_CHANGE / ON / OFF, and a piston press.</summary>
public enum ControlAction { None, Toggle, On, Off, Press }

/// <summary>
/// One element of the organ, kept by kind, manual and number, with its name so that it is still
/// found when a new version of the organ file moves it.
/// </summary>
/// <param name="Manual">0-based manual in file order (stops, couplers, divisionals); -1 otherwise.</param>
/// <param name="Index">1-based number within its manual or list (the button position for a setter general); 0 for General Cancel, Set and the sequencer buttons.</param>
public sealed record ControlTarget(ControlKind Kind, int Manual, int Index, string Name)
{
    public bool IsPiston => Kind >= ControlKind.General;

    /// <summary>
    /// The name shown on screen, in the current language. <see cref="Name"/> is kept as saved (it finds the element
    /// again), so the names Ripieno gives its own buttons are translated here; the organ's own names stay as they are.
    /// </summary>
    [JsonIgnore]
    public string DisplayName => Kind switch
    {
        ControlKind.SetterGeneral => L.F("Memoria {0} del banco", Index),
        ControlKind.General when Name == $"Generale {Index}" => L.F("Generale {0}", Index),
        ControlKind.GeneralCancel or ControlKind.SequencerNext or ControlKind.SequencerPrevious
            or ControlKind.SequencerCurrent or ControlKind.SequencerHome or ControlKind.PageNext or ControlKind.PagePrevious => L.T(Name),
        _ => Name,
    };
}

/// <summary>A drawstop or piston connected to a MIDI message, like GrandOrgue's MIDI receiver of a button.</summary>
/// <param name="Device">null = any device.</param>
/// <param name="Channel">1..16, 0 = any channel.</param>
/// <param name="Number">Note, controller or program number 0..127.</param>
public sealed record ControlMidiBinding(ControlTarget Target, string? Device, int Channel, MidiTrigger Trigger, int Number,
    ControlMidiMode Mode = ControlMidiMode.Toggle)
{
    /// <summary>
    /// What the message does to the target. <paramref name="value"/> is the velocity (0 = note off)
    /// or the controller value; a program change has none.
    /// </summary>
    public ControlAction Match(string device, int channel, MidiTrigger trigger, int number, int value)
    {
        if (trigger != Trigger || number != Number || (Channel != 0 && Channel != channel)
            || (Device != null && !string.Equals(Device, device, StringComparison.OrdinalIgnoreCase)))
            return ControlAction.None;
        if (Target.IsPiston) return trigger == MidiTrigger.Program || value > 0 ? ControlAction.Press : ControlAction.None;
        if (trigger == MidiTrigger.Program) return ControlAction.Toggle;
        if (Mode == ControlMidiMode.OnOff) return value > 0 ? ControlAction.On : ControlAction.Off;
        return value > 0 ? ControlAction.Toggle : ControlAction.None;
    }

    public override string ToString()
    {
        string message = Trigger switch
        {
            MidiTrigger.Note => L.F("nota {0}", Number),
            MidiTrigger.Controller => $"CC {Number}",
            _ => $"program change {Number}",
        };
        string text = $"{Device ?? L.T("qualsiasi dispositivo")} · {(Channel == 0 ? L.T("ogni canale") : L.F("canale {0}", Channel))} · {message}";
        if (Target.IsPiston || Trigger == MidiTrigger.Program) return text;
        return text + " · " + (Mode == ControlMidiMode.OnOff ? L.T("acceso/spento secondo il valore") : L.T("accende/spegne"));
    }
}

/// <summary>Finds the elements that MIDI control bindings name and acts on them. Call under <see cref="OrganController.Sync"/>.</summary>
public static class ControlMidi
{
    /// <summary>The target of a drawstop of this organ.</summary>
    public static ControlTarget TargetOf(OrganController organ, Drawstop drawstop)
    {
        for (int m = 0; m < organ.Manuals.Count; m++)
        {
            if (drawstop is StopControl stop && organ.Manuals[m].Stops.IndexOf(stop) is int s and >= 0)
                return new ControlTarget(ControlKind.Stop, m, s + 1, drawstop.Name);
            if (drawstop is CouplerControl coupler && organ.Manuals[m].Couplers.IndexOf(coupler) is int c and >= 0)
                return new ControlTarget(ControlKind.Coupler, m, c + 1, drawstop.Name);
            if (drawstop is CouplerControl added && organ.AddedCouplers.Where(a => a.Source == organ.Manuals[m]).ToList().IndexOf(added) is int a and >= 0)
                return new ControlTarget(ControlKind.Coupler, m, organ.Manuals[m].Couplers.Count + a + 1, drawstop.Name);
        }
        if (drawstop is TremulantControl t) return new ControlTarget(ControlKind.Tremulant, -1, organ.Tremulants.IndexOf(t) + 1, drawstop.Name);
        return new ControlTarget(ControlKind.Switch, -1, organ.Switches.IndexOf((SwitchControl)drawstop) + 1, drawstop.Name);
    }

    /// <summary>
    /// The target of a console piston: <paramref name="number"/> > 0 is a general (manual -1) or a
    /// divisional of the 0-based manual; 0 is General Cancel, -2 the Set button.
    /// </summary>
    public static ControlTarget PistonTarget(OrganController organ, int manual, int number)
    {
        if (number == 0) return new ControlTarget(ControlKind.GeneralCancel, -1, 0, "Annulla generale (GC)");
        if (number < 0) return new ControlTarget(ControlKind.Set, -1, 0, "Set");
        if (manual < 0)
            return new ControlTarget(ControlKind.General, -1, number, organ.Odf.Generals.ElementAtOrDefault(number - 1)?.Name ?? $"Generale {number}");
        string name = (uint)manual < (uint)organ.Odf.Manuals.Count
            ? organ.Odf.Manuals[manual].Divisionals.ElementAtOrDefault(number - 1)?.Name ?? $"{number}" : $"{number}";
        return new ControlTarget(ControlKind.Divisional, manual, number, name);
    }

    /// <summary>
    /// The target of a setter button (GO element Type) or of the memory bar: "General01".."General50" and
    /// the button positions 1..10 of the bar are the n-th button of the CURRENT bank (recalled with
    /// <see cref="SetterGenerals.Push"/> when the message arrives, so the binding follows the bank);
    /// Next/Prev/Current/Home are the sequencer. Null for any other setter button.
    /// </summary>
    public static ControlTarget? SetterTarget(string type) => type.ToUpperInvariant() switch
    {
        "NEXT" => new ControlTarget(ControlKind.SequencerNext, -1, 0, "Sequenza: successiva"),
        "PREV" => new ControlTarget(ControlKind.SequencerPrevious, -1, 0, "Sequenza: precedente"),
        "CURRENT" => new ControlTarget(ControlKind.SequencerCurrent, -1, 0, "Sequenza: attuale"),
        "HOME" => new ControlTarget(ControlKind.SequencerHome, -1, 0, "Sequenza: 000"),
        { } t when SetterButtons.GeneralNumber(t) is int n => SetterGeneralTarget(n),
        _ => null,
    };

    /// <summary>Button <paramref name="n"/> (1..50) of the current bank of setter generals.</summary>
    /// <summary>The page of the score read turned forward (<paramref name="direction"/> 1) or back (-1).</summary>
    public static ControlTarget PageTarget(int direction) => direction > 0
        ? new ControlTarget(ControlKind.PageNext, -1, 0, "Partitura: pagina avanti")
        : new ControlTarget(ControlKind.PagePrevious, -1, 0, "Partitura: pagina indietro");

    public static ControlTarget SetterGeneralTarget(int n) =>
        new(ControlKind.SetterGeneral, -1, n, $"Memoria {n} del banco");

    /// <summary>
    /// Where the target is now: at its number when the name still agrees, else the element of the
    /// same kind (and manual) with that name; null when the organ has nothing that fits.
    /// </summary>
    public static ControlTarget? Locate(OrganController organ, ControlTarget target)
    {
        var list = Drawstops(organ, target);
        if (list == null) return target.IsPiston ? target : null;
        if ((uint)(target.Index - 1) < (uint)list.Count && string.Equals(list[target.Index - 1].Name, target.Name, StringComparison.Ordinal))
            return target;
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Name, target.Name, StringComparison.Ordinal)) return target with { Index = i + 1 };
        return null;
    }

    /// <summary>The drawstop the target names, or null for pistons and targets no longer in the organ.</summary>
    public static Drawstop? DrawstopOf(OrganController organ, ControlTarget target) =>
        Locate(organ, target) is { } at && Drawstops(organ, at) is { } list ? list[at.Index - 1] : null;

    /// <summary>Carries out a matched message; true when something was done.</summary>
    public static bool Apply(OrganController organ, ControlTarget target, ControlAction action)
    {
        if (action == ControlAction.None) return false;
        if (!target.IsPiston)
        {
            if (DrawstopOf(organ, target) is not { IsReadOnly: false } d) return false;
            bool wanted = action switch { ControlAction.On => true, ControlAction.Off => false, _ => !d.IsEngaged };
            if (d.IsEngaged == wanted) return false;
            d.Set(wanted);
            return true;
        }
        if (action == ControlAction.Off) return false;
        switch (target.Kind)
        {
            case ControlKind.General: organ.RecallGeneral(target.Index); break;
            case ControlKind.Divisional: organ.RecallDivisional(target.Manual, target.Index); break;
            case ControlKind.GeneralCancel: organ.GeneralCancel(); break;
            case ControlKind.Set: organ.SetMode = !organ.SetMode; break;
            // The position in the bank, resolved now: the bank may have changed since the binding was learnt
            case ControlKind.SetterGeneral: organ.SetterGenerals.Push(target.Index); break;
            case ControlKind.SequencerNext: organ.Sequencer.Next(); break;
            case ControlKind.SequencerPrevious: organ.Sequencer.Previous(); break;
            case ControlKind.SequencerCurrent: organ.Sequencer.Current(); break;
            case ControlKind.SequencerHome: organ.Sequencer.Home(); break;
            case ControlKind.PageNext or ControlKind.PagePrevious: return false;   // the session's (OrganSession.DispatchControls)
        }
        return true;
    }

    private static IReadOnlyList<Drawstop>? Drawstops(OrganController organ, ControlTarget t) => t.Kind switch
    {
        ControlKind.Stop when (uint)t.Manual < (uint)organ.Manuals.Count => organ.Manuals[t.Manual].Stops,
        ControlKind.Coupler when (uint)t.Manual < (uint)organ.Manuals.Count => [.. organ.Manuals[t.Manual].Couplers, .. organ.AddedCouplers.Where(c => c.Source == organ.Manuals[t.Manual])],
        ControlKind.Tremulant => organ.Tremulants,
        ControlKind.Switch => organ.Switches,
        ControlKind.Stop or ControlKind.Coupler => [],
        _ => null,
    };
}
