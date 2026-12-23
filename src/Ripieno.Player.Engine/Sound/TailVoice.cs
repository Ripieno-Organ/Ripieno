using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// A voice of the native engine that plays a release with a compressed tail (<see cref="Samples.OpusTail"/>): the one
/// kind of voice the control side still follows (10 Dec 2026; until then it kept a mirror of every voice). The
/// engine starts the release on the raw start of the sample and says so (back.rs, EVENT_TAIL_BORN); here the tail is
/// decoded ahead (<see cref="TailJob"/>) and handed to the voice plan after plan as it grows. A pause of .NET can
/// only reach the far end of a long release: the raw start covers the first moments.
/// Frame numbers stay those of the sample. Used again for another voice once let go (<see cref="Begin"/>): following a
/// tail allocates nothing.
/// </summary>
internal sealed class TailVoice
{
    public int Slot { get; private set; }
    public uint Generation { get; private set; }
    public TailJob Job { get; private set; } = null!;

    private int _end;      // exclusive end of the sample
    private int _offset;            // the sample frame what the voice reads now starts at
    private bool _inTail;
    // The decoded tail is an array the engine reads through a pointer: pinned while this voice plays it
    private GCHandle _pin;

    /// <summary>First frame not readable yet: the end of the raw frames, then of what is decoded.</summary>
    public int ReadEnd { get; private set; }

    /// <summary>The voice reads the decoded buffer (before: the raw start of the sample).</summary>
    public bool InTail => _inTail;

    /// <summary>The array pinned for the engine (null before the voice is in its tail).</summary>
    public object? Pinned => _pin.IsAllocated ? _pin.Target : null;

    /// <summary>Follows the voice of <paramref name="slot"/>, <paramref name="n"/> as it was published, its tail decoded by <paramref name="job"/>.</summary>
    public TailVoice Begin(int slot, in NativeVoice n, TailJob job)
    {
        Slot = slot;
        Generation = n.Generation;
        Job = job;
        _end = n.End;
        _offset = n.Offset;
        ReadEnd = n.ReadEnd;
        _inTail = false;
        return this;
    }

    /// <summary>
    /// The voice in the plan of the next block, at <paramref name="pos"/> now: where its decoded frames are and how
    /// far. False while it still plays the raw start (nothing to tell).
    /// </summary>
    public unsafe bool Plan(ref NativePlanEntry e, double pos)
    {
        int available = Job.Available;
        if (!_inTail)
        {
            // Switch while the position is inside the overlap, a whole block's travel before the raw frames run out
            int tailBase = Job.Tail.BufferBase;
            if (available <= 0 || (int)pos < tailBase + 8 || Job.Buffer is not { Length: > 0 } buffer) return false;
            _pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            _offset = tailBase;
            _inTail = true;
        }
        ReadEnd = Math.Min(_end, _offset + available);
        e = new NativePlanEntry
        {
            Slot = Slot, Generation = Generation, Data = (short*)_pin.AddrOfPinnedObject(),
            Orders = NativePlanEntry.Feed, Offset = _offset, ReadEnd = ReadEnd,
        };
        return true;
    }

    /// <summary>
    /// The voice has ended (or its organ went): the decoding stops and the buffer is let go, once a block has taken a
    /// plan made after this - the block being rendered may still read it.
    /// </summary>
    public void LetGo(LaterReleases later)
    {
        later.Add(Job);
        if (_pin.IsAllocated) later.Add(_pin, default);
        _pin = default;
        Job = null!;
    }
}

/// <summary>A voice of the engine as it was last published, for the tests and for whoever asks what is sounding.</summary>
internal readonly record struct VoiceNow(bool Active, bool IsRelease, bool Stolen, int Pipe, double Pos, int End, float Fade, float FadeDelta, float Decay, float LastPeak);
