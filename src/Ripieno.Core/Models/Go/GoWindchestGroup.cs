namespace Ripieno.Core.Models.Go;

public class GoWindchestGroup
{
    public string Name { get; set; } = "WindchestGroup";
    public float AmplitudeLevel { get; set; } = 100f;
    public float Gain { get; set; }
    public float PitchTuning { get; set; }
    public float PitchCorrection { get; set; }
    public int TrackerDelay { get; set; }
    public bool IsPercussive { get; set; }
    public bool HasIndependentRelease { get; set; }

    // References (1-based indices into organ collections)
    public List<int> EnclosureRefs { get; } = new();
    public List<int> TremulantRefs { get; } = new();
}
