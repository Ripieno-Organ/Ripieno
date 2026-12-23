using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

public class BuildEnclosuresStep : IConversionStep
{
    public string Name => "Build Enclosures";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var enclosures = context.HwGraph.GetObjectsByType("Enclosure")
            .OrderBy(e => e.Id)
            .ToList();
        var pipes = context.HwGraph.GetObjectsByType("EnclosurePipe").ToList();

        int goIndex = 1;
        foreach (var enc in enclosures)
        {
            // Enclosure: b=Name; EnclosurePipe: a=EnclosureID, c=FiltParamWhenClsd_OverallAttnDb
            var attenuations = pipes
                .Where(ep => Attr(ep, "EnclosureID", "a") is { } id && id == enc.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Select(ep => double.TryParse(Attr(ep, "FiltParamWhenClsd_OverallAttnDb", "c"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double db) ? db : double.NaN)
                .Where(double.IsFinite)
                .ToList();
            var goEnc = new GoEnclosure
            {
                Name = enc.GetString("Name") ?? enc.GetString("b") ?? $"Enclosure {goIndex}",
                AmpMinimumLevel = MinimumLevel(attenuations),
            };

            context.GoOrgan.Enclosures.Add(goEnc);
            context.IdMapper.MapObject(
                IdMapper.MakeHwUid("Enclosure", enc.Id),
                $"Enclosure{goIndex:D3}",
                goIndex);
            if (attenuations.Count > 0)
                context.LogInfo($"Enclosure {goEnc.Name}: closed = -{Median(attenuations):0.#} dB in Hauptwerk -> AmpMinimumLevel {goEnc.AmpMinimumLevel}");

            goIndex++;
        }

        context.LogInfo($"Created {context.GoOrgan.Enclosures.Count} Enclosures");
        return Task.CompletedTask;
    }

    private static string? Attr(HwObject o, string name, string code) => o.GetString(name) ?? o.GetString(code);

    /// <summary>
    /// GrandOrgue's AmpMinimumLevel (percent of the amplitude left with the box shut) from what Hauptwerk says the box takes
    /// away when closed, per pipe (FiltParamWhenClsd_OverallAttnDb; the extra loss of the highs is the swell box's darkening
    /// in the player). Until 11 Nov 2026 every converted box was 1 % = -40 dB, where Hauptwerk closes Dortmund by 6 dB and
    /// Litomysl by 7-9: the division all but vanished. The median of the pipes, 1 % when Hauptwerk says nothing.
    /// </summary>
    public static int MinimumLevel(IReadOnlyList<double> attenuationsDb)
    {
        if (attenuationsDb.Count == 0) return 1;
        double db = Math.Max(0, Median(attenuationsDb));
        return (int)Math.Clamp(Math.Round(100 * Math.Pow(10, -db / 20)), 1, 100);
    }

    private static double Median(IReadOnlyList<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }
}
