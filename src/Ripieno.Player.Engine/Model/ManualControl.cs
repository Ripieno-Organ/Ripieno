namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's GOManual: a keyboard of the organ, its stops and couplers. What its keys sound - the player's own
/// key and the couplers that land here, GrandOrgue's velocities - is worked out outside .NET
/// (<see cref="NativeConsole"/>, console.rs); here a key is handed over and the keys that moved are told
/// (<see cref="KeyChanged"/>).
/// </summary>
public sealed unsafe class ManualControl
{
    private readonly NativeConsole _console;
    private int* _keys;

    internal ManualControl(NativeConsole console, string name, int logicalKeys, int firstAccessibleLogicalKey, int firstAccessibleMidiNote, int accessibleKeys)
    {
        Name = name;
        LogicalKeyCount = Math.Max(1, logicalKeys);
        FirstAccessibleLogicalKey = Math.Max(1, firstAccessibleLogicalKey);
        FirstAccessibleMidiNote = firstAccessibleMidiNote;
        AccessibleKeyCount = Math.Max(1, accessibleKeys);
        _console = console;
        Index = console.Add(this);
    }

    /// <summary>A keyboard only drawn (not part of an organ) that still shows the keys pressed on it.</summary>
    public static ManualControl Drawn(string name, int keys, int firstMidiNote)
    {
        var console = new NativeConsole(null);
        var manual = new ManualControl(console, name, keys, 1, firstMidiNote, keys);
        console.Complete();
        return manual;
    }

    /// <summary>Its number in the console.</summary>
    internal int Index { get; }

    public string Name { get; }
    public int LogicalKeyCount { get; }
    public int FirstAccessibleLogicalKey { get; }
    public int FirstAccessibleMidiNote { get; }
    public int AccessibleKeyCount { get; }

    /// <summary>MIDI note of logical key 1 (GOManual::GetFirstLogicalKeyMIDINoteNumber).</summary>
    public int FirstLogicalKeyMidiNote => FirstAccessibleMidiNote - FirstAccessibleLogicalKey + 1;

    public List<StopControl> Stops { get; } = new();
    public List<CouplerControl> Couplers { get; } = new();
    public List<TremulantControl> Tremulants { get; } = new();
    public List<SwitchControl> Switches { get; } = new();

    /// <summary>
    /// What the organist can pull on this division. Read-only drawstops follow a switch: the
    /// switch is the knob, so only that is shown. Noises of the set are no knobs either.
    /// </summary>
    public IEnumerable<Drawstop> PullableDrawstops =>
        Stops.Where(s => !s.IsNoise).Cast<Drawstop>().Concat(Couplers).Concat(Tremulants).Concat(Switches).Where(d => !d.IsReadOnly);

    /// <summary>Raised when a key (logical, 0-based) changes what it shows: pressed or driven by a coupler.</summary>
    public event Action<ManualControl, int>? KeyChanged;

    internal void RaiseKeyChanged(int key) => KeyChanged?.Invoke(this, key);

    /// <summary>The console is whole: the keys can be read.</summary>
    internal void Completed() => _keys = _console.Keys(Index);

    /// <summary>A key played on this manual, from the screen or a piece (a MIDI keyboard plays it natively). Velocity 0 = released.</summary>
    public void SetMidiNoteState(int midiNote, int velocity) => _console.Do(NativeConsole.Note, Index, midiNote, velocity);

    /// <summary>True while the logical key (0-based) is down, by the player or through a coupler.</summary>
    public bool IsKeyDown(int logicalKey)
    {
        bool down = _keys != null && (uint)logicalKey < (uint)LogicalKeyCount && Volatile.Read(ref _keys[logicalKey]) > 0;
        GC.KeepAlive(_console);   // the keys are the console's memory
        return down;
    }

    /// <summary>Releases every key the player holds on this manual (panic, organ change).</summary>
    public void ReleaseAll() => _console.Do(NativeConsole.Release, Index);

    public override string ToString() => Name;
}
