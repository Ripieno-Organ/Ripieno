using Ripieno.Core.Parsing.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Custom Organ Design Module sets (17 Dec 2026, Great American Organ, Jehmlich, Lemmer): every coupler and tremulant has a
/// stop of its own for the knock of its knob, «CouplerEffect_1421», and that name went on the knob.
/// </summary>
public class HwEffectNameTests
{
    [Fact]
    public void TheKnobIsCalledByTheCouplerAndTheTremulantItWorks()
    {
        string xml = """
            <Hauptwerk FileFormat="Organ" FileFormatVersion="4.00">
            <ObjectList ObjectType="_General"><_General><Name>Prova</Name></_General></ObjectList>
            <ObjectList ObjectType="Division"><Division><DivisionID>1</DivisionID><Name>Ped</Name></Division><Division><DivisionID>2</DivisionID><Name>GO</Name></Division></ObjectList>
            <ObjectList ObjectType="Keyboard">
              <Keyboard><KeyboardID>1</KeyboardID><Name>Ped</Name><DefaultInputOutputKeyboardAsgnCode>1</DefaultInputOutputKeyboardAsgnCode><KeyGen_NumberOfKeys>30</KeyGen_NumberOfKeys></Keyboard>
              <Keyboard><KeyboardID>2</KeyboardID><Name>GO</Name><DefaultInputOutputKeyboardAsgnCode>2</DefaultInputOutputKeyboardAsgnCode></Keyboard>
            </ObjectList>
            <ObjectList ObjectType="KeyAction">
              <KeyAction><SourceKeyboardID>1</SourceKeyboardID><DestDivisionID>2</DestDivisionID><ConditionSwitchID>10</ConditionSwitchID><Name>Grt. Ped.8</Name></KeyAction>
            </ObjectList>
            <ObjectList ObjectType="Switch"><Switch><SwitchID>10</SwitchID><Name>CouplerNode_1006</Name></Switch><Switch><SwitchID>11</SwitchID><Name>TremulantNode_1710</Name></Switch></ObjectList>
            <ObjectList ObjectType="Tremulant"><Tremulant><TremulantID>1</TremulantID><Name>Tremulant 1</Name><ControllingSwitchID>11</ControllingSwitchID></Tremulant></ObjectList>
            <ObjectList ObjectType="Stop">
              <Stop><StopID>1006</StopID><Name>CouplerEffect_1006</Name><DivisionID>1</DivisionID><ControllingSwitchID>10</ControllingSwitchID></Stop>
              <Stop><StopID>1710</StopID><Name>TremulantEffect_1710</Name><DivisionID>1</DivisionID><ControllingSwitchID>11</ControllingSwitchID></Stop>
            </ObjectList>
            </Hauptwerk>
            """;
        string folder = Directory.CreateTempSubdirectory("ripieno-effetti").FullName;
        try
        {
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Prova.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Prova.organ");
            File.WriteAllText(hw, xml);
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            var organ = new OdfReader().Read(output);
            Assert.Equal(["Grt. Ped.8", "Tremulant 1"], organ.Switches.Take(2).Select(s => s.Name));
        }
        finally { Directory.Delete(folder, true); }
    }
}
