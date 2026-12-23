namespace Ripieno.Player.Services;

/// <summary>Sound enrichment levels a user can pick for an organ.</summary>
public enum EnrichmentLevel
{
    /// <summary>The set as recorded: no reverb, no simulated stereo, no release extension, no loop smoothing.</summary>
    Spento,
    /// <summary>Only what the analysis says the set lacks (what is turned on by itself at the first load).</summary>
    Naturale,
    /// <summary>Everything: a church even for a set with its own room (lower), full stereo width, longer releases, smooth loops.</summary>
    Ricco,
}
