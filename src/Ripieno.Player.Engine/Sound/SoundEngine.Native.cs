using System.Diagnostics;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The engine with its blocks rendered outside .NET (native\ripieno-audio, engine.rs). The keys go straight there and
/// the notes start there (keys.rs), are governed there (governor.rs) and move there onto the rest of a sample read on
/// demand (demand.rs), with the wind and the tremulants of every block (wind.rs); what is decided here - the levels
/// and the settings, the decoded tails: the *control side* - is handed over
/// as a plan before every block (<see cref="PrepareNative"/>); what the engine
/// did comes back after it (<see cref="AfterNative"/>). The voices live there and nowhere else (10 Dec 2026: until then
/// this side kept a mirror of each): only those on a compressed tail are followed here (SoundEngine.Back.cs).
/// </summary>
public sealed partial class SoundEngine
{
    /// <summary>How the frames of the voices were made since the last call, for the checks (<see cref="NativeAudio.LaneCounts"/>).</summary>
    public static long[]? LaneCounts(bool on) => NativeAudio.LaneCounts(on);

    private NativeEngine? _native;
    private bool _nativeDisposed;
    private readonly LaterReleases _later = new();
    private ulong _nativeBlock;
    private uint _nativeNonFinite;
    private int _nativeThreadsUsed = 1;

    /// <summary>
    /// The one engine (21 Nov 2026, the C# mixing removed): ripieno_audio.dll renders every block, outside .NET, so no
    /// garbage collection can stop it. Without the DLL Ripieno cannot sound: the engine is not made at all.
    /// </summary>
    public static void RequireNative() => NativeAudio.EnsureReady();

    /// <summary>The native engine; null once disposed (silence).</summary>
    // The consoles whose pipes come straight into the engine's keys (console.rs): let go before the engine is freed
    private readonly List<Model.NativeConsole> _consoles = new();

    /// <summary>The pipes of <paramref name="console"/> come straight here from now on; false when the engine is closed.</summary>
    internal bool Play(Model.NativeConsole console)
    {
        lock (_consoles)
        {
            if (_nativeDisposed || _native is not { } native) return false;
            console.Attach(native.Handle);
            if (!_consoles.Contains(console)) _consoles.Add(console);
            return true;
        }
    }

    internal void Leave(Model.NativeConsole console)
    {
        lock (_consoles)
        {
            if (_native is { } native) console.Detach(native.Handle);
            _consoles.Remove(console);
        }
    }

    private NativeEngine? NativeForBlock() => _nativeDisposed ? null : _native;

    /// <summary>A block rendered there, asked from here (tests, RipienoCheck, cards whose thread is .NET's).</summary>
    private void RenderNative(NativeEngine native, Span<float> stereo, long started)
    {
        int frames = stereo.Length / 2;
        BeforeBlock(native, frames, started);
        native.Block(stereo, frames);
        AfterNative(native, started);
        Loading.DemandSamples.ServeOffline();
    }

    /// <summary>
    /// Before a block asked from here: its plan. The keys are taken by the block itself, as when the card asks the
    /// blocks, so what is tested from here is what the card plays. Only an organ just handed over is installed
    /// first (with the keys pushed for it), so its first block already has a plan made for it.
    /// </summary>
    private void BeforeBlock(NativeEngine native, int frames, long started)
    {
        InstallPending(native, frames);
        PrepareNative(native, frames, started, frames);
    }

    /// <summary>
    /// An organ handed over is installed now, with the keys pushed for it, instead of by the next block. Only where
    /// the blocks are asked from, never while one is rendered.
    /// </summary>
    private void InstallPending(NativeEngine native, int frames)
    {
        if (!OrganPending) return;
        _later.Seq = native.NextSeq;
        NativeKeySettings keys = default;
        FillKeys(ref keys, frames);
        native.TakeKeys(keys, frames);
        AfterNative(native, 0);
    }

    private readonly PinnedArray _pinCents = new(), _pinGain = new(), _pinSeatPlace = new(), _pinSeatLeft = new(), _pinSeatRight = new(), _pinFeed = new();

    /// <summary>What the keys need of the settings, as they are now (keys.rs, KeySettings).</summary>
    private unsafe void FillKeys(ref NativeKeySettings keys, int frames)
    {
        var cents = TuningCents();
        keys.VoicingCents = (float*)_pinCents.Of(cents, _later);
        keys.VoicingCentsLen = cents.Length;
        keys.Rate = SampleRate;
        keys.ReleaseAlignment = ReleaseAlignment ? 1 : 0;
        keys.ReleaseTailMs = ReleaseTailMs;
        keys.ExtendReleases = ExtendReleases && !EnrichmentBypassed ? 1 : 0;
        var temperament = Volatile.Read(ref _temperament);
        keys.TemperamentOn = temperament.Length == 12 ? 1 : 0;
        for (int i = 0; i < 12; i++) keys.Temperament[i] = temperament.Length == 12 ? temperament[i] : 0f;
        keys.StartMaster = MasterGain;
        keys.RandomDetuneCents = RandomDetuneNow;
        keys.ExtensionSegmentSeconds = (float)ReleaseExtension.SegmentSeconds;
        for (int m = 0; m < MaxMicrophones; m++) keys.MicGain[m] = Volatile.Read(ref _microphoneGain[m]);
    }

    private Task? _updating;

    /// <summary>
    /// Something was measured on the organ after the engine took its copy (the analysis in the background): the engine
    /// takes it again. Off this thread when the card is playing by itself.
    /// </summary>
    private void TakeRemeasured(OrganSound organ)
    {
        if (_table is not { } table || table.Revision == organ.Revision || _updating is { IsCompleted: false }) return;
        if (_control == null) table.Update();
        else _updating = Task.Run(table.Update);
    }

    private void WaitForUpdate()
    {
        try { _updating?.Wait(); } catch (AggregateException) { }
        _updating = null;
    }

    /// <summary>
    /// The plan of the next block: what is set for every windchest, the settings of the wind,
    /// what the engine works the gains of the voices out from, and the decoded tails of the voices that play one.
    /// </summary>
    /// <param name="advance">
    /// The time the blower and the glides move on by, in frames; 0 = a plan made again between two
    /// blocks: nothing moves on, only what was asked meanwhile is added.
    /// </param>
    private unsafe void PrepareNative(NativeEngine native, int frames, long started, int advance)
    {
        _later.Seq = native.NextSeq;
        long t0 = Stopwatch.GetTimestamp();
        ProcessEvents();
        long t1 = Stopwatch.GetTimestamp();
        _spentEvents += t1 - t0;
        _worstEvents = Math.Max(_worstEvents, t1 - t0);

        native.BeginPlan();
        ref var header = ref native.Header;
        var organ = _organ;
        if (organ != null)
        {
            TakeRemeasured(organ);
            if (advance > 0 || !ReferenceEquals(organ, _preparedOrgan))
            {
                PrepareBlock(organ, Math.Max(frames, advance));
                _preparedOrgan = organ;
            }
            var feed = Volatile.Read(ref _microphoneFeed);
            _blockFeed = feed != null && ReferenceEquals(feed.Organ, organ) ? feed.Pipes : null;
            RouteBlock(organ, _blockFeed != null ? feed : null);
            long t2 = Stopwatch.GetTimestamp();
            _spentDecide += t2 - t1;
            _worstDecide = Math.Max(_worstDecide, t2 - t1);
            t1 = t2;

            header.Chests = FillChests(native.Chests);
            var wind = Wind;
            header.WindOn = wind.Enabled ? 1 | (WindPitchHeld ? NativeEngine.WindStill : 0) : 0;
            header.WindDepth = wind.Depth;
            header.WindCapacity = wind.Capacity;
            PlanTails(native);

            // What the engine works out the gains, the place and the lane of every voice from (engine.rs, targets)
            header.Master = _blockMaster;
            header.Width = _blockWidth;
            header.ShadeCoefficient = _shadeCoefficient;
            header.Polyphase = !Polyphase ? 0 : !FineFilter ? 1 : (FinestFilter || Quality == QualityMode.Maximum) && NativeAudio.Finest ? 3 : 2;
            header.SmoothLoops = _blockSmoothLoops ? 1 : 0;
            header.VoicingGain = (float*)_pinGain.Of(_blockVoicingGain, _later);
            header.VoicingGainLen = _blockVoicingGain.Length;
            if (_blockSeats is { } seats && Volatile.Read(ref _places) is var places && places != 0)
            {
                header.Places = places;
                header.SeatsPlace = (byte*)_pinSeatPlace.Of(seats.Place, _later);
                header.SeatsLeft = (float*)_pinSeatLeft.Of(seats.Left, _later);
                header.SeatsRight = (float*)_pinSeatRight.Of(seats.Right, _later);
                header.SeatsLen = seats.Place.Length;
            }
            if (_blockFeed is { } fed)
            {
                header.Feed = (byte*)_pinFeed.Of(fed, _later);
                header.FeedLen = fed.Length;
            }
            NoiseLevels(ref header);
        }
        long t3 = Stopwatch.GetTimestamp();
        _spentVoices += t3 - t1;
        _worstVoices = Math.Max(_worstVoices, t3 - t1);
        _plans++;
        _eventsTicks = Stopwatch.GetTimestamp() - started;
        native.Route(organ != null ? Surround : SurroundRouting.Stereo);
        header.PlacesBypass = EnrichmentBypassed ? 1 : 0;
        header.Threads = MixThreads;
        header.TiltDb = BrightnessDb;
        header.PitchCents = PitchCents;
        header.Quality = Quality switch { QualityMode.Exact => 0, QualityMode.Performance => 2, _ => 1 };
        if (TestLoad is { } testLoad)
        {
            header.TestLoadOn = 1;
            header.TestLoad = testLoad;
        }
        header.Reverb = _reverb.NativeSet();
        header.Mics = _microphones.NativeSet();
        FillKeys(ref header.Keys, frames);
        header.AbruptFloor = AbruptEndFloor;
        header.AbruptRatio = AbruptEndRatio;
        header.Epoch = _epoch;
        native.Commit();
    }

    private ulong _nativeStamp;
    private uint _nativeCuts, _nativeDropped;

    /// <summary>
    /// What the engine did since the last look: the organ it installed, what it has to tell of its voices
    /// (<see cref="TakeBack"/>); and, when a block was rendered, the levels and how long it took.
    /// </summary>
    /// <param name="started">When the block was asked for here (0 = it was not: its own time counts).</param>
    /// <returns>How many blocks were rendered since the last call.</returns>
    private int AfterNative(NativeEngine native, long started)
    {
        long t0 = Stopwatch.GetTimestamp();
        if (!native.Read()) return 0;
        ref readonly var p = ref native.Published;
        if (p.Stamp == _nativeStamp) return 0;
        _nativeStamp = p.Stamp;
        _spentRead += Stopwatch.GetTimestamp() - t0;
        // Another organ plays there: this side follows before it looks at the voices
        while (_epoch != p.Epoch)
        {
            if (InstallNext()) continue;
            _epoch = p.Epoch;
        }
        Volatile.Write(ref _frame, (long)p.FramesTotal);

        Volatile.Write(ref _activeVoices, p.Active);
        Volatile.Write(ref _notesSounding, Math.Max(0, p.Active - p.Noises));
        TakeBack(native, p);
        if (p.Cuts != _nativeCuts)
        {
            _nativeCuts = p.Cuts;
            if (p.CutLevel > AbruptEndFloor && p.CutLevel != float.MaxValue) Report(SoundIssueKind.VoiceCut, p.CutPipe, Db(p.CutLevel));
        }
        if (p.Dropped != _nativeDropped)
        {
            _nativeDropped = p.Dropped;
            Report(SoundIssueKind.NoteDropped, p.DroppedPipe, 0);
        }

        // What was let go before the plan the engine last took is no longer read there
        _later.Free(p.AppliedPlan);
        DrainOldPools(native);
        for (nint gone = native.TakeRetired(); gone != 0; gone = native.TakeRetired())
            if (!_reverb.NativeRetired(gone)) _microphones.NativeRetired(gone);

        if (p.Block == _nativeBlock) return 0;   // keys taken between two blocks: nothing was rendered
        int blocks = (int)Math.Min(int.MaxValue, p.Block - _nativeBlock);
        int gcBefore = GcCount();
        _nativeBlock = p.Block;
        _nativeThreadsUsed = Math.Max(1, p.ThreadsUsed);
        Volatile.Write(ref _nativeLate, p.LateBlocks);
        Volatile.Write(ref _nativeWorstNanos, (long)p.WorstNanos);
        _governed = new GovernorState(p.Level, p.SmoothedLoad, p.PeakLoad, p.LoadPerVoice, p.BaseLoad, (long)p.GovernedLate, (long)p.Stalls,
            (long)p.Stolen, (long)p.Predictions, p.VoiceLimit, p.Stall != 0, p.Polyphase);
        Peak = p.Peak;
        if (p.NonFinite != _nativeNonFinite)
        {
            _nativeNonFinite = p.NonFinite;
            Report(SoundIssueKind.NonFinite, -1, 0);
        }
        MostPeak = Math.Max(MostPeak, p.Peak);
        LeastLimiterGain = Math.Min(LeastLimiterGain, p.LimiterGain * p.LimiterTrim);
        CheckLimiter(p.LimiterGain * p.LimiterTrim);
        _reverb.NativeActive = p.ReverbActive != 0;
        _microphones.NativeActive = p.MicsActive != 0;

        double seconds = started != 0 ? Stopwatch.GetElapsedTime(started).TotalSeconds : p.BlockNanos * 1e-9;
        _mixTicks = (long)(p.BlockNanos * 1e-9 * Stopwatch.Frequency);
        double load = seconds / ((double)Math.Max(1, p.Frames) / SampleRate);
        Volatile.Write(ref _load, load);
        AfterBlock(load, Math.Max(1, p.Frames), gcBefore);
        long t9 = Stopwatch.GetTimestamp();
        _spentAfter += t9 - t0;
        _worstAfter = Math.Max(_worstAfter, t9 - t0);
        return blocks;
    }

    private long _spentEvents, _spentDecide, _spentVoices, _spentRead, _spentAfter, _plans;
    private long _worstEvents, _worstDecide, _worstVoices, _worstAfter;

    /// <summary>
    /// Where the control side of the native engine spends its time, in microseconds a plan: the keys and what they
    /// start, what every block decides (blower, places), the voices handed over, reading what was played, taking it in.
    /// </summary>
    public string NativeControlCost
    {
        get
        {
            double us = 1e6 / Stopwatch.Frequency / Math.Max(1, _plans);
            return FormattableString.Invariant($"tasti {_spentEvents * us:0}, decisioni {_spentDecide * us:0}, voci {_spentVoices * us:0}, lettura {_spentRead * us:0}, ripresa {(_spentAfter - _spentRead) * us:0} us a piano ({_plans} piani); il piu' lungo: tasti {_worstEvents * 1e3 / Stopwatch.Frequency:0.0}, decisioni {_worstDecide * 1e3 / Stopwatch.Frequency:0.0}, voci {_worstVoices * 1e3 / Stopwatch.Frequency:0.0}, lettura e ripresa {_worstAfter * 1e3 / Stopwatch.Frequency:0.0} ms");
        }
    }

    private long _nativeLate, _nativeWorstNanos;

    /// <summary>
    /// Blocks the native engine took longer to render than they last, counted there one by one (also those this side
    /// never looked at, while it was stopped); 0 when the engine has never rendered there.
    /// </summary>
    public long NativeLateBlocks => Volatile.Read(ref _nativeLate);

    /// <summary>The longest the native engine took over a block, in milliseconds.</summary>
    public double NativeWorstBlockMs => Volatile.Read(ref _nativeWorstNanos) / 1e6;

    private long _pausesCovered, _keysAfterPause;
    private int _longestPauseMs;

    /// <summary>
    /// Times the card played more than one buffer before this side looked again (a pause of the program: a garbage
    /// collection, Windows): with the engine in .NET each would have been a late block. Since the engine started.
    /// </summary>
    public long PausesCovered => Interlocked.Read(ref _pausesCovered);

    /// <summary>The longest of those pauses, in milliseconds.</summary>
    public int LongestPauseMs => Volatile.Read(ref _longestPauseMs);

    /// <summary>Keys and stops that were waiting at the end of such a pause: they sounded that much later.</summary>
    public long KeysAfterPause => Interlocked.Read(ref _keysAfterPause);

    /// <summary>Tests: called by the control thread after it has read what was played and before it plans (blocks played in between = a plan that lands late).</summary>
    internal Action? ControlBeforePlan { get; set; }

    // The organ PrepareBlock last ran for: a plan made between two blocks runs it all the same for a new organ
    private OrganSound? _preparedOrgan;
    private Thread? _control;
    private volatile bool _controlStop;
    private WakeSignal? _controlWake;
    private int _cardFrames;

    /// <summary>The blocks are asked of the native engine by the card itself (<see cref="Detach"/>): <see cref="Render"/> gives silence.</summary>
    public bool Detached => _control != null;

    /// <summary>
    /// The sound the card holds beyond the block it asks for, in frames (a phone's deep buffer: 140 ms); 0 = none known, as
    /// with the small buffer of a PC. With it the governor counts a block slower than its length as late only once the
    /// blocks together have eaten a quarter of that reserve (governor.rs, <c>set_reserve</c>): 27 Dec 2026, the phone lowered
    /// the quality for blocks of 22 ms on 20 that left no gap. Whoever opens the card tells it.
    /// </summary>
    public int CardReserveFrames
    {
        get => _cardReserveFrames;
        set { _cardReserveFrames = Math.Max(0, value); _native?.Reserve(_cardReserveFrames); }
    }

    private int _cardReserveFrames;

    /// <summary>Frames the native engine has rendered: the clock of <see cref="KeysDue"/>, which moves only while the card asks for sound.</summary>
    public long FramesRendered => _native?.Clock ?? 0;

    /// <summary>
    /// The keys pressed and released from now on are heard at that frame of <see cref="FramesRendered"/>, whatever the size of
    /// the card's blocks; 0 = at the next block, as a hand wants. For a piece sent a little ahead (<see cref="AheadSender"/>).
    /// </summary>
    /// <param name="obey">False = the time is only written down, to measure (<see cref="KeyTimes"/>).</param>
    public void KeysDue(long frame, bool obey = true) => _native?.KeysDue(frame, obey);

    /// <summary>The last keys that had a time: the frame each was due at and the one it was taken at.</summary>
    public (int Pipe, bool On, long Due, long Taken)[] KeyTimes() => _native?.KeyTimes() ?? [];

    /// <summary>Tests: called by the control thread at every turn, before it looks at what was played (a stall put there).</summary>
    internal Action? ControlTurn { get; set; }

    /// <summary>Turns of the control thread since <see cref="Detach"/>.</summary>
    internal long ControlTurns => Volatile.Read(ref _controlTurns);
    private long _controlTurns;

    /// <summary>
    /// Hands the rendering to the sound card's own thread: the card calls the native engine (the callback of the
    /// <see cref="NativeCard"/> returned) without ever entering .NET, so a garbage collection cannot make a buffer
    /// late, and a key pressed starts its note at the next block whatever .NET is doing. What is decided here stays
    /// on a thread of its own that wakes at the end of every block: it reads what was played and hands over the plan
    /// of the next block. When that thread is stopped for a while (a collection) the engine goes on with the plan it
    /// has: the notes sound, the wind and the tremulants move, only what this side adds (a decoded tail) waits.
    /// Null when ripieno_audio.dll is not beside the program: the card must then call <see cref="Render"/>.
    /// Dispose the card object (after closing the card's stream) to come back.
    /// </summary>
    /// <param name="frames">The card's buffer, in frames (what the first plan is made for; then the blocks tell).</param>
    /// <param name="channels">The channels the card's stream is opened with (<see cref="SurroundRouting.ChannelsFor"/>).</param>
    /// <param name="cardRate">The rate the card plays at when it is not the engine's (<see cref="EngineRates"/>); 0 = the engine's.</param>
    public NativeCard? Detach(int frames, int channels = 2, int cardRate = 0)
    {
        if (_control != null) throw new InvalidOperationException("the engine is already detached");
        if (_nativeDisposed || _native == null) return null;
        // The card's buffer in the engine's own frames
        if (cardRate > 0 && cardRate != SampleRate) frames = (int)Math.Round((long)frames * SampleRate / (double)cardRate);
        _cardFrames = Math.Max(1, frames);
        InstallPending(_native, _cardFrames);   // the card is not playing yet: its first block has the organ's plan
        _controlStop = false;
        _controlWake = new WakeSignal(manualReset: false, initiallySet: true);
        var card = new NativeCard(this, _native.Handle, ringFrames: Math.Max(SampleRate * 2, 4 * _cardFrames)) { Channels = channels };
        if (cardRate > 0)
        {
            try { card.CardRate = cardRate; }
            catch
            {
                card.Dispose();   // nothing was started yet
                _controlWake.Dispose();
                _controlWake = null;
                throw;
            }
        }
        _native.SetSignal(_controlWake.Handle);
        _native.TellGap(true);
        _events.Wake = _controlWake;
        _control = new Thread(ControlLoop) { IsBackground = true, Name = "Ripieno control", Priority = ThreadPriority.Highest };
        _control.Start();
        return card;
    }

    /// <summary>Back to blocks asked through <see cref="Render"/>; the card must have stopped calling.</summary>
    internal void Attach()
    {
        var control = _control;
        if (control == null) return;
        _controlStop = true;
        _controlWake!.Set();
        control.Join();
        _events.Wake = null;
        _native?.SetSignal(0);
        _native?.TellGap(false);
        _control = null;
        _controlWake.Dispose();
        _controlWake = null;
    }

    private long _syncAsked, _syncDone;

    /// <summary>
    /// Tests: waits until the control thread has done a whole turn begun after this call - what was played is read,
    /// the events sent are taken and the plan of the next block is handed over.
    /// </summary>
    internal void ControlSync()
    {
        long mine = Interlocked.Increment(ref _syncAsked);
        _controlWake?.Set();
        var spin = new SpinWait();
        while (_control != null && Volatile.Read(ref _syncDone) < mine) spin.SpinOnce();
    }

    /// <summary>Tests: makes the control thread start a turn now.</summary>
    internal void ControlWake() => _controlWake?.Set();

    private void ControlLoop()
    {
        int frames = _cardFrames;
        bool first = true;
        long asked = 0;
        while (true)
        {
            Volatile.Write(ref _syncDone, asked);
            _controlWake!.WaitOne(100);
            if (_controlStop) return;
            asked = Volatile.Read(ref _syncAsked);
            ControlTurn?.Invoke();
            long started = Stopwatch.GetTimestamp();
            if (NativeForBlock() is not { } native) return;   // the DLL went away: nothing to do here
            long before = _frame;
            int blocks = AfterNative(native, 0);
            Loading.DemandSamples.ServeOffline();   // (in real time the decoders look by themselves: decoders.rs)
            if (blocks > 0) frames = Math.Max(1, native.Published.Frames);
            if (blocks > 1)
            {
                // The card went on by itself while this thread was stopped: what it cost, for whoever asks
                Interlocked.Increment(ref _pausesCovered);
                int ms = (int)((long)(blocks - 1) * frames * 1000 / SampleRate);
                if (ms > _longestPauseMs) _longestPauseMs = ms;
                Interlocked.Add(ref _keysAfterPause, _events.Count + native.KeysWaiting);
            }
            // After a stall the blower and the glides catch up with the blocks played meanwhile (not for ever)
            // (the frames really played: a block cut where a key of a piece is due comes in pieces of several sizes)
            int advance = first ? frames : (int)Math.Clamp(_frame - before, 0, SampleRate / 4);
            ControlBeforePlan?.Invoke();
            PrepareNative(native, frames, started, advance);
            first = false;
            Interlocked.Increment(ref _controlTurns);
        }
    }

    /// <summary>The native engine stops and what was kept for it goes.</summary>
    private void DisposeNative()
    {
        Attach();
        _nativeDisposed = true;   // a Render after this gives silence, a key goes nowhere
        var native = Interlocked.Exchange(ref _native, null);
        lock (_consoles)
        {
            if (native != null) foreach (var c in _consoles) c.Detach(native.Handle);
            _consoles.Clear();
        }
        native?.Dispose();
        WaitForUpdate();
        LetTailsGo();
        CloseSynthPools();
        FreePlaces();
        foreach (var pin in new[] { _pinCents, _pinGain, _pinSeatPlace, _pinSeatLeft, _pinSeatRight, _pinFeed }) pin.Of(null, _later);
        // The engine is gone: what waited for a block to let it go is freed now, and the organs with what they pinned
        // (or the arrays of every sample stayed pinned, so in memory, until Ripieno closed)
        _later.FreeAll();
        _table?.Dispose();
        _table = null;
        lock (_pendingOrgans)
        {
            _lastTable = null;
            while (_pendingOrgans.TryDequeue(out var pending)) pending.Dispose();
        }
        while (_pendingTables.TryDequeue(out var late)) late.Pool.Close(drain: false);
    }
}

/// <summary>
/// An array of this side that a plan names by its address: pinned for as long as a plan may name it. When another
/// array takes its place the pin of the one before goes among the late releases, freed once a block has taken a plan
/// made after. One thread (the control side).
/// </summary>
internal sealed class PinnedArray
{
    private Array? _array;
    private System.Runtime.InteropServices.GCHandle _pin;

    /// <summary>The address of <paramref name="array"/>'s first item, 0 for none or an empty one.</summary>
    public nint Of(Array? array, LaterReleases later)
    {
        if (array is { Length: 0 }) array = null;
        if (!ReferenceEquals(array, _array))
        {
            if (_pin.IsAllocated) later.Add(_pin, default);
            _pin = array != null ? System.Runtime.InteropServices.GCHandle.Alloc(array, System.Runtime.InteropServices.GCHandleType.Pinned) : default;
            _array = array;
        }
        return array != null ? _pin.AddrOfPinnedObject() : 0;
    }
}
