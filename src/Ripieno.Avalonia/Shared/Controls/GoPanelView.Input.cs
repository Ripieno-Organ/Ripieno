using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Controls;

/// <summary>
/// The pointer, as on <see cref="PanelCanvas"/>: drawstops toggle, pistons recall (or store in Set
/// mode), keys sound while held and follow a glissando, enclosures follow a vertical drag or
/// the wheel. Shared by both programs: each view (GoPanelView.Wpf.cs, the Avalonia one) turns its events into
/// <see cref="PressAt"/>, <see cref="DragTo"/>, <see cref="LetGo"/> and <see cref="WheelAt"/>; right click (MIDI) is the WPF view's.
/// </summary>
public sealed partial class GoPanelView
{
    private Layer? _pressed;
    private int _pressedNote = -1;
    private Point _dragStart;
    private int _dragStartValue;

    /// <summary>The topmost control under a panel point: GrandOrgue asks the controls from the last drawn.</summary>
    private Layer? HitAt(Point p)
    {
        for (int i = _layers.Count - 1; i >= 0; i--)
        {
            bool hit = _layers[i] switch
            {
                ButtonLayer b => b.Item.Hit(p.X, p.Y),
                ManualLayer m => m.Item.KeyAt(p.X, p.Y) != null,
                EnclosureLayer e => e.Item.ValueAt(p.X, p.Y) != null,
                _ => false,
            };
            if (hit) return _layers[i];
        }
        return null;
    }

    /// <summary>Drawstops already switched during this press: sliding over more of them switches each once, as in GrandOrgue.</summary>
    private HashSet<Drawstop>? _swept;

    /// <summary>The pointer goes down at a point of the view: true when it took something (the view keeps the pointer).</summary>
    private bool PressAt(Point viewPoint)
    {
        _swept = null;
        var p = ToPanel(viewPoint);
        switch (HitAt(p))
        {
            case ManualLayer { Manual: { } manual } m when m.Item.KeyAt(p.X, p.Y) is { } key:
                _pressed = m;
                _pressedNote = key.MidiNote;
                _session.Do(_ => manual.SetMidiNoteState(key.MidiNote, 100));
                break;
            case EnclosureLayer enc:
                _pressed = enc;
                _dragStart = p;
                // GrandOrgue jumps to the clicked position (top, middle, bottom thirds) and the drag goes on from there
                int index = enc.Item.Enclosure;
                if (enc.Item.ValueAt(p.X, p.Y) is int jump && (uint)index < (uint)(Organ?.EnclosureCount ?? 0))
                {
                    _session.Do(o => o.SetEnclosure(index, jump));
                    _dragStartValue = jump;
                }
                else _dragStartValue = EnclosureValue(index);
                break;
            case ButtonLayer { Drawstop: { } drawstop }:
                _session.Do(_ => drawstop.Toggle());
                _swept = [drawstop];
                break;
            case ButtonLayer piston:
                _pressed = piston;
                Press(piston.Item.Control);
                break;
            default:
                return false;
        }
        Redraw();
        return true;
    }

    /// <summary>The pressed pointer moves: a shoe follows it, a held key slides (glissando), stops passed over switch once.</summary>
    private void DragTo(Point viewPoint)
    {
        var p = ToPanel(viewPoint);
        if (_pressed is EnclosureLayer enc)
        {
            // The panel is scaled: the drag is measured in panel pixels, as on a real-size console
            int index = enc.Item.Enclosure;
            int value = _dragStartValue + (int)((_dragStart.Y - p.Y) * 1.5);
            _session.Do(o => o.SetEnclosure(index, value));
            Redraw();
        }
        else if (_pressed is ManualLayer { Manual: { } manual } m && m.Item.KeyAt(p.X, p.Y) is { } key && key.MidiNote != _pressedNote)
        {
            // Glissando: sliding over the keyboard moves the held note
            int old = _pressedNote;
            _pressedNote = key.MidiNote;
            _session.Do(_ =>
            {
                if (old >= 0) manual.SetMidiNoteState(old, 0);
                manual.SetMidiNoteState(key.MidiNote, 100);
            });
            Redraw();
        }
        else if (_swept != null && HitAt(p) is ButtonLayer { Drawstop: { } stop } && _swept.Add(stop))
        {
            _session.Do(_ => stop.Toggle());
            Redraw();
        }
    }

    /// <summary>The pointer leaves (or is taken away): a held key goes up, a held piston lets go.</summary>
    private void LetGo()
    {
        if (_pressed is ManualLayer { Manual: { } manual } && _pressedNote >= 0)
        {
            int note = _pressedNote;
            _session.Do(_ => manual.SetMidiNoteState(note, 0));
        }
        _pressed = null;
        _pressedNote = -1;
        _swept = null;
        Redraw();
    }

    /// <summary>The wheel over an enclosure opens or closes it; true when it was over one.</summary>
    private bool WheelAt(Point viewPoint, double delta)
    {
        if (HitAt(ToPanel(viewPoint)) is not EnclosureLayer enc) return false;
        int index = enc.Item.Enclosure, step = Math.Sign(delta) * 8;
        _session.Do(o => o.SetEnclosure(index, o.GetEnclosure(index) + step));
        Redraw();
        return true;
    }

    /// <summary>The stop, or the keyboard and its note, a press at a point of the view would play (the guided film looks for its places with it).</summary>
    internal (Drawstop? Stop, ManualControl? Manual, int Note) PlayedAt(Point viewPoint)
    {
        var p = ToPanel(viewPoint);
        return HitAt(p) switch
        {
            ManualLayer { Manual: { } manual } m when m.Item.KeyAt(p.X, p.Y) is { } key => (null, manual, key.MidiNote),
            ButtonLayer { Drawstop: { } drawstop } => (drawstop, null, 0),
            _ => (null, null, 0),
        };
    }

    /// <summary>
    /// What a right click at a point of the view connects to MIDI, like GrandOrgue: a keyboard, an enclosure, a drawstop,
    /// a piston or a setter button; null for nothing.
    /// </summary>
    private Views.MidiLearning? LearningAt(Point viewPoint)
    {
        var organ = Organ;
        if (organ == null) return null;
        return HitAt(ToPanel(viewPoint)) switch
        {
            ManualLayer { Manual: { } manual } => Views.MidiLearning.ForManual(_session, organ.Manuals.IndexOf(manual)),
            EnclosureLayer enc when enc.Item.Enclosure < organ.EnclosureCount => Views.MidiLearning.ForEnclosure(_session, enc.Item.Enclosure),
            ButtonLayer { Drawstop: { } drawstop } => Views.MidiLearning.ForStop(_session, drawstop),
            ButtonLayer piston when SetterButtons.PistonOf(organ, piston.Item.Control) is { } target => Views.MidiLearning.ForPiston(_session, target.Manual, target.Number),
            ButtonLayer { Item.Control.SetterName: { } setter } when ControlMidi.SetterTarget(setter) is { } setterTarget => Views.MidiLearning.ForTarget(_session, setterTarget),
            _ => null,
        };
    }

    private int EnclosureValue(int index)
    {
        var organ = Organ;
        return organ != null && (uint)index < (uint)organ.EnclosureCount ? organ.GetEnclosure(index) : 0;
    }

    /// <summary>A piston: generals and divisionals recall (or store in Set mode), the setter buttons do what GOSetter does.</summary>
    private void Press(GoControlRef c)
    {
        switch (c.Kind)
        {
            case GoControlKind.General:
                _session.Do(o => o.RecallGeneral(c.Index));
                break;
            case GoControlKind.Divisional:
                _session.Do(o => o.RecallDivisional(o.ManualIndexByOdfNumber(c.Manual), c.Index));
                break;
            case GoControlKind.Setter when c.SetterName is { } name:
                _session.Do(o => SetterButtons.Press(o, name));
                break;
        }
    }
}
