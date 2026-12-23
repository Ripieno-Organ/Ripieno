using Ripieno.Core.Models.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// A Hauptwerk composite made with the Custom Organ Design Module (SP Great Romantic, 8 Nov 2026: ranks of Caen, Doesburg
/// and Utrecht): it converts with no warning, its blower lives in a keyless «NOISES» division, its stop names lose the
/// «2001_» number, and the extension pipes beyond ±1800 cents are rescued instead of falling silent.
/// Runs only where the XML sits at the repository root (it is not committed).
/// </summary>
public class CompositeOrganConversionTests
{
    private static ConversionResult? Convert(string organName)
    {
        string dir = Directory.GetCurrentDirectory();
        string? xml = null, codeMap = null;
        for (int i = 0; i < 10 && xml == null; i++)
        {
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null) break;
            dir = parent;
            string candidate = Path.Combine(dir, organName + ".Organ_Hauptwerk_xml");
            if (File.Exists(candidate)) xml = candidate;
            string map = Path.Combine(dir, "src", "Ripieno.Core", "Resources", "HwObjectsAttributesDict.txt");
            if (File.Exists(map)) codeMap = map;
        }
        if (xml == null) return null;
        var options = new ConversionOptions
        {
            HwOdfPath = xml,
            OutputPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".organ"),
            SampleSetBasePath = Path.GetDirectoryName(xml)!,
            AttributeCodeMapPath = codeMap,
            AllPerspectives = true,
            AlignRankPitch = false,
        };
        return new ConversionPipeline().ExecuteAsync(options).GetAwaiter().GetResult();
    }

    [Fact]
    public void SpGreatRomantic_ConvertsWithoutWarnings_WithItsBlowerAndCleanNames()
    {
        var result = Convert("SP Great Romantic");
        if (result == null) return;

        Assert.True(result.Success, string.Join(" | ", result.Errors));
        Assert.Empty(result.Warnings);
        var stops = result.Organ!.Manuals.SelectMany(m => m.Stops).ToList();
        Assert.Contains(stops, s => s.NoiseKind == GoNoiseKind.Blower);
        Assert.Contains(stops, s => s.Name == "Contrebasse 32");
        Assert.DoesNotContain(stops, s => s.Name.Length > 5 && s.Name[..4].All(char.IsAsciiDigit) && s.Name[4] == '_');
        // the Vox Humana's bottom pipes are 2400 cents from their sample: played by a twin rank, not silent
        Assert.Contains(result.Organ.Ranks, r => r.Name.Contains("Vox-Humana", StringComparison.OrdinalIgnoreCase) && r.Name.EndsWith("(-18)", StringComparison.Ordinal));
    }
}
