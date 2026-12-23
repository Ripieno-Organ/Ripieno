using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// The last stage of the mix, computed by the native engine (native\ripieno-audio, post.rs): a stereo-linked peak
/// limiter in place of clipping, with a slow trim in front of it when it works for long. This class drives the native
/// one on its own for the tests; the engine runs its own instance inside every block. Why it behaves as it does (hold,
/// slow release, trim, deep limiting) is written in post.rs.
/// </summary>
internal sealed class Limiter : IDisposable
{
    /// <summary>Highest output level, -0.5 dBFS (CEILING in post.rs).</summary>
    public const float Ceiling = 0.944f;

    private nint _native = NativeAudio.NewLimiter();

    /// <summary>Gain applied to the last frame, 0..1 (1 = not limiting), for a meter.</summary>
    public float Gain { get; private set; } = 1f;

    /// <summary>Slow trim in front of the limiter, 0.1..1 (1 = untouched).</summary>
    public float Trim { get; private set; } = 1f;

    public void Process(Span<float> stereo, int sampleRate)
    {
        ObjectDisposedException.ThrowIf(_native == 0, this);
        (Gain, Trim) = NativeAudio.Limit(_native, stereo, sampleRate);
    }

    public void Dispose()
    {
        if (_native != 0) NativeAudio.FreeLimiter(_native);
        _native = 0;
        GC.SuppressFinalize(this);
    }

    ~Limiter()
    {
        if (_native != 0) NativeAudio.FreeLimiter(_native);
    }
}
