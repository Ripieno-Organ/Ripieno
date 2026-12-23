using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Azzio (18 Dec 2026): the first octave has no C#, the set lists its keys as 36, 38, 39, 40, each drawn by its own
/// switch picture. The drawn keyboard must light the key of the note played, not its right-hand neighbour.
/// </summary>
public class HwKeyGapTests
{
    private static string Rows(string type, params string[] rows) =>
        $"<ObjectList ObjectType=\"{type}\">" + string.Concat(rows.Select(r => $"<{type}>" + string.Concat(r.Split(' ').Select(a => a.Split('='))
            .Select(a => $"<{a[0]}>{a[1].Replace('_', ' ')}</{a[0]}>")) + $"</{type}>")) + "</ObjectList>";

    private static GoOrgan Convert(int[] notes)
    {
        string xml = "<Hauptwerk FileFormat=\"Organ\" FileFormatVersion=\"4.00\">"
            + Rows("_General", "Name=Prova Display_ConsoleScreenWidthPixels=800 Display_ConsoleScreenHeightPixels=600")
            + Rows("DisplayPage", "PageID=1 Name=Console")
            + Rows("Division", "DivisionID=1 Name=GO InpGen_NumberOfInputs=5 InpGen_MIDINoteNumberOfFirstInput=36")
            + Rows("Keyboard", "KeyboardID=1 Name=GO ShortName=GO KeyGen_GenerateKeysAutomatically=N DefaultInputOutputKeyboardAsgnCode=2")
            + Rows("KeyboardKey", notes.Select((n, i) => $"KeyboardID=1 SwitchID={100 + i} NormalMIDINoteNumber={n}").ToArray())
            + Rows("KeyAction", "SourceKeyboardID=1 DestDivisionID=1 ActionTypeCode=1 ActionEffectCode=1 MIDINoteNumOfFirstSourceKey=36 NumberOfKeys=5")
            + Rows("Switch", [.. notes.Select((n, i) => $"SwitchID={100 + i} Name=Key{n} Clickable=Y Disp_ImageSetInstanceID={100 + i} Disp_ImageSetIndexEngaged=2 Disp_ImageSetIndexDisengaged=1"),
                "SwitchID=1 Name=Principale Clickable=Y Disp_ImageSetInstanceID=1 Disp_ImageSetIndexEngaged=2 Disp_ImageSetIndexDisengaged=1"])
            + Rows("ImageSet", "ImageSetID=1 ImageWidthPixels=20 ImageHeightPixels=60 InstallationPackageID=1")
            + Rows("ImageSetElement", "ImageSetID=1 ImageIndexWithinSet=1 BitmapFilename=su.png", "ImageSetID=1 ImageIndexWithinSet=2 BitmapFilename=giu.png")
            + Rows("ImageSetInstance", [.. notes.Select((n, i) => $"ImageSetInstanceID={100 + i} ImageSetID=1 DisplayPageID=1 LeftXPosPixels={100 + 20 * i} TopYPosPixels=300"),
                "ImageSetInstanceID=1 ImageSetID=1 DisplayPageID=1 LeftXPosPixels=100 TopYPosPixels=50"])
            + Rows("Stop", "StopID=1 Name=Principale DivisionID=1 ControllingSwitchID=1")
            + Rows("Rank", "RankID=1 Name=Principale")
            + Rows("StopRank", "StopID=1 RankID=1 ActionTypeCode=1 ActionEffectCode=1 MIDINoteNumOfFirstMappedDivisionInputNode=36 NumberOfMappedDivisionInputNodes=5")
            + Rows("Pipe_SoundEngine01", Enumerable.Range(36, 5).Select(n => $"PipeID={n} RankID=1 NormalMIDINoteNumber={n}").ToArray())
            + "</Hauptwerk>";
        string folder = Directory.CreateTempSubdirectory("ripieno-tasti").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "OrganInstallationPackages", "000001"));
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Prova.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Prova.organ");
            File.WriteAllText(hw, xml);
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions
            { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder, AllPerspectives = true }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            return new OdfReader().Read(output);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static GoPanelElement Keyboard(GoOrgan organ) =>
        Assert.Single(organ.Panels.SelectMany(p => p.Elements), e => e.ElementType == PanelElementType.Manual);

    [Fact]
    public void EveryDrawnKeyLightsTheNoteTheSetGivesIt()
    {
        var keys = Keyboard(Convert([36, 38, 39, 40])).ExtraSettings;
        Assert.Equal("4", keys["DisplayKeys"]);
        Assert.Equal(["36", "38", "39", "40"], Enumerable.Range(1, 4).Select(i => keys[$"DisplayKey{i:D3}"]));
        Assert.Equal(["36", "38", "39", "40"], Enumerable.Range(1, 4).Select(i => keys[$"DisplayKey{i:D3}Note"]));
    }

    [Fact]
    public void ConsecutiveKeysNeedNoNoteOfTheirOwn()
    {
        var keys = Keyboard(Convert([36, 37, 38, 39])).ExtraSettings;
        Assert.Equal("36", keys["DisplayFirstNote"]);
        Assert.DoesNotContain(keys.Keys, k => k.StartsWith("DisplayKey0", StringComparison.Ordinal));
    }
}
