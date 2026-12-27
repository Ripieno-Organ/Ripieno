using Ripieno.Conversion.Mapping;
using Ripieno.Core.Models.Hw;
using Xunit;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// The conversion wizard lets the user pick "the sample folder" by hand; whichever level of the
/// Hauptwerk layout they click, it must land on the folder that holds OrganInstallationPackages,
/// and it must tell a sample set that is not installed there from one that is.
/// </summary>
public sealed class SampleSetLocatorTests : IDisposable
{
    private readonly string _root;

    public SampleSetLocatorTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "gostudio-locator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "OrganDefinitions"));
        Directory.CreateDirectory(Path.Combine(_root, "OrganInstallationPackages", "001632", "pipe"));
        File.WriteAllText(Path.Combine(_root, "OrganInstallationPackages", "001632", "pipe", "036-C.wav"), "");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("")]                                   // the root itself
    [InlineData("OrganInstallationPackages")]
    [InlineData("OrganInstallationPackages\\001632")]  // one package
    [InlineData("OrganDefinitions")]                   // the sibling folder with the XMLs
    public void AnyLevelOfTheLayoutResolvesToTheRoot(string picked) =>
        Assert.Equal(_root, SampleSetLocator.NormalizeRoot(Path.Combine(_root, Ripieno.Core.Io.OrganPath.Local(picked))));

    [Fact]
    public void AnUnrelatedFolderIsRejected()
    {
        string other = Path.Combine(_root, "OrganDefinitions", "nested", "deeper", "still");
        Directory.CreateDirectory(other);
        Assert.Null(SampleSetLocator.NormalizeRoot(other));
    }

    [Fact]
    public void RootIsGuessedFromTheOrganDefinition() =>
        Assert.Equal(_root, SampleSetLocator.GuessRootFromOrganDefinition(
            Path.Combine(_root, "OrganDefinitions", "Test.Organ_Hauptwerk_xml")));

    [Fact]
    public void AllSamplesPresent()
    {
        var check = SampleSetLocator.Check(Graph((1, 1632, "pipe/036-C.wav")), _root);
        Assert.True(check.AllFound);
        Assert.Equal(1, check.FoundSamples);
    }

    [Fact]
    public void MissingFileAndMissingPackageAreReported()
    {
        var check = SampleSetLocator.Check(Graph(
            (1, 1632, "pipe/036-C.wav"),
            (2, 1632, "pipe/037-C#.wav"),
            (3, 2001, "pipe/036-C.wav")), _root);

        Assert.False(check.AllFound);
        Assert.Equal(1, check.FoundSamples);
        Assert.Equal(2, check.MissingSamples);
        Assert.Equal(new[] { 2001 }, check.MissingPackages);
        Assert.Equal(2, check.MissingFiles.Count);
    }

    [Theory]
    [InlineData("RIFF", false)]
    [InlineData("wvpk", false)]
    [InlineData("çZ", true)] // what an encrypted Hauptwerk sample starts with: anything but a known header
    public void ProtectedSampleSetsAreRecognised(string header, bool isProtected)
    {
        string dir = Path.Combine(_root, "OrganInstallationPackages", "001632", "pipe");
        var samples = new List<(int, int, string)>();
        for (int i = 0; i < 4; i++)
        {
            File.WriteAllBytes(Path.Combine(dir, $"p{i}.wav"), [.. header.Select(c => (byte)c), .. new byte[16]]);
            samples.Add((10 + i, 1632, $"pipe/p{i}.wav"));
        }

        var check = SampleSetLocator.Check(Graph([.. samples]), _root);

        Assert.Equal(4, check.ProbedSamples);
        Assert.Equal(isProtected, check.IsProtected);
    }

    [Fact]
    public void HbwSamplesAreProtectedEvenBeforeReadingThem()
    {
        var check = SampleSetLocator.Check(Graph((1, 1632, "02/036-C.hbw"), (2, 1632, "02/037-C#.hbw")), _root);
        Assert.True(check.IsProtected);
    }

    [Fact]
    public void EmptyFilesTellNothingAboutProtection()
    {
        var check = SampleSetLocator.Check(Graph((1, 1632, "pipe/036-C.wav")), _root);
        Assert.Equal(0, check.ProbedSamples);
        Assert.False(check.IsProtected);
    }

    // Compressed attribute names, as the real sample sets carry them: b=package, c=filename
    private static HwObjectGraph Graph(params (int id, int package, string file)[] samples)
    {
        var graph = new HwObjectGraph();
        foreach (var (id, package, file) in samples)
        {
            var sample = new HwObject("Sample", id);
            sample.SetAttribute("b", package.ToString());
            sample.SetAttribute("c", file);
            graph.Add(sample);
        }
        return graph;
    }
}
