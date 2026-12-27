using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Model;

/// <summary>console.rs ConsoleEvent.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeConsoleEvent
{
    public int Kind, A, B;
}

/// <summary>
/// The console outside .NET (native\ripieno-audio, console.rs; 10 Dec 2026): which pipes a key sounds - manuals,
/// couplers, stops, ranks, GrandOrgue's rules - is worked out there, so a key played on a MIDI keyboard reaches the
/// engine without waiting for .NET (<see cref="Midi.MidiRouter"/>). <see cref="ManualControl"/>,
/// <see cref="StopControl"/>, <see cref="CouplerControl"/> and <see cref="RankControl"/> describe themselves to it
/// and ask it; what it did comes back here as events (<see cref="Drain"/>): the keys that moved, and the pipes when
/// no engine is attached (a recorder in the tests, an engine given as a plain <see cref="IPipeSink"/>).
/// </summary>
internal sealed unsafe class NativeConsole
{
    // ripieno_console_build
    public const int Rank = 0, Manual = 1, Stop = 2, StopRank = 3, Coupler = 4, Reference = 5;
    private const int Done = 6;
    // ripieno_console_do
    public const int Note = 0, StopSet = 1, CouplerSet = 2, Release = 3, IsEffect = 4, IsSounding = 5;
    private const int PipeOn = 0, PipeOff = 1, Key = 2;

    private nint _handle;
    private readonly IPipeSink? _sink;
    private readonly List<ManualControl> _manuals = new();

    public NativeConsole(IPipeSink? sink)
    {
        NativeAudio.EnsureReady();
        _handle = NativeAudio.ripieno_console_new();
        _sink = sink;
    }

    ~NativeConsole()
    {
        // 0 when it was never made (no engine beside the program): a throw here would end the whole program
        if (_handle != 0) NativeAudio.ripieno_console_free(_handle);
        _handle = 0;
    }

    /// <summary>For the native code that plays it (the MIDI router, an engine); valid while this object lives.</summary>
    internal nint Handle => _handle;

    /// <summary>Adds a part while the console is built; its number there.</summary>
    public int Build(int what, int a = 0, int b = 0, int c = 0, int d = 0, int e = 0, int f = 0, int g = 0)
    {
        int id = NativeAudio.ripieno_console_build(_handle, what, a, b, c, d, e, f, g);
        GC.KeepAlive(this);
        return id;
    }

    public int Add(ManualControl manual)
    {
        _manuals.Add(manual);
        return Build(Manual, manual.LogicalKeyCount, manual.FirstAccessibleLogicalKey, manual.FirstAccessibleMidiNote, manual.AccessibleKeyCount);
    }

    /// <summary>Every part is in: the per-key tables are made.</summary>
    public void Complete()
    {
        Build(Done);
        foreach (var m in _manuals) m.Completed();
    }

    /// <summary>A key, a stop or a coupler moved by this side; the events it caused are raised before returning.</summary>
    public void Do(int what, int a, int b = 0, int c = 0)
    {
        NativeAudio.ripieno_console_do(_handle, what, a, b, c);
        Drain();
    }

    public bool Ask(int what, int a, int b = 0)
    {
        bool yes = NativeAudio.ripieno_console_do(_handle, what, a, b, 0) != 0;
        GC.KeepAlive(this);
        return yes;
    }

    public int* Keys(int manual)
    {
        int* keys = NativeAudio.ripieno_console_keys(_handle, manual);
        GC.KeepAlive(this);
        return keys;
    }

    /// <summary>The pipes go straight to this native engine (0 = back here, as events).</summary>
    public void Attach(nint engine)
    {
        NativeAudio.ripieno_console_attach(_handle, engine, 0);
        GC.KeepAlive(this);
    }

    /// <summary>Lets go of <paramref name="engine"/> if it is the one attached: it is about to be freed.</summary>
    public void Detach(nint engine)
    {
        if (engine != 0) NativeAudio.ripieno_console_attach(_handle, 0, engine);
        GC.KeepAlive(this);
    }

    /// <summary>Global numbers of the pipes held on now (references excluded: their target rank lists them).</summary>
    public List<int> SoundingPipes()
    {
        int count = NativeAudio.ripieno_console_sounding(_handle, null, 0);
        var pipes = new int[count];
        fixed (int* p = pipes) count = Math.Min(count, NativeAudio.ripieno_console_sounding(_handle, p, pipes.Length));
        GC.KeepAlive(this);
        return pipes.Take(count).ToList();
    }

    /// <summary>
    /// Raises what the console did since the last call: also the keys the native MIDI input played, which nobody
    /// here has heard of yet. Called by whoever holds the organ's lock.
    /// </summary>
    public void Drain()
    {
        const int Room = 128;
        NativeConsoleEvent* events = stackalloc NativeConsoleEvent[Room];
        int n;
        do
        {
            n = NativeAudio.ripieno_console_drain(_handle, events, Room);
            for (int i = 0; i < n; i++)
            {
                var e = events[i];
                if (e.Kind == PipeOn) _sink?.PipeOn(e.A);
                else if (e.Kind == PipeOff) _sink?.PipeOff(e.A);
                else if (e.Kind == Key && (uint)e.A < (uint)_manuals.Count) _manuals[e.A].RaiseKeyChanged(e.B);
            }
        }
        while (n == Room);
        GC.KeepAlive(this);
    }
}
