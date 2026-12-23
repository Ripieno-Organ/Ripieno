namespace Ripieno.Player.Engine.Model;

/// <summary>Receives pipe on/off: the <see cref="Sound.SoundEngine"/> in the player, a recorder in tests.</summary>
public interface IPipeSink
{
    void PipeOn(int pipe);
    void PipeOff(int pipe);
}

/// <summary>
/// GrandOrgue's GORank: several stops may drive the same rank (borrowings, extensions); a pipe
/// sounds while at least one of them holds it, and is released when the last one lets go. Kept outside .NET
/// (<see cref="NativeConsole"/>, console.rs).
/// </summary>
public sealed class RankControl
{
    private readonly NativeConsole _console;

    internal RankControl(NativeConsole console, string name, int pipeCount, int firstGlobalPipe)
    {
        Name = name;
        PipeCount = pipeCount;
        FirstGlobalPipe = firstGlobalPipe;
        _console = console;
        Index = console.Build(NativeConsole.Rank, pipeCount, firstGlobalPipe);
    }

    /// <summary>Its number in the console.</summary>
    internal int Index { get; }

    public string Name { get; }
    public int PipeCount { get; }
    public int FirstGlobalPipe { get; }

    /// <summary>Makes a pipe of this rank a reference ("REF:m:s:p") to a pipe of another rank.</summary>
    internal void ForwardPipe(int pipe, RankControl target, int targetPipe) =>
        _console.Build(NativeConsole.Reference, Index, pipe, target.Index, targetPipe);

    public bool IsSounding(int pipe) => _console.Ask(NativeConsole.IsSounding, Index, pipe);
}
