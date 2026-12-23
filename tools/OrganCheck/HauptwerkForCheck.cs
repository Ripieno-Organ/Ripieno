using Ripieno.Conversion.Batch;
using Ripieno.Conversion.Mapping;
using Ripieno.Core.Parsing.Hw;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.OrganCheck;

/// <summary>The Hauptwerk conversion for «RipienoCheck importa», as the player's HauptwerkImport does it (every microphone).</summary>
internal sealed class HauptwerkForCheck : IHauptwerkConverter
{
    private static readonly string CodeMap = FindCodeMap();

    private static string FindCodeMap()
    {
        return HwAttributeCodeMap.FindFile() ?? throw new InvalidOperationException("Manca HwObjectsAttributesDict.txt (lancia RipienoCheck dalla cartella del repo)");
    }

    public IReadOnlyList<string> SampleFiles(string xmlPath) =>
        SampleSetLocator.SampleFiles(new HwXmlReader(HwAttributeCodeMap.LoadFromFile(CodeMap)).Parse(xmlPath));

    public IReadOnlyDictionary<int, string> PackageNames(string xmlPath) =>
        SampleSetLocator.PackageNames(new HwXmlReader(HwAttributeCodeMap.LoadFromFile(CodeMap)).Parse(xmlPath));

    public async Task<string?> ConvertAsync(string xmlPath, string outputOrgan, IProgress<string>? progress, CancellationToken cancel)
    {
        var result = await new BatchConverter(CodeMap).ConvertAsync(new BatchCandidate(xmlPath, outputOrgan, false),
            new BatchSettings { AllPerspectives = true }, progress, cancel);
        return result.Outcome == BatchOutcome.Converted ? null : result.Message;
    }
}
