using System.Diagnostics;
using Ripieno.Conversion.Steps;

namespace Ripieno.Conversion.Pipeline;

public class ConversionPipeline
{
    private readonly List<IConversionStep> _steps = new();

    public ConversionPipeline()
    {
        // Steps execute in dependency order
        _steps.Add(new LoadHwOdfStep());
        _steps.Add(new BuildManualsStep());
        _steps.Add(new BuildEnclosuresStep());
        _steps.Add(new BuildWindchestsStep());   // needs enclosures
        _steps.Add(new BuildWindStep());
        _steps.Add(new BuildTremulantsStep());
        _steps.Add(new BuildSwitchesStep());     // must run before stops/couplers (they reference switches)
        _steps.Add(new BuildStopsStep());
        _steps.Add(new BuildNoisesStep());       // needs the stops' switches and the manuals
        _steps.Add(new BuildCouplersStep());
        _steps.Add(new BuildCombinationsStep()); // needs manuals, must run before the panel
        _steps.Add(new BuildPanelsStep());
        _steps.Add(new FinalizeOrganStep());
    }

    public async Task<ConversionResult> ExecuteAsync(
        ConversionOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var context = new ConversionContext(options);

        try
        {
            for (int i = 0; i < _steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var step = _steps[i];
                progress?.Report($"[{i + 1}/{_steps.Count}] {step.Name}...");
                context.LogInfo($"Step {i + 1}: {step.Name}");

                await step.ExecuteAsync(context, progress, ct);
            }

            var result = new ConversionResult
            {
                Organ = context.GoOrgan,
                HwGraph = context.HwGraph,
                Success = context.Errors.Count == 0,
                PitchAlignedPipes = context.PitchAlignedPipes,
                Duration = sw.Elapsed
            };
            result.Warnings.AddRange(context.Warnings);
            result.Errors.AddRange(context.Errors);
            result.Log.AddRange(context.Log);
            result.PitchCorrections.AddRange(context.PitchCorrections);
            return result;
        }
        catch (Exception ex)
        {
            context.LogError($"Fatal error: {ex.Message}");
            var result = new ConversionResult
            {
                Success = false,
                Duration = sw.Elapsed
            };
            result.Errors.AddRange(context.Errors);
            result.Log.AddRange(context.Log);
            return result;
        }
    }
}
