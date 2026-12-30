using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Services;

public enum MidiKind { NoteOn, NoteOff, Controller, ProgramChange }

/// <summary>
/// A MIDI message reduced to what the organ needs. Channel is 1..16; Device is the input it came from.
/// <paramref name="Played"/>: the native router already played it on the organ (a note, all notes off); false = left to
/// this side, which plays it with <see cref="MidiInput.Play"/>.
/// </summary>
public readonly record struct MidiMessage(MidiKind Kind, int Channel, int Data1, int Data2, string Device = "", bool Played = false);

/// <summary>
/// The MIDI input devices. Their messages go to the native router (<see cref="MidiRouter"/>, midi.rs), which plays the
/// notes on the organ on the driver's own thread, without .NET; this side hears of every message afterwards, on the
/// thread «Ripieno MIDI» (<see cref="Received"/>). On Windows the router opens the devices itself (WinMM); on Linux and
/// macOS they are opened here (RtMidi, <see cref="RtMidiIn"/>) and fed to it.
/// </summary>
public sealed class MidiInput : IDisposable
{
    private readonly List<IDisposable> _open = new();

    /// <summary>Every message, after the router saw it (thread «Ripieno MIDI»).</summary>
    public event Action<MidiMessage>? Received;

    public IReadOnlyList<string> OpenDevices { get => Pictured ?? field; private set; } = [];

    /// <summary>For the pictures of the videos only: these inputs are shown as connected and open instead of this PC's; null = the real ones.</summary>
    internal static IReadOnlyList<string>? Pictured { get; set; }

    /// <summary>For the pictures of the videos only: <paramref name="m"/> as if a connected keyboard had sent it.</summary>
    internal void PictureMessage(MidiMessage m) => Received?.Invoke(m);

    /// <summary>The input devices by the names the settings use (a repeated product name gets " (2)").</summary>
    public static IReadOnlyList<string> Devices() => Pictured ?? Enumerate().Select(d => d.Name).ToList();

    private static List<(int Index, string Name)> Enumerate()
    {
        var found = new List<(int, string)>();
        if (!OperatingSystem.IsWindows())
        {
            try { found.AddRange(RtMidiIn.PortNames().Select((name, i) => (i, name))); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
            {
                // No RtMidi on this system (librtmidi missing): no MIDI, the program goes on; said once in the log
                if (!s_noRtMidiLogged) AudioLoadLog.AppendError("MIDI: RtMidi non disponibile (installa librtmidi)", ex);
                s_noRtMidiLogged = true;
            }
        }
        else found.AddRange(MidiRouter.SystemInputs().Select((name, i) => (i, name)));
        var unique = MidiDeviceNames.MakeUnique(found.Select(f => f.Item2));
        return found.Select((f, k) => (f.Item1, unique[k])).ToList();
    }

    private static bool s_noRtMidiLogged;

    /// <summary>Opens the named devices, or every device when the list is empty. Busy devices are skipped.</summary>
    public IReadOnlyList<string> Open(IReadOnlyCollection<string> wanted)
    {
        lock (_gate) return OpenCore(wanted);
    }

    private readonly object _gate = new();
    private IReadOnlyCollection<string> _wanted = [];
    private string _seen = "";
    private DateTime _openedAt;
    private System.Threading.Timer? _watch;

    // The router and what it was last told (under _gate). A device's slot is its place in _slots.
    private volatile MidiRouter? _router;
    private volatile string[] _slots = [];
    private Thread? _pump;
    private volatile bool _pumping;
    private bool _disposed;
    private OrganController? _organ;
    private IReadOnlyList<MidiBinding> _manuals = [];
    private int _transpose;
    private bool _hold;

    // 15 Nov 2026: after a Windows update the new MIDI service (midisrv) starts on demand, seconds after boot; inputs opened
    // before it was ready stayed silent ("MIDI ○" and no notes). Every 3 s: reopen when the service started after our open
    // or the device list changed (a keyboard made ready late or plugged in).
    private void Watch(object? _)
    {
        try
        {
            lock (_gate)
            {
                if (_watch == null) return;
                string seen = string.Join("|", Enumerate().Select(d => d.Name));
                DateTime? service = MidiServiceStart();
                if (seen != _seen || service > _openedAt)
                {
                    // A note, not an error: this is the keyboard found again (and only Windows has a MIDI service to name)
                    AudioLoadLog.AppendNote("MIDI riaperto", $"dispositivi «{seen}»" + (service != null ? $", servizio MIDI di Windows avviato {service:HH:mm:ss}" : ""));
                    OpenCore(_wanted);
                }
            }
        }
        catch (Exception ex) { AudioLoadLog.AppendError("controllo MIDI", ex); }
    }

    private static DateTime? MidiServiceStart()
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("midisrv"))
            using (p)
                try { return p.StartTime; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return null;
    }

    private IReadOnlyList<string> OpenCore(IReadOnlyCollection<string> wanted)
    {
        CloseCore();
        if (_disposed) return [];
        _wanted = wanted.ToList();
        _openedAt = DateTime.Now;
        var devices = Enumerate();
        _seen = string.Join("|", devices.Select(d => d.Name));
        _watch ??= new System.Threading.Timer(Watch, null, 3000, 3000);
        // The slots are the devices as listed now: the router learns where each manual listens before any is open
        string[] before = _slots;
        _slots = devices.Select(d => d.Name).ToArray();
        var router = Router();
        // A keyboard unplugged with keys down sends no more note-offs: its keys go up now, by the message a keyboard sends for it
        // (all notes off), before the slots change place (30 Dec 2026)
        for (int slot = 0; slot < before.Length; slot++)
            if (!_slots.Contains(before[slot], StringComparer.OrdinalIgnoreCase)) router.Feed(slot, 0xB0 | 123 << 8);
        PushRoute();
        var opened = new List<string>();
        for (int slot = 0; slot < devices.Count; slot++)
        {
            var (i, name) = devices[slot];
            // (the inputs ticked in Impostazioni; one of them come back under another name is opened too, StandIn = owner of when)
            if (wanted.Count > 0 && !wanted.Contains(name) && !wanted.Any(w => MidiDeviceNames.StandIn(w, wanted, _slots) == name)) continue;
            if (OperatingSystem.IsWindows())
            {
                // Refused = taken by another program (a DAW, GrandOrgue): left alone
                if (!router.Open(i, slot)) continue;
            }
            else
            {
                try
                {
                    int from = slot;
                    var input = new RtMidiIn(i);
                    input.Received += raw => router.Feed(from, raw);
                    _open.Add(input);
                }
                catch (InvalidOperationException) { continue; }
            }
            opened.Add(name);
        }
        OpenDevices = opened;
        return opened;
    }

    /// <summary>The router, made at the first need together with the thread that listens to it (under _gate).</summary>
    private MidiRouter Router()
    {
        if (_router is { } made) return made;
        var router = new MidiRouter();
        router.Hold(_hold);
        _router = router;
        _pumping = true;
        _pump = new Thread(() => Pump(router)) { Name = "Ripieno MIDI", IsBackground = true };
        _pump.Start();
        return router;
    }

    /// <summary>
    /// The organ the notes play (null = none), where each of its manuals listens and the transposer: remembered and
    /// given to the router, the one owner of the routing of the notes while playing. <paramref name="helps"/>: those of
    /// «Una tastiera sola» (<see cref="OneKeyboard.On"/>), null = none.
    /// </summary>
    public void Route(OrganController? organ, IReadOnlyList<MidiBinding> manuals, int transpose, MidiHelps? helps = null)
    {
        lock (_gate)
        {
            _organ = organ;
            _manuals = manuals;
            _transpose = transpose;
            _helps = helps ?? MidiHelps.None;
            PushRoute();
        }
    }

    private MidiHelps _helps = MidiHelps.None;

    private void PushRoute()
    {
        if (_router is not { } router) return;
        var routes = new MidiRoute[_manuals.Count];
        for (int i = 0; i < routes.Length; i++)
        {
            var b = _manuals[i];
            routes[i] = new MidiRoute
            {
                Slot = b.Device == null ? MidiRouter.AnyDevice : SlotOf(b.Device) is >= 0 and int slot ? slot : StandInSlot(b.Device),
                Channel = b.IsSet ? b.Channel : 0,
            };
        }
        router.Route(_organ, routes, _transpose);
        router.Help(_organ == null ? MidiHelps.None : _helps);
    }

    private int SlotOf(string device) =>
        Array.FindIndex(_slots, name => string.Equals(name, device, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The slot of the keyboard that came back under another name (<see cref="MidiDeviceNames.StandIn"/> = owner of when),
    /// so that it is never mute without a word; <see cref="MidiRouter.NoDevice"/> when there is a doubt. Said once in the log.
    /// </summary>
    private int StandInSlot(string missing)
    {
        if (MidiDeviceNames.StandIn(missing, _manuals.Select(m => m.Device), _slots) is not { } now) return MidiRouter.NoDevice;
        if (_stoodIn != (missing, now))
        {
            _stoodIn = (missing, now);
            AudioLoadLog.AppendNote("MIDI", $"«{missing}» non è collegato: le sue tastiere ascoltano «{now}», il solo dispositivo collegato senza tastiere");
        }
        return SlotOf(now);
    }

    private (string Missing, string Now) _stoodIn;

    /// <summary>
    /// While on, the router does not play the notes: a listener («premi un tasto», «Scrivi») decides first, and what it
    /// does not take is played with <see cref="Play"/>.
    /// </summary>
    public void Hold(bool on)
    {
        lock (_gate)
        {
            _hold = on;
            _router?.Hold(on);
        }
    }

    /// <summary>Plays on the organ a message the router left to this side (<see cref="MidiMessage.Played"/> false).</summary>
    public void Play(MidiMessage m)
    {
        int status = m.Kind switch { MidiKind.NoteOn => 0x90, MidiKind.NoteOff => 0x80, MidiKind.Controller => 0xB0, _ => 0 };
        if (status == 0 || _router is not { } router) return;
        int slot = SlotOf(m.Device);
        router.Play(slot >= 0 ? slot : MidiRouter.NoDevice, status | ((m.Channel - 1) & 0x0F) | (m.Data1 & 0x7F) << 8 | (m.Data2 & 0x7F) << 16);
    }

    /// <summary>A message as if device <paramref name="slot"/> had sent it (the devices opened here, and the tests).</summary>
    internal void Feed(int slot, int raw)
    {
        MidiRouter router;
        lock (_gate)
        {
            if (_disposed) return;
            bool isNew = _router == null;
            router = Router();
            if (isNew) PushRoute();
        }
        router.Feed(slot, raw);
    }

    /// <summary>The names the slots go by, for a test that feeds messages without devices.</summary>
    internal void NameSlots(params string[] names)
    {
        lock (_gate)
        {
            _slots = names;
            PushRoute();
        }
    }

    private void Pump(MidiRouter router)
    {
        var taken = new RoutedMidi[256];
        int wait = 250;
        while (_pumping)
        {
            int n = router.Take(wait, taken);
            wait = n == taken.Length ? 0 : 250;   // more are waiting: no pause
            for (int i = 0; i < n && _pumping; i++) OnMessage(taken[i]);
        }
    }

    private void OnMessage(RoutedMidi e)
    {
        var names = _slots;
        string device = (uint)e.Slot < (uint)names.Length ? names[e.Slot] : "";
        int raw = e.Raw;
        int status = raw & 0xF0;
        int channel = (raw & 0x0F) + 1;
        int d1 = (raw >> 8) & 0x7F;
        int d2 = (raw >> 16) & 0x7F;
        bool played = e.Played != 0;
        MidiMessage? message = status switch
        {
            0x90 when d2 > 0 => new MidiMessage(MidiKind.NoteOn, channel, d1, d2, device, played),
            0x90 or 0x80 => new MidiMessage(MidiKind.NoteOff, channel, d1, 0, device, played),
            0xB0 => new MidiMessage(MidiKind.Controller, channel, d1, d2, device, played),
            0xC0 => new MidiMessage(MidiKind.ProgramChange, channel, d1, 0, device, played),
            _ => null,
        };
        if (message is not { } m) return;
        try
        {
            Received?.Invoke(m);
        }
        catch (Exception ex)
        {
            // The thread has no handler: an error here would close the program mid-piece
            AudioLoadLog.AppendError("MIDI " + device, ex);
            Error?.Invoke(ex.Message);
        }
    }

    /// <summary>A message could not be played (the error is in the audio log); raised on the MIDI thread.</summary>
    public event Action<string>? Error;

    public void Close()
    {
        lock (_gate)
        {
            _watch?.Dispose();
            _watch = null;
            CloseCore();
        }
    }

    private void CloseCore()
    {
        _router?.CloseAll();
        foreach (var input in _open)
        {
            try { input.Dispose(); }
            catch (InvalidOperationException) { }
        }
        _open.Clear();
        OpenDevices = [];
    }

    public void Dispose()
    {
        MidiRouter? router;
        Thread? pump;
        lock (_gate)
        {
            _disposed = true;
            _watch?.Dispose();
            _watch = null;
            CloseCore();
            router = _router;
            pump = _pump;
            _router = null;
            _pump = null;
        }
        if (router == null) return;
        // The listening thread must be out of the router before it is freed; outside the lock, a listener may be
        // asking for it. A thread that does not come back keeps the router (never freed under its feet).
        _pumping = false;
        router.Wake();
        if (pump == null || pump == Thread.CurrentThread || pump.Join(2000)) router.Dispose();
    }
}
