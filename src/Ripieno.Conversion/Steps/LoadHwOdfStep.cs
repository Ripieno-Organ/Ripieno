using Ripieno.Core.Models.Hw;
using Ripieno.Core.Parsing.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

public class LoadHwOdfStep : IConversionStep
{
    public string Name => "Load Hauptwerk ODF";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        // Load attribute code map if available
        HwAttributeCodeMap? codeMap = null;
        if (!string.IsNullOrEmpty(context.Options.AttributeCodeMapPath) &&
            File.Exists(context.Options.AttributeCodeMapPath))
        {
            codeMap = HwAttributeCodeMap.LoadFromFile(context.Options.AttributeCodeMapPath);
            context.LogInfo($"Loaded attribute code map from: {context.Options.AttributeCodeMapPath}");
            context.LogInfo($"  Code map has {codeMap.GetObjectTypes().Count()} object types");
        }
        else
        {
            context.LogWarning($"Attribute code map NOT found at: {context.Options.AttributeCodeMapPath ?? "(null)"}");
            context.LogWarning("Compressed HW XML files may not convert correctly without the code map!");
        }

        // Parse HW XML
        var reader = new HwXmlReader(codeMap);
        context.HwGraph = reader.Parse(context.Options.HwOdfPath, progress);
        context.LogInfo($"Loaded {context.HwGraph.TotalObjectCount} HW objects");

        if (HwPalletWiring.AddStopRanks(context.HwGraph) is > 0 and var rows)
            context.LogInfo($"No StopRank in the file: {rows} read back from the wiring of the pallets");

        // Link objects
        var linker = new HwObjectLinker();
        linker.LinkObjects(context.HwGraph, progress);
        RestoreCutStopNames(context.HwGraph);

        // Set organ metadata from _General
        var general = context.HwGraph.General;
        if (general != null)
        {
            // _General: c=Identification_Name, e=OrganInfo_Location, f=OrganInfo_Builder, g=OrganInfo_BuildDate
            // n1=AudioEngine_BasePitchHz, b1=AudioOut_AmplitudeLevelAdjustDecibels
            context.GoOrgan.ChurchName = general.GetString("Identification_Name")
                ?? general.GetString("c")
                ?? general.GetString("OrganInfo_ChurchName", "Converted Organ");
            context.GoOrgan.ChurchAddress = general.GetString("OrganInfo_Location")
                ?? general.GetString("e", "");
            context.GoOrgan.OrganBuilder = general.GetString("OrganInfo_Builder")
                ?? general.GetString("f", "");
            context.GoOrgan.OrganBuildDate = general.GetString("OrganInfo_BuildDate")
                ?? general.GetString("g", "");
            context.GoOrgan.Gain = general.GetFloat("AudioOut_AmplitudeLevelAdjustDecibels",
                general.GetFloat("b1"));

            // A base pitch of 0 (seen in HW files re-saved in 2025) gave log2(0) = -Infinity,
            // which GrandOrgue refuses to load: BasePitchHz falls back to 440 in that case
            double? rawBasePitch = context.HwGraph.RawBasePitchHz;
            double basePitch = context.HwGraph.BasePitchHz;
            if (rawBasePitch.HasValue && !HwObjectGraph.IsPlausibleBasePitch(rawBasePitch))
                context.LogWarning($"Organ base pitch {rawBasePitch}Hz is not usable, 440Hz assumed");
            if (Math.Abs(basePitch - HwObjectGraph.DefaultBasePitchHz) > 0.01)
            {
                // Calculate global pitch tuning in cents from base pitch
                double cents = 1200.0 * Math.Log2(basePitch / HwObjectGraph.DefaultBasePitchHz);
                context.GoOrgan.PitchTuning = (float)Math.Round(cents);
                context.LogInfo($"Organ base pitch: {basePitch}Hz -> PitchTuning={context.GoOrgan.PitchTuning} cents");
            }
        }

        // Add header comment
        // (with the converter's level: an organ imported before a later fix is told «da importare di nuovo»)
        context.GoOrgan.HeaderComments.AddRange(Ripieno.Core.Models.Go.HwConversionLevel.Header());
        context.GoOrgan.HeaderComments.Add($"; Source: {Path.GetFileName(context.Options.HwOdfPath)}");
        // No timestamp: GrandOrgue hashes the whole file and asks to re-import the .cmb whenever
        // it changes, so converting the same organ twice must give the same bytes.

        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops whose name lost its beginning in the file («dun 8» playing the rank «Bordun 8», Prib Pozitiv 2007): the name of
    /// their rank is taken. Only when the cut falls inside a word of that name; every other name stays as the set writes it.
    /// </summary>
    private static void RestoreCutStopNames(HwObjectGraph graph)
    {
        var ranksByStop = graph.GetObjectsByType("StopRank").ToLookup(r => HwDisplayResolver.A(r, "StopID", "a"));
        foreach (var stop in graph.GetObjectsByType("Stop"))
        {
            if (HwDisplayResolver.S(stop, "Name", "b") is not { Length: > 2 } cut || !char.IsLower(cut[0])) continue;
            foreach (var row in ranksByStop[stop.Id])
                if (graph.GetObject("Rank", HwDisplayResolver.A(row, "RankID", "d")) is { } rank && HwDisplayResolver.S(rank, "Name", "b") is { } whole
                    && whole.Length > cut.Length && whole.EndsWith(cut, StringComparison.Ordinal) && char.IsLetter(whole[whole.Length - cut.Length - 1]))
                {
                    stop.SetAttribute("Name", whole);
                    break;
                }
        }
    }
}
