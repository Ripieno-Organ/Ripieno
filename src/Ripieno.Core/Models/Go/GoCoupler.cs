namespace Ripieno.Core.Models.Go;

public class GoCoupler
{
    public string Name { get; set; } = "Coupler";
    public bool Displayed { get; set; }
    public bool UnisonOff { get; set; }
    public int DestinationManual { get; set; }
    public int DestinationKeyshift { get; set; }
    public int FirstMIDINoteNumber { get; set; } = 36;
    public int NumberOfKeys { get; set; } = 61;
    public string Function { get; set; } = "Input";
    public bool DefaultToEngaged { get; set; }
    public int GcState { get; set; }
    public bool StoreInDivisional { get; set; } = true;
    public bool StoreInGeneral { get; set; } = true;
    public bool CoupleToSubsequentUnisonIntermanualCouplers { get; set; }
    public bool CoupleToSubsequentUpwardIntermanualCouplers { get; set; }
    public bool CoupleToSubsequentDownwardIntermanualCouplers { get; set; }
    public bool CoupleToSubsequentUpwardIntramanualCouplers { get; set; }
    public bool CoupleToSubsequentDownwardIntramanualCouplers { get; set; }
    public List<int> SwitchRefs { get; } = new();

    /// <summary>GrandOrgue's CouplerType: «Normal», «Bass» (only the lowest key held goes on) or «Melody» (only the highest).</summary>
    public string CouplerType { get; set; } = "Normal";

    /// <summary>
    /// A unison off that silences only its keys (FirstMIDINoteNumber, NumberOfKeys) instead of the whole manual: a Hauptwerk
    /// set may wire single keys of a keyboard through a switch (Costa Serina's short octave, 18 Dec 2026). GrandOrgue has no
    /// such thing, so it is written as the comment <c>;RipienoUnisonOffKeysOnly</c>, which it ignores.
    /// </summary>
    public bool UnisonOffKeysOnly { get; set; }

    public const string KeysOnlyComment = ";RipienoUnisonOffKeysOnly";
    public bool IsBass => string.Equals(CouplerType, "Bass", StringComparison.OrdinalIgnoreCase);
    public bool IsMelody => string.Equals(CouplerType, "Melody", StringComparison.OrdinalIgnoreCase);

    // Display
    public string? ImageOn { get; set; }
    public string? ImageOff { get; set; }
}
