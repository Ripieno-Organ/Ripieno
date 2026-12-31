using System.Diagnostics;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The control side of the sound engine. The voices are started, mixed and let go outside .NET (native\ripieno-audio):
/// a key goes straight there (<see cref="PipeOn"/>), the wind and the tremulants move there (wind.rs), and what is
/// set here - the levels, the swell boxes, the settings - reaches the engine as a plan for every block
/// (SoundEngine.Native.cs).
/// </summary>
public sealed partial class SoundEngine : Model.IPipeSink, IDisposable
{
    /// <summary>Why the native engine cannot be used on this PC (<see cref="NativeAudio.Fault"/>), or null: for the self-check.</summary>
    public static string? NativeFault() => NativeAudio.Fault();

    private readonly int _maxVoices;
    // What is not a key: a table of a synthetic pipe changed
    private readonly EventQueue _events = new(16384);
    private OrganSound? _organ;
    // Organs handed over by SetOrgan, each installed here when the native engine says it has taken its Install key:
    // the keys pushed right after SetOrgan (the blower OrganController.Start engages) belong to it
    private readonly Queue<NativeOrgan> _pendingOrgans = new();
    private NativeOrgan? _table;            // the organ playing, as the native engine has it

    /// <summary>The organ playing brings its own wind (a Hauptwerk organ's compartments, <see cref="WindNetwork"/>) and the engine has taken it.</summary>
    public bool RealWind => _table?.RealWind == true;
    private uint _epoch;                    // organs installed here so far (NativePublished.Epoch)
    private float[] _windchestGain = [];    // set by other threads (enclosures)
    private float[] _windchestClosed = [];  // set by other threads: how far the swell box of the windchest is closed, 0..1
    private float _shadeCoefficient;
    private float _blockWidth;
    private bool _blockSmoothLoops;              // LoopSmoothing on this block                   // simulated stereo width this block, gliding to its target
    private long _frame;
    private int _activeVoices, _notesSounding;
    private double _load;

    public SoundEngine(int sampleRate, int maxVoices = 4096)
    {
        RequireNative();
        SampleRate = sampleRate;
        _maxVoices = maxVoices;
        // Made at once: the keys go straight to it, also before the first block
        _native = new NativeEngine(maxVoices);
    }

    public int SampleRate { get; }
    public int MaxVoices => _maxVoices;

    /// <summary>Linear master gain; -12 dB by default leaves headroom for full organ.</summary>
    public float MasterGain { get; set; } = 0.25f;

    /// <summary>Releases start in phase with the attack they replace (GrandOrgue's default, on).</summary>
    public bool ReleaseAlignment { get; set; } = true;

    /// <summary>GrandOrgue's "release tail length": releases are faded out after this many ms; 0 = whole release.</summary>
    public int ReleaseTailMs { get; set; }

    /// <summary>GrandOrgue's polyphase (8-tap sinc) interpolation, its default; off = 4-point Hermite, cheaper.</summary>
    public bool Polyphase { get; set; } = true;

    /// <summary>False = the 16-tap table even where <see cref="LoadGovernor.FineFilter"/> gives the 32-tap one (to measure one against the other).</summary>
    public bool FineFilter { get; set; } = true;

    /// <summary>
    /// The finest filter (64 taps, rows blended) where the governor finds the time for it: what «Massima qualità»
    /// (<see cref="QualityMode.Maximum"/>) asks for by itself; set by hand to measure it in an exact engine, which then
    /// uses it always.
    /// </summary>
    public bool FinestFilter { get; set; }

    /// <summary>Per-organ linear gain on top of <see cref="MasterGain"/>.</summary>
    public float OrganGain { get; set; } = 1f;

    /// <summary>
    /// GrandOrgue's "randomize speaking": every note starts up to this many cents off, either way,
    /// like real pipes that never speak twice the same. GrandOrgue uses 1 cent; 0 = off.
    /// </summary>
    public float RandomDetuneCents { get; set; } = 1f;

    /// <summary>
    /// The wind's pitch on a lane for each windchest instead of on every voice (native windlane.rs): the pipes that
    /// sound at the pitch of their samples copy them while the wind moves, as they do with the wind held. Their random
    /// detune takes the nearest of five steps. Notes on a lane sound 0.7 ms later.
    /// </summary>
    public bool WindLanes
    {
        get => _windLanes;
        set { _windLanes = value; _native?.WindLanes(value); }
    }
    private bool _windLanes;

    /// <summary>
    /// Tilt of the whole organ in dB: positive lifts the highs above ~1.5 kHz and dips the lows
    /// below ~500 Hz by the same amount (GrandOrgue's tone balance, one-pole shelves); 0 = flat.
    /// </summary>
    public float BrightnessDb { get; set; }

    // Level of each noise kind (index = GoNoiseKind; 0 = real pipes, always 1): 0 when switched off
    private readonly float[] _noiseGain = [1f, 1f, 1f, 1f];

    /// <summary>
    /// Switches a kind of noise of the set on or off and sets its level, like Hauptwerk's noise
    /// controls. Applied at the next block to what is sounding too (the blower keeps running silent).
    /// </summary>
    public void SetNoise(Ripieno.Core.Models.Go.GoNoiseKind kind, bool on, double db)
    {
        int k = (int)kind;
        if (k <= 0 || k >= _noiseGain.Length) return;
        float gain = on ? (float)Math.Pow(10, db / 20) : 0f;
        // A blower switched on comes up to speed again (SoundEngine.Blower.cs)
        if (kind == Ripieno.Core.Models.Go.GoNoiseKind.Blower && gain > 0f && Volatile.Read(ref _noiseGain[k]) == 0f) _blowerRestart = true;
        // The preview of Ripieno's blower plays at the organ's level even with the blower switched off
        if (kind == Ripieno.Core.Models.Go.GoNoiseKind.Blower) _blowerLevel = (float)Math.Pow(10, db / 20);
        Volatile.Write(ref _noiseGain[k], gain);
    }

    public float NoiseGain(Ripieno.Core.Models.Go.GoNoiseKind kind) => _noiseGain[(int)kind];

    // Level of each microphone of a multi-microphone set (index = PipeSound.Microphone), 1 = as converted
    private readonly float[] _microphoneGain = Enumerable.Repeat(1f, MaxMicrophones).ToArray();
    private const int MaxMicrophones = 16;

    /// <summary>
    /// Level of one microphone (index in <see cref="OrganSound.Microphones"/>) in dB, like Hauptwerk's per-perspective
    /// faders; applied at the next block to what is sounding too.
    /// </summary>
    public void SetMicrophoneLevel(int microphone, double db)
    {
        if ((uint)microphone >= MaxMicrophones) return;
        Volatile.Write(ref _microphoneGain[microphone], (float)Math.Pow(10, db / 20));
    }

    public float MicrophoneGain(int microphone) => (uint)microphone < MaxMicrophones ? _microphoneGain[microphone] : 1f;

    private readonly ReverbStage _reverb = new();

    /// <summary>
    /// Convolution reverb on the mix (a synthetic room or an IR file, see <see cref="ReverbSettings"/>).
    /// The convolver is built on the thread pool and crossfaded in by the audio thread; null or
    /// disabled fades it out. <see cref="ReverbBuilding"/> tells when the change has landed.
    /// </summary>
    public void SetReverb(ReverbSettings? settings)
    {
        _reverb.SampleRateHint = SampleRate;
        bool background = !ReverbTailOnAudioThread;
        _reverb.Set(() => ConvolutionReverb.Build(settings, SampleRate, background));
    }

    /// <summary>Tests: any response as the reverb (hand-made ones), handed over like a built one.</summary>
    internal void SetReverb(Func<ConvolutionReverb?> build)
    {
        _reverb.SampleRateHint = SampleRate;
        _reverb.Set(build);
    }

    /// <summary>Tests: the reverb's long tail is convolved inside the block instead of on its own thread (deterministic under load).</summary>
    internal bool ReverbTailOnAudioThread { get; set; }

    public bool ReverbBuilding => _reverb.Building;

    /// <summary>
    /// A/B against the original: true plays the set as recorded, without what the sound
    /// enrichment adds (reverb, simulated stereo, release extension, loop smoothing). Fades in 20-50 ms; the limiter stays on.
    /// </summary>
    public bool EnrichmentBypassed
    {
        get => _reverb.Bypass;
        set => _reverb.Bypass = value;
    }

    /// <summary>
    /// Simulated stereo for mono samples, 0 (off) .. 1 (pipes spread over the whole width); see
    /// <see cref="SimulatedStereo"/>. Glides over 50 ms; off while <see cref="EnrichmentBypassed"/>.
    /// </summary>
    public float SimulatedStereoWidth { get; set; }

    /// <summary>
    /// Releases cut short by the set go on past their end (<see cref="ReleaseExtension"/>); applies
    /// to the releases started from now on, not while <see cref="EnrichmentBypassed"/>.
    /// </summary>
    public bool ExtendReleases { get; set; }

    /// <summary>
    /// Closing a swell box darkens its division as well as softening it (<see cref="SwellBox"/>); on by default, off while
    /// <see cref="EnrichmentBypassed"/> (the set as GrandOrgue plays it: softer only).
    /// </summary>
    public bool SwellBoxDarkens { get; set; } = true;

    /// <summary>How far the swell box of a windchest is closed: 0 = open, 1 = shut (its real expression pedals only).</summary>
    public void SetWindchestClosed(int windchest, float closed)
    {
        var all = Volatile.Read(ref _windchestClosed);
        if ((uint)windchest < (uint)all.Length) all[windchest] = Math.Clamp(closed, 0f, 1f);
    }

    /// <summary>Loops that click fade into their start (<see cref="LoopSmoothing"/>); off while <see cref="EnrichmentBypassed"/>.</summary>
    public bool SmoothLoops { get; set; }

    /// <summary>Why the last <see cref="SetReverb"/> failed (IR file unreadable), null when it did not.</summary>
    public string? ReverbError => _reverb.LastError;

    private float _blockMaster;                // per-block constants handed to the native engine with every voice

    /// <summary>Tests: the last block was mixed with the 32-tap filter.</summary>
    internal bool FineFilterNow => _governed.Polyphase == 2;

    /// <summary>The last block was mixed with the finest filter (64 taps, rows blended).</summary>
    public bool FinestFilterNow => _governed.Polyphase == 3;

    /// <summary>
    /// Threads the native engine mixes the voices on, the card's thread included: 0 = every core but one (at most 8),
    /// 1 = the card's thread alone. Few voices always stay on the card's thread.
    /// </summary>
    public int MixThreads { get; set; }

    /// <summary>Threads that mixed the last block.</summary>
    public int MixThreadsUsed => _nativeThreadsUsed;

    /// <summary>Stops the native engine and frees what it held; Render afterwards gives silence.</summary>
    public void Dispose()
    {
        DisposeNative();
        // The convolvers' tail threads too: an engine replaced at every audio restart would leave one each behind
        _reverb.Dispose();
        _microphones.Dispose();
    }

    /// <summary>
    /// The wind model: under a big chord the windchest's pressure sags a little and the pipes get
    /// slightly softer and flatter, then it recovers. The model is the engine's (wind.rs): here its settings.
    /// </summary>
    public WindSettings Wind { get; } = new();

    /// <summary>
    /// Overall tuning of the organ in cents (diapason): -100 = a semitone lower. Applied to new
    /// notes and, at the next block, to the notes already sounding, so held chords stay in tune.
    /// </summary>
    public float PitchCents { get; set; }
    private float _appliedPitchCents;   // what the last plan said: the engine retunes what is sounding by it

    private float[] _temperament = [];

    /// <summary>
    /// GrandOrgue's temperament: cents added to each new note by its MIDI key % 12 (C first), on
    /// pipes that accept retuning. Empty = "original temperament", the sample set's own tuning.
    /// Like GrandOrgue, notes already sounding keep their pitch.
    /// </summary>
    public void SetTemperament(float[] centsByNote) =>
        Volatile.Write(ref _temperament, centsByNote.Length == 12 ? centsByNote.ToArray() : []);

    /// <summary>The temperament as the list gives it: its cents, and whether each pipe sounds as recorded (<see cref="RecordedPitch"/>).</summary>
    public void SetTemperament(Temperament temperament)
    {
        SetTemperament(temperament.Cents);
        _asRecorded = temperament.AsRecorded;
    }

    /// <summary>
    /// The metronome is not mixed by <see cref="Render"/>: whoever feeds the card adds
    /// <c>Metronome.Render</c> after it, before or after the recorder tap depending on
    /// <see cref="Sound.Metronome.IncludeInRecording"/>.
    /// </summary>
    public Metronome Metronome { get; } = new();

    public int ActiveVoices => Volatile.Read(ref _activeVoices);

    /// <summary>The frames rendered since the engine was made, at its own rate: what was played, not the time gone by.</summary>
    public long FramesPlayed => Volatile.Read(ref _frame);

    /// <summary>
    /// The voices of real pipes, without the noises: 0 = nobody is playing. Not <see cref="ActiveVoices"/>, which never
    /// comes to 0 on an organ whose blower is heard as long as it is on (27 Dec 2026, Azzio).
    /// </summary>
    public int NotesSounding => Volatile.Read(ref _notesSounding);

    /// <summary>Share of the buffer time spent mixing, 0..1 (above 1 the audio drops out).</summary>
    public double Load => Volatile.Read(ref _load);

    /// <summary>Peak of the last block (before the limiter), for a level meter.</summary>
    public float Peak { get; private set; }

    /// <summary>The highest <see cref="Peak"/> and the lowest gain of the limiter (1 = never at work) since <see cref="ForgetPeaks"/>, for the trials.</summary>
    public float MostPeak { get; private set; }
    public float LeastLimiterGain { get; private set; } = 1f;
    public void ForgetPeaks() => (MostPeak, LeastLimiterGain) = (0, 1);

    /// <summary>
    /// Installs a loaded organ. The engine swaps it in at the start of its next block and silences what was playing,
    /// so this is safe to call while audio runs. What the engine needs of the organ to start its notes is copied
    /// here, on the caller's thread (<see cref="NativeOrgan"/>).
    /// </summary>
    public void SetOrgan(OrganSound organ)
    {
        PrepareForPlaying();
        _windHold.Reset();   // another organ starts with its wind whole
        if (_nativeDisposed || _native is not { } native) return;
        var table = new NativeOrgan(organ);
        bool taken;
        lock (_pendingOrgans)
        {
            // In the order of the keys: the engine installs them one after the other, and so does this side
            taken = native.Key(NativeEngine.Install, 0, table.Handle);
            if (taken)
            {
                _pendingOrgans.Enqueue(table);
                _lastTable = table;
            }
        }
        if (!taken) table.Dispose();   // the queue of the keys is full: the engine is not running
    }

    /// <summary>Lets go of the organ playing (before another is loaded, so its samples free the memory the next one needs).</summary>
    public void ClearOrgan() => SetOrgan(OrganSound.Empty);

    /// <summary>An organ handed over that the engine has not installed yet.</summary>
    public bool OrganPending { get { lock (_pendingOrgans) return _pendingOrgans.Count > 0; } }

    // The keys go straight into the native engine, which starts and lets go the notes at its next block: nothing
    // of .NET stands between a key and its sound (10 Dec 2026)
    public void PipeOn(int pipe) => _native?.Key(NativeEngine.PipeOn, pipe);
    public void PipeOff(int pipe) => _native?.Key(NativeEngine.PipeOff, pipe);

    public void AllNotesOff()
    {
        _native?.Key(NativeEngine.AllOff, 0);
        _blowerOn = false;   // Ripieno's blower went with the rest: started again at the next block
    }

    /// <summary>A key like the others: a note pressed after a tremulant is drawn already plays with it (wind.rs).</summary>
    public void SetTremulant(int tremulant, bool on) => _native?.Key(NativeEngine.Tremulant, tremulant, on ? 1 : 0);

    /// <summary>Static gain of a windchest (product of its enclosures), 0..1.</summary>
    public void SetWindchestGain(int windchest, float gain)
    {
        var gains = Volatile.Read(ref _windchestGain);
        if ((uint)windchest < (uint)gains.Length) gains[windchest] = gain;
    }

    /// <summary>Mixes the next block into <paramref name="stereo"/> (interleaved L/R, overwritten).</summary>
    public void Render(Span<float> stereo)
    {
        // What can wait (the decoders of the samples read on demand) works between one block and the next
        AudioGap.Enter();
        try { RenderBlock(stereo); }
        finally { AudioGap.Exit(); }
    }

    private void RenderBlock(Span<float> stereo)
    {
        long started = Stopwatch.GetTimestamp();
        // The card asks the native engine itself (Detach): nothing is rendered from here
        if (_control != null)
        {
            stereo.Clear();
            return;
        }
        // The whole block outside .NET (SoundEngine.Native.cs); after Dispose there is nothing left to render
        if (NativeForBlock() is { } native) RenderNative(native, stereo, started);
        else stereo.Clear();
    }

    /// <summary>
    /// What a block needs decided before its plan is handed to the native engine: the blower, the constants every
    /// voice reads, the glide of the simulated stereo.
    /// </summary>
    private void PrepareBlock(OrganSound organ, int frames)
    {
        _appliedPitchCents = PitchCents;
        UpdateBlower(organ);
        _shadeCoefficient = SwellBox.Coefficient(SampleRate);
        _blockMaster = MasterGain * OrganGain;
        _blockVoicingGain = Volatile.Read(ref _voicingGain);
        float width = EnrichmentBypassed ? 0f : Math.Clamp(SimulatedStereoWidth, 0f, 1f);
        float glide = frames / (0.05f * SampleRate);
        _blockWidth = width > _blockWidth ? Math.Min(width, _blockWidth + glide) : Math.Max(width, _blockWidth - glide);
        UpdateSeats(organ);
        _blockSmoothLoops = SmoothLoops && !EnrichmentBypassed;
    }

    /// <summary>The engine has installed the next organ handed over: this side follows. False when none was handed over.</summary>
    private bool InstallNext()
    {
        NativeOrgan? table;
        lock (_pendingOrgans) _pendingOrgans.TryDequeue(out table);
        if (table == null) return false;
        var organ = table.Organ;
        LetTailsGo();
        var gains = new float[organ.WindchestCount];
        Array.Fill(gains, 1f);
        Volatile.Write(ref _windchestClosed, new float[organ.WindchestCount]);
        // The organ before is no longer played by the engine: what was kept for it goes
        WaitForUpdate();
        InstallSynthPools(organ, table);
        _table?.Dispose();
        _table = table;
        TakeTables();   // those handed over for this organ before it was installed here
        _epoch++;
        _blowerOn = false;
        _blowerRiseStart = _frame;   // the organ's blower starts with it: from the bottom of its spin-up
        Volatile.Write(ref _windchestGain, gains);
        _organ = organ;
        return true;
    }

    /// <summary>What reaches this side as an event: the tables of the synthetic pipes.</summary>
    private void ProcessEvents()
    {
        while (_events.TryDequeue(out var e))
        {
            switch (e.Type)
            {
                case EngineEventType.Retable:
                    TakeTables();
                    break;
            }
        }
    }

    /// <summary>
    /// What is set for every windchest, into the plan: the gain of its enclosures and how far its swell box darkens.
    /// Where the windchest is block by block (its wind, its tremulants) is the engine's (wind.rs).
    /// </summary>
    private int FillChests(Span<NativeChestSet> chests)
    {
        var gains = Volatile.Read(ref _windchestGain);
        var closed = Volatile.Read(ref _windchestClosed);
        bool darken = SwellBoxDarkens && !EnrichmentBypassed;
        int count = Math.Min(chests.Length, gains.Length);
        for (int w = 0; w < count; w++)
            chests[w] = new NativeChestSet { Gain = gains[w], Shade = darken && w < closed.Length ? closed[w] * SwellBox.ClosedMix : 0f };
        return count;
    }
}
