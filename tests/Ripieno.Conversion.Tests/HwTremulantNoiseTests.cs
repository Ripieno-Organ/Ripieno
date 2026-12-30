using Ripieno.Conversion.Pipeline;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Custom Organ Design Module sets (27 Dec 2026, Prudhoe Methodist, St. Stephen's): the knock of the tremulant's lever is
/// always on in the definition, as a blower is, and it was taken for the blower.
/// </summary>
public class HwTremulantNoiseTests
{
    [Theory]
    [InlineData("Noises: Tremulant Action", "TremulantActionNoise", false)]
    [InlineData("Noises: Blower", "BlowerNoise", true)]
    [InlineData("Noises: Blower", "TremulantAndBlowerNoise", true)]
    public void OnlyABlowerBecomesTheBlower(string rank, string folderOfSample, bool blower)
    {
        string xml = $"""
            <Hauptwerk FileFormat="Organ" FileFormatVersion="4.00">
            <ObjectList ObjectType="_General"><_General><Name>Prova</Name></_General></ObjectList>
            <ObjectList ObjectType="Division"><Division><DivisionID>1</DivisionID><Name>GO</Name></Division></ObjectList>
            <ObjectList ObjectType="Keyboard"><Keyboard><KeyboardID>1</KeyboardID><Name>GO</Name><DefaultInputOutputKeyboardAsgnCode>2</DefaultInputOutputKeyboardAsgnCode></Keyboard></ObjectList>
            <ObjectList ObjectType="Switch"><Switch><SwitchID>10</SwitchID><Name>Node</Name></Switch></ObjectList>
            <ObjectList ObjectType="Rank"><Rank><RankID>9</RankID><Name>{rank}</Name></Rank></ObjectList>
            <ObjectList ObjectType="Stop"><Stop><StopID>1</StopID><Name>Effect</Name><DivisionID>1</DivisionID><ControllingSwitchID>10</ControllingSwitchID></Stop></ObjectList>
            <ObjectList ObjectType="StopRank"><StopRank><StopID>1</StopID><RankID>9</RankID><ActionTypeCode>21</ActionTypeCode><ActionEffectCode>1</ActionEffectCode><MIDINoteNumOfFirstMappedDivisionInputNode>60</MIDINoteNumOfFirstMappedDivisionInputNode><NumberOfMappedDivisionInputNodes>1</NumberOfMappedDivisionInputNodes></StopRank></ObjectList>
            <ObjectList ObjectType="Pipe_SoundEngine01"><Pipe_SoundEngine01><PipeID>5</PipeID><RankID>9</RankID><NormalMIDINoteNumber>60</NormalMIDINoteNumber></Pipe_SoundEngine01></ObjectList>
            <ObjectList ObjectType="Pipe_SoundEngine01_Layer"><Pipe_SoundEngine01_Layer><LayerID>6</LayerID><PipeID>5</PipeID></Pipe_SoundEngine01_Layer></ObjectList>
            <ObjectList ObjectType="Pipe_SoundEngine01_AttackSample"><Pipe_SoundEngine01_AttackSample><UniqueID>7</UniqueID><LayerID>6</LayerID><SampleID>8</SampleID></Pipe_SoundEngine01_AttackSample></ObjectList>
            <ObjectList ObjectType="Sample"><Sample><SampleID>8</SampleID><InstallationPackageID>2</InstallationPackageID><SampleFilename>{folderOfSample}/060-C.wav</SampleFilename></Sample></ObjectList>
            </Hauptwerk>
            """;
        string folder = Directory.CreateTempSubdirectory("ripieno-tremolo").FullName;
        try
        {
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Prova.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Prova.organ");
            File.WriteAllText(hw, xml);
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            var organ = new OdfReader().Read(output);
            Assert.Equal(blower, organ.Manuals.SelectMany(m => m.Stops).Any(s => GoNoise.FromName(s.Name) == GoNoiseKind.Blower));
        }
        finally { Directory.Delete(folder, true); }
    }
}
