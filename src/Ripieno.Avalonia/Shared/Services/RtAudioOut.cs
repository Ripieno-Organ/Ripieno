using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace Ripieno.Player.Services;

/// <summary>Pulls float stereo blocks straight into the card's buffer, without NAudio's byte buffers.</summary>
internal interface IFloatSource
{
    void Fill(Span<float> interleaved);
}

/// <summary>
/// What feeds the card can render outside .NET: the card's thread then calls a native function for every buffer and
/// never enters managed code, so a garbage collection cannot make a buffer late (16 Nov 2026).
/// </summary>
internal interface INativeSource
{
    /// <summary>The rate the card is opened at.</summary>
    int SampleRate { get; }

    /// <summary>Hands the rendering to the card's own thread (the only way since 21 Nov 2026).</summary>
    /// <param name="frames">The card's buffer, in frames.</param>
    /// <param name="channels">The channels the card's stream is opened with (2 = stereo).</param>
    INativeFeed Detach(int frames, int channels);
}

/// <summary>The native function a card calls for its buffers, and what it leaves behind. Dispose after the stream is closed.</summary>
internal interface INativeFeed : IDisposable
{
    /// <summary>PortAudio's stream callback (cdecl) for a stereo float32 output stream.</summary>
    nint Callback { get; }

    /// <summary>The user data to open the stream with.</summary>
    nint UserData { get; }

    /// <summary>The channels of the stream, when it could not be opened with those asked at <see cref="INativeSource.Detach"/>. Before it starts.</summary>
    int Channels { set; }

    /// <summary>Buffers the driver reported as underflows.</summary>
    int Underruns { get; }

    /// <summary>True: the callback gives silence and asks the stream to end.</summary>
    bool Stopping { set; }

    /// <summary>Takes what was played since the last call to whoever wants it (the recorder); called every few milliseconds.</summary>
    void Pump();
}

/// <summary>An output through a native library: knows its real latency and engine name.</summary>
internal interface INativeOutput : IWavePlayer
{
    /// <summary>Frames the card actually asks for per callback, once the stream is open.</summary>
    int BufferFrames { get; }
    int LatencyFrames { get; }

    /// <summary>Callbacks the driver flagged as an output underflow: the card really ran dry (a crackle).</summary>
    int Underruns { get; }
    string EngineName { get; }
}

/// <summary>
/// ASIO output through rtaudio.dll: GrandOrgue's own RtAudio fork (Native/LEGGIMI.txt). A driver
/// that GrandOrgue opens, we open with the same calls in the same order, and when it refuses we
/// show RtAudio's error text, the same GrandOrgue would log.
/// Create, start and dispose it on the UI thread: ASIO drivers are apartment-threaded COM objects.
/// </summary>
internal sealed unsafe class RtAudioOut : INativeOutput
{
    private const string Dll = "rtaudio";
    private const int ApiAsio = 6;          // RTAUDIO_API_WINDOWS_ASIO
    private const uint FormatFloat32 = 0x10; // RTAUDIO_FORMAT_FLOAT32
    private const int Abort = 2;            // callback return: stop the stream, nothing more to play

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public uint Id, OutputChannels, InputChannels, DuplexChannels;
        public int IsDefaultOutput, IsDefaultInput;
        public uint NativeFormats, PreferredSampleRate;
        public fixed uint SampleRates[16];
        public fixed byte Name[512];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamParameters { public uint DeviceId, Channels, FirstChannel; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamOptions
    {
        public uint Flags, NumBuffers;
        public int Priority;
        public fixed byte Name[512];
    }

    [DllImport(Dll)] private static extern IntPtr rtaudio_version();
    [DllImport(Dll)] private static extern IntPtr rtaudio_create(int api);
    [DllImport(Dll)] private static extern void rtaudio_destroy(IntPtr audio);
    [DllImport(Dll)] private static extern IntPtr rtaudio_error(IntPtr audio);
    [DllImport(Dll)] private static extern void rtaudio_show_warnings(IntPtr audio, int show);
    [DllImport(Dll)] private static extern int rtaudio_device_count(IntPtr audio);
    [DllImport(Dll)] private static extern uint rtaudio_get_device_id(IntPtr audio, int index);
    [DllImport(Dll)] private static extern DeviceInfo rtaudio_get_device_info(IntPtr audio, uint id);
    [DllImport(Dll)] private static extern int rtaudio_open_stream(IntPtr audio, StreamParameters* output, StreamParameters* input,
        uint format, uint sampleRate, uint* bufferFrames,
        delegate* unmanaged[Cdecl]<void*, void*, uint, double, uint, void*, int> callback, void* userData,
        StreamOptions* options, IntPtr errorCallback);
    [DllImport(Dll)] private static extern void rtaudio_close_stream(IntPtr audio);
    [DllImport(Dll)] private static extern int rtaudio_start_stream(IntPtr audio);
    [DllImport(Dll)] private static extern int rtaudio_stop_stream(IntPtr audio);
    [DllImport(Dll)] private static extern int rtaudio_is_stream_running(IntPtr audio);
    [DllImport(Dll)] private static extern int rtaudio_get_stream_latency(IntPtr audio);   // C long = 32 bit on Windows
    [DllImport(Dll)] private static extern uint rtaudio_get_stream_sample_rate(IntPtr audio);

    public static string Version => Marshal.PtrToStringAnsi(rtaudio_version()) ?? "?";

    /// <summary>The installed ASIO drivers with at least one output, as RtAudio names them.</summary>
    public static IReadOnlyList<string> Devices()
    {
        var audio = rtaudio_create(ApiAsio);
        if (audio == IntPtr.Zero) return [];
        try
        {
            rtaudio_show_warnings(audio, 0);
            var names = new List<string>();
            int count = rtaudio_device_count(audio);
            for (int i = 0; i < count; i++)
            {
                var info = rtaudio_get_device_info(audio, rtaudio_get_device_id(audio, i));
                if (info.OutputChannels > 0) names.Add(NameOf(ref info));
            }
            return names;
        }
        finally
        {
            rtaudio_destroy(audio);
        }
    }

    /// <summary>Every ASIO driver RtAudio sees, also the ones it cannot open, with the error it reports: for the ASIO test tool.</summary>
    public static IReadOnlyList<string> Diagnose()
    {
        var audio = rtaudio_create(ApiAsio);
        if (audio == IntPtr.Zero) return ["rtaudio_create non ha creato nulla"];
        var lines = new List<string>();
        try
        {
            rtaudio_show_warnings(audio, 0);
            int count = rtaudio_device_count(audio);
            // RtAudio drops the drivers it cannot initialise from the list: the reason is only in the last error
            string probe = Marshal.PtrToStringAnsi(rtaudio_error(audio)) ?? "";
            lines.Add($"RtAudio vede {count} driver ASIO{(probe.Length > 0 ? "; ultimo errore durante il rilevamento: " + probe : "")}");
            for (int i = 0; i < count; i++)
            {
                uint id = rtaudio_get_device_id(audio, i);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var info = rtaudio_get_device_info(audio, id);
                string why = Marshal.PtrToStringAnsi(rtaudio_error(audio)) ?? "";
                lines.Add($"  #{i} id {id} «{NameOf(ref info)}»: uscite {info.OutputChannels}, ingressi {info.InputChannels}, frequenza preferita {info.PreferredSampleRate} Hz, "
                    + $"analizzato in {clock.ElapsedMilliseconds} ms{(why.Length > 0 ? ", messaggio: " + why : "")}");
            }
        }
        finally
        {
            rtaudio_destroy(audio);
        }
        return lines;
    }

    private static string NameOf(ref DeviceInfo info)
    {
        fixed (byte* p = info.Name) return Marshal.PtrToStringAnsi((IntPtr)p) ?? "";
    }

    private IntPtr _audio;
    private readonly uint _deviceId;
    private readonly int _requestedFrames;
    private readonly string _name;
    private GCHandle _self;
    private IFloatSource? _source;
    private IWaveProvider? _provider;
    private byte[] _bytes = [];
    private volatile bool _stopping;

    public RtAudioOut(string driverName, int bufferFrames)
    {
        _name = driverName;
        _requestedFrames = bufferFrames;
        _audio = rtaudio_create(ApiAsio);
        if (_audio == IntPtr.Zero) throw new InvalidOperationException(L.T("RtAudio non parte (rtaudio.dll mancante o non caricabile)."));
        rtaudio_show_warnings(_audio, 0);
        int count = rtaudio_device_count(_audio);
        for (int i = 0; i < count; i++)
        {
            uint id = rtaudio_get_device_id(_audio, i);
            var info = rtaudio_get_device_info(_audio, id);
            if (NameOf(ref info) == driverName && info.OutputChannels > 0) { _deviceId = id; break; }
        }
        if (_deviceId == 0)
        {
            string why = LastError();
            rtaudio_destroy(_audio);
            _audio = IntPtr.Zero;
            throw new InvalidOperationException(L.F("il driver ASIO «{0}» non risponde", driverName) + (why.Length > 0 ? ": " + why : ""));
        }
    }

    public string EngineName => $"ASIO · RtAudio {Version}";
    public int BufferFrames { get; private set; }
    public int LatencyFrames { get; private set; }

    private const uint OutputUnderflow = 0x2;   // RTAUDIO_OUTPUT_UNDERFLOW
    private int _underruns;
    public int Underruns => Volatile.Read(ref _underruns);
    public WaveFormat OutputWaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public float Volume { get; set; } = 1;
    public PlaybackState PlaybackState { get; private set; }
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider)
    {
        if (_audio == IntPtr.Zero) throw new ObjectDisposedException(nameof(RtAudioOut));
        _provider = waveProvider;
        _source = waveProvider as IFloatSource;
        OutputWaveFormat = waveProvider.WaveFormat;
        _self = GCHandle.Alloc(this);
        var output = new StreamParameters { DeviceId = _deviceId, Channels = 2, FirstChannel = 0 };
        var options = new StreamOptions();
        uint frames = (uint)_requestedFrames;
        int error = rtaudio_open_stream(_audio, &output, null, FormatFloat32, (uint)waveProvider.WaveFormat.SampleRate, &frames,
            &Callback, (void*)GCHandle.ToIntPtr(_self), &options, IntPtr.Zero);
        if (error != 0)
        {
            string why = LastError();
            _self.Free();
            throw new InvalidOperationException(L.F("«{0}» rifiuta {1} Hz stereo, {2} campioni: {3}", _name, waveProvider.WaveFormat.SampleRate, _requestedFrames, why));
        }
        BufferFrames = (int)frames;
        LatencyFrames = rtaudio_get_stream_latency(_audio);
        uint rate = rtaudio_get_stream_sample_rate(_audio);
        if (rate != 0 && rate != waveProvider.WaveFormat.SampleRate)
        {
            rtaudio_close_stream(_audio);
            _self.Free();
            throw new InvalidOperationException(L.F("«{0}» lavora a {1} Hz, non a {2} Hz: cambia la frequenza nelle impostazioni.", _name, rate, waveProvider.WaveFormat.SampleRate));
        }
    }

    public void Play()
    {
        if (PlaybackState == PlaybackState.Playing) return;
        _stopping = false;
        int error = rtaudio_start_stream(_audio);
        if (error != 0) throw new InvalidOperationException(L.F("«{0}» non parte: {1}", _name, LastError()));
        PlaybackState = PlaybackState.Playing;
    }

    public void Pause() => Stop();

    public void Stop()
    {
        if (PlaybackState == PlaybackState.Stopped) return;
        _stopping = true;
        if (rtaudio_is_stream_running(_audio) != 0) rtaudio_stop_stream(_audio);
        PlaybackState = PlaybackState.Stopped;
    }

    public void Dispose()
    {
        if (_audio == IntPtr.Zero) return;
        Stop();
        rtaudio_close_stream(_audio);
        rtaudio_destroy(_audio);
        _audio = IntPtr.Zero;
        if (_self.IsAllocated) _self.Free();
        GC.SuppressFinalize(this);
    }

    ~RtAudioOut() => Dispose();

    private string LastError() => _audio == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(rtaudio_error(_audio)) ?? "";

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Callback(void* output, void* input, uint frames, double time, uint status, void* user)
    {
        var self = (RtAudioOut)GCHandle.FromIntPtr((IntPtr)user).Target!;
        if ((status & OutputUnderflow) != 0) Interlocked.Increment(ref self._underruns);
        return self.Render(new Span<float>(output, (int)frames * 2));
    }

    private int Render(Span<float> block)
    {
        if (_stopping) { block.Clear(); return Abort; }
        try
        {
            NativeOutputs.Fill(block, _source, _provider, ref _bytes);
            return 0;
        }
        catch (Exception ex)
        {
            block.Clear();
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(ex));
            return Abort;
        }
    }
}

internal static class NativeOutputs
{
    /// <summary>The rates to try on a card that may refuse the one asked for: that one first, then the common ones.</summary>
    public static int[] RatesToTry(int wanted) => new[] { wanted, 48000, 44100, 96000, 88200 }.Distinct().ToArray();

    /// <summary>Fills a card block from the engine, or from any NAudio provider through a byte buffer.</summary>
    public static void Fill(Span<float> block, IFloatSource? source, IWaveProvider? provider, ref byte[] bytes)
    {
        if (source != null) { source.Fill(block); return; }
        if (provider == null) { block.Clear(); return; }
        int wanted = block.Length * 4;
        if (bytes.Length < wanted) bytes = new byte[wanted];
        int read = provider.Read(bytes, 0, wanted);
        MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, read)).CopyTo(block);
        if (read < wanted) block[(read / 4)..].Clear();
    }
}
