namespace Ripieno.Player.Engine.Sound;

/// <summary>The sounding part of a loaded organ: every pipe, indexed as the organ model numbers them.</summary>
public sealed class OrganSound
{
    /// <summary>Null for DUMMY pipes and pipes whose samples could not be loaded.</summary>
    public required PipeSound?[] Pipes { get; init; }
    public required int WindchestCount { get; init; }

    /// <summary>The microphones of a set recorded with several (labels of <see cref="Model.PerspectiveFinder"/>), empty otherwise.</summary>
    public IReadOnlyList<string> Microphones { get; set; } = [];
    public TremulantSettings[] Tremulants { get; init; } = [];

    /// <summary>
    /// The wind the organ brings with it (a Hauptwerk organ's compartments and the air of its pipes, <see cref="WindNetwork"/>);
    /// null = none, and the engine's classic wind as ever.
    /// </summary>
    public OrganWind? Wind { get; init; }

    /// <summary>For each windchest, the tremulants (0-based) acting on it.</summary>
    public required int[][] WindchestTremulants { get; init; }

    /// <summary>
    /// Index in <see cref="Pipes"/> of Ripieno's own blower (<see cref="SyntheticBlower"/>), added at the end of every organ
    /// (-1 only for <see cref="Empty"/>). The engine plays it for a set without a recorded blower when asked
    /// (<see cref="SoundEngine.SyntheticBlowerOn"/>), and for any organ during the preview in the settings.
    /// </summary>
    public int SyntheticBlower { get; init; } = -1;

    /// <summary>The set has a recorded blower noise of its own: Ripieno's plays only in the preview.</summary>
    public bool OwnBlower { get; init; }

    /// <summary>
    /// Index in <see cref="Pipes"/> of the first of Ripieno's drawstop noises (<see cref="SyntheticStopAction.Pipes"/>, the
    /// pulls then the pushes), added after its blower (-1 when there are none). Played by <see cref="SoundEngine.StopAction"/>.
    /// </summary>
    public int SyntheticStopActions { get; init; } = -1;

    /// <summary>The set has recorded drawstop noises of its own: Ripieno's are never played.</summary>
    public bool OwnStopActions { get; init; }

    /// <summary>A pipe Ripieno added to the organ (its blower, its drawstop noises), not one of the set.</summary>
    public bool IsRipienos(int pipe) =>
        pipe == SyntheticBlower || SyntheticStopActions >= 0 && pipe >= SyntheticStopActions && pipe < SyntheticStopActions + SyntheticStopAction.PipeCount;

    private int _revision;

    /// <summary>Raised by <see cref="Remeasured"/>.</summary>
    internal int Revision => Volatile.Read(ref _revision);

    /// <summary>
    /// Something an engine copies when the organ is installed (<see cref="NativeOrgan"/>) was set on the pipes after
    /// the load: their gain, how the releases cut short go on, the smoothing of the loops. The engines playing the
    /// organ take it again. Called by whoever measures (<see cref="ReleaseExtension"/>, <see cref="LoopSmoothing"/>,
    /// <see cref="MicrophoneSimulation.TrimFeed"/>).
    /// </summary>
    public void Remeasured() => Interlocked.Increment(ref _revision);

    /// <summary>No pipes: what the engine plays between two organs.</summary>
    public static OrganSound Empty { get; } = new() { Pipes = [], WindchestCount = 1, WindchestTremulants = [[]] };
}
