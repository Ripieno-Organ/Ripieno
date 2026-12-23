namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// An event the native engine can set at the end of a block and .NET can wait on (20 Nov 2026, Linux/macOS port).
/// On Windows it is the usual Windows event, whose handle the engine sets with SetEvent: nothing changed there.
/// Elsewhere a .NET wait handle cannot be set from native code, so the event is the engine's own
/// (native\ripieno-audio\src\signal.rs) and the waits go through it; without the native library it is a plain .NET
/// event and <see cref="Handle"/> is 0 (nothing native renders then anyway).
/// </summary>
public sealed class WakeSignal : IDisposable
{
    private readonly EventWaitHandle? _managed;
    private nint _native;

    public WakeSignal(bool manualReset, bool initiallySet)
    {
        if (!OperatingSystem.IsWindows() && NativeAudio.Available)
            _native = NativeAudio.ripieno_signal_new(manualReset ? 1 : 0, initiallySet ? 1 : 0);
        if (_native == 0)
            _managed = new EventWaitHandle(initiallySet, manualReset ? EventResetMode.ManualReset : EventResetMode.AutoReset);
    }

    /// <summary>What the native engine is given to set: a Windows event handle, or the engine's own signal; 0 = none.</summary>
    public nint Handle => _native != 0 ? _native
        : OperatingSystem.IsWindows() && _managed != null ? _managed.SafeWaitHandle.DangerousGetHandle() : 0;

    public void Set()
    {
        if (_native != 0) NativeAudio.ripieno_signal_set(_native, 1);
        else _managed?.Set();
    }

    public void Reset()
    {
        if (_native != 0) NativeAudio.ripieno_signal_set(_native, 0);
        else _managed?.Reset();
    }

    /// <summary>True when set within <paramref name="milliseconds"/> (an auto-reset signal is taken).</summary>
    public bool WaitOne(int milliseconds) =>
        _native != 0 ? NativeAudio.ripieno_signal_wait(_native, milliseconds) != 0 : _managed?.WaitOne(milliseconds) ?? false;

    /// <summary>Only once no engine holds <see cref="Handle"/> and nobody waits.</summary>
    public void Dispose()
    {
        if (_native != 0) NativeAudio.ripieno_signal_free(_native);
        _native = 0;
        _managed?.Dispose();
    }
}
