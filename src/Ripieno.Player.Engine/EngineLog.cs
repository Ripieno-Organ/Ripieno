namespace Ripieno.Player.Engine;

/// <summary>
/// Where the engine reports what it swallowed (a cache it could not write, a reverb file it could not
/// load, a damaged Opus packet): the player points <see cref="Sink"/> at its audio log, so nothing
/// that went wrong while playing stays only in a comment. Null = silent (tests, the CLI).
/// </summary>
public static class EngineLog
{
    public static Action<string, Exception>? Sink { get; set; }

    /// <summary>Reports an error with where it happened; never throws.</summary>
    public static void Report(string where, Exception ex)
    {
        try { Sink?.Invoke(where, ex); }
        catch (Exception) { }
    }
}
