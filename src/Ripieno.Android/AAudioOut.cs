using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Android;

/// <summary>
/// The phone's sound card through AAudio (Android 8 and later): its own thread calls the native engine (card.rs) and never
/// enters .NET, as PortAudio does on the PC. The phone's stream is opened at the engine's rate; Android converts if it must.
/// </summary>
internal sealed unsafe class AAudioOut : IDisposable
{
    private const string Lib = "libaaudio.so";
    private const int FormatFloat = 2, SharingShared = 1, LowLatency = 12, NoLatency = 10, StateDisconnected = 13;

    [DllImport(Lib)] private static extern int AAudio_createStreamBuilder(nint* builder);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setFormat(nint builder, int format);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setChannelCount(nint builder, int channels);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setSampleRate(nint builder, int rate);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setSharingMode(nint builder, int mode);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setPerformanceMode(nint builder, int mode);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setFramesPerDataCallback(nint builder, int frames);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setBufferCapacityInFrames(nint builder, int frames);
    [DllImport(Lib)] private static extern void AAudioStreamBuilder_setDataCallback(nint builder, nint callback, nint user);
    [DllImport(Lib)] private static extern int AAudioStreamBuilder_openStream(nint builder, nint* stream);
    [DllImport(Lib)] private static extern int AAudioStreamBuilder_delete(nint builder);
    [DllImport(Lib)] private static extern int AAudioStream_requestStart(nint stream);
    [DllImport(Lib)] private static extern int AAudioStream_requestStop(nint stream);
    [DllImport(Lib)] private static extern int AAudioStream_close(nint stream);
    [DllImport(Lib)] private static extern int AAudioStream_getState(nint stream);
    [DllImport(Lib)] private static extern int AAudioStream_getXRunCount(nint stream);
    [DllImport(Lib)] private static extern int AAudioStream_setBufferSizeInFrames(nint stream, int frames);
    [DllImport(Lib)] private static extern int AAudioStream_getBufferSizeInFrames(nint stream);
    [DllImport("ripieno_audio")] private static extern nint ripieno_card_aaudio();

    private readonly NativeCard _card;
    private nint _stream;

    /// <param name="frames">Frames of every block asked of the engine.</param>
    /// <param name="quick">The phone's fast path (short delay, for a keyboard); false = its ordinary one, with more room.</param>
    public AAudioOut(SoundEngine engine, int frames, bool quick)
    {
        _card = engine.Detach(frames) ?? throw new InvalidOperationException("motore nativo non disponibile");
        try
        {
            nint builder;
            Check(AAudio_createStreamBuilder(&builder), "createStreamBuilder");
            try
            {
                AAudioStreamBuilder_setFormat(builder, FormatFloat);
                AAudioStreamBuilder_setChannelCount(builder, 2);
                AAudioStreamBuilder_setSampleRate(builder, engine.SampleRate);
                AAudioStreamBuilder_setSharingMode(builder, SharingShared);
                AAudioStreamBuilder_setPerformanceMode(builder, quick ? LowLatency : NoLatency);
                AAudioStreamBuilder_setFramesPerDataCallback(builder, frames);
                AAudioStreamBuilder_setBufferCapacityInFrames(builder, frames * 8);
                AAudioStreamBuilder_setDataCallback(builder, ripieno_card_aaudio(), _card.UserData);
                nint stream;
                Check(AAudioStreamBuilder_openStream(builder, &stream), "openStream");
                _stream = stream;
            }
            finally { AAudioStreamBuilder_delete(builder); }
            AAudioStream_setBufferSizeInFrames(_stream, frames * (quick ? 3 : 8));
            Check(AAudioStream_requestStart(_stream), "requestStart");
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Times the phone ran out of sound (a gap that is heard).</summary>
    public int Gaps => _stream != 0 ? Math.Max(0, AAudioStream_getXRunCount(_stream)) : 0;
    public int BufferFrames => _stream != 0 ? AAudioStream_getBufferSizeInFrames(_stream) : 0;

    /// <summary>Headphones put in or taken out: the stream is dead and another must be opened.</summary>
    public bool Lost => _stream != 0 && AAudioStream_getState(_stream) == StateDisconnected;

    private static void Check(int result, string what)
    {
        if (result < 0) throw new InvalidOperationException($"AAudio {what}: errore {result}");
    }

    public void Dispose()
    {
        if (_stream != 0)
        {
            _card.Stopping = true;
            AAudioStream_requestStop(_stream);
            AAudioStream_close(_stream);   // returns when the callback is over
            _stream = 0;
        }
        _card.Dispose();
    }
}
