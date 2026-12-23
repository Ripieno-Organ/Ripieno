namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// A tremulant as the audio thread sees it. A synth tremulant modulates the amplitude of its
/// windchests; a wave tremulant only switches new notes to the samples recorded with tremulant.
/// </summary>
public sealed record TremulantSettings(bool IsWave, int PeriodMs, int StartRate, int StopRate, int AmpModDepth)
{
    /// <summary>Seconds to reach full depth: the ODF rate 1..100, 8 (GrandOrgue default) = a quarter second.</summary>
    public float StartSeconds => 2f / Math.Max(1, StartRate);
    public float StopSeconds => 2f / Math.Max(1, StopRate);
}
