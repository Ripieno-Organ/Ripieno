namespace Ripieno.Player.Engine.Sound;

/// <summary>A reverb chosen for a set: the room as the per-organ settings name it, its level and what to tell the player.</summary>
/// <param name="Room">"Bundled:&lt;file&gt;" for a real church of the catalogue, else a synthetic kind.</param>
public sealed record ReverbChoice(string Room, double WetDb, string Description);

/// <summary>
/// The automatic sound enrichment: from what <see cref="SampleSetAnalyzer"/> found, what to add.
/// Decides only; applying it (once per organ, never over a choice made by hand) is up to the player.
/// </summary>
public static class SoundEnrichment
{
    public const string BundledPrefix = ImpulseResponseCatalog.BundledPrefix;

    /// <summary>A parish church: enough room for a dry set without drowning it.</summary>
    public const double TargetRt60 = 2.0;
    public const double DryWetDb = -6;

    /// <summary>Reverb level on a set that has its own room (level Ricco only): a touch, not a second church.</summary>
    public const double OwnRoomWetDb = -14;

    /// <summary>Simulated stereo width for a mono set: wide, but the treble stays near the middle.</summary>
    public const double MonoStereoWidth = 0.7;

    /// <summary>
    /// A church for a dry set (no room in its releases); null when the set already has its room or
    /// was not measured, unless <paramref name="evenWithItsOwnRoom"/> (level Ricco: then lower).
    /// Picks the bundled church closest to <see cref="TargetRt60"/>, else the synthetic "Chiesa".
    /// </summary>
    public static ReverbChoice? ChooseReverb(SampleSetAnalysis? analysis, IReadOnlyList<BundledRoom> rooms,
        bool evenWithItsOwnRoom = false)
    {
        bool dry = analysis?.Acoustics == SetAcoustics.Dry;
        if (!dry && !evenWithItsOwnRoom) return null;
        double wetDb = dry ? DryWetDb : OwnRoomWetDb;
        string why = dry ? L.F("il set è registrato senza ambiente (coda {0:0.0} s)", analysis!.ReverbSeconds) : L.T("è stato scelto il livello Ricco");
        var church = rooms
            .Where(r => r.Category.Contains("church", StringComparison.OrdinalIgnoreCase) && r.Rt60 > 0)
            .OrderBy(r => Math.Abs(r.Rt60 - TargetRt60))
            .FirstOrDefault();
        return church == null
            ? new ReverbChoice("Chiesa", wetDb, L.F("riverbero di chiesa, perché {0}", why))
            : new ReverbChoice(BundledPrefix + church.File, wetDb, L.F("riverbero «{0}», perché {1}", L.T(church.DisplayName), why));
    }

    /// <summary>
    /// Width of the simulated stereo: always on (30 Oct 2026, the user's choice). The pan touches mono samples only,
    /// so on a stereo set it changes nothing and on a mono one, or a stereo one loaded as mono, it spreads the pipes:
    /// better or equal, never worse, whatever the analysis says or whether it ran at all.
    /// </summary>
    public static double ChooseStereoWidth() => MonoStereoWidth;
}
