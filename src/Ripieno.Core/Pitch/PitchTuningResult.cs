namespace Ripieno.Core.Pitch;

public record PitchTuningResult
{
    public const double MaxCents = 1800.0;
    public const double MinCents = -1800.0;

    /// <summary>Pitch tuning in cents to apply to the pipe</summary>
    public double PitchTuningCents { get; init; }

    /// <summary>Whether the result is within GO's valid range (±1800 cents)</summary>
    public bool IsValid { get; init; } = true;

    /// <summary>Optional harmonic number override for this pipe (0 = use rank default)</summary>
    public int PipeHarmonicNumber { get; init; }

    /// <summary>Diagnostic message for logging/debugging</summary>
    public string DiagnosticMessage { get; init; } = string.Empty;

    public static PitchTuningResult NoTuning => new() { PitchTuningCents = 0, IsValid = true };

    public static PitchTuningResult Invalid(double cents, string reason) => new()
    {
        PitchTuningCents = cents,
        IsValid = false,
        DiagnosticMessage = reason
    };
}
