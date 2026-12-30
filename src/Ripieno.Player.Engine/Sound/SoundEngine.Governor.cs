namespace Ripieno.Player.Engine.Sound;

/// <summary>A block that took longer than it lasts, with what was going on (for the log the user can send).</summary>
public readonly record struct LateBlock(
    long TimeUtcTicks, int Frames, double Load, int Voices, int Threads, int Level, bool GcDuringBlock, bool Stall,
    double EventsMicros = 0, double MixMicros = 0);

/// <summary>
/// What this side keeps of the load governor, which lives in the native engine (governor.rs): the quality asked for,
/// what the governor said after the last block, and the late blocks recorded with their context for the log.
/// </summary>
public sealed partial class SoundEngine
{
    // What the governor said after the last block read (written by the control side, read by whoever asks)
    private GovernorState _governed = GovernorState.None;
    private readonly LateBlock[] _late = new LateBlock[128];
    private long _lateWritten;
    // Of the block just rendered: the keys' events with what they start (before the mix), and the mix
    private long _eventsTicks, _mixTicks;

    /// <summary>
    /// Exact by default: an engine never changes its sound by itself (tests, offline renders); the player passes
    /// the user's choice (<see cref="QualityMode"/>). Taken by the engine with the next plan.
    /// </summary>
    public QualityMode Quality { get; set; } = QualityMode.Exact;

    /// <summary>0 = full quality; above, how far the governor is reducing (see governor.rs).</summary>
    public int QualityLevel => _governed.Level;

    /// <summary>Blocks rendered late since the engine started (each a likely crackle).</summary>
    public long LateBlocks => _governed.LateBlocks;

    /// <summary>Late blocks the voices do not explain: Windows or a driver paused the audio.</summary>
    public long Stalls => _governed.Stalls;

    /// <summary>Voices faded out early to keep within the budget, since the engine started.</summary>
    public long StolenVoices => _governed.Stolen;

    /// <summary>What the governor said after the last block (diagnostics, the bench).</summary>
    public GovernorState Governor => _governed;

    /// <summary>Smoothed share of the block spent rendering (the governor's view of <see cref="Load"/>).</summary>
    public double SmoothedLoad => _governed.SmoothedLoad;

    /// <summary>
    /// Copies the late blocks recorded since <paramref name="cursor"/> into <paramref name="into"/> and
    /// moves the cursor; call from any one thread. When more than the ring holds were missed, the oldest are skipped.
    /// </summary>
    public int ReadLateBlocks(ref long cursor, Span<LateBlock> into)
    {
        long written = Volatile.Read(ref _lateWritten);
        if (written - cursor > _late.Length) cursor = written - _late.Length;
        int n = 0;
        while (cursor < written && n < into.Length) into[n++] = _late[cursor++ % _late.Length];
        return n;
    }

    private static int _compiled;

    /// <summary>
    /// Done on the caller's thread before an organ plays: the control side's code is compiled now, not under the first
    /// chord (where it cost a late block, and taught the governor a cost ten times too high).
    /// </summary>
    private void PrepareForPlaying()
    {
        if (Interlocked.Exchange(ref _compiled, 1) != 0) return;
        try
        {
            foreach (var (type, name) in new[] { (typeof(SoundEngine), "PrepareNative"), (typeof(SoundEngine), "AfterNative"),
                         (typeof(SoundEngine), "TakeBack"), (typeof(SoundEngine), "FillKeys"),
                         (typeof(TailVoice), nameof(TailVoice.Plan)),
                         (typeof(SoundEngine), nameof(Render)) })
                foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                    if (m.Name == name) System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);
        }
        catch (Exception)
        {
            // Only a head start: if the runtime refuses, the methods compile at their first call as usual
        }
    }

    /// <summary>Voices the governor has taken because a block had no time for them (not those nobody could hear).</summary>
    public long VoicesTakenForTime => _native?.TakenForTime() ?? 0;

    private readonly WindHold _windHold = new();
    private long _takenForTime;

    /// <summary>The wind's pitch is held still because this PC did not keep up with this organ (<see cref="WindHold"/> = owner of the rule).</summary>
    public bool WindPitchHeldByLoad => _windHold.Held;

    /// <summary>
    /// The wind's pitch stands still: by the rule above, or because the user chose «Massime prestazioni» (computers that
    /// are slow anyway). The wind's loudness goes on moving. Taken by the engine with the next plan.
    /// </summary>
    public bool WindPitchHeld => Quality == QualityMode.Performance || HoldWindPitch || _windHold.Held;

    /// <summary>
    /// The wind's pitch held from the first note, whatever the load and with the quality still «Automatica» (releases
    /// whole, the fine filter): for a device that is short of processor by nature, the phone (29 Dec 2026). There a
    /// pipe at its own pitch then copies its sample from the start, instead of after the first late blocks have been
    /// heard. The loudness goes on breathing with the wind.
    /// </summary>
    public bool HoldWindPitch { get; set; }

    /// <summary>
    /// The random detune the next notes get: none while the wind's pitch is held. It is drawn again at every note, so it
    /// cannot be written into a sample, and a cent of it is enough to make every pipe work its frames out one by one:
    /// held, a pipe at its own pitch must copy (voice.rs, <c>whole</c>). Notes already sounding keep theirs.
    /// </summary>
    public float RandomDetuneNow => WindPitchHeld ? 0f : RandomDetuneCents;

    /// <summary>Tests: the load the governor is told for every block, instead of the measured one.</summary>
    internal double? TestLoad { get; set; }

    /// <summary>Played with no card waiting (a film): a late block costs nothing, so the governor never lowers the quality.</summary>
    public void NothingWaits() => TestLoad = 0.1;

    /// <summary>After a block: when it was late it is recorded with its context.</summary>
    private void AfterBlock(double load, int frames, int gcBefore)
    {
        load = TestLoad ?? load;
        // Only where Ripieno may change the sound by itself: «Exact» (measures, files rendered as fast as the PC can: a slow
        // block there is not a PC falling behind) never does, «Massime prestazioni» holds it anyway
        if (Quality is QualityMode.Automatic or QualityMode.Maximum)
        {
            long taken = _native?.TakenForTime() ?? 0;
            _windHold.Block((double)frames / SampleRate, load > 1 && !_governed.LastWasStall && GcCount() == gcBefore, _governed.Level, taken > _takenForTime);
            _takenForTime = taken;
        }
        if (load <= 1) return;
        long at = _lateWritten;
        _late[at % _late.Length] = new LateBlock(DateTime.UtcNow.Ticks, frames, load, _activeVoices, MixThreadsUsed,
            _governed.Level, GcCount() != gcBefore, _governed.LastWasStall,
            _eventsTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency, _mixTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency);
        Volatile.Write(ref _lateWritten, at + 1);
    }

    private static int GcCount() => GC.CollectionCount(0);
}
