namespace Ripieno.Core.Models.Go;

public class GoGeneral
{
    public string Name { get; set; } = "General";
    public bool Protected { get; set; }
    public List<GoGeneralRef> StopRefs { get; } = new();
    public List<GoGeneralRef> CouplerRefs { get; } = new();
    public List<GoGeneralRef> TremulantRefs { get; } = new();
    public List<GoGeneralRef> SwitchRefs { get; } = new();
    public List<GoGeneralRef> DivisionalCouplerRefs { get; } = new();
}

public class GoGeneralRef
{
    public int Index { get; set; }       // object index
    public int ManualIndex { get; set; } // manual index (for stops/couplers)
    public bool IsOn { get; set; }
}

public class GoDivisional
{
    public string Name { get; set; } = "Divisional";
    public bool Protected { get; set; }

    /// <summary>
    /// NNN of the [DivisionalNNN] section it was read from (0 when built in memory): GrandOrgue's
    /// .cmb files name the divisional by it. The writer renumbers them across the manuals.
    /// </summary>
    public int OdfNumber { get; set; }
    public List<GoGeneralRef> StopRefs { get; } = new();
    public List<GoGeneralRef> CouplerRefs { get; } = new();
    public List<GoGeneralRef> TremulantRefs { get; } = new();
    public List<GoGeneralRef> SwitchRefs { get; } = new();
}

public class GoDivisionalCoupler
{
    public string Name { get; set; } = "DivisionalCoupler";
    public bool BiDirectionalCoupling { get; set; } = true;
    public List<int> ManualRefs { get; } = new();
}

public class GoReversiblePiston
{
    public string Name { get; set; } = "ReversiblePiston";
    public string ObjectType { get; set; } = "Stop";
    public int ObjectNumber { get; set; } = 1;
    public int ManualNumber { get; set; }
}
