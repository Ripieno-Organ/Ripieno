namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// A sample read from the organ's package when it is played (see <see cref="SampleData.Demand"/> and
/// <see cref="Loading.DemandSamples"/>): how long it is, what the native decoders know it by, and when a voice last
/// played it. What is in memory of it, and who is decoding it, is the decoders' to say (decoders.rs).
/// </summary>
public sealed class DemandSample
{
    private nint _rest;

    /// <param name="id">The sample's number for the decoders of <paramref name="owner"/>.</param>
    /// <param name="rest">The sample for the native engine (<c>ripieno_decoders_add</c>): this object's from here on.</param>
    internal DemandSample(Loading.DemandSamples owner, string key, int frames, int id, nint rest)
    {
        Owner = owner;
        Key = key;
        Frames = frames;
        Id = id;
        _rest = rest;
    }

    ~DemandSample()
    {
        // (an organ that names it keeps it alive there)
        nint rest = Interlocked.Exchange(ref _rest, 0);
        if (rest != 0) Sound.NativeAudio.ripieno_rest_free(rest);
    }

    /// <summary>
    /// The sample as the native engine knows it (demand.rs, <c>Rest</c>): there the decoders say what is in memory of
    /// it, the engine's voices move onto it by themselves and say when they play it.
    /// </summary>
    internal nint Rest => _rest;

    /// <summary>The engine's clock in milliseconds: what <see cref="LastUsed"/> is told in.</summary>
    internal static long Now => Sound.NativeAudio.ripieno_now_ms();

    internal Loading.DemandSamples Owner { get; }

    internal int Id { get; }

    /// <summary>The sample's key in the package.</summary>
    internal string Key { get; }

    /// <summary>Frames of the whole sample (of the baked one, once the decoders bake it: <see cref="Loading.DemandSamples.Baked"/>).</summary>
    public int Frames { get; internal set; }

    /// <summary>When a voice last played it (<see cref="Now"/>; far in the past = never): written by the engine's block.</summary>
    internal long LastUsed
    {
        get
        {
            long used = Sound.NativeAudio.ripieno_rest_last_used(_rest);
            GC.KeepAlive(this);
            return used;
        }
    }

    /// <summary>Analyses of this side walking the whole sample (<see cref="SampleData.Hold"/>); changed under this object's lock.</summary>
    internal int Holds;

    /// <summary>The whole sample is decoded, in memory beside its start.</summary>
    public bool Whole => (Owner.StateOf(Id) & 1) != 0;

    /// <summary>The whole sample in memory has its low 8 bits (24 bit).</summary>
    internal bool WholeHasLow => (Owner.StateOf(Id) & 32) != 0;

    /// <summary>A decoder has it in hand or in its queue.</summary>
    internal bool Queued => (Owner.StateOf(Id) & 2) != 0;

    /// <summary>The request in the decoders' hands is of a note being held.</summary>
    internal bool Held => (Owner.StateOf(Id) & 4) != 0;

    /// <summary>
    /// It is played now: not given back meanwhile. The engine's voices say so by themselves at every block
    /// (demand.rs); this is for who plays or needs it from this side.
    /// </summary>
    public void Touch()
    {
        Sound.NativeAudio.ripieno_rest_touch(_rest);
        GC.KeepAlive(this);
    }

    /// <summary>
    /// Asks for a sample that will sound soon (the release of a key just pressed), as the engine's block does:
    /// decoded after what the voices sounding now wait for.
    /// </summary>
    internal void Prepare()
    {
        Touch();
        Owner.Ask(Id, want: 1, seconds: 0);
    }

    internal IDisposable Hold(SampleData sample, bool giveBack = false) => Owner.Hold(sample, giveBack);
}
