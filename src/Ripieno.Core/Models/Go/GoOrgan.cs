using System.Collections.ObjectModel;

namespace Ripieno.Core.Models.Go;

public class GoOrgan
{
    // Organ metadata
    public string ChurchName { get; set; } = "Unnamed Organ";
    public string ChurchAddress { get; set; } = string.Empty;
    public string OrganBuilder { get; set; } = string.Empty;
    public string OrganBuildDate { get; set; } = string.Empty;
    public string OrganComments { get; set; } = string.Empty;
    public string RecordingDetails { get; set; } = string.Empty;
    public string InfoFilename { get; set; } = string.Empty;

    // Global settings
    public bool HasPedals { get; set; }
    public float AmplitudeLevel { get; set; } = 100f;
    public float Gain { get; set; }
    public float PitchTuning { get; set; }
    public float PitchCorrection { get; set; }
    public int TrackerDelay { get; set; }
    public bool IsPercussive { get; set; }
    public bool HasIndependentRelease { get; set; }

    // Combination storage settings
    public bool DivisionalsStoreIntermanualCouplers { get; set; } = true;
    public bool DivisionalsStoreIntramanualCouplers { get; set; } = true;
    public bool DivisionalsStoreTremulants { get; set; } = true;
    public bool GeneralsStoreDivisionalCouplers { get; set; } = true;
    public bool CombinationsStoreNonDisplayedDrawstops { get; set; } = true;

    // Collections
    public ObservableCollection<GoManual> Manuals { get; } = new();
    public ObservableCollection<GoWindchestGroup> WindchestGroups { get; } = new();
    public ObservableCollection<GoEnclosure> Enclosures { get; } = new();
    public ObservableCollection<GoTremulant> Tremulants { get; } = new();
    public ObservableCollection<GoSwitch> Switches { get; } = new();
    public ObservableCollection<GoRank> Ranks { get; } = new();
    public ObservableCollection<GoGeneral> Generals { get; } = new();
    public ObservableCollection<GoDivisionalCoupler> DivisionalCouplers { get; } = new();
    public ObservableCollection<GoReversiblePiston> ReversiblePistons { get; } = new();
    public ObservableCollection<GoPanel> Panels { get; } = new();

    // Header comments
    public List<string> HeaderComments { get; } = new();

    /// <summary>The wind system the organ brings with it (a conversion from Hauptwerk); null = none.</summary>
    public GoWind? Wind { get; set; }

    /// <summary>What the reader had to drop or repair while reading the file (never written back); shown to the user.</summary>
    public List<string> LoadWarnings { get; } = new();
}
