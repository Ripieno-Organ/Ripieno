using Ripieno.Core.Models.Go;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

public class BuildTremulantsStep : IConversionStep
{
    public string Name => "Build Tremulants";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var tremulants = context.HwGraph.GetObjectsByType("Tremulant")
            .OrderBy(t => t.Id)
            .ToList();

        int goIndex = 1;
        foreach (var trem in tremulants)
        {
            // Tremulant: b=Name, d=FrequencyWhenEngagedHz, f=StartRatePercent, g=StopRatePercent
            double freqHz = trem.GetDouble("FrequencyWhenEngagedHz", trem.GetDouble("d", 0));
            int period = freqHz > 0 ? (int)Math.Round(1000.0 / freqHz) : 160; // GO Period is in ms (32..441000)
            period = Math.Clamp(period, 32, 441000);

            var goTrem = new GoTremulant
            {
                Name = trem.GetString("Name") ?? trem.GetString("b") ?? $"Tremulant {goIndex}",
                Period = period,
                StartRate = Math.Clamp(trem.GetInt("StartRatePercent", trem.GetInt("f", 8)), 1, 100),
                StopRate = Math.Clamp(trem.GetInt("StopRatePercent", trem.GetInt("g", 8)), 1, 100),
                AmpModDepth = 18,
                // Driven by its console switch (drawn as a Switch element); hidden itself
                Displayed = false,
            };

            context.GoOrgan.Tremulants.Add(goTrem);
            context.IdMapper.MapObject(
                IdMapper.MakeHwUid("Tremulant", trem.Id),
                $"Tremulant{goIndex:D3}",
                goIndex);

            goIndex++;
        }

        context.LogInfo($"Created {context.GoOrgan.Tremulants.Count} Tremulants");
        return Task.CompletedTask;
    }

    /// <summary>Links tremulants to their console switches; called after switches exist.</summary>
    public static void LinkSwitches(ConversionContext context)
    {
        var tremulants = context.HwGraph.GetObjectsByType("Tremulant").OrderBy(t => t.Id).ToList();
        for (int i = 0; i < tremulants.Count && i < context.GoOrgan.Tremulants.Count; i++)
        {
            int swId = HwDisplayResolver.A(tremulants[i], "ControllingSwitchID", "c");
            int goSwitch = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", swId));
            var goTrem = context.GoOrgan.Tremulants[i];
            if (goSwitch > 0)
            {
                goTrem.Function = "And";
                goTrem.SwitchRefs.Add(goSwitch);
            }
            else
            {
                // No switch found: let GrandOrgue draw a default drawstop so it stays usable
                goTrem.Displayed = true;
            }
        }
    }
}
