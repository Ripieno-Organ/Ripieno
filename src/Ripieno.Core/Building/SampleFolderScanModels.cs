namespace Ripieno.Core.Building;

/// <summary>How the MIDI note of a sample was found.</summary>
public enum SampleNoteSource
{
    /// <summary>Number or note name in the file name ("036-c.wav", "C2.wav").</summary>
    FileName,
    /// <summary>MIDI unity note of the WAV's smpl chunk.</summary>
    WavUnityNote,
    /// <summary>Pitch measured from the audio (slow; optional).</summary>
    PitchDetection,
}

/// <summary>Options of <see cref="SampleFolderScanner"/>.</summary>
public sealed class SampleFolderScanOptions
{
    /// <summary>
    /// Measure the pitch of files whose note neither the name nor the smpl chunk gives. Slow on big
    /// sets: when false those files stay in <see cref="ScannedRank.PendingFiles"/> and can be
    /// resolved later with <see cref="SampleFolderScanner.ResolvePendingByPitch"/>.
    /// </summary>
    public bool DetectPitch { get; set; } = true;

    /// <summary>Pitch of A4 used to turn a measured frequency into a note (440 Hz).</summary>
    public double ReferencePitchHz { get; set; } = 440.0;

    /// <summary>Read the smpl chunk's unity note when the name gives no note.</summary>
    public bool UseWavUnityNote { get; set; } = true;
}

/// <summary>One key of a scanned rank: its attack sample and the releases mapped to it.</summary>
public sealed class ScannedNote
{
    /// <summary>MIDI note of the KEY the pipe is drawn on (not its sounding pitch).</summary>
    public int MidiNote { get; init; }

    /// <summary>Absolute path of the attack (sustain) sample.</summary>
    public string AttackPath { get; init; } = string.Empty;

    /// <summary>Absolute paths of the release samples of the same note.</summary>
    public List<string> ReleasePaths { get; } = new();

    public SampleNoteSource Source { get; init; }

    /// <summary>
    /// Cents the sample sounds above the ideal pitch of its key (equal temperament at the reference
    /// pitch, times the rank's harmonic). Measured for <see cref="SampleNoteSource.PitchDetection"/>,
    /// the smpl pitch fraction for <see cref="SampleNoteSource.WavUnityNote"/>, null otherwise.
    /// </summary>
    public double? CentsOffset { get; init; }

    /// <summary>Measured frequency in Hz (pitch detection only).</summary>
    public double? DetectedHz { get; init; }
}

/// <summary>A folder that directly holds WAV files: one candidate rank.</summary>
public sealed class ScannedRank
{
    /// <summary>Folder name made readable, without the footage.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Footage as written for the user ("8'", "2 2/3'"), empty when the name has none.</summary>
    public string FootageText { get; set; } = string.Empty;

    /// <summary>Footage in feet, null when the folder name states none (then 8' is assumed).</summary>
    public double? Footage { get; set; }

    /// <summary>GrandOrgue HarmonicNumber from the footage (64 / feet), 8 when unknown.</summary>
    public int HarmonicNumber => SampleNaming.HarmonicNumberFromFootage(Footage ?? 8);

    /// <summary>Absolute path of the folder holding the attack samples.</summary>
    public string FolderPath { get; set; } = string.Empty;

    /// <summary>Folder relative to the scanned root, with backslashes ("." for the root itself).</summary>
    public string RelativeFolder { get; set; } = string.Empty;

    /// <summary>Notes by MIDI key number.</summary>
    public SortedDictionary<int, ScannedNote> Notes { get; } = new();

    /// <summary>WAV files whose note is still unknown (pitch detection disabled or failed).</summary>
    public List<string> PendingFiles { get; } = new();

    /// <summary>Release files of the rank, attached to their attack once its note is known.</summary>
    internal List<ReleaseCandidate> Releases { get; } = new();

    /// <summary>Messages for the user, in Italian.</summary>
    public List<string> Warnings { get; } = new();

    public int? FirstNote => Notes.Count > 0 ? Notes.Keys.First() : null;
    public int? LastNote => Notes.Count > 0 ? Notes.Keys.Last() : null;

    /// <summary>Keys between the first and the last note that have no sample.</summary>
    public IReadOnlyList<int> Gaps
    {
        get
        {
            if (Notes.Count == 0) return Array.Empty<int>();
            var gaps = new List<int>();
            for (int n = FirstNote!.Value; n <= LastNote!.Value; n++)
                if (!Notes.ContainsKey(n)) gaps.Add(n);
            return gaps;
        }
    }

    public override string ToString() =>
        FootageText.Length > 0 ? $"{Name} {FootageText}" : Name;
}

/// <summary>A release file and what is known of its note so far.</summary>
internal sealed class ReleaseCandidate
{
    public string Path { get; init; } = string.Empty;
    /// <summary>File name without extension and release marker, to pair it with an attack of the same name.</summary>
    public string StemKey { get; init; } = string.Empty;
    public int? Note { get; set; }
    public bool Attached { get; set; }
}

/// <summary>Result of scanning a sample folder.</summary>
public sealed class SampleFolderScanResult
{
    public string RootFolder { get; init; } = string.Empty;
    public List<ScannedRank> Ranks { get; } = new();

    /// <summary>Messages that concern no single rank, in Italian.</summary>
    public List<string> Warnings { get; } = new();
}
