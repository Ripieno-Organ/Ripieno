namespace Ripieno.Player.Services;

/// <summary>
/// Keeps the sound alive when the card misbehaves, the way a player expects: a device that Windows invalidates
/// (a USB headset suspended, taken by another app, the audio service restarted) is reopened after a moment, three
/// times with growing waits; when it stays dead the sound goes to the Windows default; when the wanted device comes
/// back, or the Windows default changes while we follow it, the card is reopened on the right one. Everything runs
/// on a pool thread, never on the audio thread that reported the failure (disposing a player from its own callback
/// would deadlock) and never two at a time.
/// </summary>
public sealed partial class OrganSession
{
    private static readonly int[] RetryDelaysMs = [500, 1000, 2000];
    private readonly AudioDeviceWatcher _deviceWatcher = new();
    private readonly object _audioGate = new();
    private int _recovering;              // 1 while a recovery is running
    private int _deviceChangeSerial;      // debounce of device notifications

    /// <summary>A notice about the audio (fallback, muted endpoint, recovery in progress); null when all is as asked.</summary>
    public string? AudioNotice => _recoveryNotice ?? Audio.Notice;
    private string? _recoveryNotice;

    private void WatchAudioDevices()
    {
        Audio.Failed += OnAudioFailed;
        _deviceWatcher.DefaultChanged += _ => OnDevicesChanged();
        _deviceWatcher.DeviceStateChanged += (_, _) => OnDevicesChanged();
    }

    /// <summary>The card stopped by itself: say why, and reopen it when it is worth trying.</summary>
    private void OnAudioFailed(Exception ex)
    {
        AudioError = L.T("si è fermato: ") + AudioErrors.Describe(ex);
        // PortAudio (every card since 21 Nov 2026) reports plain exceptions with no HRESULT: the card went away or the
        // driver choked, and the cure is the same - try again, then the default device - never a silent organ
        if (Interlocked.Exchange(ref _recovering, 1) == 1) return;
        bool gone = AudioErrors.IsDeviceGone(ex);
        _ = Task.Run(async () =>
        {
            try
            {
                for (int attempt = 0; attempt < RetryDelaysMs.Length && !gone; attempt++)
                {
                    _recoveryNotice = L.F("riapro l'audio… tentativo {0} di {1}", attempt + 1, RetryDelaysMs.Length);
                    await Task.Delay(RetryDelaysMs[attempt]).ConfigureAwait(false);
                    if (TryStartAudio(fallback: false)) {
                        // (gone to another output: which one is said too)
                        _recoveryNotice = L.T("audio riaperto dopo un'interruzione") + (Audio.UsingFallback && Audio.Notice is { } elsewhere ? " · " + elsewhere : "");
                        return;
                    }
                }
                _recoveryNotice = null;
                if (TryStartAudio(fallback: true)) _recoveryNotice = L.T("il dispositivo scelto non risponde: ") + Audio.Notice;
            }
            finally { Volatile.Write(ref _recovering, 0); }
        });
    }

    /// <summary>
    /// Windows changed its devices. Debounced: a USB headset fires several notifications in a row. Then: the wanted
    /// device is back while we play elsewhere -> go back to it; we follow the Windows default and it changed -> follow;
    /// the device in use is gone -> the player will report it and OnAudioFailed takes over, nothing to do here.
    /// </summary>
    private void OnDevicesChanged()
    {
        int serial = Interlocked.Increment(ref _deviceChangeSerial);
        _ = Task.Run(async () =>
        {
            await Task.Delay(600).ConfigureAwait(false);
            if (serial != Volatile.Read(ref _deviceChangeSerial)) return;   // a newer notification is on its way
            if (Volatile.Read(ref _recovering) == 1) return;
            if (Settings.Driver is not (AudioDriver.WasapiShared or AudioDriver.WasapiExclusive) && !Audio.UsingFallback) return;   // WASAPI endpoints only
            bool followsDefault = string.IsNullOrEmpty(Settings.AudioDevice) || Audio.UsingFallback;
            bool wantedIsBack = Audio.UsingFallback && !string.IsNullOrEmpty(Audio.WantedDevice)
                && AudioOutput.Devices(AudioDriver.WasapiShared).Contains(Audio.WantedDevice);
            bool defaultMoved = followsDefault && Audio.CurrentDeviceId != null && Audio.CurrentDeviceId != DefaultRenderId();
            if (!wantedIsBack && !defaultMoved) return;
            if (Interlocked.Exchange(ref _recovering, 1) == 1) return;
            try
            {
                if (TryStartAudio(fallback: false)) _recoveryNotice = wantedIsBack ? L.T("il dispositivo scelto è tornato: audio riaperto") : L.T("il dispositivo predefinito di Windows è cambiato: audio riaperto");
            }
            finally { Volatile.Write(ref _recovering, 0); }
        });
    }

    private static string? DefaultRenderId()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            return device.ID;
        }
        catch { return null; }
    }

    /// <summary>StartAudio from a pool thread; true when the card opened. The gate keeps the UI and the recovery from opening two players.</summary>
    private bool TryStartAudio(bool fallback)
    {
        lock (_audioGate)
        {
            StartAudioCore(fallback);
            return AudioError == null;
        }
    }
}
