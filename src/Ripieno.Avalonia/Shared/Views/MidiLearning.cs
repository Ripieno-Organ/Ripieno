using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// GrandOrgue's way of connecting a piece of the organ to MIDI, without drawing it: right click on it, press a key or move
/// a pedal of the real console, and the player keeps what arrived. A keyboard takes the device and channel of a note; an
/// enclosure a controller; a drawstop or a piston the next note, controller or program change (GrandOrgue's MIDI receiver
/// of a button). One source for the WPF MidiLearnWindow and the Avalonia box (18 Nov 2026).
/// </summary>
internal sealed class MidiLearning
{
    private readonly OrganSession _session;
    private readonly bool _enclosure, _volume;
    private readonly int _index;   // the keyboard, the enclosure or the volume
    private MidiMessage? _last;

    /// <summary>The stop, coupler or piston being connected; null for a keyboard or an enclosure.</summary>
    public ControlTarget? Control { get; }

    /// <summary>A pull-on/push-off stop (a real contact): the message says on or off, instead of each one switching it.</summary>
    public bool OnOff { get; set; }

    /// <summary>Only from the device the message came from (on by default).</summary>
    public bool OnlyDevice { get; set; } = true;

    public string Name { get; }
    public string Title { get; }
    public string Prompt { get; }
    public string Current { get; }

    /// <summary>Whether the «acceso/spento» choice is offered (stops and couplers, not pistons, keyboards or enclosures).</summary>
    public bool OffersOnOff => Control is { IsPiston: false };

    /// <summary>The 0-based manual of the organ this box connects (a keyboard); -1 for anything else.</summary>
    public int ManualIndex => !Glides && Control == null ? _index : -1;

    /// <summary>It follows a shoe or a knob: an enclosure or a volume.</summary>
    private bool Glides => _enclosure || _volume;

    /// <summary>The organ and the settings this box works on (for what is chosen beside the MIDI, as the computer keyboard).</summary>
    public Ripieno.Player.Engine.Model.OrganController? Organ => _session.Organ;

    public PlayerSettings Settings => _session.Settings;

    public static string OnOffText => L.T("Acceso/spento secondo il messaggio (placchette con contatto vero: nota o CC 127 accende, nota rilasciata o CC 0 spegne)");
    public static string OnlyDeviceText => L.T("Solo da questo dispositivo MIDI");
    public static string Waiting => L.T("In attesa del MIDI…");
    public static string Use => L.T("Usa questo");
    public string None => Control != null ? L.T("Rimuovi collegamento") : L.T("Nessun MIDI");

    public static MidiLearning? ForManual(OrganSession session, int manual) => Make(session, false, manual, null);
    public static MidiLearning? ForEnclosure(OrganSession session, int enclosure) => Make(session, true, enclosure, null);
    /// <summary><see cref="OrganSession.GeneralVolume"/> or a division's (OrganSession.Divisions).</summary>
    public static MidiLearning? ForVolume(OrganSession session, int volume) => Make(session, false, volume, null, volume: true);
    public static MidiLearning? ForTarget(OrganSession session, ControlTarget target) => Make(session, false, -1, target);

    public static MidiLearning? ForStop(OrganSession session, Drawstop drawstop)
    {
        if (session.Organ is not { } organ) return null;
        ControlTarget target;
        lock (organ.Sync) target = ControlMidi.TargetOf(organ, drawstop);
        return Make(session, false, -1, target);
    }

    /// <summary><paramref name="number"/> > 0 is a general (manual -1) or a divisional of the 0-based manual, 0 General Cancel, -2 Set.</summary>
    public static MidiLearning? ForPiston(OrganSession session, int manual, int number) =>
        session.Organ is { } organ ? Make(session, false, -1, ControlMidi.PistonTarget(organ, manual, number)) : null;

    private static MidiLearning? Make(OrganSession session, bool enclosure, int index, ControlTarget? control, bool volume = false) =>
        session.Organ == null ? null : new MidiLearning(session, enclosure, index, control, volume);

    private MidiLearning(OrganSession session, bool enclosure, int index, ControlTarget? control, bool volume)
    {
        _session = session;
        _enclosure = enclosure;
        _volume = volume;
        _index = index;
        Control = control;
        var organ = session.Organ!;
        var bound = control == null ? null : session.ControlMidiFor(control);
        OnOff = bound?.Mode == ControlMidiMode.OnOff;
        Name = control?.DisplayName ?? (volume ? VolumeName(index) : enclosure ? organ.EnclosureName(index) : organ.Manuals[index].Name);
        string current = control != null ? bound?.ToString() ?? L.T("Nessun MIDI")
            : volume ? session.VolumeMidiFor(index).ToString() : enclosure ? session.EnclosureMidi[index].ToString() : session.ManualMidi[index].ToString();
        Current = L.F("Adesso: {0}", current);
        Title = control != null ? control.IsPiston ? L.F("MIDI di pistone {0}", Name) : L.F("MIDI di registro {0}", Name)
            : volume ? $"MIDI: {Name}" : enclosure ? L.F("MIDI della cassa espressiva {0}", Name) : L.F("MIDI della tastiera {0}", Name);
        Prompt = control != null
            ? control.IsPiston
                ? L.T("Premi il pistone o il tasto MIDI che deve azionarlo: il player prende la nota, il controller o il program change che arriva.")
                : L.T("Premi la placchetta o il tasto MIDI che deve azionare il registro: il player prende la nota, il controller o il program change che arriva.")
            : volume
            ? L.T("Muovi la staffa o la manopola MIDI che deve regolarlo. Tutta aperta dà il volume del cursore, tutta chiusa il silenzio, come in GrandOrgue.")
            : enclosure
            ? L.T("Muovi il pedale della cassa espressiva: il player prende il controller che arriva.")
            : L.T("Premi un tasto qualsiasi della tastiera vera: il player prende il dispositivo e il canale da cui arriva la nota.");
    }

    private string VolumeName(int volume) => volume == OrganSession.GeneralVolume ? CouplerBarText.GeneralVolume
        : CouplerBarText.VolumeTip(_session.Organ!.TitleOf(_session.Organ.Manuals[volume]));

    /// <summary>
    /// Starts listening: <paramref name="heard"/> is called on the MIDI thread with each message this piece can take
    /// (the view passes it to its own thread and calls <see cref="Heard"/>). What is listened to does not sound.
    /// </summary>
    public void Start(Action<MidiMessage> heard)
    {
        _session.StartLearning(m =>
        {
            bool wanted = Control != null
                ? m.Kind is MidiKind.NoteOn or MidiKind.ProgramChange || (m.Kind == MidiKind.Controller && m.Data1 is not (120 or 123))
                : Glides ? m.Kind == MidiKind.Controller && m.Data1 is not (120 or 123) : m.Kind == MidiKind.NoteOn;
            if (wanted) heard(m);
            return m.Kind is MidiKind.NoteOn or MidiKind.NoteOff || ((Glides || Control != null) && m.Kind is MidiKind.Controller or MidiKind.ProgramChange);
        });
    }

    public void Stop() => _session.StopLearning();

    /// <summary>A message arrived (on the view's thread).</summary>
    public void Heard(MidiMessage m) => _last = m;

    /// <summary>What would be saved now; null while nothing has arrived.</summary>
    public object? Learned()
    {
        if (_last is not { } m) return null;
        string? device = OnlyDevice && m.Device.Length > 0 ? m.Device : null;
        if (Control != null)
        {
            var trigger = m.Kind switch { MidiKind.Controller => MidiTrigger.Controller, MidiKind.ProgramChange => MidiTrigger.Program, _ => MidiTrigger.Note };
            return new ControlMidiBinding(Control, device, m.Channel, trigger, m.Data1, OnOff ? ControlMidiMode.OnOff : ControlMidiMode.Toggle);
        }
        return Glides ? new EnclosureMidiBinding(device, m.Channel, m.Data1) : new MidiBinding(device, m.Channel);
    }

    /// <summary>The line «Ricevuto: …»; null while nothing has arrived.</summary>
    public string? HeardText()
    {
        if (Learned() is not { } learned || _last is not { } m) return null;
        return L.F("Ricevuto: {0}", learned) + (Control != null ? "" : Glides ? L.F(" (valore {0})", m.Data2) : L.F(" (nota {0})", m.Data1));
    }

    /// <summary>What else listens to the same message and would move with it; empty when nothing does.</summary>
    public string Warning()
    {
        var learned = Learned();
        if (learned is ControlMidiBinding control)
        {
            var others = _session.ControlsListeningTo(control).Where(t => t != Control).Select(t => t.DisplayName).ToList();
            return others.Count == 0 ? "" : L.F("Attenzione: anche {0} ascolta questo messaggio e si muoverebbe insieme.", string.Join(", ", others));
        }
        if (learned is EnclosureMidiBinding shoe)
        {
            var others = _session.MovedBy(shoe, VolumeName, Name);
            return others.Count == 0 ? "" : L.F("Attenzione: anche {0} ascolta questo messaggio e si muoverebbe insieme.", string.Join(", ", others));
        }
        // Two keyboards on the same input play together: say so, the user may want it or not
        var organ = _session.Organ;
        var clashes = new List<string>();
        if (organ != null && learned is MidiBinding b)
            for (int i = 0; i < _session.ManualMidi.Count && i < organ.Manuals.Count; i++)
                if (i != _index && _session.ManualMidi[i].IsSet && Overlaps(_session.ManualMidi[i], b))
                    clashes.Add(organ.Manuals[i].Name);
        return clashes.Count == 0 ? "" : L.F("Attenzione: anche {0} ascolta questo ingresso e suonerebbe insieme.", string.Join(", ", clashes));
    }

    private static bool Overlaps(MidiBinding a, MidiBinding b) =>
        a.Channel == b.Channel && (a.Device == null || b.Device == null || string.Equals(a.Device, b.Device, StringComparison.OrdinalIgnoreCase));

    /// <summary>Keeps what was learned (null = no MIDI for this piece) in the organ's settings.</summary>
    public void Save(object? learned)
    {
        if (Control != null) _session.SetControlMidi(Control, learned as ControlMidiBinding);
        else if (_volume) _session.SetVolumeMidi(_index, learned as EnclosureMidiBinding ?? EnclosureMidiBinding.None);
        else if (_enclosure) _session.SetEnclosureMidi(_index, learned as EnclosureMidiBinding ?? EnclosureMidiBinding.None);
        else _session.SetManualMidi(_index, learned as MidiBinding ?? MidiBinding.None);
    }
}
