using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Building;

/// <summary>A keyboard of the organ to build.</summary>
public sealed class SampleOrganManualSpec
{
    public string Name { get; set; } = "Manuale";
    public int FirstMidiNote { get; set; } = 36;
    public int KeyCount { get; set; } = 61;

    /// <summary>The pedalboard: GrandOrgue Manual000 and HasPedals=Y. At most one.</summary>
    public bool IsPedal { get; set; }
}

/// <summary>A stop of the organ to build: one scanned rank on one keyboard.</summary>
public sealed class SampleOrganStopSpec
{
    public ScannedRank Rank { get; set; } = new();

    /// <summary>Index of the keyboard in <see cref="SampleOrganSpec.Manuals"/>.</summary>
    public int ManualIndex { get; set; }

    /// <summary>Stop name; null = rank name and footage ("Principale 8'").</summary>
    public string? Name { get; set; }

    /// <summary>GrandOrgue HarmonicNumber; null = from the rank's footage (64 / feet, 8 when unknown).</summary>
    public int? HarmonicNumber { get; set; }
}

/// <summary>What <see cref="SampleFolderOrganBuilder"/> builds.</summary>
public sealed class SampleOrganSpec
{
    /// <summary>Folder the .organ will be saved in: every sample path is written relative to it.</summary>
    public string RootFolder { get; set; } = string.Empty;

    public string OrganName { get; set; } = "Nuovo organo";
    public List<SampleOrganManualSpec> Manuals { get; } = new();
    public List<SampleOrganStopSpec> Stops { get; } = new();

    /// <summary>
    /// Fill keys without a sample with the nearest sample, transposed with PitchTuning (at most
    /// <see cref="MaxBorrowSemitones"/> away). Off: those keys are silent (DUMMY).
    /// </summary>
    public bool BorrowNearestSample { get; set; }

    public int MaxBorrowSemitones { get; set; } = 12;

    /// <summary>Retune the samples whose pitch was measured from the audio to their key.</summary>
    public bool CorrectDetectedPitch { get; set; } = true;
}

/// <summary>The organ built and the messages for the user (Italian).</summary>
public sealed class SampleOrganBuildResult
{
    public GoOrgan Organ { get; init; } = new();
    public List<string> Warnings { get; } = new();
}
