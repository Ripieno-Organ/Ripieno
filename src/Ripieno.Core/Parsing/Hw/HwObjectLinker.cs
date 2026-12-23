using Ripieno.Core.Models.Hw;

namespace Ripieno.Core.Parsing.Hw;

/// <summary>
/// Builds parent-child relationships between HW objects by scanning
/// ID-reference attributes (e.g., KeyboardID in Division links Division to Keyboard).
/// </summary>
public class HwObjectLinker
{
    // Maps: (ChildType, ReferenceAttribute) -> ParentType
    private static readonly (string ChildType, string RefAttr, string ParentType)[] LinkDefinitions =
    {
        ("Division", "KeyboardID", "Keyboard"),
        ("DivisionInput", "DivisionID", "Division"),
        ("DivisionInput", "KeyboardID", "Keyboard"),
        ("Stop", "DivisionID", "Division"),
        ("StopRank", "StopID", "Stop"),
        ("StopRank", "RankID", "Rank"),
        ("Pipe_SoundEngine01", "RankID", "Rank"),
        ("Pipe_SoundEngine01_Layer", "PipeID", "Pipe_SoundEngine01"),
        ("Pipe_SoundEngine01_AttackSample", "LayerID", "Pipe_SoundEngine01_Layer"),
        ("Pipe_SoundEngine01_AttackSample", "SampleID", "Sample"),
        ("Pipe_SoundEngine01_ReleaseSample", "LayerID", "Pipe_SoundEngine01_Layer"),
        ("Pipe_SoundEngine01_ReleaseSample", "SampleID", "Sample"),
        ("KeyAction", "SourceKeyboardID", "Keyboard"),
        ("KeyAction", "DestDivisionID", "Division"),
        ("KeyboardKey", "KeyboardID", "Keyboard"),
        ("KeyboardKey", "SwitchID", "Switch"),
        ("ImageSetInstance", "ImageSetID", "ImageSet"),
        ("ImageSetInstance", "DisplayPageID", "DisplayPage"),
        ("ImageSetElement", "ImageSetID", "ImageSet"),
        ("TextInstance", "DisplayPageID", "DisplayPage"),
        ("TextInstance", "TextStyleID", "TextStyle"),
        ("Switch", "DivisionID", "Division"),
        ("SwitchLinkage", "SourceSwitchID", "Switch"),
        ("SwitchLinkage", "DestSwitchID", "Switch"),
        ("Tremulant", "DivisionID", "Division"),
        ("TremulantWaveform", "TremulantID", "Tremulant"),
        ("TremulantWaveformPipe", "TremulantWaveformID", "TremulantWaveform"),
        ("EnclosurePipe", "EnclosureID", "Enclosure"),
        ("Enclosure", "DivisionID", "Division"),
        ("WindCompartmentLinkage", "WindCompartmentID", "WindCompartment"),
        ("ContinuousControlLinkage", "SourceControlID", "ContinuousControl"),
        ("ContinuousControlLinkage", "DestControlID", "ContinuousControl"),
        ("Combination", "ActivatingSwitchID", "Switch"),
        ("CombinationElement", "CombinationID", "Combination"),
        ("CombinationElement", "ControlledSwitchID", "Switch"),
        ("KeyImageSet", "KeyboardID", "Keyboard"),
        ("ThreePositionSwitchImage", "ImageSetInstanceID", "ImageSetInstance"),
    };

    public void LinkObjects(HwObjectGraph graph, IProgress<string>? progress = null)
    {
        int linkCount = 0;

        foreach (var (childType, refAttr, parentType) in LinkDefinitions)
        {
            foreach (var child in graph.GetObjectsByType(childType))
            {
                int parentId = child.GetInt(refAttr);
                if (parentId <= 0) continue;

                var parent = graph.GetObject(parentType, parentId);
                if (parent == null) continue;

                var link = new HwObjectLink(parent, child, refAttr);
                parent.AddChildLink(link);
                child.AddParentLink(link);
                linkCount++;
            }
        }

        progress?.Report($"Created {linkCount} object links");
    }
}
