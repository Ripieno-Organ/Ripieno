using Ripieno.Player.Engine.Sound;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime;

namespace Ripieno.Player.Services;

/// <summary>
/// Opens the sound card for the <see cref="SoundEngine"/>: always through PortAudio (WASAPI shared or exclusive, ASIO, or
/// the system's side on Linux/macOS), whose thread calls the native engine directly - no .NET on the audio thread (21 Nov
/// 2026, user: «io voglio eliminare il .net»; the NAudio WASAPI output and the retry fed through .NET are gone). NAudio
/// stays only off the audio thread: the list of Windows devices, their volume and mute, the device watcher.
/// </summary>
public sealed class AudioOutput : IDisposable
{
    private PortAudioOut? _player;

    public SoundEngine? Engine { get; private set; }

    /// <summary>Records what goes to the card; stopped when the audio restarts.</summary>
    public AudioRecorder Recorder { get; } = new();
    public string Description { get; private set; } = L.T("Audio spento");

    /// <summary>The library the sound goes through with its version and the device as it names it: for the log and for who helps, never on the bar.</summary>
    public string Library { get; private set; } = "";
    public double LatencyMs { get; private set; }

    /// <summary>The channels the card is playing with (2 = stereo), the most it can open, and the speakers Windows has for it (0 = nobody can tell): what <see cref="SurroundRouting"/> chose from.</summary>
    public int Channels { get; private set; } = 2;
    public int CardChannels { get; private set; } = 2;
    public int Speakers { get; private set; }

    /// <summary>Blocks the card reported as underflows (it really ran dry).</summary>
    public int CardUnderruns => _player?.Underruns ?? 0;

    /// <summary>
    /// Why the card stopped on its own (device unplugged, driver error, an exception while
    /// rendering): without this the organ would just fall silent. Raised on the audio thread.
    /// </summary>
    public event Action<Exception>? Failed;

    /// <summary>Something the user should know about how the card was opened (a fallback, a muted endpoint); null when all is as asked.</summary>
    public string? Notice { get => _muted == null ? _notice : Join(_notice, _muted); private set => _notice = value; }
    private string? _notice;
    private Timer? _systemVolumeTimer;
    private volatile string? _muted;          // the Windows endpoint muted or nearly silent, kept up to date while playing
    private MMDevice? _endpoint;              // the WASAPI endpoint whose volume is watched

    /// <summary>A card silent this long with no error of its own is reopened (17 Nov 2026).</summary>
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(3);
    private readonly System.Runtime.CompilerServices.StrongBox<long> _played = new();   // frames handed to the card
    private Timer? _stallTimer;

    /// <summary>True when the sound goes to the Windows default instead of the device the settings name.</summary>
    public bool UsingFallback { get; private set; }

    /// <summary>Windows id of the WASAPI endpoint in use (null for ASIO or when the audio is off).</summary>
    public string? CurrentDeviceId { get; private set; }

    /// <summary>The device the settings name, as last asked; the watcher uses it to go back when it reappears.</summary>
    public string? WantedDevice { get; private set; }

    public static IReadOnlyList<string> Devices(AudioDriver driver)
    {
        try
        {
            // Linux/macOS: one way only, PortAudio's own (ALSA/JACK/PulseAudio, Core Audio), whatever driver is set
            if (!OperatingSystem.IsWindows()) return PortAudioOut.Devices(PortAudioHost.System);
            if (driver == AudioDriver.Asio) return PortAudioOut.Devices();
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => d.FriendlyName).ToList();
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("elenco schede audio " + driver, ex);
            return [];
        }
    }

    /// <summary>
    /// The names to show in a list, without touching any driver: ASIO drivers are read from the registry
    /// (HKLM\SOFTWARE\ASIO, the same names RtAudio and PortAudio use), because loading an ASIO driver to list it
    /// while the same card is playing (WASAPI exclusive, or ASIO itself) froze the sound on the M-Track (15 Nov 2026).
    /// </summary>
    public static IReadOnlyList<string> DeviceNames(AudioDriver driver)
    {
        if (!OperatingSystem.IsWindows() || driver != AudioDriver.Asio) return Devices(driver);
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ASIO");
            return key?.GetSubKeyNames().ToList() ?? [];
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("elenco driver ASIO dal registro", ex);
            return [];
        }
    }

    /// <summary>The driver the settings name among those RtAudio/PortAudio report (they cut names at 31 characters).</summary>
    private static string? MatchDriver(IReadOnlyList<string> names, string? wanted) =>
        string.IsNullOrEmpty(wanted) ? null
            : names.FirstOrDefault(n => n == wanted) ?? names.FirstOrDefault(n => n.Length > 0 && wanted.StartsWith(n, StringComparison.Ordinal));

    /// <summary>
    /// Opens the device and starts a fresh engine. Throws with a readable message when the device refuses (the session
    /// then retries and goes to the default device). With <paramref name="fallback"/> the driver and device of the
    /// settings are ignored and the sound goes to the system's default in shared mode: the last resort when the chosen
    /// card is gone or refuses.
    /// </summary>
    public SoundEngine Start(PlayerSettings settings, bool fallback = false)
    {
        Stop();
        Notice = null;
        Library = "";
        _muted = null;
        if (Filmed is { } shown) return StartFilmed(settings, shown);
        UsingFallback = fallback;
        WantedDevice = settings.AudioDevice;
        // No full blocking collections while the organ plays: a gen-2 pause is a crackle
        // (inside QuietCollector's no-GC region the mode cannot be set: the region is stricter anyway)
        if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion) GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        // Out of Windows 11's power throttling (EcoQoS): measured on a 12th-gen Intel, a throttled
        // player had its mixing threads parked on slow cores and 580 of 1500 blocks late; 0 without
        AudioThreads.DisablePowerThrottling();
        int rate = settings.SampleRate;   // 0 = automatic: the device's own rate, found below for each driver
        int speakers = 0;
        PortAudioOut player;

        if (!OperatingSystem.IsWindows())
        {
            // Linux/macOS: the system's side of PortAudio; the native engine is called by the card as with WASAPI.
            // A device that is not there (or the fallback) = PortAudio's default device.
            LinuxCardHolder.AskIfFree(fallback ? null : settings.AudioDevice);
            var system = new PortAudioOut(fallback ? null : settings.AudioDevice, settings.BufferFrames, PortAudioHost.System);
            if (!fallback && !string.IsNullOrEmpty(settings.AudioDevice) && PortAudioOut.IndexOf([system.DeviceName], settings.AudioDevice) < 0)
            {
                UsingFallback = true;
                Notice = L.F("«{0}» non c'è su questo PC: suono su «{1}»", settings.AudioDevice, system.DeviceName);
            }
            try { rate = system.Negotiate(rate); }
            catch { system.Dispose(); throw; }
            player = system;
            // PortAudio calls the desktop's output «default», «pipewire», «pulse»: the user reads the card's own name
            // (28 Dec 2026, user: the bar was «ALSA · PortAudio V19.6.0-devel, revision 396fe4b6… · default»)
            string card = system.DeviceName is "default" or "pipewire" or "pulse" or "" ? LinuxSystemVolume.CardName() ?? system.DeviceName : system.DeviceName;
            Description = card.Length > 0 ? card : system.EngineName;
            Library = $"{system.EngineName} · {PortAudioOut.Version} · {system.DeviceName}";
            // The desktop's own volume and the «no card» output, asked now and every few seconds (LinuxSystemVolume = owner)
            if (OperatingSystem.IsLinux()) _systemVolumeTimer = new Timer(_ => _muted = LinuxSystemVolume.Notice(), null, 0, 5000);
        }
        else if (!fallback && settings.Driver == AudioDriver.Asio)
        {
            var names = Devices(settings.Driver);
            string? name = MatchDriver(names, settings.AudioDevice) ?? names.FirstOrDefault();
            if (name == null) throw new InvalidOperationException(L.T("Nessun driver ASIO installato (o nessuno risponde): usa il driver della scheda, oppure FlexASIO o ASIO4ALL, gratuiti."));
            player = new PortAudioOut(name, settings.BufferFrames);
            if (rate <= 0) rate = player.Negotiate(rate);   // the ASIO driver's own rate
            Description = $"{player.EngineName} · {name}";
            Library = PortAudioOut.Version;
        }
        else
        {
            using var enumerator = new MMDeviceEnumerator();
            var active = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
            if (active.Count == 0) throw new InvalidOperationException(L.T("Nessun dispositivo di riproduzione attivo in Windows."));
            var wanted = fallback || string.IsNullOrEmpty(settings.AudioDevice) ? null : active.FirstOrDefault(d => d.FriendlyName == settings.AudioDevice);
            var device = wanted ?? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (wanted == null && !fallback && !string.IsNullOrEmpty(settings.AudioDevice))
            {
                UsingFallback = true;
                Notice = L.F("«{0}» non c'è su questo PC: suono su «{1}»", settings.AudioDevice, device.FriendlyName);
            }
            else if (fallback) Notice = L.F("suono sul dispositivo predefinito di Windows «{0}»", device.FriendlyName);
            bool exclusive = !fallback && settings.Driver == AudioDriver.WasapiExclusive;
            // Shared mode runs at the Windows mixer rate whatever we ask; automatic takes it in exclusive mode too
            var mix = device.AudioClient.MixFormat;
            if (!exclusive || rate <= 0) rate = mix.SampleRate;
            // The speakers set up in Windows for this device: the one sure sign of a surround system
            speakers = mix.Channels;
            CurrentDeviceId = device.ID;
            WatchVolume(device);
            AskIfFree(device);
            (player, rate) = OpenWasapi(device.FriendlyName, exclusive, rate, settings.BufferFrames);
            Description = exclusive ? L.F("WASAPI esclusivo · {0}", device.FriendlyName) : L.F("WASAPI condiviso · {0}", device.FriendlyName);
        }

        // The engine at the rate of the organ's samples when the card's is another (EngineRates = owner of the choice)
        CardRate = rate;
        int engineRate = EngineRates.For(OrganRate, rate);
        var engine = EngineFor(settings, engineRate);
        var provider = new EngineSource(engine, rate, Recorder, _played);
        int channels = SurroundRouting.ChannelsFor(settings.Surround, player.MaxChannels, speakers);
        try
        {
            player.WantedChannels = channels;
            player.Init(provider);
            (Channels, CardChannels, Speakers) = (player.Channels, player.MaxChannels, speakers);
            if (player.Channels != channels)
                Notice = Join(Notice, L.F("la scheda rifiuta {0} canali: suono in stereo", channels));
            player.Stopped += ex =>
            {
                if (!ReferenceEquals(_player, player)) return;
                AudioLoadLog.AppendError("audio fermato", ex);
                Failed?.Invoke(ex);
            };
            player.Play();
            // Linux: the second buffer in the card is a reserve the governor may count on (27 Dec 2026, the phone's way)
            engine.CardReserveFrames = (int)((long)player.ReserveFrames * engineRate / rate);   // in the engine's frames
        }
        catch
        {
            player.Dispose();
            engine.Dispose();
            throw;
        }

        _player = player;
        Engine = engine;
        WatchForStall(player, Description);
        LatencyMs = player.LatencyFrames * 1000.0 / rate;
        Description += L.F(" · {0} Hz · {1} campioni", rate, player.BufferFrames);
        if (player.CardFormat is { } format) Description += " · " + format;
        if (engineRate != rate) Description += " · " + L.F("organo a {0} Hz", engineRate);
        if (Channels > 2) Description += " · " + L.F("surround a {0} canali", Channels);
        return engine;
    }

    /// <summary>The rate the loaded organ's samples were recorded at (<see cref="EngineRates.Of"/>); 0 = no organ, or not known. Told by the session before <see cref="Start"/>.</summary>
    public int OrganRate { get; set; }

    /// <summary>The rate the card was opened at; 0 = not open.</summary>
    public int CardRate { get; private set; }

    /// <summary>The engine that is playing was made at another rate than <see cref="OrganRate"/> now asks for: the audio must start again.</summary>
    public bool WantsAnotherEngineRate => Engine is { } engine && Filmed == null && CardRate > 0 && EngineRates.For(OrganRate, CardRate) != engine.SampleRate;

    private static SoundEngine EngineFor(PlayerSettings settings, int rate) => new(rate, settings.MaxPolyphony)
    {
        MasterGain = (float)Math.Pow(10, settings.MasterVolumeDb / 20),
        ReleaseAlignment = settings.ReleaseAlignment,
        ReleaseTailMs = settings.ReleaseTailMs,
        MixThreads = settings.MixThreads,
        Quality = settings.Quality,
        WindLanes = settings.WindLanes,
    };

    /// <summary>
    /// For the films only (23 Dec 2026: another program took the card in the middle of one, and the organ fell silent): the
    /// card the page names, with none behind it. Null = the real card.
    /// </summary>
    internal static string? Filmed { get; set; }

    private const int FilmRate = 48000, FilmBlock = 256;
    private Thread? _filming;

    /// <summary>
    /// The engine played in real time by a thread of ours into the recorder, heard by nobody. The clock counts the blocks, so
    /// a late one is made up for: the film's sound has no holes, whatever the PC is doing.
    /// </summary>
    private SoundEngine StartFilmed(PlayerSettings settings, string card)
    {
        var engine = Engine = EngineFor(settings, FilmRate);
        engine.NothingWaits();
        ShowAs(card, FilmBlock);
        LatencyMs = 2 * FilmBlock * 1000.0 / FilmRate;
        _filming = new Thread(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var block = new float[2 * FilmBlock];
            for (long made = 0; ReferenceEquals(_filming, Thread.CurrentThread);)
            {
                if (made > clock.Elapsed.TotalSeconds * FilmRate) { Thread.Sleep(1); continue; }
                engine.Render(block);
                engine.Metronome.Render(block, FilmRate);   // added here as the card does for a real take (EngineFeed.Pump): in a film it is always heard
                Recorder.Write(block, engine.Peak);
                made += FilmBlock;
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "film senza scheda" };
        _filming.Start();
        return engine;
    }

    private void ShowAs(string card, int frames) =>
        Description = L.F("WASAPI esclusivo · {0}", card) + L.F(" · {0} Hz · {1} campioni", FilmRate, frames);

    /// <summary>
    /// Another program holds the card for itself: said here, by Windows, before PortAudio is asked. PortAudio fails four times
    /// over a card in use and spoils its own memory: the next Pa_Initialize, that of the fallback, closed Ripieno without a
    /// word (29 Dec 2026, seen with two Ripieno; it was so in 0.9.197 too). Any other doubt is left to the real opening.
    /// </summary>
    private static void AskIfFree(MMDevice device)
    {
        using var client = device.AudioClient;
        try { client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 2_000_000, 0, client.MixFormat, Guid.Empty); }
        catch (System.Runtime.InteropServices.COMException ex) when (ex.HResult != AudioErrors.DeviceInUse) { }
    }

    /// <summary>
    /// WASAPI through PortAudio, whose thread calls the native engine: in exclusive mode a rate the card refuses is
    /// retried at the other common ones (<see cref="PortAudioOut.Negotiate"/>), a buffer it refuses is doubled up to
    /// 100 ms when the stream opens. Throws when PortAudio does not find the device or the card refuses every rate.
    /// </summary>
    private static (PortAudioOut Player, int Rate) OpenWasapi(string device, bool exclusive, int rate, int bufferFrames)
    {
        var output = new PortAudioOut(device, bufferFrames, PortAudioHost.Wasapi, exclusive);
        try
        {
            if (output.DeviceName != device) throw new InvalidOperationException(L.F("PortAudio non trova il dispositivo «{0}»", device));
            return (output, output.Negotiate(rate));
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A muted or nearly silent endpoint is the usual reason for "no sound" with no error: say it, and keep saying it
    /// right while playing (17 Nov 2026: before, only what Windows had when the card opened was seen).
    /// </summary>
    private void WatchVolume(MMDevice device)
    {
        try
        {
            var volume = device.AudioEndpointVolume;
            _muted = MutedText(volume.Mute, volume.MasterVolumeLevelScalar);
            volume.OnVolumeNotification += data => _muted = MutedText(data.Muted, data.MasterVolume);
            _endpoint = device;
        }
        catch { /* some endpoints have no volume control */ }
    }

    private static string? MutedText(bool muted, float level) =>
        muted ? L.T("il dispositivo è MUTO in Windows")
        : level < 0.05f ? L.F("volume di Windows al {0:0}%", level * 100)
        : null;

    /// <summary>
    /// Every half second: has the card taken any sound? One that stands still for <see cref="StallLimit"/> while it
    /// should be playing is reported as failed, and the session reopens it like an unplugged device.
    /// </summary>
    private void WatchForStall(PortAudioOut player, string device)
    {
        var watch = new StallWatch(StallLimit);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _stallTimer = new Timer(_ =>
        {
            if (!ReferenceEquals(_player, player) || !player.Playing) return;
            if (!watch.Stalled(Volatile.Read(ref _played.Value), clock.Elapsed)) return;
            var ex = new AudioStalledException(device, StallLimit.TotalSeconds);
            AudioLoadLog.AppendError("audio fermo senza errore", ex);
            Failed?.Invoke(ex);
        }, null, 500, 500);
    }

    private static string Join(string? a, string b) => string.IsNullOrEmpty(a) ? b : a + " · " + b;

    public void Stop()
    {
        CurrentDeviceId = null;
        _stallTimer?.Dispose();
        _stallTimer = null;
        _systemVolumeTimer?.Dispose();
        _systemVolumeTimer = null;
        try { _endpoint?.AudioEndpointVolume.Dispose(); _endpoint?.Dispose(); } catch { /* the device may be gone already */ }
        _endpoint = null;
        Recorder.Stop();
        var filming = _filming;
        _filming = null;
        filming?.Join();
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        Engine?.Dispose();   // stops the mixing threads
        Engine = null;
        CardRate = 0;
        Description = L.T("Audio spento");
    }

    /// <summary>
    /// For the pictures of the videos only: an engine with no card behind it, shown as open on <paramref name="card"/>
    /// (the user's own Ripieno may be holding the real one).
    /// </summary>
    internal void Picture(PlayerSettings settings, string card)
    {
        Stop();
        Engine = new SoundEngine(FilmRate, settings.MaxPolyphony);
        ShowAs(card, settings.BufferFrames);
    }

    public void Dispose()
    {
        Stop();
        Recorder.Dispose();
    }

    /// <summary>The engine rendering for the card outside .NET; what was played goes from its ring to the recorder.</summary>
    private sealed class EngineFeed : INativeFeed
    {
        private readonly NativeCard _card;
        private readonly SoundEngine _engine;
        private readonly AudioRecorder _recorder;
        private readonly System.Runtime.CompilerServices.StrongBox<long> _played;
        private readonly float[] _block = new float[2 * 4096];
        private int _clickTail;   // frames still to make after the metronome stops: its last click dies away

        public EngineFeed(NativeCard card, SoundEngine engine, AudioRecorder recorder, System.Runtime.CompilerServices.StrongBox<long> played)
        {
            (_card, _engine, _recorder, _played) = (card, engine, recorder, played);
            card.Tapped = true;
        }

        public nint Callback => _card.Callback;
        public nint UserData => _card.UserData;
        public int Channels { set => _card.Channels = value; }
        public int Underruns => _card.Underruns;
        public bool Stopping { set => _card.Stopping = value; }

        /// <summary>The metronome is made this far ahead of the card: more than the longest wait between two calls of Pump.</summary>
        private const int ClickAheadMs = 60;

        public void Pump()
        {
            // What the card played comes back through this ring: it is also the count the stall watch looks at
            for (int frames = _card.Read(_block); frames > 0; frames = _card.Read(_block))
            {
                _recorder.Write(_block.AsSpan(0, 2 * frames), _engine.Peak);
                Volatile.Write(ref _played.Value, _played.Value + frames);
            }

            // The metronome is made here, a little ahead, and added by the card to what the engine renders
            var metronome = _engine.Metronome;
            int rate = _engine.SampleRate;
            _card.ExtraRecorded = metronome.IncludeInRecording;
            if (metronome.Running) _clickTail = rate / 2;
            if (_clickTail <= 0) return;
            for (int need = rate * ClickAheadMs / 1000 - _card.ExtraQueued; need > 0;)
            {
                int frames = Math.Min(need, _block.Length / 2);
                var part = _block.AsSpan(0, 2 * frames);
                part.Clear();
                metronome.Render(part, rate);
                if (_card.WriteExtra(part) < frames) break;
                need -= frames;
                if (!metronome.Running) _clickTail -= frames;
            }
        }

        public void Dispose() => _card.Dispose();
    }

    /// <summary>What the card is opened with: its rate, and the engine's native side it calls for every block.</summary>
    private sealed class EngineSource(SoundEngine engine, int rate, AudioRecorder recorder, System.Runtime.CompilerServices.StrongBox<long> played) : INativeSource
    {
        public int SampleRate => rate;

        public INativeFeed Detach(int frames, int channels) =>
            new EngineFeed(engine.Detach(frames, channels, rate) ?? throw new InvalidOperationException("il motore audio non si stacca per la scheda"), engine, recorder, played);
    }
}
