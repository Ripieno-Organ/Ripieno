using System.Runtime.InteropServices;
using System.Text;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// Samples read from the organ's package when they are played (10 Nov 2026, road B, user's design): the first moments of
/// every sample stay in memory for good, so every key sounds at once; the whole sample is decoded by dedicated threads as
/// soon as a voice asks for it, and ahead of play while the PC has memory to spare, the keys in the middle of the keyboard
/// first. When the PC runs short the samples not played for a while are given back (the lateral keys first), and come
/// back from the package the next time they sound. The compressed package stays small on disk, and what Windows keeps of
/// it in its file cache it can drop at any moment without the page file.
/// <para>
/// 12 Dec 2026: the decoders, their queues and the give-back are the native engine's (decoders.rs), so nothing
/// between a key and the rest of its sample waits for .NET. Here stay what this side alone knows: where each sample
/// is in the package and its start (read at load), how much RAM the PC has free (told to the decoders every tenth
/// of a second), and the holds of the analyses that walk a whole sample.
/// </para>
/// </summary>
public sealed unsafe class DemandSamples : IDisposable
{
    /// <summary>Seconds of every sample kept decoded for good: what a voice plays while the rest is decoded.</summary>
    public const double HeadSeconds = 0.5;

    /// <summary>Frames kept before the moments from a cue point: what the baking's filter reads before it (half its 64 taps, and the rounding of the place).</summary>
    public const int CueLeadFrames = 40;

    /// <summary>
    /// RAM that must be free for a load on demand to go on: far less than the reserve of a whole load, since only the
    /// starts are loaded (11 Nov 2026: with 1.9 GB free of 16 the load was refused, though it takes 120 MB).
    /// </summary>
    public const long LoadFloorBytes = 512L << 20;

    /// <summary>
    /// Logical cores a PC needs for the samples to be read on demand (user, 13 Nov 2026: below a number of cores the choice
    /// cannot be made, and Ripieno says why). Measured on the synthetic organ made heavy (decoding 8 times as slow, memory
    /// short, full-organ chords held 600 ms from a cold start): with 8 cores no held note is left silent (and the home PC,
    /// 8 cores, passes on the real Litomysl); with 6 held notes stay silent for 74 000-154 000 voice frames in 40 s, with
    /// 4 for 1.4 million (0.1 million even with decoding only 4 times as slow); with 2 the audio blocks themselves come
    /// late five times as often as with the whole organ in memory. Short notes pass from 4 cores up.
    /// </summary>
    public const int MinCores = 8;

    /// <summary>This PC has the cores for it.</summary>
    public static bool Possible => Environment.ProcessorCount >= MinCores;

    /// <summary>Frames that voices played as silence because their sample was not decoded yet (should stay 0).</summary>
    public static long MissedFrames;

    /// <summary>
    /// Releases that ended at the end of their start because the rest of the sample did not come in time: a tail cut
    /// short (it dies away over its last moments), not a gap. Only when the decoders cannot keep up.
    /// </summary>
    public static long CutReleases;

    /// <summary>
    /// Frames that notes held played on the last moments of their start, waiting for the rest of the sample: the pipe
    /// sounds, standing still, where it would have gone silent (<see cref="MissedFrames"/>). Only when the decoders
    /// cannot keep up; said in the reports, never passed off as nothing.
    /// </summary>
    public static long HeldOnStart;


    /// <summary>Decoding ahead of play; off only to test the decoding on demand alone (RipienoCheck --senza-anticipo).</summary>
    public static bool Ahead { get; set; } = true;

    private static volatile bool _offline;

    /// <summary>
    /// Offline rendering (RipienoCheck), faster than real time: a voice's sample is decoded at once on the rendering thread
    /// (<see cref="ServeOffline"/>), since the start in memory would be used up before a decoder could answer. Never in the player.
    /// </summary>
    public static bool Offline
    {
        get => _offline;
        set
        {
            _offline = value;
            foreach (var demand in Volatile.Read(ref _live)) demand.Tell(TellOffline, value ? 1 : 0);
        }
    }

    /// <summary>Decoders to start, 0 = by the number of cores; set by RipienoCheck to try a small PC.</summary>
    public static int Decoders { get; set; }

    /// <summary>
    /// Makes every piece asked by a voice take this many times as long (RipienoCheck --decodifica-lenta): a set with longer
    /// samples that compress less, or a slower PC, tried on a small synthetic organ. 1 = as it is.
    /// </summary>
    public static double Slowdown { get; set; } = 1;

    private static bool _lockStarts;

    /// <summary>
    /// In trial (11 Dec 2026, RipienoCheck --blocca-inizi): the starts of the samples stay locked in RAM, so the system
    /// cannot page them out when the PC is short of memory and the mix never waits for the disk to play one (lock.rs,
    /// the owner). For the organs installed in an engine from then on.
    /// </summary>
    public static bool LockStarts
    {
        get => _lockStarts;
        set
        {
            Sound.NativeAudio.EnsureReady();
            Sound.NativeAudio.ripieno_lock_starts(value ? 1 : 0);
            _lockStarts = value;
        }
    }

    /// <summary>Bytes of starts locked in RAM now, the most there were at once, and bytes the system refused to lock since the program started.</summary>
    public static unsafe (long Locked, long Most, long Refused) LockedStarts()
    {
        Sound.NativeAudio.EnsureReady();
        ulong locked, most, refused;
        Sound.NativeAudio.ripieno_lock_numbers(&locked, &most, &refused);
        return ((long)locked, (long)most, (long)refused);
    }

    // What ripieno_decoders_tell is told
    private const int TellFree = 0, TellOffline = 1, TellServeNow = 2, TellWholeIn16 = 3;

    private readonly WholeOrganPack _pack;
    private readonly bool _fullResolution, _mono;
    // The native decoders (decoders.rs); 0 once disposed. A call into them counts itself in `_calls` first, and
    // Dispose waits for the calls under way before it frees them
    private nint _native;
    private int _calls;
    // The samples by the number the decoders know them by, and the package files by theirs
    private readonly List<SampleData> _all = [];
    private readonly Dictionary<string, int> _files = new(StringComparer.OrdinalIgnoreCase);
    private static DemandSamples[] _live = [];
    private static readonly object LiveLock = new();
    private Timer? _memory;
    private long _failedSaid;

    /// <param name="pack">Opened for this organ alone: disposed with it.</param>
    /// <param name="reserve">RAM the PC keeps free (<see cref="SampleCompression.EffectiveReserve"/>): decoding ahead stops at
    /// twice it, samples are given back under it.</param>
    public DemandSamples(WholeOrganPack pack, bool fullResolution, bool mono, long reserve)
    {
        _pack = pack;
        _fullResolution = fullResolution;
        _mono = mono;
        Sound.NativeAudio.EnsureReady();
        // Under the floor no new sample is decoded, whoever asks (a PC that swaps stops the audio for seconds):
        // half the reserve, 512 MB at most, the same floor the loading on demand stops at
        _native = Sound.NativeAudio.ripieno_decoders_new(fullResolution ? 1 : 0, mono ? 1 : 0, reserve, Math.Min(reserve / 2, LoadFloorBytes),
            HeadSeconds, Sound.AudioGap.Counter, Sound.AudioGap.IdleHandle);
        lock (LiveLock) _live = [.. _live, this];
        if (_offline) Tell(TellOffline, 1);
    }

    /// <summary>The decoders, for one call (0 = disposed: nothing to call); <see cref="Leave"/> after it.</summary>
    private nint Enter()
    {
        Interlocked.Increment(ref _calls);
        nint native = Volatile.Read(ref _native);
        if (native == 0) Interlocked.Decrement(ref _calls);
        return native;
    }

    private void Leave() => Interlocked.Decrement(ref _calls);

    private void Tell(int what, long value)
    {
        nint native = Enter();
        if (native == 0) return;
        Sound.NativeAudio.ripieno_decoders_tell(native, what, value);
        Leave();
    }

    /// <summary>
    /// Offline rendering: what the engines asked of the decoders in the block just rendered is decoded now, on the
    /// caller's thread. Called after every block by whoever follows an engine; nothing to do in real time, where
    /// the decoders look by themselves.
    /// </summary>
    internal static void ServeOffline()
    {
        if (!_offline) return;
        foreach (var demand in Volatile.Read(ref _live)) demand.Tell(TellServeNow, 0);
    }

    /// <summary>What a sample is doing (decoders.rs, <c>state</c>): see <see cref="DemandSample.Whole"/> and its neighbours.</summary>
    internal int StateOf(int id)
    {
        nint native = Enter();
        if (native == 0) return 0;
        int state = Sound.NativeAudio.ripieno_decoders_state(native, id);
        Leave();
        return state;
    }

    /// <summary>Asks for a sample as the engine's block does (1 = it will sound soon, 2 = a release plays it, 3 = a note held).</summary>
    internal void Ask(int id, int want, double seconds)
    {
        nint native = Enter();
        if (native == 0) return;
        Sound.NativeAudio.ripieno_decoders_ask(native, id, want, seconds);
        Leave();
    }

    /// <summary>
    /// These samples may sound soon (their stop was just drawn, <see cref="Model.OrganController.ReadAhead"/>): those
    /// read on demand are read from their package now, ahead of the keys, so the first chord does not wait for a cold
    /// disk (decoders.rs, <c>soon</c>, the owner: each sample once, in the order of the file, nothing decoded or kept).
    /// </summary>
    public static void ReadAhead(IEnumerable<SampleData> samples)
    {
        foreach (var group in samples.Where(s => s.Demand != null).GroupBy(s => s.Demand!.Owner))
        {
            int[] ids = [.. group.Select(s => s.Demand!.Id)];
            nint native = group.Key.Enter();
            if (native == 0) continue;
            fixed (int* p = ids) Sound.NativeAudio.ripieno_decoders_soon(native, p, ids.Length);
            group.Key.Leave();
        }
    }

    /// <summary>Samples of the stops drawn are still being read from the package (<see cref="ReadAhead"/>).</summary>
    public bool ReadingAhead => Numbers().SoonWaiting > 0;

    private DecoderNumbers Numbers()
    {
        DecoderNumbers numbers = default;
        nint native = Enter();
        if (native == 0) return _last;
        Sound.NativeAudio.ripieno_decoders_numbers(native, &numbers);
        Leave();
        return numbers;
    }

    private DecoderNumbers _last;   // the numbers when the decoders were closed: what a report written afterwards says

    /// <summary>
    /// The organ was asked at 24 bit but its whole samples are decoded at 16: at 24 they do not fit the RAM of this PC
    /// (the starts, always in memory, stay at 24 bit). 14 Nov 2026, Skinner at home, 13 GB at 24 bit on a 16 GB PC:
    /// notes stood on their start for seconds waiting for samples there was no room for, and one audio block took
    /// 2.3 s with the RAM full; the same organ at 16 bit on demand played with no late block. The 16 bits are the 24
    /// rounded, so a voice moving from its start to the whole sample only loses what is below -96 dB.
    /// </summary>
    public bool WholeIn16Bit => Numbers().WholeIn16 != 0;

    /// <summary>From here on the whole samples are decoded at 16 bit (the RAM is short; tests).</summary>
    internal void DecodeWholeIn16Bit() => Tell(TellWholeIn16, 0);

    /// <summary>Decoded samples in memory now, beyond their starts.</summary>
    public long ResidentBytes => Numbers().ResidentBytes;

    /// <summary>Bytes taken from the cache so far: the starts at load, then what is decoded while playing.</summary>
    public long CacheBytesRead => _pack.BytesRead + Numbers().BytesRead;

    /// <summary>Samples read on demand.</summary>
    public int Count { get { lock (_all) return _all.Count; } }

    public override string ToString()
    {
        var n = Numbers();
        return $"campioni su richiesta {Count} (nella cache in formato semplice, cioè a fondo scala o con i canali in controfase: {_pack.PlainCount}): decodificati {n.Decoded} ({n.ResidentBytes / 1048576} MB in memoria), "
            + $"chiesti dalle voci {n.Requested}, restituiti {n.Given}, lasciati perché non più suonati {n.Dropped}, chiesti in anticipo al tasto {n.Prepared}, frame mancati {Interlocked.Read(ref MissedFrames)}, frame di note tenute sull'inizio {Interlocked.Read(ref HeldOnStart)}, rilasci accorciati {Interlocked.Read(ref CutReleases)}, decodifiche non riuscite {n.Failed}; "
            + $"decodifica media {Ms(n.DecodeNanos, n.Decoded):0.0} ms, attesa delle richieste media {Ms(n.WaitNanos, n.Served):0} ms, massima {Ms(n.WaitMaxNanos, 1):0} ms, thread {n.Threads}; "
            + $"letture dal pacchetto {n.Reads} ({n.BytesRead / 1048576} MB): media {Ms(n.ReadNanos, n.Reads):0.0} ms, massima {Ms(n.ReadMaxNanos, 1):0} ms, in tutto {n.ReadNanos / 1e9:0.0} s; "
            + $"memoria dei campioni chiesta al sistema: media {Ms(n.MemoryNanos, n.Reads):0.0} ms; attesa delle pause dell'audio per i pezzi chiesti dalle voci: {n.GapNanos / 1e9:0.0} s in tutto; "
            + $"letti in anticipo per i registri tirati {n.SoonReads} campioni ({n.SoonBytes / 1048576} MB) in {n.SoonNanos / 1e9:0.0} s"
            + (n.AheadOver != 0 ? ", decodifica in anticipo fermata (la RAM non basta per tutto l'organo: in memoria solo quello che si suona)" : "")
            + (n.WholeIn16 != 0 ? ", campioni interi decodificati a 16 bit (a 24 bit non stanno nella RAM; gli inizi restano a 24 bit)" : "");
    }

    private static double Ms(long nanos, long count) => count == 0 ? 0 : nanos / 1e6 / count;

    /// <summary>
    /// The sample with only its first moments in memory, read on demand from the package; null when the sample is too short
    /// to be worth it (it stays whole).
    /// </summary>
    internal SampleData? StartOf(string key, SampleData whole) => StartOf(key, whole, whole.Frames);

    /// <summary>
    /// Reads from the package only the frames a sample keeps for good (10 Nov 2026, «decodifica solo l'inizio»): its start
    /// and the moments from its cue point, never the whole of it. The same sample <see cref="StartOf(string, SampleData)"/>
    /// makes from the whole one, bit for bit; a sample too short to be read on demand comes back whole. Null when the
    /// package does not hold it.
    /// </summary>
    internal SampleData? ReadStart(string key)
    {
        if (!_pack.Shape(key, out SampleShape shape)) return null;
        var (total, rate, cue) = (shape.Frames, shape.Rate, shape.Cue);
        int head = (int)(HeadSeconds * rate);
        // The release recorded after an attack: its moments are read from the block that holds the cue point, without
        // decoding the whole attack before it (packages of format 6)
        if (total >= 2 * head && cue > head && _pack.ReadCueWindow(key, _fullResolution, _mono, head, CueLeadFrames, out var window, out var windowLow, out int led)
            && _pack.ReadStart(key, _fullResolution, _mono, head, out _) is { } first)
        {
            int ledSamples = led * first.Channels;
            return StartOf(key, first, total, SampleMemory.Copy(window.AsSpan(ledSamples)), windowLow == null ? null : SampleMemory.Copy(windowLow.AsSpan(ledSamples)),
                window[..ledSamples], windowLow?[..ledSamples]);
        }
        int frames = total < 2 * head ? total : cue > 0 ? Math.Max(head, Math.Min(total, cue + head)) : head;
        var start = _pack.ReadStart(key, _fullResolution, _mono, frames, out total);
        // A cue near the end may need every frame: read whole, but still kept as a start
        return start == null ? null : StartOf(key, start, total) ?? start;
    }

    /// <summary>
    /// The frames a sample keeps for good when read on demand: <paramref name="Head"/> from its start, <paramref name="Window"/>
    /// from its cue point; <paramref name="Whole"/> = too short to be read on demand, kept whole. The one rule
    /// <see cref="StartOf"/> follows and <see cref="SampleFootprint"/> counts (6 Dec 2026: the estimate left the cue window
    /// and the short releases out).
    /// </summary>
    public static (int Head, int Window, bool Whole) StartFrames(int totalFrames, int rate, int cue)
    {
        int head = (int)(HeadSeconds * rate);
        if (totalFrames < 2 * head) return (head, 0, true);
        return (head, cue > 0 ? Math.Clamp(totalFrames - cue, 0, head) : 0, false);
    }

    /// <param name="read">The sample's first frames, as many as the start and the cue window need (or the whole sample).</param>
    /// <param name="totalFrames">Frames of the whole sample.</param>
    /// <param name="window">The moments from the cue point when they were read apart; else they are taken from <paramref name="read"/>.</param>
    /// <param name="lead">The frames before <paramref name="window"/>, when it was read apart (<see cref="SampleData.CueLead"/>).</param>
    private SampleData? StartOf(string key, SampleData read, int totalFrames, short[]? window = null, byte[]? windowLow = null, short[]? lead = null, byte[]? leadLow = null)
    {
        var whole = read;
        int ch = whole.Channels;
        var (head, frames, wholeKept) = StartFrames(totalFrames, whole.SampleRate, whole.CuePoint);
        if (whole.Tail != null || wholeKept) return null;
        int windowStart = 0;
        // A release starts at the cue point (GrandOrgue): the first moments from there stay too, so it sounds at once
        // (10 Nov 2026: without them every release was silent for the 50-100 ms of the decoding)
        if (whole.CuePoint > 0)
        {
            windowStart = whole.CuePoint;
            if (frames > 0 && window == null)
            {
                window = SampleMemory.Copy(whole.Data.AsSpan(windowStart * ch, frames * ch));
                windowLow = whole.Low == null ? null : SampleMemory.Copy(whole.Low.AsSpan(windowStart * ch, frames * ch));
                int led = Math.Min(CueLeadFrames, windowStart);
                lead = whole.Data.AsSpan((windowStart - led) * ch, led * ch).ToArray();
                leadLow = whole.Low?.AsSpan((windowStart - led) * ch, led * ch).ToArray();
            }
        }
        // Where the decoders find it: they read the package by themselves. One the package cannot give stays on
        // its start for good (layout 0: never decoded), as before
        if (!_pack.Place(key, out string file, out NativePlace place))
            place = new NativePlace { Channels = ch, Frames = totalFrames, Rate = whole.SampleRate };
        place.WindowStart = window != null ? windowStart : 0;
        place.HeadLow = whole.Low != null ? 1 : 0;
        lock (_all)
        {
            nint native = Enter();
            if (native == 0) return null;
            nint rest;
            int id;
            try
            {
                if (file.Length > 0) place.File = FileNumber(native, file);
                id = Sound.NativeAudio.ripieno_decoders_add(native, &place, &rest);
            }
            finally { Leave(); }
            if (id != _all.Count) throw new InvalidOperationException("campioni su richiesta: numero " + id + ", atteso " + _all.Count);
            var sample = new SampleData
            {
                Data = SampleMemory.Copy(whole.Data.AsSpan(0, head * ch)),
                Low = whole.Low == null ? null : SampleMemory.Copy(whole.Low.AsSpan(0, head * ch)),
                Channels = ch,
                SampleRate = whole.SampleRate,
                Loops = whole.Loops,
                CuePoint = whole.CuePoint,
                MidiUnityNote = whole.MidiUnityNote,
                MidiPitchFraction = whole.MidiPitchFraction,
                LoopCrossfades = whole.LoopCrossfades,
                PresetLevels = whole.Levels,
                Demand = new DemandSample(this, key, totalFrames, id, rest),
                CueWindow = window,
                CueWindowLow = windowLow,
                CueWindowStart = windowStart,
                CueLead = window != null ? lead : null,
                CueLeadLow = window != null ? leadLow : null,
            };
            _all.Add(sample);
            return sample;
        }
    }

    /// <summary>
    /// The sample <paramref name="original"/> (one of this organ's, read on demand) baked by <paramref name="plan"/>
    /// (Sound.Baking, 31 Dec 2026): its start and the moments from its cue point are baked here, from the frames kept
    /// for good, and the decoders are told to bake the rest whenever they decode it (decoders.rs, <c>bake</c>), so a
    /// voice moves from the start to the whole sample over the very same frames. Only the first frames from the cue
    /// point are not the decoders' to the bit, when the package gave fewer than <see cref="CueLeadFrames"/> frames before
    /// it (its block begins nearer: about one sample in two): the filter reads silence there, under the fade-in of the
    /// release, and a voice that finds the whole sample in memory plays the exact ones. The baked sample takes the place of
    /// the original for the decoders: the original is not to be played any more. Null when it cannot be (an older
    /// library, the plan refused): the original stays as it was.
    /// </summary>
    /// <param name="rate">The rate the baked frames are at.</param>
    /// <param name="bakedCents">What of the baking is tuning (<see cref="SampleData.BakedCents"/>).</param>
    internal SampleData? Baked(SampleData original, Sound.NativeBakePlan plan, int rate, float bakedCents)
    {
        if (original.Demand is not { } d || d.Owner != this) return null;
        int ch = original.Channels, head = original.HeadData.Length / ch;
        try
        {
            // The start: as many baked frames as its frames reach
            var data = SampleMemory.Shorts((int)Math.Min(plan.Frames, (long)(head / plan.Step) + 2) * ch);
            var low = original.HeadLow == null ? null : SampleMemory.Bytes(data.Length);
            int made;
            fixed (short* from = original.HeadData, to = data)
            fixed (byte* fromLow = original.HeadLow, toLow = low)
                made = Sound.NativeAudio.ripieno_bake_start(&plan, from, fromLow, ch, head, to, toLow, data.Length / ch);
            if (made <= 0) return null;
            short[]? window = null;
            byte[]? windowLow = null;
            int windowStart = 0;
            if (original.CueWindow is { Length: > 0 } cue)
            {
                // The moments from the cue point, read with the frames before them
                int led = (original.CueLead?.Length ?? 0) / ch, frames = cue.Length / ch;
                short[] source = [.. original.CueLead ?? [], .. cue];
                byte[]? sourceLow = original.CueWindowLow == null ? null : [.. original.CueLeadLow ?? [], .. original.CueWindowLow];
                windowStart = Sound.NativeAudio.ripieno_bake_place(&plan, original.CueWindowStart);
                window = SampleMemory.Shorts((int)Math.Min(plan.Frames - windowStart, (long)(frames / plan.Step) + 2) * ch);
                windowLow = sourceLow == null ? null : SampleMemory.Bytes(window.Length);
                int there;
                fixed (short* from = source, to = window)
                fixed (byte* fromLow = sourceLow, toLow = windowLow)
                    there = Sound.NativeAudio.ripieno_bake_part(&plan, from, fromLow, ch, original.CueWindowStart - led, led + frames, windowStart, to, toLow, window.Length / ch);
                if (there <= 0) return null;
                if (there * ch < window.Length) (window, windowLow) = (SampleMemory.Copy(window.AsSpan(0, there * ch)), windowLow == null ? null : SampleMemory.Copy(windowLow.AsSpan(0, there * ch)));
            }
            nint native = Enter();
            if (native == 0) return null;
            try
            {
                if (Sound.NativeAudio.ripieno_decoders_bake(native, d.Id, &plan) == 0) return null;
            }
            finally { Leave(); }
            d.Frames = plan.Frames;
            var baked = new SampleData
            {
                Data = made * ch == data.Length ? data : SampleMemory.Copy(data.AsSpan(0, made * ch)),
                Low = low == null ? null : made * ch == low.Length ? low : SampleMemory.Copy(low.AsSpan(0, made * ch)),
                Channels = ch,
                SampleRate = rate,
                Loops = plan.LoopStart >= 0 ? [new SampleLoop(plan.LoopStart, plan.LoopEnd)] : [],
                CuePoint = original.CuePoint >= 0 ? Sound.NativeAudio.ripieno_bake_place(&plan, original.CuePoint) : -1,
                MidiUnityNote = original.MidiUnityNote,
                MidiPitchFraction = original.MidiPitchFraction,
                PresetLevels = original.Levels,
                BakedCents = bakedCents,
                Demand = d,
                CueWindow = window,
                CueWindowLow = windowLow,
                CueWindowStart = windowStart,
            };
            lock (_all) _all[d.Id] = baked;
            return baked;
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    /// <summary>The number the decoders know a package file by (under the lock of the samples).</summary>
    private int FileNumber(nint native, string path)
    {
        if (_files.TryGetValue(path, out int number)) return number;
        byte[] utf8 = Encoding.UTF8.GetBytes(path);
        fixed (byte* p = utf8) number = Sound.NativeAudio.ripieno_decoders_file(native, p, utf8.Length);
        return _files[path] = number;
    }

    /// <summary>
    /// Starts the decoders. <paramref name="priority"/> orders the decoding ahead of play (lower first): the loader gives
    /// the distance of the pipe's key from the middle of the keyboard.
    /// </summary>
    public void Start(Func<SampleData, double> priority, int threads = 0)
    {
        // Every core but one, up to 8 (13 Nov 2026; it was a quarter of them, up to 6). They only work when voices wait
        // and in the pauses of the audio, when the cores are free: measured on 8 cores with a heavy set, 7 decoders
        // served a full chord of held notes in 115 ms at most, 4 in 300-650 ms (frames missed), and the audio blocks
        // were late no more often
        if (threads <= 0) threads = Decoders > 0 ? Decoders : Math.Clamp(Environment.ProcessorCount - 1, 2, 8);
        double[] priorities;
        lock (_all) priorities = [.. _all.Select(priority)];
        nint native = Enter();
        if (native == 0) return;
        try
        {
            // The free RAM first: whether the whole organ fits at 24 bit is decided when they start
            Sound.NativeAudio.ripieno_decoders_tell(native, TellFree, SystemMemory.AvailableBytes());
            fixed (double* p = priorities)
                Sound.NativeAudio.ripieno_decoders_start(native, p, priorities.Length, threads, Slowdown, Ahead ? 1 : 0);
        }
        finally { Leave(); }
        _memory = new Timer(_ => Watch(), null, 100, 100);
    }

    /// <summary>
    /// Every tenth of a second: the decoders are told how much RAM the PC has free (<see cref="SystemMemory"/> is the
    /// one that knows; between two tellings they count what they take and give back themselves), and a decoding that
    /// failed is said in the log the first times, not only counted: the voices of that sample end after its start.
    /// </summary>
    private void Watch()
    {
        Tell(TellFree, SystemMemory.AvailableBytes());
        long failed = Numbers().Failed;
        while (_failedSaid < failed && _failedSaid < 5)
        {
            _failedSaid++;
            EngineLog.Report("campione su richiesta non decodificato", new InvalidDataException("memoria finita, oppure cache dell'organo illeggibile o rovinata"));
        }
    }

    /// <summary>
    /// Keeps the whole sample in memory until disposed, decoding it now if it is not (always through the decoders,
    /// which look under the sample's lock: 7 Dec 2026). While it lasts the sample reads whole from this side
    /// (<see cref="SampleData.Resident"/>); a sample the package cannot give is held all the same, on its start.
    /// </summary>
    internal IDisposable Hold(SampleData sample, bool giveBack = false)
    {
        var d = sample.Demand!;
        long since = DemandSample.Now;
        short* data = null;
        byte* low = null;
        int length = 0, mine = 0;
        nint native = Enter();
        if (native != 0)
        {
            try { mine = Sound.NativeAudio.ripieno_decoders_hold(native, d.Id, &data, &low, &length); }
            finally { Leave(); }
            // No memory for it: nothing is held
            if (mine < 0) throw new OutOfMemoryException();
        }
        lock (d)
        {
            d.Holds++;
            if (data != null && sample.Resident == null) sample.SetHeld(new NativeSamples(data, low, length));
        }
        return new Holder(this, sample, native != 0, mine > 0, since, giveBack);
    }

    private sealed class Holder(DemandSamples owner, SampleData sample, bool native, bool decodedHere, long since, bool giveBack) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            var d = sample.Demand!;
            lock (d)
            {
                if (--d.Holds == 0 && sample.Resident is { } view)
                {
                    // No reader of this side is left inside before the decoders may give the memory back
                    sample.SetHeld(null);
                    view.Retire();
                }
            }
            if (!native) return;
            nint decoders = owner.Enter();
            if (decoders == 0) return;
            // Decoded only for the analysis and no voice played it meanwhile: back to its start at once
            Sound.NativeAudio.ripieno_decoders_unhold(decoders, d.Id, decodedHere ? 1 : 0, giveBack ? 1 : 0, since);
            owner.Leave();
        }
    }

    public void Dispose()
    {
        lock (LiveLock) _live = [.. _live.Where(d => d != this)];
        _memory?.Dispose();
        nint native = Volatile.Read(ref _native);
        if (native == 0) return;
        _last = Numbers();
        if (Interlocked.CompareExchange(ref _native, 0, native) != native) return;
        var spin = new SpinWait();
        while (Volatile.Read(ref _calls) != 0) spin.SpinOnce();
        // The decoders stop and every sample no analysis holds goes back to its start (the samples keep what the
        // engine knows them by alive for as long as an organ names them)
        Sound.NativeAudio.ripieno_decoders_free(native);
        _pack.Dispose();
    }
}

/// <summary>What the native decoders say of their work (decoders.rs, Numbers): keep the order.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DecoderNumbers
{
    public long ResidentBytes, Decoded, Requested, Given, Dropped, Prepared, Failed, DecodeNanos, WaitNanos, WaitMaxNanos, Served, BytesRead, Threads, AheadOver, WholeIn16, Reads, ReadNanos, ReadMaxNanos, MemoryNanos, GapNanos, SoonReads, SoonBytes, SoonNanos, SoonWaiting;
}
