using Ripieno.Core.Models.Go;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// GrandOrgue windchest groups carry the enclosure/tremulant assignment of the ranks.
/// Hauptwerk models wind physically (WindCompartment), which has no GO equivalent, so like
/// OdfEdit we create one open-air windchest plus one windchest per enclosure.
/// Ranks are assigned in <see cref="BuildStopsStep"/> through EnclosurePipe rows.
/// </summary>
public class BuildWindchestsStep : IConversionStep
{
    public string Name => "Build Windchest Groups";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var organ = context.GoOrgan;
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Open air" });

        for (int i = 0; i < organ.Enclosures.Count; i++)
        {
            var wc = new GoWindchestGroup { Name = $"Enclosure {organ.Enclosures[i].Name}" };
            wc.EnclosureRefs.Add(i + 1);
            organ.WindchestGroups.Add(wc);
        }

        context.LogInfo($"Created {organ.WindchestGroups.Count} WindchestGroups");
        return Task.CompletedTask;
    }

    /// <summary>1-based windchest index for a GO enclosure index (1-based); 1 = open air.</summary>
    public static int WindchestForEnclosure(int goEnclosureIndex) => goEnclosureIndex > 0 ? goEnclosureIndex + 1 : 1;
}
