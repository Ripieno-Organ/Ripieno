namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's GOStop. A key of the manual reaches each referenced rank shifted by the stop's
/// own mapping: key k of the stop sounds pipe (k + FirstPipeNumber - FirstAccessibleKeyNumber). The keys are followed
/// outside .NET (<see cref="NativeConsole"/>, console.rs); here the stop is a drawstop that tells it when it goes on or off.
/// </summary>
public sealed class StopControl : Drawstop
{
    private readonly NativeConsole _console;
    private readonly int _id;

    internal StopControl(NativeConsole console, ManualControl manual, string name, DrawstopFunction function, int firstAccessiblePipeLogicalKeyNumber, int numberOfAccessiblePipes)
        : base(name, function)
    {
        FirstAccessiblePipeLogicalKeyNumber = Math.Max(1, firstAccessiblePipeLogicalKeyNumber);
        NumberOfAccessiblePipes = Math.Max(1, numberOfAccessiblePipes);
        _console = console;
        _id = console.Build(NativeConsole.Stop, manual.Index, FirstAccessiblePipeLogicalKeyNumber, NumberOfAccessiblePipes);
    }

    public int FirstAccessiblePipeLogicalKeyNumber { get; }
    public int NumberOfAccessiblePipes { get; }

    /// <summary>A noise of the set (blower, key or stop action) kept as a stop: Settings turns it on and off, not a knob.</summary>
    public bool IsNoise { get; init; }

    /// <param name="firstPipeNumber">1-based pipe of the rank under the first key</param>
    /// <param name="firstAccessibleKeyNumber">1-based key of the stop where the rank starts</param>
    internal void AddRank(RankControl rank, int firstPipeNumber, int pipeCount, int firstAccessibleKeyNumber)
    {
        _console.Build(NativeConsole.StopRank, _id, rank.Index, firstPipeNumber, pipeCount, firstAccessibleKeyNumber);
        _links.Add((rank, firstPipeNumber, pipeCount));
    }

    private readonly List<(RankControl Rank, int FirstPipe, int Count)> _links = [];

    /// <summary>The pipes its keys can sound, by their number in the whole organ (a REF: pipe as itself).</summary>
    public IEnumerable<int> GlobalPipes =>
        _links.SelectMany(l => Enumerable.Range(Math.Max(1, l.FirstPipe) - 1, Math.Max(0, Math.Min(l.Count, l.Rank.PipeCount - Math.Max(1, l.FirstPipe) + 1)))
            .Select(p => l.Rank.FirstGlobalPipe + p));

    /// <summary>A stop with a single one-pipe rank is an effect (bell, nightingale): it sounds while drawn.</summary>
    public bool IsForEffects => _console.Ask(NativeConsole.IsEffect, _id);

    protected override void OnStateChanged(bool on) => _console.Do(NativeConsole.StopSet, _id, on ? 1 : 0);
}

public sealed class TremulantControl : Drawstop
{
    private readonly Action<int, bool> _apply;

    public TremulantControl(string name, DrawstopFunction function, int index, Action<int, bool> apply) : base(name, function)
    {
        Index = index;
        _apply = apply;
    }

    /// <summary>0-based tremulant number, as the sound engine knows it.</summary>
    public int Index { get; }

    protected override void OnStateChanged(bool on) => _apply(Index, on);
}
