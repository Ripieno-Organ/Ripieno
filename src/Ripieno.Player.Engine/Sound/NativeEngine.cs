using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>A response for a stage of the native engine: the same fields, in the same order, as <c>StageSet</c> in engine.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeStageSet
{
    public nint Reverb;
    public uint Change;
    public int Rate;
    public float Wet, Dry, Mid, Side;
    public int Bypass;
    public int Pad;
}

/// <summary>
/// Same as <c>ChestSet</c> in wind.rs: what is set for a windchest. Where the windchest is block by block - its wind,
/// its tremulants - is worked out by the engine.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeChestSet
{
    /// <summary>The product of its enclosures, 0..1.</summary>
    public float Gain;
    /// <summary><see cref="SwellBox"/>: share of the low-passed copy.</summary>
    public float Shade;
}

/// <summary>Same as <c>KeySettings</c> in keys.rs: what the keys need of the settings, as they are when the keys are taken.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeKeySettings
{
    public float* VoicingCents;
    public int VoicingCentsLen;
    public int Rate;
    public int ReleaseAlignment;
    public int ReleaseTailMs;
    public int ExtendReleases;
    public int TemperamentOn;
    public float StartMaster;
    public float RandomDetuneCents;
    public float ExtensionSegmentSeconds;
    public float PadF;
    public fixed float MicGain[16];
    public fixed float Temperament[12];
}

/// <summary>Same as <c>PlanHeader</c> in engine.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativePlanHeader
{
    public ulong Seq;
    /// <summary>
    /// A voice that runs off the end of its sample above this level, and above this share of its own loudest, ended
    /// audibly (<see cref="SoundEngine.AbruptEndFloor"/>, <see cref="SoundEngine.AbruptEndRatio"/>).
    /// </summary>
    public float AbruptFloor, AbruptRatio;
    public NativeStageSet Reverb;
    public NativeStageSet Mics;
    /// <summary>The places of the simulated stereo (0 = none).</summary>
    public nint Places;
    public float* VoicingGain;
    public byte* SeatsPlace;
    public float* SeatsLeft;
    public float* SeatsRight;
    public byte* Feed;
    /// <summary>Tests (<see cref="TestLoadOn"/> = 1): the load the governor is told for every block.</summary>
    public double TestLoad;
    public NativeKeySettings Keys;
    public int Count;
    public int Threads;
    /// <summary>Stereo pairs mixed apart when the card has more than two channels (<see cref="SurroundRouting"/>); 0 or 1 = one.</summary>
    public int Buses;
    /// <summary>Bit 0 = the wind model is on (<see cref="WindSettings"/>; the model itself is wind.rs); <see cref="NativeEngine.WindStill"/> = its pitch held still.</summary>
    public int WindOn;
    /// <summary>The bus what the simulated microphones add goes to; 0 = on top of their source.</summary>
    public int WetBus;
    public int PlacesBypass;
    public uint Epoch;
    public int Chests;
    public int VoicingGainLen;
    public int SeatsLen;
    public int FeedLen;
    public int BlowerPipe;
    public int BlowerKind;
    /// <summary>The best interpolation the settings allow (voice.rs: 0 = Hermite, 1 = 16 taps, 2 = 32 taps); the governor there says which a block gets.</summary>
    public int Polyphase;
    public int SmoothLoops;
    /// <summary>governor.rs, MODE_*: 0 = never reduce, 1 = automatic, 2 = the cheap settings from the start.</summary>
    public int Quality;
    public int TestLoadOn;
    public int Pad;
    public float TiltDb;
    public float Master;
    public float BlowerFactor;
    public float Width;
    public float ShadeCoefficient;
    public float PitchCents;
    public float WindDepth;
    public float WindCapacity;
    public fixed float Noise[4];
    public fixed int MicBus[16];
    /// <summary><see cref="SurroundRouting.Matrix"/>.</summary>
    public fixed float Matrix[SurroundRouting.MaxOut * 2 * SurroundRouting.MaxBuses];
}

/// <summary>
/// Same as <c>PlanEntry</c> in engine.rs: a voice this side has something to give to, its decoded tail
/// (<see cref="TailVoice"/>). Every other voice lives and ends there by itself.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativePlanEntry
{
    public const int Feed = 1;

    public short* Data;
    public byte* Low;
    public int Slot;
    public uint Generation;
    public int Orders;
    public int Offset;
    public int ReadEnd;
    public int Pending;
}

/// <summary>Same as <c>Published</c> in engine.rs: what a finished block tells.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativePublished
{
    public ulong Block;
    public ulong FramesTotal;
    public ulong AppliedPlan;
    public ulong BlockNanos;
    /// <summary>Raised every time the voices are published (a block, or keys taken between two).</summary>
    public ulong Stamp;
    public ulong KeysTaken;
    public ulong WorstNanos;
    /// <summary>The governor after the block (governor.rs).</summary>
    public ulong GovernedLate;
    public ulong Stalls;
    public ulong Stolen;
    public ulong Predictions;
    /// <summary>The samples read on demand, since the engine was made: frames a voice wanted and were not there yet, frames a voice was held on its start.</summary>
    public long MissedFrames, HeldFrames;
    public double SmoothedLoad;
    public double PeakLoad;
    public double LoadPerVoice;
    public double BaseLoad;
    public int Slots;
    public int Active;
    public int Frames;
    public int ThreadsUsed;
    public uint NonFinite;
    public int ReverbActive;
    public int MicsActive;
    public int LateTailBlocks;
    public float MixPeak;
    public float Peak;
    public float LimiterGain;
    public float LimiterTrim;
    public uint LateBlocks;
    /// <summary>Organs installed so far.</summary>
    public uint Epoch;
    public uint Cuts;
    public int CutPipe;
    public float CutLevel;
    public uint Dropped;
    public int DroppedPipe;
    public int Level;
    public int VoiceLimit;
    public int Stall;
    /// <summary>The interpolation the block was mixed with.</summary>
    public int Polyphase;
    /// <summary>Releases shortened because the rest of their sample did not come in time, since the engine was made.</summary>
    public uint CutReleases;
    /// <summary>Events, and pipes short of states, that found their list full (back.rs): this side then looks at every voice, at every pipe, once.</summary>
    public uint EventsLost, LowLost;
    /// <summary>Of the <see cref="Active"/> voices, those of a noise (blower, stops, keys).</summary>
    public int Noises;
}

/// <summary>Same as <c>Event</c> in back.rs: something the block tells this side.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeEvent
{
    /// <summary>A release started on a sample whose tail is decoded while it plays (<see cref="TailVoice"/>).</summary>
    public const int TailBorn = 1;
    /// <summary>A voice ran off the end of its sample while still audible; <see cref="Value"/> = its level then over its loudest.</summary>
    public const int AbruptEnd = 2;
    /// <summary>A loop that clicks was started without loop smoothing (once for a pipe).</summary>
    public const int ClickingLoop = 3;

    public int Kind;
    public int Slot;
    public uint Generation;
    public int Pipe;
    public int Section;
    public float Value;
    /// <summary><see cref="NativePublished.Stamp"/> of the publication that first shows the voice (<see cref="TailBorn"/>): the event may be read before it.</summary>
    public ulong Stamp;
}

/// <summary>
/// The engine that renders whole blocks outside .NET (native\ripieno-audio, engine.rs): the voices live there and
/// are started there, from the keys pushed to it (<see cref="Key"/>); here a plan is filled for every block and what
/// the block did is read back. The two never wait for each other.
/// </summary>
internal sealed unsafe class NativeEngine : IDisposable
{
    /// <summary>The kinds of <see cref="Key"/> (keys.rs).</summary>
    public const int PipeOn = 0, PipeOff = 1, AllOff = 2, Install = 3, SetPipe = 4, Tremulant = 5;

    /// <summary>In the plan's WindOn: the wind's pitch held still (WIND_STILL in engine.rs).</summary>
    public const int WindStill = 2;

    private nint _engine;
    private readonly int _capacity;
    private NativePlanHeader* _header;
    private NativePlanEntry* _entries;
    private int _count;
    private ulong _seq;
    private NativeVoice* _states;
    private int* _alive;
    private NativePublished _published;
    // The voices are copied only when somebody asks for one after a Read (11 Dec 2026: every slot after every
    // block was the whole cost of the control side, and with no compressed tail nobody looks at them)
    private bool _statesRead;
    private int _stateSlots;

    public NativeEngine(int maxVoices)
    {
        NativeAudio.EnsureReady();
        const int Sizes = 12;
        int* sizes = stackalloc int[Sizes];
        NativeAudio.ripieno_engine_sizes(sizes);
        ReadOnlySpan<int> mine = [sizeof(NativeVoice), sizeof(NativePlanEntry), sizeof(NativePlanHeader), sizeof(NativePublished), sizeof(NativeChestSet),
            sizeof(NativeTremulantDesc), sizeof(NativePipeDesc), sizeof(NativeAttackDesc), sizeof(NativeReleaseDesc), sizeof(NativeSampleDesc), sizeof(NativeLoopDesc), sizeof(NativeEvent)];
        if (!mine.SequenceEqual(new ReadOnlySpan<int>(sizes, Sizes)))
            throw new InvalidOperationException($"ripieno_audio.dll: layout {string.Join('/', new ReadOnlySpan<int>(sizes, Sizes).ToArray())}, expected {string.Join('/', mine.ToArray())}");
        _capacity = maxVoices;
        _engine = NativeAudio.ripieno_engine_new(maxVoices);
        if (_engine == 0) throw new InvalidOperationException("ripieno_engine_new failed");
        _states = (NativeVoice*)NativeMemory.AllocZeroed((nuint)maxVoices, (nuint)sizeof(NativeVoice));
        _alive = (int*)NativeMemory.AllocZeroed((nuint)maxVoices, sizeof(int));
    }

    /// <summary>For whoever calls the block from native code (the card's callback).</summary>
    public nint Handle => _engine;

    /// <summary>The number the plan being filled (or the next one) will be committed with.</summary>
    public ulong NextSeq => _seq + 1;

    /// <summary>A key for the next block, from any thread; false when the engine is gone or its queue is full.</summary>
    public bool Key(int kind, int index, nint pointer = 0)
    {
        nint engine = _engine;
        return engine != 0 && NativeAudio.ripieno_engine_key(engine, kind, index, pointer) != 0;
    }

    /// <summary>The card holds that many frames of sound beyond the block it asks for; 0 = none known.</summary>
    public void Reserve(int frames) { if (_engine != 0) NativeAudio.ripieno_engine_reserve(_engine, frames); }

    /// <summary>
    /// The notes from here on that copy their frames share a wind lane (windlane.rs): the wind's pitch is put on the
    /// lane, once, instead of on every voice. Nothing with a library older than 30 Dec 2026, which filters every voice.
    /// </summary>
    public void WindLanes(bool on)
    {
        if (_engine == 0) return;
        try { NativeAudio.ripieno_engine_wind_lanes(_engine, on ? 1 : 0); }
        catch (EntryPointNotFoundException) { }
    }

    private bool _noTaken;

    /// <summary>
    /// Voices the governor has taken for lack of time since the engine was made: not those nobody could hear. 0 with a
    /// library older than 29 Dec 2026, which does not say.
    /// </summary>
    public long TakenForTime()
    {
        if (_engine == 0 || _noTaken) return 0;
        try { return (long)NativeAudio.ripieno_engine_taken(_engine); }
        catch (EntryPointNotFoundException) { _noTaken = true; return 0; }
    }

    /// <summary>Frames rendered since the engine was made.</summary>
    public long Clock => _engine != 0 ? NativeAudio.ripieno_engine_clock(_engine) : 0;

    /// <summary>The keys from now on are due at that frame of <see cref="Clock"/>; 0 = at the next block.</summary>
    public void KeysDue(long frame, bool obey) { if (_engine != 0) NativeAudio.ripieno_engine_keys_due(_engine, frame, obey ? 1 : 0); }

    /// <summary>The last keys that had a time: which pipe, on or off, the frame it was due at and the frame it was taken at.</summary>
    public (int Pipe, bool On, long Due, long Taken)[] KeyTimes()
    {
        if (_engine == 0) return [];
        var raw = new long[3 * 8192];
        int count;
        fixed (long* p = raw) count = NativeAudio.ripieno_engine_key_times(_engine, p, raw.Length);
        return Enumerable.Range(0, count).Select(i => ((int)(raw[3 * i] >> 1), (raw[3 * i] & 1) != 0, raw[3 * i + 1], raw[3 * i + 2])).ToArray();
    }

    /// <summary>Keys pushed that no block has taken yet.</summary>
    public int KeysWaiting => _engine != 0 ? NativeAudio.ripieno_engine_keys_waiting(_engine) : 0;

    /// <summary>
    /// Takes the keys waiting now and publishes the voices they start, without rendering: for whoever asks the blocks
    /// from here and plans each after its keys. Never while a block is rendered.
    /// </summary>
    public void TakeKeys(in NativeKeySettings settings, int frames)
    {
        fixed (NativeKeySettings* s = &settings) NativeAudio.ripieno_engine_take_keys(_engine, s, frames);
    }

    public void BeginPlan()
    {
        NativePlanHeader* header;
        NativePlanEntry* entries;
        NativeAudio.ripieno_engine_plan_begin(_engine, &header, &entries);
        _header = header;
        _entries = entries;
        *_header = default;
        _count = 0;
        NativeChestSet* chests;
        _chestRoom = NativeAudio.ripieno_engine_plan_chests(_engine, &chests);
        _chests = chests;
    }

    private NativeChestSet* _chests;
    private int _chestRoom;

    /// <summary>Where the windchests of the plan being filled go (<see cref="NativePlanHeader.Chests"/> says how many are told).</summary>
    public Span<NativeChestSet> Chests => new(_chests, _chestRoom);

    public ref NativePlanHeader Header => ref *_header;

    /// <summary>The buses of the plan being filled and where each goes on the card.</summary>
    public void Route(SurroundRouting routing)
    {
        _header->Buses = routing.Buses;
        _header->WetBus = routing.WetBus;
        routing.Matrix.CopyTo(new Span<float>(_header->Matrix, SurroundRouting.MaxOut * 2 * SurroundRouting.MaxBuses));
        for (int m = 0; m < 16; m++) _header->MicBus[m] = routing.BusOf(m);
    }

    /// <summary>The entry to fill next; kept only by <see cref="Keep"/>.</summary>
    public ref NativePlanEntry Next => ref _entries[_count];

    public bool Full => _count >= _capacity;

    public void Keep() => _count++;

    /// <summary>Hands the plan to the next block.</summary>
    public void Commit()
    {
        _header->Seq = ++_seq;
        _header->Count = _count;
        NativeAudio.ripieno_engine_plan_commit(_engine);
    }

    /// <summary>Renders a block here and now (tests, RipienoCheck, cards that call into .NET); a native card calls the engine itself.</summary>
    public void Block(Span<float> stereo, int frames)
    {
        fixed (float* output = stereo) NativeAudio.ripieno_engine_block(_engine, output, frames);
    }

    /// <summary>
    /// The same for a card of <paramref name="channels"/> channels (each bus to its channels); <paramref name="downmix"/>
    /// (stereo, may be empty) gets the buses summed.
    /// </summary>
    public void BlockWide(Span<float> output, int frames, int channels, Span<float> downmix)
    {
        fixed (float* o = output)
        fixed (float* d = downmix)
            NativeAudio.ripieno_engine_block_wide(_engine, o, frames, channels, downmix.Length >= 2 * frames ? d : null);
    }

    /// <summary>
    /// Takes a copy of what was last published (a block, or keys taken): the totals; false when nothing could be read.
    /// The voices are read when the first is asked for (<see cref="State"/>, <see cref="Alive"/>).
    /// </summary>
    public bool Read()
    {
        NativePublished published;
        if (NativeAudio.ripieno_engine_read(_engine, &published, null, null, 0) == 0) return false;
        _published = published;
        _statesRead = false;
        return true;
    }

    public ref readonly NativePublished Published => ref _published;

    /// <summary>
    /// A voice as published at the last <see cref="Read"/>, or later: a block may have ended between that and the first
    /// voice asked for, never the other way round. Whoever follows a voice checks its generation.
    /// </summary>
    public ref readonly NativeVoice State(int slot)
    {
        if (!_statesRead) ReadStates();
        return ref _states[slot];
    }

    public bool Alive(int slot)
    {
        if (!_statesRead) ReadStates();
        return slot < _stateSlots && _alive[slot] != 0;
    }

    private void ReadStates()
    {
        NativePublished then;
        _stateSlots = NativeAudio.ripieno_engine_read(_engine, &then, _states, _alive, _capacity) != 0 ? Math.Clamp(then.Slots, 0, _capacity) : 0;
        _statesRead = true;
    }

    /// <summary>A response the engine no longer uses (0 = none): its maker frees it.</summary>
    public nint TakeRetired() => NativeAudio.ripieno_engine_take_retired(_engine);

    /// <summary>The next thing the block has to tell; false when there is none.</summary>
    public bool TakeEvent(out NativeEvent e)
    {
        fixed (NativeEvent* into = &e) return NativeAudio.ripieno_engine_take_event(_engine, into) != 0;
    }

    /// <summary>The next synthetic pipe of the organ playing left with few sounding states waiting; -1 when there is none.</summary>
    public int TakeLow() => NativeAudio.ripieno_engine_take_low(_engine);

    /// <summary>A sounding state whose note ended and whose pipe had no room for it (0 = none): the caller frees it.</summary>
    public nint TakeSpare() => NativeAudio.ripieno_engine_take_spare(_engine);

    /// <summary>An event the engine sets at the end of every block (<see cref="WakeSignal.Handle"/>; 0 = none).</summary>
    public void SetSignal(nint handle) => NativeAudio.ripieno_engine_set_signal(_engine, handle);

    /// <summary>
    /// The engine itself says when a block starts and ends (<see cref="AudioGap"/>): for when the card calls it
    /// without passing through .NET. Not while a block is being rendered.
    /// </summary>
    public void TellGap(bool on) =>
        NativeAudio.ripieno_engine_set_gap(_engine, on ? AudioGap.Counter : 0, on ? AudioGap.IdleHandle : 0);

    private void Free()
    {
        nint engine = Interlocked.Exchange(ref _engine, 0);
        if (engine != 0) NativeAudio.ripieno_engine_free(engine);
        NativeMemory.Free(_states);
        NativeMemory.Free(_alive);
        _states = null;
        _alive = null;
    }

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    ~NativeEngine() => Free();
}

/// <summary>
/// What the voices let go of while the native engine may still be reading it: freed once a block has taken a plan
/// made after it was let go (<see cref="Free"/>), never before. One thread (the control side).
/// </summary>
internal sealed class LaterReleases
{
    private struct Item
    {
        public ulong Seq;
        public GCHandle First, Second;
        public TailJob? Tail;
        public NativeOrgan? Organ;
    }

    private readonly List<Item> _items = new(256);

    /// <summary>The plan being filled, or the next one: the first that no longer names what is let go now.</summary>
    public ulong Seq { get; set; } = 1;

    public int Count => _items.Count;

    public void Add(GCHandle first, GCHandle second) => _items.Add(new Item { Seq = Seq, First = first, Second = second });
    public void Add(TailJob tail) => _items.Add(new Item { Seq = Seq, Tail = tail });
    /// <summary>The description of an organ no longer playing, with what it kept pinned.</summary>
    public void Add(NativeOrgan organ) => _items.Add(new Item { Seq = Seq, Organ = organ });

    /// <summary>Frees what was let go before the plan <paramref name="applied"/> was made.</summary>
    public void Free(ulong applied)
    {
        int kept = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (item.Seq > applied) { _items[kept++] = item; continue; }
            Release(item);
        }
        _items.RemoveRange(kept, _items.Count - kept);
    }

    /// <summary>The engine no longer renders: everything goes.</summary>
    public void FreeAll() => Free(ulong.MaxValue);

    private static void Release(in Item item)
    {
        if (item.First.IsAllocated) item.First.Free();
        if (item.Second.IsAllocated) item.Second.Free();
        item.Tail?.VoiceDone();
        item.Organ?.Dispose();
    }
}
