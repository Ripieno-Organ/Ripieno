namespace Ripieno.Core.Models.Go;

public enum TremulantType { Synth, Wave }

public class GoTremulant
{
    public string Name { get; set; } = "Tremulant";
    public TremulantType TremType { get; set; } = TremulantType.Synth;
    public int Period { get; set; } = 160;
    public int StartRate { get; set; } = 8;
    public int StopRate { get; set; } = 8;
    public int AmpModDepth { get; set; } = 18;
    public string Function { get; set; } = "Input";
    public bool DefaultToEngaged { get; set; }
    public int GcState { get; set; }
    public bool Displayed { get; set; } = true;
    public bool StoreInDivisional { get; set; } = true;
    public bool StoreInGeneral { get; set; } = true;
    public List<int> SwitchRefs { get; } = new();
}
