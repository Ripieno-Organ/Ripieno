using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Ripieno.Player.Services;

/// <summary>
/// Listens to Windows for sound devices coming, going and changing default. Events arrive on a COM thread:
/// the subscriber must move to its own thread before touching the player. Only render (playback) endpoints matter.
/// </summary>
/// <remarks>
/// 18 Nov 2026: what Windows calls is a small <see cref="Relay"/> that stays alive for the whole run, never this object.
/// Windows (MMDevAPI) keeps calling a registered callback from its own threads - dozens of property changes every time
/// a stream opens or closes - and does not stop .NET from collecting it: a callback collected while still known to
/// Windows (a session never disposed, or a call already on its way when the registration was taken back) made the next
/// call land on freed memory, «Internal CLR error 0x80131506» inside COMToCLRWorker, the whole program gone. The relay
/// sees the watcher only through a weak reference, so a session left behind is not kept alive by it either.
/// </remarks>
internal sealed class AudioDeviceWatcher : IDisposable
{
    // Windows only (Core Audio is COM): on Linux/macOS nothing is watched, the card failing is still seen by AudioOutput
    private readonly MMDeviceEnumerator? _enumerator = OperatingSystem.IsWindows() ? new() : null;
    private readonly Relay _relay;
    private bool _registered;

    /// <summary>The default playback device of Windows changed (id of the new one).</summary>
    public event Action<string>? DefaultChanged;

    /// <summary>A playback device changed state: id and whether it is now active.</summary>
    public event Action<string, bool>? DeviceStateChanged;

    public AudioDeviceWatcher()
    {
        _relay = new Relay(this);
        if (_enumerator == null) return;
        try
        {
            Relay.Keep(_relay);
            _enumerator.RegisterEndpointNotificationCallback(_relay);
            _registered = true;
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("sorveglianza dispositivi audio", ex);
        }
    }

    /// <summary>The friendly name of a render device by id, or null when it is not a render device any more.</summary>
    public string? NameOf(string deviceId)
    {
        try
        {
            if (_enumerator == null) return null;
            using var device = _enumerator.GetDevice(deviceId);
            return device.DataFlow == DataFlow.Render ? device.FriendlyName : null;
        }
        catch { return null; }
    }

    public void Dispose()
    {
        _relay.Forget();
        try { if (_registered) _enumerator?.UnregisterEndpointNotificationCallback(_relay); }
        catch (Exception ex) { AudioLoadLog.AppendError("sorveglianza dispositivi audio: annullamento", ex); }
        _registered = false;
        _enumerator?.Dispose();
    }

    /// <summary>
    /// What Windows calls. Every relay ever registered stays referenced here until the program ends (a few objects of a
    /// few bytes: one per session), so none can be collected while Windows may still call it.
    /// </summary>
    internal sealed class Relay(AudioDeviceWatcher watcher) : IMMNotificationClient
    {
        private static readonly List<Relay> s_kept = [];
        private readonly WeakReference<AudioDeviceWatcher> _watcher = new(watcher);
        private volatile bool _forgotten;

        /// <summary>Relays alive for the rest of the run (tests).</summary>
        internal static int Kept { get { lock (s_kept) return s_kept.Count; } }

        internal static void Keep(Relay relay) { lock (s_kept) s_kept.Add(relay); }

        /// <summary>From now on the calls that still come are ignored.</summary>
        public void Forget() => _forgotten = true;

        private AudioDeviceWatcher? Watcher => !_forgotten && _watcher.TryGetTarget(out var w) ? w : null;

        void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) =>
            Watcher?.DeviceStateChanged?.Invoke(deviceId, newState == DeviceState.Active);
        void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) => Watcher?.DeviceStateChanged?.Invoke(pwstrDeviceId, true);
        void IMMNotificationClient.OnDeviceRemoved(string deviceId) => Watcher?.DeviceStateChanged?.Invoke(deviceId, false);
        void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) Watcher?.DefaultChanged?.Invoke(defaultDeviceId);
        }
        void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
