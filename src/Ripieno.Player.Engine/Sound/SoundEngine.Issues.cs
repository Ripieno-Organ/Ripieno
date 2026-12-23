namespace Ripieno.Player.Engine.Sound;

/// <summary>Something the engine did that is heard as a fault (a click, a missing note, distortion).</summary>
public enum SoundIssueKind
{
    /// <summary>A voice reached the end of its sample while still audible: a click. Value = its last level against its loudest, dB.</summary>
    AbruptEnd,
    /// <summary>Every voice busy: the oldest release was cut dead to make room. Value = its level, dBFS.</summary>
    VoiceCut,
    /// <summary>Every voice busy and nothing to take: a note did not sound.</summary>
    NoteDropped,
    /// <summary>A loop that clicks was played without loop smoothing (once per pipe).</summary>
    ClickingLoop,
    /// <summary>The limiter turned the mix down hard: too loud. Value = its gain, dB.</summary>
    LimiterHeavy,
    /// <summary>The mix held NaN or infinity (a bug): the block was silenced.</summary>
    NonFinite,
}

/// <summary>One <see cref="SoundIssueKind"/> with when, which pipe (-1 = none) and what was sounding.</summary>
public readonly record struct SoundIssue(long TimeUtcTicks, SoundIssueKind Kind, int Pipe, float Value, int Voices, double Load);

/// <summary>
/// The engine watching itself while it plays: whatever it does that a listener hears as a fault
/// is recorded in a ring (without allocating) for the log the player writes. What happens to a voice - it ends
/// with a click, its loop clicks - is told by the engine (SoundEngine.Back.cs).
/// </summary>
public sealed partial class SoundEngine
{
    /// <summary>A voice ending above this share of its own loudest level ended audibly (-40 dB).</summary>
    public const float AbruptEndRatio = 0.01f;

    /// <summary>...and above this absolute level (-80 dBFS): quieter than that nobody hears the cut.</summary>
    public const float AbruptEndFloor = 1e-4f;

    /// <summary>The limiter at or below this gain (-6 dB) is reported once per episode.</summary>
    public const float LimiterHeavyGain = 0.5f;

    private readonly SoundIssue[] _issues = new SoundIssue[512];
    private long _issuesWritten;
    private bool _limiterReported;

    /// <summary>
    /// Copies the issues recorded since <paramref name="cursor"/> into <paramref name="into"/> and
    /// moves the cursor; call from any one thread. When more than the ring holds were missed, the oldest are skipped.
    /// </summary>
    public int ReadIssues(ref long cursor, Span<SoundIssue> into)
    {
        long written = Volatile.Read(ref _issuesWritten);
        if (written - cursor > _issues.Length) cursor = written - _issues.Length;
        int n = 0;
        while (cursor < written && n < into.Length) into[n++] = _issues[cursor++ % _issues.Length];
        return n;
    }

    /// <summary>Records an issue; audio thread only (the one writer of the ring).</summary>
    private void Report(SoundIssueKind kind, int pipe, float value)
    {
        long at = _issuesWritten;
        _issues[at % _issues.Length] = new SoundIssue(DateTime.UtcNow.Ticks, kind, pipe, value, _activeVoices, _load);
        Volatile.Write(ref _issuesWritten, at + 1);
    }

    /// <summary>The native limiter's gain times its trim (the trim takes over from a limiter that works on and on).</summary>
    private void CheckLimiter(float gain)
    {
        if (gain <= LimiterHeavyGain && !_limiterReported)
        {
            _limiterReported = true;
            Report(SoundIssueKind.LimiterHeavy, -1, Db(gain));
        }
        else if (gain > 0.9f) _limiterReported = false;
    }

    private static float Db(float ratio) => ratio > 0 ? 20f * MathF.Log10(ratio) : -120f;
}
