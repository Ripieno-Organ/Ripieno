namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// The frames of a whole sample read on demand, as this side sees them while it holds the sample
/// (<see cref="SampleData.Hold"/>). The memory is the native decoders' (decoders.rs; 12 Dec 2026): they decode into
/// it, the engine's voices read it there, and it goes back to the PC without the collector knowing of it (14 Nov
/// 2026: as arrays these samples filled its heap, and every collection of it was a click). This is only a view:
/// it frees nothing.
/// <para>
/// A reader takes it with <see cref="TryAcquire"/> (refused once the hold is over) and lets it go with
/// <see cref="Release"/>; <see cref="Retire"/>, called when the last hold ends, waits for the readers still inside,
/// and only then the decoders are told they may give the sample back.
/// </para>
/// </summary>
public sealed unsafe class NativeSamples
{
    private const int Retired = 1 << 30;

    private readonly short* _data;
    private readonly byte* _low;
    private int _state;   // readers, plus Retired once the hold is over

    /// <param name="length">Samples (frames times channels).</param>
    /// <param name="low">The low 8 bits of 24-bit material, or null.</param>
    internal NativeSamples(short* data, byte* low, int length)
    {
        _data = data;
        _low = low;
        Length = length;
    }

    public int Length { get; }

    public bool HasLow => _low != null;

    /// <summary>The top 16 bits of every sample, interleaved when stereo.</summary>
    public Span<short> Data => new(_data, Length);

    /// <summary>The low 8 bits (unsigned); empty for 16-bit material.</summary>
    public Span<byte> Low => _low == null ? default : new(_low, Length);

    public long Bytes => (long)Length * (sizeof(short) + (_low == null ? 0 : 1));

    /// <summary>A reader takes it; false when the hold is over (the reader goes on with the sample's start).</summary>
    public bool TryAcquire()
    {
        while (true)
        {
            int s = Volatile.Read(ref _state);
            if ((s & Retired) != 0) return false;
            if (Interlocked.CompareExchange(ref _state, s + 1, s) == s) return true;
        }
    }

    /// <summary>The reader that took it lets it go.</summary>
    public void Release() => Interlocked.Decrement(ref _state);

    /// <summary>The hold is over: no new reader, and the ones inside are waited for (each reads a few samples).</summary>
    internal void Retire()
    {
        Interlocked.Or(ref _state, Retired);
        var spin = new SpinWait();
        while (Volatile.Read(ref _state) != Retired) spin.SpinOnce();
    }
}
