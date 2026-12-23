namespace Ripieno.Core.Models.Go;

public class GoSwitch
{
    public string Name { get; set; } = "Switch";
    public string Function { get; set; } = "Input";
    public bool DefaultToEngaged { get; set; }
    public int GcState { get; set; }
    public bool Displayed { get; set; }
    public bool StoreInDivisional { get; set; } = true;
    public bool StoreInGeneral { get; set; } = true;
    public List<int> SwitchRefs { get; } = new();

    /// <summary>
    /// Switches (1-based) pushed in when the organist engages this one: the positions of one lever, a radio group.
    /// GrandOrgue has no such thing, so it is written as the comment <c>;RipienoExcludes=7,8</c>, which it ignores
    /// (as <see cref="GoNoise.MarkerPrefix"/>).
    /// </summary>
    public List<int> Excludes { get; } = new();
    public const string ExcludesPrefix = ";RipienoExcludes=";
}
