using Ripieno.Conversion.Batch;
using Ripieno.Conversion.Mapping;
using Ripieno.Core.Parsing.Hw;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Services;

/// <summary>The Hauptwerk conversion as «Carica nuovo organo» uses it: every microphone, like «Crea tutti i pacchetti».</summary>
public sealed class HauptwerkImport : IHauptwerkConverter
{
    private readonly string? _codeMap = Ripieno.Core.Parsing.Hw.HwAttributeCodeMap.FindFile();

    private string CodeMap => _codeMap ?? throw new InvalidOperationException(L.T("Manca il file dei codici di Hauptwerk accanto a Ripieno: non posso leggere l'organo."));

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
