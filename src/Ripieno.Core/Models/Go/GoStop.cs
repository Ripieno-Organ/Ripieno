namespace Ripieno.Core.Models.Go;

public class GoStop
{
    public string Name { get; set; } = "Stop";
    public string Function { get; set; } = "Input";
    public bool DefaultToEngaged { get; set; }
    public int GcState { get; set; }
    public bool Displayed { get; set; } = true;
    public bool StoreInDivisional { get; set; } = true;
    public bool StoreInGeneral { get; set; } = true;

    /// <summary>A noise of a converted Hauptwerk set (blower, drawstop or key action); None for a real stop.</summary>
    public GoNoiseKind NoiseKind { get; set; }

    // Pipe mapping
    public int FirstAccessiblePipeLogicalKeyNumber { get; set; } = 1;
    public int NumberOfAccessiblePipes { get; set; }
    public int FirstAccessiblePipeLogicalPipeNumber { get; set; } = 1;

    // Rank references (preferred over inline pipes)
    public List<GoStopRankRef> RankRefs { get; } = new();

    /// <summary>
    /// Pipes written in the [Stop] section itself (old-style ODF, no NumberOfRanks): GrandOrgue
    /// turns them into a hidden rank of their own. Null when the stop references ranks.
    /// </summary>
    public GoRank? InlineRank { get; set; }

    // Switch references
    public List<int> SwitchRefs { get; } = new();
    public int SwitchCount { get; set; }

    // Display
    public string? ImageOn { get; set; }
    public string? ImageOff { get; set; }
}

public class GoStopRankRef
{
    public int RankNumber { get; set; }  // 1-based index into Organ.Ranks
    public int FirstPipeNumber { get; set; } = 1;
    public int PipeCount { get; set; }
    public int FirstAccessibleKeyNumber { get; set; } = 1;
}
