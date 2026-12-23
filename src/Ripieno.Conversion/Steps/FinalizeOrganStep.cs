using Ripieno.Core.Parsing.Go;
using Ripieno.Core.Validation;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

public class FinalizeOrganStep : IConversionStep
{
    public string Name => "Finalize & Validate";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var organ = context.GoOrgan;

        // Log summary
        context.LogInfo($"Organ: {organ.ChurchName}");
        context.LogInfo($"  Manuals: {organ.Manuals.Count}");
        context.LogInfo($"  Stops: {organ.Manuals.Sum(m => m.Stops.Count)}");
        context.LogInfo($"  Ranks: {organ.Ranks.Count}");
        context.LogInfo($"  Couplers: {organ.Manuals.Sum(m => m.Couplers.Count)}");
        context.LogInfo($"  Tremulants: {organ.Tremulants.Count}");
        context.LogInfo($"  Enclosures: {organ.Enclosures.Count}");
        context.LogInfo($"  WindchestGroups: {organ.WindchestGroups.Count}");
        context.LogInfo($"  Switches: {organ.Switches.Count}");
        context.LogInfo($"  Panels: {organ.Panels.Count}");

        // Validate
        var validator = new OdfValidator();
        var validationResult = validator.Validate(organ);

        foreach (var msg in validationResult.Messages)
        {
            switch (msg.Severity)
            {
                case ValidationSeverity.Error:
                    context.LogError($"Validation: [{msg.Section}] {msg.Attribute}: {msg.Message}");
                    break;
                case ValidationSeverity.Warning:
                    context.LogWarning($"Validation: [{msg.Section}] {msg.Attribute}: {msg.Message}");
                    break;
            }
        }

        // Save ODF if output path is set
        if (!string.IsNullOrEmpty(context.Options.OutputPath))
        {
            progress?.Report("Writing ODF file...");
            var writer = new OdfWriter();
            writer.Write(organ, context.Options.OutputPath);
            context.LogInfo($"ODF saved to: {context.Options.OutputPath}");
            string folder = Path.GetDirectoryName(Path.GetFullPath(context.Options.OutputPath)) ?? "";
            foreach (var (name, bytes) in context.GeneratedImages)
            {
                using var file = Ripieno.Core.Io.OrganFiles.Create(Path.Combine(folder, name));
                file.Write(bytes);
            }
        }

        return Task.CompletedTask;
    }
}
