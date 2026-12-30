using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Services;

/// <summary>
/// The side of PortAudio a stream goes through (its PaHostApiTypeId). <see cref="System"/> (not a PortAudio number) =
/// the side PortAudio itself uses by default: ALSA/JACK/PulseAudio on Linux, CoreAudio on macOS (20 Nov 2026).
/// </summary>
internal enum PortAudioHost { System = -1, Asio = 3, Wasapi = 13 }

/// <summary>
/// The only way Ripieno opens a sound card (21 Nov 2026): portaudio.dll (Native/LEGGIMI.txt) as ASIO, WASAPI (shared or
/// exclusive) or the system's side on Linux/macOS. PortAudio's own thread calls the native engine (<see cref="INativeFeed"/>)
/// and never enters .NET, so a garbage collection cannot make a buffer late; what is played comes back through a ring
/// that a thread here empties into the recorder.
/// Create, start and dispose it on the UI thread: ASIO drivers are apartment-threaded COM objects.
/// </summary>
internal sealed unsafe class PortAudioOut : IDisposable
{
    private const string Dll = "portaudio";
    private const uint Float32 = 0x1;       // paFloat32
    private const int NoDevice = -1;
    private const int UnanticipatedHostError = -9999;
    private const int IncompatibleStreamInfo = -9984;   // paIncompatibleHostApiSpecificStreamInfo
    private const uint WasapiExclusive = 1;             // paWinWasapiExclusive
    private const uint WasapiThreadPriority = 16;       // paWinWasapiThreadPriority
    private const int ThreadPriorityProAudio = 6;       // eThreadPriorityProAudio

    [StructLayout(LayoutKind.Sequential)]
    private struct HostApiInfo
    {
        public int StructVersion, Type;
        public IntPtr Name;
        public int DeviceCount, DefaultInputDevice, DefaultOutputDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public int StructVersion;
        public IntPtr Name;
        public int HostApi, MaxInputChannels, MaxOutputChannels;
        public double DefaultLowInputLatency, DefaultLowOutputLatency, DefaultHighInputLatency, DefaultHighOutputLatency, DefaultSampleRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamParameters
    {
        public int Device, ChannelCount;
        public uint SampleFormat;
        public double SuggestedLatency;
        public IntPtr HostApiSpecificStreamInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamInfo
    {
        public int StructVersion;
        public double InputLatency, OutputLatency, SampleRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HostErrorInfo
    {
        public int HostApiType;
        public CLong ErrorCode;     // C long: 4 bytes on Windows, 8 on Linux and macOS (as an int the text pointer was read from the wrong place there)
        public IntPtr ErrorText;
    }

    /// <summary>
    /// PaWasapiStreamInfo. Its size depends on the PortAudio it was built from (the last fields came later) and
    /// PortAudio refuses a size that is not its own: <see cref="WasapiSizes"/> are tried in turn.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WasapiStreamInfo
    {
        public uint Size;
        public int HostApiType;
        public uint Version;
        public uint Flags;
        public uint ChannelMask;
        public IntPtr HostProcessorOutput, HostProcessorInput;
        public int ThreadPriority;
        public int StreamCategory;
        public int StreamOption;
        public int Passthrough0, Passthrough1, Passthrough2, Passthrough3;
    }

    /// <summary>paInvalidDevice: no buffer would help, and every refused opening is a risk (AudioOutput.AskIfFree).</summary>
    private const int InvalidDevice = -9996;
    private static readonly uint[] WasapiSizes = [72, 56, 48];

    [DllImport(Dll, EntryPoint = "Pa_Initialize")] private static extern int PaInitializeRaw();
    [DllImport(Dll, EntryPoint = "Pa_Terminate")] private static extern int PaTerminateRaw();

    // PortAudio's init/terminate are not thread-safe: two at once answer «can not be initialized recursively»
    // (8 Dec 2026: two audio starts at the same moment, both refused, no sound at all)
    private static readonly Lock PaGate = new();
    private static int Pa_Initialize() { lock (PaGate) return PaInitializeRaw(); }
    private static int Pa_Terminate() { lock (PaGate) return PaTerminateRaw(); }
    [DllImport(Dll)] private static extern IntPtr Pa_GetVersionText();
    [DllImport(Dll)] private static extern IntPtr Pa_GetErrorText(int error);
    [DllImport(Dll)] private static extern HostErrorInfo* Pa_GetLastHostErrorInfo();
    [DllImport(Dll)] private static extern int Pa_GetHostApiCount();
    [DllImport(Dll)] private static extern int Pa_GetDefaultHostApi();
    [DllImport(Dll)] private static extern HostApiInfo* Pa_GetHostApiInfo(int hostApi);
    [DllImport(Dll)] private static extern int Pa_HostApiDeviceIndexToDeviceIndex(int hostApi, int hostApiDeviceIndex);
    [DllImport(Dll)] private static extern DeviceInfo* Pa_GetDeviceInfo(int device);
    [DllImport(Dll)] private static extern int Pa_IsFormatSupported(StreamParameters* input, StreamParameters* output, double sampleRate);
    [DllImport(Dll)] private static extern int Pa_OpenStream(IntPtr* stream, StreamParameters* input, StreamParameters* output,
        double sampleRate, uint framesPerBuffer, uint flags,
        delegate* unmanaged[Cdecl]<void*, void*, uint, void*, uint, void*, int> callback, void* userData);
    [DllImport(Dll)] private static extern int Pa_CloseStream(IntPtr stream);
    [DllImport(Dll)] private static extern int Pa_StartStream(IntPtr stream);
    [DllImport(Dll)] private static extern int Pa_StopStream(IntPtr stream);
    [DllImport(Dll)] private static extern int Pa_AbortStream(IntPtr stream);
    [DllImport(Dll)] private static extern int Pa_IsStreamActive(IntPtr stream);
    [DllImport(Dll)] private static extern StreamInfo* Pa_GetStreamInfo(IntPtr stream);
    // pa_win_wasapi.h: fills a WAVEFORMATEXTENSIBLE with the format the stream really has; returns the bytes written
    [DllImport(Dll)] private static extern int PaWasapi_GetDeviceCurrentFormat(IntPtr stream, void* format, uint formatSize, int output);

    public static string Version => Marshal.PtrToStringAnsi(Pa_GetVersionText()) ?? "?";

    /// <summary>The installed ASIO drivers with at least one output. Loads every driver once, like the DAWs do.</summary>
    public static IReadOnlyList<string> Devices() => Devices(PortAudioHost.Asio);

    /// <summary>The devices of one side of PortAudio with at least one output.</summary>
    public static IReadOnlyList<string> Devices(PortAudioHost host)
    {
        if (Pa_Initialize() != 0) return [];
        try
        {
            return HostDevices(host, out _).Select(d => d.Name).ToList();
        }
        finally
        {
            Pa_Terminate();
        }
    }

    /// <summary>Call between Pa_Initialize and Pa_Terminate.</summary>
    /// <param name="defaultDevice">The device that side would use when none is named; -1 = none.</param>
    private static List<(int Index, string Name)> HostDevices(PortAudioHost wanted, out int defaultDevice)
    {
        var devices = new List<(int, string)>();
        defaultDevice = NoDevice;
        int apis = Pa_GetHostApiCount();
        int systemApi = wanted == PortAudioHost.System ? Pa_GetDefaultHostApi() : NoDevice;
        for (int api = 0; api < apis; api++)
        {
            var host = Pa_GetHostApiInfo(api);
            if (host == null || (wanted == PortAudioHost.System ? api != systemApi : host->Type != (int)wanted)) continue;
            defaultDevice = host->DefaultOutputDevice;
            for (int i = 0; i < host->DeviceCount; i++)
            {
                int index = Pa_HostApiDeviceIndexToDeviceIndex(api, i);
                var info = index >= 0 ? Pa_GetDeviceInfo(index) : null;
                if (info != null && info->MaxOutputChannels > 0)
                    devices.Add((index, Marshal.PtrToStringUTF8(info->Name) ?? ""));   // PortAudio's names are UTF-8
            }
        }
        return devices;
    }

    private static string ErrorText(int error)
    {
        string text = Marshal.PtrToStringAnsi(Pa_GetErrorText(error)) ?? L.F("errore {0}", error);
        if (error != UnanticipatedHostError) return text;
        var host = Pa_GetLastHostErrorInfo();
        string detail = host == null ? "" : Marshal.PtrToStringAnsi(host->ErrorText) ?? "";
        return detail.Length > 0 ? L.F("{0}: {1} (codice {2})", text, detail, host->ErrorCode.Value) : text;
    }

    private bool _initialised;
    private IntPtr _stream;
    private readonly int _device;
    private readonly int _requestedFrames;
    private readonly string _name;
    private readonly PortAudioHost _host;
    private readonly bool _exclusive;
    private uint _wasapiSize = WasapiSizes[0];
    private int _channels = 2;
    private volatile bool _stopping;
    // When the card calls the engine itself: its side of the engine, and the thread that empties what was played
    private INativeFeed? _card;
    private Thread? _drain;

    /// <summary>
    /// The place of the device saved as <paramref name="wanted"/>, -1 = not there. On Linux ALSA puts the card's number in the
    /// name, «M-Track: USB Audio (hw:2,0)», and another start or socket gives another number: the same name without it is the
    /// same card, when only one has it.
    /// </summary>
    internal static int IndexOf(IReadOnlyList<string> names, string? wanted)
    {
        if (string.IsNullOrEmpty(wanted)) return -1;
        for (int i = 0; i < names.Count; i++) if (names[i] == wanted) return i;
        static string Card(string name) => System.Text.RegularExpressions.Regex.Replace(name, @"\s*\(hw:\d+,\d+\)$", "");
        string card = Card(wanted);
        if (card == wanted) return -1;
        var same = Enumerable.Range(0, names.Count).Where(i => names[i] != card && Card(names[i]) == card).ToList();
        return same.Count == 1 ? same[0] : -1;
    }

    /// <param name="deviceName">The device wanted; for WASAPI and the system side null (or one that is not there) = the default.</param>
    /// <param name="exclusive">WASAPI only: the card for this program alone.</param>
    public PortAudioOut(string? deviceName, int bufferFrames, PortAudioHost host = PortAudioHost.Asio, bool exclusive = false)
    {
        _host = host;
        _exclusive = exclusive && host == PortAudioHost.Wasapi;
        _requestedFrames = bufferFrames;
        int error = Pa_Initialize();
        if (error != 0) throw new InvalidOperationException(L.F("PortAudio non parte: {0}", ErrorText(error)));
        _initialised = true;
        _device = NoDevice;
        _name = deviceName ?? "";
        var devices = HostDevices(host, out int defaultDevice);
        if (IndexOf(devices.Select(d => d.Name).ToList(), deviceName) is >= 0 and int at) (_device, _name) = devices.ElementAt(at);
        if (_device == NoDevice && host is PortAudioHost.Wasapi or PortAudioHost.System && defaultDevice != NoDevice)
        {
            _device = defaultDevice;
            _name = devices.FirstOrDefault(d => d.Index == defaultDevice).Name ?? "";
        }
        var chosen = _device == NoDevice ? null : Pa_GetDeviceInfo(_device);
        MaxChannels = chosen == null ? 2 : Math.Max(2, chosen->MaxOutputChannels);
        if (_device == NoDevice)
        {
            Pa_Terminate();
            _initialised = false;
            throw new InvalidOperationException(host == PortAudioHost.Asio
                ? L.F("il driver ASIO «{0}» non risponde a PortAudio", deviceName ?? "")
                : L.F("PortAudio non trova il dispositivo «{0}»", deviceName ?? ""));
        }
    }

    /// <summary>The side of the system the sound goes through, as the user knows it; the library's own version is <see cref="Version"/>, for the log.</summary>
    public string EngineName => _host switch { PortAudioHost.Asio => "ASIO", PortAudioHost.Wasapi => "WASAPI", _ => SystemHostName() };

    /// <summary>The name PortAudio gives its default side (ALSA, JACK, Core Audio...).</summary>
    private static string SystemHostName()
    {
        var host = Pa_GetHostApiInfo(Pa_GetDefaultHostApi());
        return host == null ? "PortAudio" : Marshal.PtrToStringUTF8(host->Name) ?? "PortAudio";
    }

    /// <summary>The device the stream goes to (the Windows default when the one asked for was not there).</summary>
    public string DeviceName => _name;

    /// <summary>The most output channels the device says it can open.</summary>
    public int MaxChannels { get; }

    /// <summary>The channels to ask for at <see cref="Init"/> (surround); refused = stereo.</summary>
    public int WantedChannels { get; set; } = 2;

    /// <summary>The channels the stream was opened with.</summary>
    public int Channels => _channels;

    public int BufferFrames { get; private set; }
    public int LatencyFrames { get; private set; }

    /// <summary>
    /// What the card really gets (WASAPI): Ripieno hands PortAudio float, and PortAudio turns it into what the card
    /// accepts (to 16 bit with dither). «24 bit», «16 bit», «32 bit float»…; null where it cannot be known (ASIO, Linux,
    /// a PortAudio without the call). 29 Dec 2026: nobody could say whether a card played 24 or 16 bit.
    /// </summary>
    public string? CardFormat { get; private set; }

    /// <summary>Reads the stream's WAVEFORMATEXTENSIBLE: valid bits, and whether whole numbers or float.</summary>
    private string? ReadCardFormat(IntPtr stream)
    {
        if (_host != PortAudioHost.Wasapi || !OperatingSystem.IsWindows()) return null;
        try
        {
            byte* format = stackalloc byte[40];
            new Span<byte>(format, 40).Clear();
            if (PaWasapi_GetDeviceCurrentFormat(stream, format, 40, 1) < 18) return null;
            int tag = *(ushort*)format, container = *(ushort*)(format + 14), valid = container;
            bool isFloat = tag == 3;
            // WAVE_FORMAT_EXTENSIBLE: the bits that count and the kind are in the extension
            if (tag == 0xFFFE)
            {
                valid = *(ushort*)(format + 18) is > 0 and var v ? v : container;
                isFloat = *(uint*)(format + 24) == 3;
            }
            return FormatText(container, valid, isFloat);
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    internal static string? FormatText(int container, int valid, bool isFloat)
    {
        if (container <= 0) return null;
        if (isFloat) return L.F("{0} bit in virgola mobile", container);
        return valid != container ? L.F("{0} bit (in {1})", valid, container) : L.F("{0} bit", valid);
    }

    /// <summary>Blocks the card reported as underflows (counted on the native side).</summary>
    public int Underruns => _card?.Underruns ?? 0;
    public bool Playing { get; private set; }

    /// <summary>The stream ended by itself (device unplugged, driver giving up): raised on the drain thread.</summary>
    public event Action<Exception>? Stopped;

    /// <summary>
    /// How many buffers wait before the card. One on Windows, where the thread feeding the card comes before all others.
    /// Two on Linux (27 Dec 2026, first real one): with one, a full organ left the card empty some 20 times in 14 s though
    /// the blocks were nearly all in time; with two, never. A smaller buffer in the settings gives the delay back.
    /// </summary>
    private int QueuedBuffers => _host == PortAudioHost.System && OperatingSystem.IsLinux() ? 2 : 1;

    /// <summary>
    /// The sound the card holds beyond the block it asks for, in frames: what the buffers queued here add, and no more
    /// than the card says it really holds. 0 with one buffer (Windows). Told to the engine (SoundEngine.CardReserveFrames),
    /// as the phone does: a block a little slower than its length that leaves no hole is then no reason to lower the quality.
    /// </summary>
    public int ReserveFrames => Math.Clamp(LatencyFrames - BufferFrames, 0, (QueuedBuffers - 1) * BufferFrames);

    private StreamParameters Output(int frames, int rate, WasapiStreamInfo* wasapi)
    {
        var output = new StreamParameters
        {
            Device = _device, ChannelCount = _channels, SampleFormat = Float32,
            SuggestedLatency = (double)frames * QueuedBuffers / rate,
        };
        if (_host != PortAudioHost.Wasapi) return output;
        *wasapi = new WasapiStreamInfo
        {
            Size = _wasapiSize, HostApiType = (int)PortAudioHost.Wasapi, Version = 1,
            Flags = WasapiThreadPriority | (_exclusive ? WasapiExclusive : 0),
            ThreadPriority = ThreadPriorityProAudio,
        };
        output.HostApiSpecificStreamInfo = (IntPtr)wasapi;
        return output;
    }

    /// <summary>
    /// The rate the stream can be opened at: for ASIO the one asked (the driver says no at <see cref="Init"/>); for
    /// WASAPI shared the rate of the Windows mixer, whatever is asked; for WASAPI exclusive the one asked when the
    /// card takes it, else the first of the common ones it takes. 0 asks for the device's own rate.
    /// </summary>
    public int Negotiate(int rate)
    {
        // 0 = automatic: the device's own rate (an ASIO driver's current one, the system's mixer)
        if (rate <= 0)
        {
            var own = Pa_GetDeviceInfo(_device);
            rate = own != null && own->DefaultSampleRate > 0 ? (int)Math.Round(own->DefaultSampleRate) : 48000;
        }
        if (_host == PortAudioHost.System)
        {
            if (Ask(_requestedFrames, rate, null, null, null) == 0) return rate;
            var device = Pa_GetDeviceInfo(_device);
            return device != null && device->DefaultSampleRate > 0 ? (int)Math.Round(device->DefaultSampleRate) : rate;
        }
        if (_host != PortAudioHost.Wasapi) return rate;
        if (!_exclusive)
        {
            var info = Pa_GetDeviceInfo(_device);
            return info != null && info->DefaultSampleRate > 0 ? (int)Math.Round(info->DefaultSampleRate) : rate;
        }
        int last = 0;
        foreach (int r in NativeOutputs.RatesToTry(rate))
        {
            last = Ask(_requestedFrames, r, null, null, null);
            if (last == 0) return r;
        }
        throw new InvalidOperationException(L.T("Il dispositivo non accetta nessuna frequenza né buffer in modo esclusivo: ") + ErrorText(last));
    }

    /// <summary>
    /// Asks PortAudio for stereo float at this rate and buffer: whether it can (<paramref name="stream"/> null) or to
    /// open the stream. For WASAPI the structure goes in the sizes PortAudio may know until one is not refused.
    /// Returns PortAudio's error, 0 = yes.
    /// </summary>
    private int Ask(int frames, int rate, IntPtr* stream, delegate* unmanaged[Cdecl]<void*, void*, uint, void*, uint, void*, int> callback, void* user)
    {
        int error = 0;
        foreach (uint size in _host == PortAudioHost.Wasapi ? WasapiSizes : [0u])
        {
            _wasapiSize = size;
            WasapiStreamInfo wasapi;
            var output = Output(frames, rate, &wasapi);
            error = stream == null ? Pa_IsFormatSupported(null, &output, rate)
                : Pa_OpenStream(stream, null, &output, rate, (uint)frames, 0, callback, user);
            if (error != IncompatibleStreamInfo) break;
        }
        return error;
    }

    /// <summary>Opens the stream: the card's thread will call the native engine of <paramref name="source"/> for every block.</summary>
    public void Init(INativeSource source)
    {
        if (!_initialised) throw new ObjectDisposedException(nameof(PortAudioOut));
        int rate = source.SampleRate;
        _channels = Math.Clamp(WantedChannels, 2, MaxChannels);
        _card = source.Detach(_requestedFrames, _channels);
        var callback = (delegate* unmanaged[Cdecl]<void*, void*, uint, void*, uint, void*, int>)_card.Callback;
        void* user = (void*)_card.UserData;

        // WASAPI: a buffer the card refuses is doubled up to 100 ms
        IntPtr stream = IntPtr.Zero;
        int frames, error;
        while (true)
        {
            frames = _requestedFrames;
            while ((error = Ask(frames, rate, &stream, callback, user)) != 0 && error != InvalidDevice
                   && _host is PortAudioHost.Wasapi or PortAudioHost.System && (long)frames * 2 * 1000 / rate <= 100)
                frames *= 2;
            // Surround refused: the organ must sound all the same, in stereo
            if (error == 0 || _channels == 2) break;
            _channels = 2;
            _card.Channels = 2;
        }
        if (error != 0)
        {
            ReleaseCard();
            throw new InvalidOperationException(L.F("«{0}» rifiuta {1} Hz stereo, {2} campioni: {3}", _name, rate, _requestedFrames, ErrorText(error)));
        }
        _stream = stream;
        BufferFrames = frames;
        var info = Pa_GetStreamInfo(stream);
        LatencyFrames = info == null ? frames : (int)Math.Round(info->OutputLatency * rate);
        CardFormat = ReadCardFormat(stream);
    }

    public void Play()
    {
        if (Playing) return;
        _stopping = false;
        if (_card != null) _card.Stopping = false;
        int error = Pa_StartStream(_stream);
        if (error != 0) throw new InvalidOperationException(L.F("«{0}» non parte: {1}", _name, ErrorText(error)));
        Playing = true;
        if (_card != null && _drain is not { IsAlive: true })
        {
            _drain = new Thread(Drain) { IsBackground = true, Name = "Ripieno: suonato" };
            _drain.Start();
        }
    }

    public void Stop()
    {
        if (!Playing) return;
        _stopping = true;
        if (_card != null) _card.Stopping = true;
        if (Pa_IsStreamActive(_stream) == 1) Pa_StopStream(_stream); else Pa_AbortStream(_stream);
        Playing = false;
    }

    /// <summary>
    /// What the card played, out of the native ring and into the recorder; and the watch on a stream that ends by
    /// itself (the device unplugged, the driver giving up): nothing calls into .NET to say so.
    /// </summary>
    private void Drain()
    {
        var card = _card!;
        while (!_stopping)
        {
            card.Pump();
            if (!_stopping && Pa_IsStreamActive(_stream) != 1)
            {
                Playing = false;
                Stopped?.Invoke(new InvalidOperationException(L.F("«{0}» ha smesso di chiedere suono", _name)));
                return;
            }
            Thread.Sleep(5);
        }
    }

    /// <summary>The engine takes its blocks back (the stream must be closed, or never opened).</summary>
    private void ReleaseCard()
    {
        _stopping = true;
        if (_drain != null && _drain != Thread.CurrentThread) _drain.Join();
        _drain = null;
        _card?.Dispose();
        _card = null;
    }

    public void Dispose()
    {
        if (!_initialised) return;
        if (_stream != IntPtr.Zero)
        {
            Stop();
            Pa_CloseStream(_stream);
            _stream = IntPtr.Zero;
        }
        ReleaseCard();
        Pa_Terminate();
        _initialised = false;
        GC.SuppressFinalize(this);
    }

    ~PortAudioOut() => Dispose();
}
