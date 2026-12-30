namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's GOCoupler (normal type). It copies the keys of its manual onto the destination
/// manual, shifted by DestinationKeyshift. Whether it also forwards what OTHER couplers brought to
/// its manual is decided by those couplers' CoupleToSubsequent... flags, as in GrandOrgue.
/// A UnisonOff coupler instead silences the manual's own keys while keeping coupled ones.
/// The keys are followed outside .NET (<see cref="NativeConsole"/>, console.rs); here the coupler is a drawstop that
/// tells it when it goes on or off.
/// </summary>
public sealed class CouplerControl : Drawstop
{
    private readonly NativeConsole _console;
    private readonly int _id;

    internal CouplerControl(NativeConsole console, string name, DrawstopFunction function, ManualControl source, ManualControl? destination,
        bool unisonOff, int destinationKeyshift, int firstMidiNote, int numberOfKeys, CoupleFlags flags,
        CouplerKind kind = CouplerKind.Normal, bool unisonOffKeysOnly = false)
        : base(name, function)
    {
        // A coupler whose destination is missing acts as a unison off, as it always has here
        UnisonOff = unisonOff || destination == null;
        Flags = unisonOff ? default : flags;
        IsIntermanual = !UnisonOff && destination != source;
        Kind = UnisonOff ? CouplerKind.Normal : kind;
        _console = console;
        Source = source;
        Destination = UnisonOff ? null : destination;
        Keyshift = destinationKeyshift;
        int from = Math.Max(0, firstMidiNote - source.FirstLogicalKeyMidiNote), to = Math.Min(source.LogicalKeyCount, from + Math.Max(0, numberOfKeys));
        KeysServed = Math.Max(0, to - from) / (double)source.LogicalKeyCount;
        int extra = (Kind == CouplerKind.Bass ? BassBit : 0) | (Kind == CouplerKind.Melody ? MelodyBit : 0)
            | (UnisonOff && unisonOffKeysOnly ? KeysOnlyBit : 0);
        _id = console.Build(NativeConsole.Coupler, source.Index, UnisonOff ? -1 : destination!.Index, UnisonOff ? 1 : 0,
            destinationKeyshift, firstMidiNote, numberOfKeys, Bits(Flags) | extra);
    }

    public bool UnisonOff { get; }
    public CouplerKind Kind { get; }

    /// <summary>The manual whose keys it copies.</summary>
    public ManualControl Source { get; }

    /// <summary>The manual that sounds; null for a unison off.</summary>
    public ManualControl? Destination { get; }

    /// <summary>Semitones the copied keys are moved by (12 = the octave above).</summary>
    public int Keyshift { get; }

    /// <summary>How much of its keyboard it copies, 0..1.</summary>
    public double KeysServed { get; }

    /// <summary>console.rs COUPLER_BASS / COUPLER_MELODY / UNISON_OFF_KEYS_ONLY, beside the CoupleToSubsequent flags.</summary>
    private const int BassBit = 32, MelodyBit = 64, KeysOnlyBit = 128;
    public CoupleFlags Flags { get; }
    public bool IsIntermanual { get; }

    /// <summary>console.rs FLAG_*.</summary>
    private static int Bits(CoupleFlags f) =>
        (f.UnisonIntermanual ? 1 : 0) | (f.UpwardIntermanual ? 2 : 0) | (f.DownwardIntermanual ? 4 : 0)
        | (f.UpwardIntramanual ? 8 : 0) | (f.DownwardIntramanual ? 16 : 0);

    protected override void OnStateChanged(bool on) => _console.Do(NativeConsole.CouplerSet, _id, on ? 1 : 0);
}

/// <summary>GrandOrgue's CouplerType: a bass coupler passes on only the lowest key held, a melody coupler only the highest.</summary>
public enum CouplerKind { Normal, Bass, Melody }

public readonly record struct CoupleFlags(
    bool UnisonIntermanual, bool UpwardIntermanual, bool DownwardIntermanual,
    bool UpwardIntramanual, bool DownwardIntramanual);
