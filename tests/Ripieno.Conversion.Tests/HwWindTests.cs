using System.Runtime.CompilerServices;
using Ripieno.Conversion.Pipeline;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// The wind of a Hauptwerk organ: <c>Dati/Vento.Organ_Hauptwerk_xml</c> is made up, with the shape of the real ones (29 Dec 2026).
/// The conversion carries the wind into the organ file as comment lines (GoWind).
/// </summary>
public class HwWindTests
{
    internal static string Definition([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Dati", "Vento.Organ_Hauptwerk_xml");

    /// <summary>
    /// In the compacted definitions a continuous-control linkage has «Invert» in j, the increment in k, the coefficient in
    /// l (29 Dec 2026, seen at home on pairs of files): the dictionary had them one letter on.
    /// </summary>
    [Fact]
    public void TheLettersOfACompactedControlLinkage()
    {
        var map = Ripieno.Core.Parsing.Hw.HwAttributeCodeMap.LoadFromFile(Ripieno.Core.Parsing.Hw.HwAttributeCodeMap.FindFile()!);
        Assert.Equal(["InvertSourceControlValue", "SourceControlValueIncrement", "SourceControlValueCoefficient", "SourceControlValueIndex", "ReevaluateIfCondSwitchChangesState"],
            new[] { "j", "k", "l", "m", "n" }.Select(code => map.Decode("ContinuousControlLinkage", code)));
    }

    [Fact]
    public void TheMadeUpOrganConverts()
    {
        string folder = Directory.CreateTempSubdirectory("ripieno-vento").FullName;
        try
        {
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Vento.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Vento.organ");
            File.Copy(Definition(), hw);
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            var organ = new OdfReader().Read(output);
            Assert.Equal(["Principale 8", "Bordone 8", "Flauto 8"], organ.Manuals.SelectMany(m => m.Stops).Select(s => s.Name));

            // The wind travels in the file, as comments only: no line GrandOrgue would not know
            var wind = organ.Wind!;
            Assert.Equal([1, 2, 3, 4, 5, 6, 7], wind.Compartments.Select(c => c.Id));
            Assert.Null(wind.Compartments[1].VolumeM3);
            Assert.Equal(8, wind.Compartments[1].PressureInches);
            // The bellows: 300 kg on 1.5 x 1.5 m = 5.25 inches of water
            Assert.True(wind.Compartments[4].Weighted);
            Assert.Equal(0.5, wind.Compartments[4].VolumeM3);
            Assert.Equal(5.25, wind.Compartments[4].PressureInches, 2);
            Assert.False(wind.Compartments[5].Weighted);
            // The regulator's valve and the valve on the blower's switch are open while the organ plays
            Assert.All(wind.Linkages, l => Assert.True(l.Open));
            Assert.Contains(wind.Linkages, l => l is { From: 3, To: 5, FlowKgPerSecond: 0.8, AtInches: 0.5 });
            Assert.Equal((4.0, 0.95), (wind.FlatCents, wind.FlatAtFlowShare));
            var pipes = organ.Ranks.SelectMany(r => r.Pipes).Where(p => p.WindCompartment > 0).ToList();
            Assert.Equal([6, 6, 6, 6, 7, 7, 7, 7, 4, 4], pipes.Select(p => p.WindCompartment));
            Assert.Equal((0.0008, 5.0, 1.0, 1.0), (pipes[0].WindFlow, pipes[0].WindAtInches, pipes[0].WindPitchShare, pipes[0].WindLevelShare));
            Assert.DoesNotContain(File.ReadLines(output), line => line.Contains("Wind", StringComparison.Ordinal) && !line.StartsWith(';') && !line.StartsWith("WindchestGroup") && !line.StartsWith("[WindchestGroup") && !line.StartsWith("NumberOfWindchestGroups"));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>While the organ plays its supplies are open and what lets the wind out is shut, whatever the file leaves unsaid.</summary>
    [Fact]
    public void TheVentsAreShutWhileTheOrganPlays()
    {
        string Linkage(int from, int to, string name, string valve) => $"<WindCompartmentLinkage><FirstWindCompartmentID>{from}</FirstWindCompartmentID><SecondWindCompartmentID>{to}</SecondWindCompartmentID><Name>{name}</Name>{valve}<MassFlowRateKilogramsPerSecAtReferencePressureDiff>0.3</MassFlowRateKilogramsPerSecAtReferencePressureDiff><ReferencePressureDifferenceInches>2</ReferencePressureDifferenceInches></WindCompartmentLinkage>";
        string OnSwitch(int id) => $"<ValveControlTypeCode>2</ValveControlTypeCode><ValveControllingSwitchID>{id}</ValveControllingSwitchID>";
        string folder = Directory.CreateTempSubdirectory("ripieno-vento").FullName;
        try
        {
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Vento.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Vento.organ");
            // 20 = the blower, on at the start; 10 = a stop, off at the start; the four valves do not say when they open
            File.WriteAllText(hw, File.ReadAllText(Definition()).Replace("<ObjectList ObjectType=\"WindCompartmentLinkage\">", "<ObjectList ObjectType=\"WindCompartmentLinkage\">"
                + Linkage(3, 1, "Blower stopped", OnSwitch(20)) + Linkage(5, 1, "Safety vent", "<ValveControlTypeCode>3</ValveControlTypeCode><ValveControllingContinuousControlID>32</ValveControllingContinuousControlID>")
                + Linkage(2, 7, "Slow blower", OnSwitch(20)) + Linkage(6, 7, "Shut by a stop", OnSwitch(10))));
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            var added = new OdfReader().Read(output).Wind!.Linkages.Where(l => l.FlowKgPerSecond == 0.3).Select(l => (l.From, l.To, l.Open));
            Assert.Equal([(3, 1, false), (5, 1, false), (2, 7, false), (6, 7, true)], added);
        }
        finally { Directory.Delete(folder, true); }
    }
}
