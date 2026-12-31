using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>Same as <c>SampleDesc</c> in keys.rs: a sample as the keys need it, what of it is always in memory.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeSampleDesc
{
    public const int Demand = 1, Tail = 2;

    public short* Data;
    public byte* Low;
    public short* Window;
    public byte* WindowLow;
    public nint Rest;
    public int Frames;
    public int Readable;
    public int Channels;
    public int Rate;
    public int WindowStart;
    public int WindowFrames;
    public int Flags;
    public int LoopsAt;
    public int Loops;
    /// <summary>The cents the frames were retuned by at the load (<see cref="Baking"/>); 0 = as recorded.</summary>
    public float BakedCents;
}

/// <summary>Same as <c>Plan</c> in bake.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeBakePlan
{
    public double Step;
    public double Cents;
    public int Frames;
    public int LoopStart;
    public int LoopEnd;
    public int Turns;
    public int SourceFrames;
    public int SourceLoopStart;
    public int SourceLoopEnd;
    public int Pad;
}

/// <summary>Same as <c>LoopDesc</c> in keys.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeLoopDesc
{
    public int Start;
    public int End;
    public int Crossfade;
    public int Pad;
}

/// <summary>Same as <c>AttackDesc</c> in keys.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeAttackDesc
{
    public int Sample;
    public int TremulantState;
    public int ReleaseCrossfadeMs;
    public int Aligner;
}

/// <summary>Same as <c>ReleaseDesc</c> in keys.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeReleaseDesc
{
    public int Sample;
    public int Start;
    public int TremulantState;
    public int MaxKeyPress;
    public int CrossfadeMs;
    public int Aligner;
    public float ExtensionDecay;
    public int Pad;
}

/// <summary>Same as <c>PipeDesc</c> in keys.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativePipeDesc
{
    public const int Present = 1, AcceptsRetuning = 2, Percussive = 4, IndependentRelease = 8;

    public nint SynthTable;
    public int Windchest;
    public int MidiKey;
    public int PhysicalPipe;
    public int Microphone;
    public int NoiseKind;
    public int Flags;
    public int DefaultCrossfadeMs;
    public int AttacksAt;
    public int Attacks;
    public int ReleasesAt;
    public int Releases;
    public int Pad;
    public float PitchCents;
    public float Gain;
    public float Pan;
    public float PadF;
}

/// <summary>Same as <c>TremulantDesc</c> in wind.rs.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeTremulantDesc
{
    public int Wave;
    public int PeriodMs;
    public int StartRate;
    public int StopRate;
    public int AmpModDepth;
}

/// <summary>
/// An organ as the native engine needs it to start the notes by itself (keys.rs, <c>Organ</c>): every pipe with its
/// attacks, releases, loops and phase tables, its windchests and tremulants (the wind is blown there: wind.rs),
/// copied there once, and the samples' memory kept where it is (pinned)
/// for as long as this object lives. One for each engine an organ is installed in; made off the audio path
/// (<see cref="SoundEngine.SetOrgan"/>), let go once the engine has installed another.
/// <see cref="PipeSound"/> stays the owner of what a pipe is: this is its copy for the engine, taken again when the
/// organ says something was measured on it (<see cref="OrganSound.Remeasured"/>).
/// </summary>
internal sealed unsafe class NativeOrgan : IDisposable
{
    private nint _organ;
    private readonly List<GCHandle> _pins = [];
    private readonly Dictionary<object, nint> _pinned = new(ReferenceEqualityComparer.Instance);

    public NativeOrgan(OrganSound organ)
    {
        NativeAudio.EnsureReady();
        Organ = organ;
        Revision = organ.Revision;
        var flat = new Flat(this);
        foreach (var pipe in organ.Pipes) flat.Add(pipe, null);
        var tremulants = organ.Tremulants.Select(t => new NativeTremulantDesc
            { Wave = t.IsWave ? 1 : 0, PeriodMs = t.PeriodMs, StartRate = t.StartRate, StopRate = t.StopRate, AmpModDepth = t.AmpModDepth }).ToArray();
        // Which tremulants act on which windchest: pairs (windchest, tremulant)
        var links = new List<int>();
        for (int w = 0; w < organ.WindchestTremulants.Length; w++)
            foreach (int t in organ.WindchestTremulants[w]) { links.Add(w); links.Add(t); }
        fixed (NativePipeDesc* pipes = flat.PipeSpan)
        fixed (NativeAttackDesc* attacks = flat.AttackSpan)
        fixed (NativeReleaseDesc* releases = flat.ReleaseSpan)
        fixed (NativeSampleDesc* samples = flat.SampleSpan)
        fixed (NativeLoopDesc* loops = flat.LoopSpan)
        fixed (int* aligners = flat.AlignerSpan)
        fixed (NativeTremulantDesc* trems = tremulants)
        fixed (int* pairs = CollectionsMarshal.AsSpan(links))
            _organ = NativeAudio.ripieno_organ_new(pipes, flat.Pipes.Count, attacks, flat.Attacks.Count, releases, flat.Releases.Count,
                samples, flat.Samples.Count, loops, flat.Loops.Count, aligners, flat.Aligners.Count, organ.WindchestCount,
                trems, tremulants.Length, pairs, links.Count / 2);
        if (_organ == 0) throw new InvalidOperationException("ripieno_organ_new failed");
        BringWind(organ);
    }

    /// <summary>The organ's own wind, when it has one and the library knows it (one built before 29 Dec 2026: the classic wind).</summary>
    private void BringWind(OrganSound organ)
    {
        if (organ.Wind is not { Shapes.Length: > 0 } wind || wind.CompartmentOfPipe.Length != wind.NeedOfPipe.Length) return;
        // The pipes Ripieno adds after the organ's (its blower, its drawstop noises) draw from nothing
        int count = organ.Pipes.Length;
        var of = new int[count];
        var need = new float[count];
        var pitch = new float[count];
        var level = new float[count];
        Array.Fill(of, -1);
        Array.Fill(pitch, 1f);
        Array.Fill(level, 1f);
        int given = Math.Min(count, wind.CompartmentOfPipe.Length);
        Array.Copy(wind.CompartmentOfPipe, of, given);
        Array.Copy(wind.NeedOfPipe, need, given);
        Array.Copy(wind.PitchShareOfPipe, pitch, Math.Min(given, wind.PitchShareOfPipe.Length));
        Array.Copy(wind.LevelShareOfPipe, level, Math.Min(given, wind.LevelShareOfPipe.Length));
        try
        {
            fixed (int* ofPipe = of)
            fixed (float* needs = need, pitches = pitch, levels = level)
            fixed (NativeWindShape* shapes = wind.Shapes)
                RealWind = NativeAudio.ripieno_organ_wind(_organ, ofPipe, needs, pitches, levels, count, shapes, wind.Shapes.Length) == 1;
        }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>The engine plays this organ with its own wind.</summary>
    public bool RealWind { get; private set; }

    public OrganSound Organ { get; }

    /// <summary>For <see cref="NativeEngine.Key"/> (Install).</summary>
    public nint Handle => _organ;

    /// <summary><see cref="OrganSound.Revision"/> of what the engine has.</summary>
    public int Revision { get; private set; }

    // The pipes the organ was made with, where a key may have put another since (KeepFirst)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, nint> _first = new();

    /// <summary>The pipe at <paramref name="index"/> as the organ was made (its pool of synthetic states); 0 = none.</summary>
    public nint Pipe(int index) => _first.TryGetValue(index, out nint first) ? first : NativeAudio.ripieno_organ_pipe(_organ, index);

    /// <summary>
    /// Before the first <see cref="NativeEngine.SetPipe"/> key for <paramref name="index"/> is pushed: the pipe made
    /// with the organ is remembered, the engine names another there once it has taken the key.
    /// </summary>
    public void KeepFirst(int index) => _first.GetOrAdd(index, static (i, organ) => NativeAudio.ripieno_organ_pipe(organ, i), _organ);

    /// <summary>
    /// A pipe to take the place of one of this organ (<see cref="NativeEngine.SetPipe"/>): from then on it belongs to
    /// the organ. <paramref name="table"/>: played live on this table instead of the pipe's own.
    /// </summary>
    public nint NewPipe(PipeSound pipe, SynthTable? table = null)
    {
        var flat = new Flat(this);
        flat.Add(pipe, table);
        var desc = flat.Pipes[0];
        fixed (NativeAttackDesc* attacks = flat.AttackSpan)
        fixed (NativeReleaseDesc* releases = flat.ReleaseSpan)
        fixed (NativeSampleDesc* samples = flat.SampleSpan)
        fixed (NativeLoopDesc* loops = flat.LoopSpan)
        fixed (int* aligners = flat.AlignerSpan)
            return NativeAudio.ripieno_pipe_new(&desc, attacks, flat.Attacks.Count, releases, flat.Releases.Count,
                samples, flat.Samples.Count, loops, flat.Loops.Count, aligners, flat.Aligners.Count);
    }

    /// <summary>
    /// The pipes described again after something was measured on them: the engine takes their gain, how their releases
    /// cut short go on and the smoothing of their loops. While the organ plays; one call at a time.
    /// </summary>
    public void Update()
    {
        int revision = Organ.Revision;
        var flat = new Flat(null);
        foreach (var pipe in Organ.Pipes) flat.Add(pipe, null);
        fixed (NativePipeDesc* pipes = flat.PipeSpan)
        fixed (NativeAttackDesc* attacks = flat.AttackSpan)
        fixed (NativeReleaseDesc* releases = flat.ReleaseSpan)
        fixed (NativeSampleDesc* samples = flat.SampleSpan)
        fixed (NativeLoopDesc* loops = flat.LoopSpan)
            NativeAudio.ripieno_organ_update(_organ, pipes, flat.Pipes.Count, attacks, flat.Attacks.Count, releases, flat.Releases.Count,
                samples, flat.Samples.Count, loops, flat.Loops.Count);
        Revision = revision;
    }

    private nint Pin(Array? array)
    {
        if (array == null || array.Length == 0) return 0;
        lock (_pins)
        {
            if (_pinned.TryGetValue(array, out nint at)) return at;
            var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
            _pins.Add(handle);
            return _pinned[array] = handle.AddrOfPinnedObject();
        }
    }

    /// <summary>Pipes written as the flat arrays keys.rs reads. <paramref name="owner"/> null = nothing is pinned (the pointers stay empty).</summary>
    private sealed class Flat(NativeOrgan? owner)
    {
        public readonly List<NativePipeDesc> Pipes = [];
        public readonly List<NativeAttackDesc> Attacks = [];
        public readonly List<NativeReleaseDesc> Releases = [];
        public readonly List<NativeSampleDesc> Samples = [];
        public readonly List<NativeLoopDesc> Loops = [];
        public readonly List<int> Aligners = [];
        private readonly Dictionary<object, int> _samples = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, int> _aligners = new(ReferenceEqualityComparer.Instance);

        public Span<NativePipeDesc> PipeSpan => CollectionsMarshal.AsSpan(Pipes);
        public Span<NativeAttackDesc> AttackSpan => CollectionsMarshal.AsSpan(Attacks);
        public Span<NativeReleaseDesc> ReleaseSpan => CollectionsMarshal.AsSpan(Releases);
        public Span<NativeSampleDesc> SampleSpan => CollectionsMarshal.AsSpan(Samples);
        public Span<NativeLoopDesc> LoopSpan => CollectionsMarshal.AsSpan(Loops);
        public Span<int> AlignerSpan => CollectionsMarshal.AsSpan(Aligners);

        public void Add(PipeSound? pipe, SynthTable? table)
        {
            if (pipe == null)
            {
                Pipes.Add(default);
                return;
            }
            table ??= pipe.Live;
            var desc = new NativePipeDesc
            {
                SynthTable = table?.Handle ?? 0,
                Windchest = pipe.Windchest,
                MidiKey = pipe.MidiKey,
                PhysicalPipe = pipe.PhysicalPipe,
                Microphone = pipe.Microphone,
                NoiseKind = (int)pipe.NoiseKind,
                Flags = NativePipeDesc.Present | (pipe.AcceptsRetuning ? NativePipeDesc.AcceptsRetuning : 0)
                    | (pipe.Percussive ? NativePipeDesc.Percussive : 0) | (pipe.IndependentRelease ? NativePipeDesc.IndependentRelease : 0),
                DefaultCrossfadeMs = pipe.DefaultCrossfadeMs,
                AttacksAt = Attacks.Count,
                ReleasesAt = Releases.Count,
                PitchCents = pipe.PitchCents,
                Gain = pipe.Gain,
                Pan = SimulatedStereo.PanOf(pipe),
            };
            if (table == null)
            {
                foreach (var a in pipe.Attacks)
                    Attacks.Add(new NativeAttackDesc { Sample = Sample(a.Sample), TremulantState = a.TremulantState, ReleaseCrossfadeMs = a.ReleaseCrossfadeMs, Aligner = Aligner(a.Aligner) });
                foreach (var r in pipe.Releases)
                    Releases.Add(new NativeReleaseDesc
                    {
                        Sample = Sample(r.Sample), Start = r.Start, TremulantState = r.TremulantState, MaxKeyPress = r.MaxKeyPressTime,
                        CrossfadeMs = r.CrossfadeMs, Aligner = Aligner(r.Aligner), ExtensionDecay = r.ExtensionDecay,
                    });
            }
            desc.Attacks = Attacks.Count - desc.AttacksAt;
            desc.Releases = Releases.Count - desc.ReleasesAt;
            Pipes.Add(desc);
        }

        private int Sample(SampleData sample)
        {
            if (_samples.TryGetValue(sample, out int index)) return index;
            // What is always in memory: the whole sample, its start when it is read on demand, its raw frames before an Opus tail
            short[] data = sample.HeadData;
            var desc = new NativeSampleDesc
            {
                Data = (short*)(owner?.Pin(data) ?? 0),
                Low = (byte*)(owner?.Pin(sample.HeadLow) ?? 0),
                Frames = sample.Frames,
                Readable = data.Length / Math.Max(1, sample.Channels),
                Channels = sample.Channels,
                Rate = sample.SampleRate,
                Rest = owner != null ? sample.Demand?.Rest ?? 0 : 0,
                Flags = (sample.Demand != null ? NativeSampleDesc.Demand : 0) | (sample.Tail != null ? NativeSampleDesc.Tail : 0),
                LoopsAt = Loops.Count,
                Loops = sample.Loops.Count,
                BakedCents = sample.BakedCents,
            };
            if (sample.Demand != null && sample.CueWindow is { } window)
            {
                desc.Window = (short*)(owner?.Pin(window) ?? 0);
                desc.WindowLow = (byte*)(owner?.Pin(sample.CueWindowLow) ?? 0);
                desc.WindowStart = sample.CueWindowStart;
                desc.WindowFrames = window.Length / Math.Max(1, sample.Channels);
            }
            var crossfades = sample.LoopCrossfades;
            for (int i = 0; i < sample.Loops.Count; i++)
                Loops.Add(new NativeLoopDesc { Start = sample.Loops[i].Start, End = sample.Loops[i].End, Crossfade = crossfades != null && i < crossfades.Length ? crossfades[i] : 0 });
            Samples.Add(desc);
            return _samples[sample] = Samples.Count - 1;
        }

        private int Aligner(ReleaseAlignTable? table)
        {
            if (table == null || owner == null) return -1;
            if (_aligners.TryGetValue(table, out int index)) return index;
            index = Aligners.Count / ReleaseAlignTable.PlanInts;
            CollectionsMarshal.SetCount(Aligners, Aligners.Count + ReleaseAlignTable.PlanInts);
            table.CopyTo(CollectionsMarshal.AsSpan(Aligners)[^ReleaseAlignTable.PlanInts..]);
            return _aligners[table] = index;
        }
    }

    private void Free()
    {
        nint organ = Interlocked.Exchange(ref _organ, 0);
        if (organ == 0) return;
        NativeAudio.ripieno_organ_free(organ);
        lock (_pins)
        {
            foreach (var pin in _pins) pin.Free();
            _pins.Clear();
            _pinned.Clear();
        }
    }

    /// <summary>Only once no engine plays it any more (it has installed another organ, or it is gone).</summary>
    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    ~NativeOrgan() => Free();
}
