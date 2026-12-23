namespace Ripieno.Core.Models.Go;

public class GoRank
{
    public string Name { get; set; } = "Rank";
    public int FirstMidiNoteNumber { get; set; } = 36;
    public int NumberOfLogicalPipes { get; set; }
    public int WindchestGroupIndex { get; set; } = 1;  // 1-based
    public float AmplitudeLevel { get; set; } = 100f;
    public float Gain { get; set; }
    public float PitchTuning { get; set; }
    public float PitchCorrection { get; set; }
    public int TrackerDelay { get; set; }
    public int HarmonicNumber { get; set; } = 8;
    public bool IsPercussive { get; set; }
    public bool HasIndependentRelease { get; set; }
    public bool AcceptsRetuning { get; set; } = true;
    public float MinVelocityVolume { get; set; } = 100f;
    public float MaxVelocityVolume { get; set; } = 100f;

    public List<GoPipe> Pipes { get; } = new();
}
