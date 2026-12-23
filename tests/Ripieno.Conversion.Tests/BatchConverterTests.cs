using Ripieno.Conversion.Batch;
using Ripieno.Core.Models.Hw;
using Xunit;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Batch conversion: which organs of OrganDefinitions still need a .organ, and which must be
/// skipped because their sample set is not (fully) installed.
/// </summary>
public sealed class BatchConverterTests : IDisposable
{
    private readonly string _root;
    private readonly string _defs;

    public BatchConverterTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "gostudio-batch-" + Guid.NewGuid().ToString("N"));
        _defs = Path.Combine(_root, "OrganDefinitions");
        Directory.CreateDirectory(_defs);
        Directory.CreateDirectory(Path.Combine(_root, "OrganInstallationPackages", "001632", "pipe"));
        File.WriteAllText(Path.Combine(_root, "OrganInstallationPackages", "001632", "pipe", "036-C.wav"), "");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Scan_ListsTheHauptwerkOrgans_AndSeesWhichHaveAnOrganAlready()
    {
        File.WriteAllText(Path.Combine(_defs, "Zeta.Organ_Hauptwerk_xml"), "");
        File.WriteAllText(Path.Combine(_defs, "Alfa.Organ_Hauptwerk_xml"), "");
        File.WriteAllText(Path.Combine(_defs, "Alfa.organ"), "");
        File.WriteAllText(Path.Combine(_defs, "notes.txt"), "");

        var list = BatchConverter.Scan(_defs);

        Assert.Equal(new[] { "Alfa", "Zeta" }, list.Select(c => c.Name));
        Assert.True(list[0].AlreadyConverted);
        Assert.False(list[1].AlreadyConverted);
        Assert.Equal(Path.Combine(_defs, "Zeta.organ"), list[1].OutputPath);
    }

    [Fact]
    public void Scan_OfAMissingFolder_IsEmpty() =>
        Assert.Empty(BatchConverter.Scan(Path.Combine(_root, "nope")));

    [Fact]
    public void AllSamplesPresent_IsConverted() =>
        Assert.Null(BatchConverter.ReasonToSkip(Organ((1632, "pipe/036-C.wav")), _root, allowMissingSamples: false));

    [Fact]
    public void SampleSetNotInstalled_IsSkipped()
    {
        var skip = BatchConverter.ReasonToSkip(Organ((1305, "pipe/036-C.wav")), _root, allowMissingSamples: true);
        Assert.Equal(BatchOutcome.Skipped, skip?.Outcome);
        Assert.Contains("001305", skip!.Message);
    }

    [Fact]
    public void SomeSamplesMissing_IsSkippedUnlessAllowed()
    {
        var organ = Organ((1632, "pipe/036-C.wav"), (1632, "pipe/037-C#.wav"));
        Assert.Contains("mancano 1 sample su 2",
            BatchConverter.ReasonToSkip(organ, _root, allowMissingSamples: false)?.Message);
        Assert.Null(BatchConverter.ReasonToSkip(organ, _root, allowMissingSamples: true));
    }

    [Fact]
    public void NoSampleRoot_IsSkipped() =>
        Assert.Equal(BatchOutcome.Skipped,
            BatchConverter.ReasonToSkip(Organ((1632, "pipe/036-C.wav")), null, allowMissingSamples: true)?.Outcome);

    [Fact]
    public void NotAnOrgan_IsSkipped() =>
        Assert.Equal(BatchOutcome.Skipped,
            BatchConverter.ReasonToSkip(new HwObjectGraph(), _root, allowMissingSamples: true)?.Outcome);

    private static HwObjectGraph Organ(params (int package, string file)[] samples)
    {
        var graph = new HwObjectGraph();
        graph.Add(new HwObject("Stop", 1));
        int id = 1;
        foreach (var (package, file) in samples)
        {
            var sample = new HwObject("Sample", id++);
            sample.SetAttribute("b", package.ToString());
            sample.SetAttribute("c", file);
            graph.Add(sample);
        }
        return graph;
    }
}
