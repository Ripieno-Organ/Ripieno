namespace Ripieno.Player.Tests;

/// <summary>
/// What a piece of work allocates every time it is done: the one measure of the tests that want none on the audio thread.
/// .NET itself allocates once, a few hundred milliseconds after the start, when it compiles again the code that runs most (48 bytes,
/// none with DOTNET_TieredCompilation=0; 26 Dec 2026, GitHub's build): a single round could catch it, or not when another
/// test had warmed the same code. An allocation of the engine comes back in every round, that one never does.
/// </summary>
internal static class Allocations
{
    /// <summary>The bytes allocated on this thread by the round that allocated least: 0 as soon as one round has none.</summary>
    public static long EveryRound(Action round)
    {
        long least = long.MaxValue;
        for (int i = 0; i < 3 && least > 0; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            round();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }
}
