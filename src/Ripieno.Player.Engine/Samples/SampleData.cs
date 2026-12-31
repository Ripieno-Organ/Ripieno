namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// A WAV file decoded into memory, interleaved when stereo. <see cref="Data"/> holds the top 16
/// bits of every sample; a 24-bit (or float) file loaded at full resolution also keeps the low
/// 8 bits in <see cref="Low"/>, so the exact value is <c>Data[i] + Low[i] / 256</c> in 16-bit
/// units. Three bytes per sample, like Hauptwerk's 24-bit option, instead of the four of a float.
/// </summary>
public sealed class SampleData
{
    private short[] _data = [];
    private byte[]? _low;
    private volatile NativeSamples? _resident;

    /// <summary>
    /// The frames in memory as an array. For a sample read on demand (<see cref="Demand"/>) these are always only its
    /// first moments: the whole of it, while it is held, is in <see cref="Resident"/> (not an array, see
    /// <see cref="NativeSamples"/>) and is read through <see cref="this[int]"/>, <see cref="Top"/> and <see cref="FrameSum"/>.
    /// </summary>
    public required short[] Data { get => _data; init => _data = value; }

    /// <summary>Low 8 bits of a 24-bit sample (unsigned), null for 16-bit material or 16-bit loading.</summary>
    public byte[]? Low { get => _low; init => _low = value; }

    /// <summary>
    /// The sample is read from the organ's package when it is played (10 Nov 2026, road B): only its first moments stay in
    /// memory for good, the whole of it is decoded on demand and given back when the PC needs the memory. Null = all in memory.
    /// </summary>
    public DemandSample? Demand { get; init; }

    /// <summary>
    /// The whole sample, while this side holds it (<see cref="Hold"/>): only then it cannot be given back, and its
    /// memory freed, while it is read. Null without a hold, and the sample then reads as its start, also when the
    /// whole of it is in memory for the engine's voices (<see cref="DemandSample.Whole"/>). Every read still takes
    /// and lets go the view (<see cref="NativeSamples.TryAcquire"/>), so a reader never reads past the end of the hold.
    /// </summary>
    public NativeSamples? Resident => _resident;

    /// <summary>
    /// Lets go of the frames: for a sample nothing plays any more (its baked copy took its place, <see cref="Sound.Baking"/>),
    /// so that an organ is never twice in memory while it is baked (Cracow at home, 30 Dec 2026: 14 GB + 14 GB).
    /// </summary>
    internal void GiveUp()
    {
        _data = [];
        _low = null;
    }

    internal short[] HeadData => _data;
    internal byte[]? HeadLow => _low;

    /// <summary>The first hold sets the view, the last takes it away (<see cref="Loading.DemandSamples.Hold"/>).</summary>
    internal void SetHeld(NativeSamples? whole) => _resident = whole;

    /// <summary>
    /// For a sample read on demand with a cue point: its first moments from the cue point, kept with the start, so a release
    /// starting there sounds at once (and the release alignment reads them).
    /// </summary>
    internal short[]? CueWindow { get; init; }
    internal byte[]? CueWindowLow { get; init; }
    internal int CueWindowStart { get; init; }

    /// <summary>
    /// The last frames before <see cref="CueWindow"/> (as many as could be read, <see cref="Loading.DemandSamples.CueLeadFrames"/>
    /// at most): never played, they are what the baking's filter reads before the cue point (Sound.Baking).
    /// Under 250 bytes a sample, how many depends on where the package's block begins: not counted in <see cref="PermanentBytes"/>.
    /// </summary>
    internal short[]? CueLead { get; init; }
    internal byte[]? CueLeadLow { get; init; }

    public required int Channels { get; init; }
    public required int SampleRate { get; init; }

    /// <summary>
    /// The cents these frames were retuned by when the organ was loaded (Sound.Baking): the pitch its pipe is tuned to is
    /// in the frames already, and a note is tuned only by what is left. 0 = as recorded.
    /// </summary>
    public float BakedCents { get; init; }

    /// <summary>
    /// The release tail kept as Opus (see <see cref="OpusTail"/>): <see cref="Data"/> then holds only the raw
    /// frames before it, and the voices decode the rest while they play.
    /// </summary>
    public OpusTail? Tail { get; init; }

    /// <summary>Frames of the whole sample, tail included.</summary>
    public int Frames => Tail != null ? Tail.RawFrames + Tail.TailFrames : Demand?.Frames ?? Data.Length / Channels;

    /// <summary>Frames held raw in <see cref="Data"/> (all of them unless a tail is compressed).</summary>
    public int RawFrames => (_resident?.Length ?? Data.Length) / Channels;

    /// <summary>Loops from the smpl chunk, both ends inclusive, in frames.</summary>
    public IReadOnlyList<SampleLoop> Loops { get; init; } = [];

    /// <summary>For each loop, the crossfade that hides its click (Sound.LoopSmoothing); 0 or null = seamless.</summary>
    public int[]? LoopCrossfades { get; set; }

    /// <summary>Start of the release inside the same file (cue chunk), -1 when there is none.</summary>
    public int CuePoint { get; init; } = -1;

    /// <summary>MIDI note of the sample (smpl chunk), 0 when unknown.</summary>
    public int MidiUnityNote { get; init; }
    public double MidiPitchFraction { get; init; }

    /// <summary>What is in memory now: for a sample read on demand its start, or the whole of it once decoded.</summary>
    public long MemoryBytes => Demand is { Whole: true } d
        ? (long)d.Frames * Channels * (d.WholeHasLow ? 3 : 2) + PermanentBytes - (long)_data.Length * sizeof(short) - (_low?.Length ?? 0)
        : PermanentBytes;

    /// <summary>What stays in memory for good: for a sample read on demand only its start (and cue window).</summary>
    public long PermanentBytes => (long)_data.Length * sizeof(short) + (_low?.Length ?? 0) + (Tail?.MemoryBytes ?? 0) + (CueWindow?.Length ?? 0) * sizeof(short) + (CueWindowLow?.Length ?? 0);

    /// <summary>
    /// Keeps the whole sample in memory until disposed (a sample read on demand is decoded now if it is not): for the
    /// analyses that walk all of it. Nothing to do for an ordinary sample.
    /// </summary>
    /// <param name="giveBack">Back to its start when disposed even if a voice played it meanwhile (the level measure plays it on an engine of its own).</param>
    public IDisposable Hold(bool giveBack = false) => Demand?.Hold(this, giveBack) ?? NoHold.Instance;

    private sealed class NoHold : IDisposable
    {
        public static readonly NoHold Instance = new();
        public void Dispose() { }
    }

    /// <summary>
    /// The same sample with everything after <paramref name="rawFrames"/> frames kept as Opus. The levels the
    /// release alignment needs are measured here, on the full signal, before it is split.
    /// </summary>
    public SampleData Compressed(int rawFrames, int bitrateKbps)
    {
        var levels = Levels;
        // A bitrate of 0 asks for the lossless codec instead of Opus
        var tail = bitrateKbps <= 0 ? OpusTail.EncodeLossless(Data, Channels, rawFrames) : OpusTail.Encode(Data, Channels, rawFrames, bitrateKbps);
        return new SampleData
        {
            Data = Data[..(rawFrames * Channels)],
            Low = Low?[..(rawFrames * Channels)],
            Channels = Channels,
            SampleRate = SampleRate,
            Loops = Loops,
            CuePoint = CuePoint,
            MidiUnityNote = MidiUnityNote,
            MidiPitchFraction = MidiPitchFraction,
            Tail = tail,
            _levels = levels,
        };
    }

    /// <summary>Sample <paramref name="index"/> of the interleaved data, in 16-bit units.</summary>
    public float this[int index]
    {
        get
        {
            if (_resident is not { } whole || !whole.TryAcquire()) return Low == null ? Data[index] : Data[index] + Low[index] * (1f / 256f);
            float value = whole.HasLow ? whole.Data[index] + whole.Low[index] * (1f / 256f) : whole.Data[index];
            whole.Release();
            return value;
        }
    }

    /// <summary>The top 16 bits of sample <paramref name="index"/> of the interleaved data (what <see cref="Data"/> holds).</summary>
    public short Top(int index)
    {
        if (_resident is not { } whole || !whole.TryAcquire()) return Data[index];
        short value = whole.Data[index];
        whole.Release();
        return value;
    }

    /// <summary>Channels summed at one frame, in 16-bit units: what release alignment compares.</summary>
    public int FrameSum(int frame)
    {
        int sum = 0, b = frame * Channels;
        if (_resident is { } whole && whole.TryAcquire())
        {
            var all = whole.Data;
            for (int c = 0; c < Channels; c++) sum += all[b + c];
            whole.Release();
            return sum;
        }
        var d = Data;
        if (b + Channels > d.Length && CueWindow is { } window && frame >= CueWindowStart)
        {
            // A sample read on demand, not in memory: the release alignment reads the frames kept at its cue point
            d = window;
            b = (frame - CueWindowStart) * Channels;
        }
        for (int c = 0; c < Channels; c++) sum += d[b + c];
        return sum;
    }

    // Measured on first use; Compressed() hands them over because a split sample cannot measure itself
    private (int, int, int)? _levels;

    /// <summary>Levels measured earlier (sample cache), so a compressed sample need not measure itself.</summary>
    internal (int Amplitude, int Derivative, int Peak)? PresetLevels { init => _levels = value; }


    /// <summary>
    /// Largest |channel sum|, |frame-to-frame change of it| and |single sample| (GrandOrgue's
    /// GetMaxAmplitudeAndDerivative). Computed once; the loader asks for it on its worker threads.
    /// </summary>
    public (int Amplitude, int Derivative, int Peak) Levels => _levels ??= ComputeLevels();

    /// <summary>
    /// The levels of frames held in an array (interleaved when stereo): what <see cref="Levels"/> gives for a sample whole in
    /// memory. One and two channels have their own loop (25 Dec 2026: an import spent more time here than coding the sample).
    /// </summary>
    public static (int Amplitude, int Derivative, int Peak) LevelsOf(ReadOnlySpan<short> data, int channels)
    {
        int amplitude = 0, derivative = 0, peak = 0, prev = 0;
        if (channels == 1)
        {
            for (int i = 0; i < data.Length; i++)
            {
                int f = data[i];
                amplitude = Math.Max(amplitude, Math.Abs(f));
                if (i != 0) derivative = Math.Max(derivative, Math.Abs(f - prev));
                prev = f;
            }
            return (amplitude, derivative, amplitude);
        }
        if (channels == 2)
        {
            data = data[..(data.Length & ~1)];
            for (int i = 0; i < data.Length; i += 2)
            {
                int l = data[i], r = data[i + 1], f = l + r;
                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                amplitude = Math.Max(amplitude, Math.Abs(f));
                if (i != 0) derivative = Math.Max(derivative, Math.Abs(f - prev));
                prev = f;
            }
            return (amplitude, derivative, peak);
        }
        for (int i = 0; i + channels <= data.Length; i += channels)
        {
            int f = 0;
            for (int c = 0; c < channels; c++)
            {
                f += data[i + c];
                peak = Math.Max(peak, Math.Abs((int)data[i + c]));
            }
            amplitude = Math.Max(amplitude, Math.Abs(f));
            if (i != 0) derivative = Math.Max(derivative, Math.Abs(f - prev));
            prev = f;
        }
        return (amplitude, derivative, peak);
    }

    private (int, int, int) ComputeLevels()
    {
        // Whole in its array: the plain measure. Otherwise (read on demand, a tail kept as Opus) frame by frame through the views
        if (_resident == null && Demand == null && Tail == null) return LevelsOf(Data, Channels);
        int amplitude = 0, derivative = 0, peak = 0, prev = 0;
        for (int i = 0; i < Frames; i++)
        {
            int f = FrameSum(i);
            for (int c = 0; c < Channels; c++) peak = Math.Max(peak, Math.Abs((int)Data[i * Channels + c]));
            amplitude = Math.Max(amplitude, Math.Abs(f));
            if (i != 0) derivative = Math.Max(derivative, Math.Abs(f - prev));
            prev = f;
        }
        return (amplitude, derivative, peak);
    }
}

public readonly record struct SampleLoop(int Start, int End);
