namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The numbers of the engine's load governor that this side shows or tests by. The governor itself - the levels, the
/// cost model, which voices go - lives in the native engine (native\ripieno-audio, governor.rs, since 10 Dec 2026:
/// it sees the voices of the very block it governs and goes on while .NET is stopped); these are read from there.
/// </summary>
public static class LoadGovernor
{
    private static readonly double[] Numbers = Read();

    private static unsafe double[] Read()
    {
        NativeAudio.EnsureReady();
        var numbers = new double[5];
        fixed (double* n = numbers) NativeAudio.ripieno_governor_numbers(n);
        return numbers;
    }

    /// <summary>The highest level (0 = full quality).</summary>
    public static int MaxLevel => (int)Numbers[0];

    /// <summary>Never fewer voices than this are budgeted: a few notes must always sound whole.</summary>
    public static int MinVoiceBudget => (int)Numbers[1];

    /// <summary>Load of a block the voice budget aims at.</summary>
    public static double TargetLoad => Numbers[2];

    /// <summary>The level comes back down when the smoothed load stays below this.</summary>
    public static double CalmLoad => Numbers[3];

    /// <summary>What a voice costs with the 32-tap filter over the 16-tap one; the cost of a voice is kept in 16-tap units.</summary>
    public static double FineCost => Numbers[4];
}

/// <summary>What the engine's load governor said after the last block (diagnostics, the bench, the log).</summary>
/// <param name="Level">0 = full quality; above, how far it is reducing.</param>
/// <param name="LoadPerVoice">Share of a block one voice costs with the 16-tap filter; 0 until learnt.</param>
/// <param name="BaseLoad">Share of a block that does not depend on the voices.</param>
/// <param name="LateBlocks">Blocks that took longer than they last (each a likely crackle).</param>
/// <param name="Stalls">Late blocks the voices do not explain: the system paused the audio.</param>
/// <param name="Stolen">Voices faded out early to keep within the budget.</param>
/// <param name="Predictions">Times the level went up on a forecast, before any late block.</param>
/// <param name="VoiceLimit">Voices it lets a block mix now; int.MaxValue = any.</param>
/// <param name="LastWasStall">The last block was a stall.</param>
/// <param name="Polyphase">The interpolation the last block was mixed with: 0 = Hermite, 1 = 16 taps, 2 = 32 taps.</param>
public readonly record struct GovernorState(int Level, double SmoothedLoad, double PeakLoad, double LoadPerVoice, double BaseLoad,
    long LateBlocks, long Stalls, long Stolen, long Predictions, int VoiceLimit, bool LastWasStall, int Polyphase)
{
    public static readonly GovernorState None = new(0, 0, 0, 0, 0, 0, 0, 0, 0, int.MaxValue, false, 0);
}
