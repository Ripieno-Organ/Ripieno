namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The table of one synthetic pipe played live by the native engine (synth.rs, the layout of LiveTable.Make), read
/// once at load (22 Nov 2026, trial). Shared by every engine that plays the organ; the native memory goes when nothing
/// holds this object any more: the organ, and every engine that plays it (<see cref="SynthPool"/>) until the organ is
/// replaced there, so no block can still read it.
/// </summary>
public sealed class SynthTable
{
    private nint _handle;

    /// <summary>Reads <paramref name="bytes"/>; throws <see cref="InvalidDataException"/> when they are not a table the engine can play.</summary>
    public SynthTable(ReadOnlySpan<byte> bytes)
    {
        _handle = NativeAudio.NewSynthTable(bytes);
        if (_handle == 0) throw new InvalidDataException("tabella della canna sintetica non valida");
        (Rate, Channels, Harmonics, ReleaseFrames) = NativeAudio.SynthTableInfo(_handle);
    }

    internal nint Handle => _handle;

    public int Rate { get; }
    public int Channels { get; }
    public int Harmonics { get; }
    public int ReleaseFrames { get; }

    ~SynthTable()
    {
        nint table = Interlocked.Exchange(ref _handle, 0);
        if (table != 0) NativeAudio.FreeSynthTable(table);
    }
}

/// <summary>
/// The sounding states of one synthetic pipe for one engine (control side only): made here, never in a block, and
/// handed to the engine's pipe ahead of the notes, which take them there (keys.rs, <c>Pipe::take_synth</c>). A state
/// whose note ended goes back to the pipe there, by the block itself (10 Dec 2026: <c>Audio::give_back</c>), so between
/// two notes of a pipe there is nothing of .NET; here more are made when the engine says the pipe is short of them
/// (<see cref="NativeEngine.TakeLow"/>). Closed when the organ is replaced or the pipe changes table.
/// </summary>
internal sealed class SynthPool
{
    private bool _closed;

    /// <summary>
    /// States kept waiting in the engine's pipe, so a note does not wait for one (SYNTH_WANTED in keys.rs). Two: a key
    /// struck again finds the state of the note before still dying away, and making one costs more than starting three
    /// notes (23 Nov 2026: 3.6 µs against 1.2, hundreds of times in the block where a chord of the whole organ starts).
    /// </summary>
    private const int Wanted = 2;

    public SynthPool(SynthTable table) => Table = table;

    /// <summary>Kept alive by every pool, and so for as long as a voice of the organ may still read it.</summary>
    public SynthTable Table { get; }

    /// <summary>States waiting in the engine's pipe for a note.</summary>
    public int Ready => _pipe != 0 ? NativeAudio.ripieno_pipe_synth_waiting(_pipe) : 0;

    // The engine's pipe the states wait in (NativeOrgan.Pipe, NativeOrgan.NewPipe): one pool, one pipe
    private nint _pipe;

    /// <summary>The engine's <paramref name="pipe"/> is the pool's own from here on, and gets its first states.</summary>
    public void Fill(nint pipe)
    {
        _pipe = pipe;
        Fill();
    }

    /// <summary>Makes states and hands them to the pipe until <see cref="Wanted"/> wait there.</summary>
    public void Fill()
    {
        if (_closed || _pipe == 0) return;
        while (NativeAudio.ripieno_pipe_synth_waiting(_pipe) < Wanted)
        {
            nint voice = NativeAudio.NewSynthVoice(Table.Handle);
            if (voice == 0) return;
            if (NativeAudio.ripieno_pipe_synth_put(_pipe, voice) == 0)
            {
                NativeAudio.FreeSynthVoice(voice);
                return;
            }
        }
    }

    /// <summary>
    /// The organ is replaced, the pipe changes table or the engine stops: nothing more is handed over. What still
    /// sounds goes back to the pipe and is freed with it. <paramref name="drain"/>: the states waiting in the engine's
    /// pipe go now - only once no key still to be taken can start a note on that pipe (false: later, with
    /// <see cref="Drain"/>, or with the pipe itself when it is freed first).
    /// </summary>
    public void Close(bool drain)
    {
        _closed = true;
        if (drain) Drain();
    }

    /// <summary>The states waiting in the engine's pipe of a closed pool are taken out and freed; the pipe must still be there.</summary>
    public void Drain()
    {
        if (_pipe != 0)
            for (nint voice = NativeAudio.ripieno_pipe_synth_take(_pipe); voice != 0; voice = NativeAudio.ripieno_pipe_synth_take(_pipe))
                NativeAudio.FreeSynthVoice(voice);
        _pipe = 0;
    }
}
