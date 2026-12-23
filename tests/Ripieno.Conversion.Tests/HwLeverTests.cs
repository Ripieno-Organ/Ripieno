using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// The Sesquialtera lever of Azzio (17 Dec 2026), reduced to its rows: off, first rank only (button 6), both ranks
/// (button 7). Both stops hang from the internal switch 26, the amplitude controls 13 and 14 decide what is heard, the
/// picture follows control 25.
/// </summary>
public class HwLeverTests
{
    private static string Rows(string type, params string[] rows) =>
        $"<ObjectList ObjectType=\"{type}\">" + string.Concat(rows.Select(r => $"<{type}>" + string.Concat(r.Split(' ').Select(a => a.Split('='))
            .Select(a => $"<{a[0]}>{a[1].Replace('_', ' ')}</{a[0]}>")) + $"</{type}>")) + "</ObjectList>";

    private static GoOrgan Convert(string? group = null, Func<string, string>? file = null)
    {
        string[] pipes(int rank, int from, int to) => Enumerable.Range(from, to - from + 1).Select(n => $"PipeID={rank * 1000 + n} RankID={rank} NormalMIDINoteNumber={n}").ToArray();
        string[] layers(int rank, int from, int to, int control, int lowControl = 0) => Enumerable.Range(from, to - from + 1)
            .Select(n => $"LayerID={rank * 1000 + n} PipeID={rank * 1000 + n} AmpLvl_ScalingContinuousControlID={(n < 48 && lowControl > 0 ? lowControl : control)}").ToArray();
        string xml = "<Hauptwerk FileFormat=\"Organ\" FileFormatVersion=\"4.00\">"
            + Rows("_General", "Name=Prova Display_ConsoleScreenWidthPixels=800 Display_ConsoleScreenHeightPixels=600")
            + Rows("DisplayPage", "PageID=1 Name=Console")
            + Rows("Division", "DivisionID=1 Name=GO InpGen_NumberOfInputs=24 InpGen_MIDINoteNumberOfFirstInput=36")
            + Rows("Keyboard", "KeyboardID=1 Name=GO KeyGen_NumberOfKeys=24 KeyGen_MIDINoteNumberOfFirstKey=36 DefaultInputOutputKeyboardAsgnCode=2")
            + Rows("KeyAction", "SourceKeyboardID=1 DestDivisionID=1 ActionTypeCode=1 ActionEffectCode=1")
            + Rows("Switch",
                "SwitchID=6 Name=06._Sesquialtera_(prima_fila) Clickable=Y Disp_ImageSetInstanceID=22 Disp_ImageSetIndexEngaged=1 Disp_ImageSetIndexDisengaged=1 DefaultInputOutputSwitchAsgnCode=2104",
                "SwitchID=7 Name=07._Sesquialtera_(due_file) Clickable=Y Disp_ImageSetInstanceID=21 Disp_ImageSetIndexEngaged=1 Disp_ImageSetIndexDisengaged=1 DefaultInputOutputSwitchAsgnCode=2105",
                "SwitchID=21 Clickable=N", "SwitchID=22 Clickable=N", "SwitchID=23 Clickable=N", "SwitchID=26 Clickable=N")
            + (group ?? Rows("SwitchLinkage",
                "SourceSwitchID=7 DestSwitchID=6 SourceSwitchLinkIfEngaged=Y EngageLinkActionCode=2 DisengageLinkActionCode=7",
                "SourceSwitchID=6 DestSwitchID=7 ConditionSwitchID=7 SourceSwitchLinkIfEngaged=Y ConditionSwitchLinkIfEngaged=Y EngageLinkActionCode=2 DisengageLinkActionCode=7"))
            + Rows("SwitchLinkage",
                "SourceSwitchID=6 DestSwitchID=22 ConditionSwitchID=23 SourceSwitchLinkIfEngaged=Y ConditionSwitchLinkIfEngaged=N EngageLinkActionCode=1 DisengageLinkActionCode=2",
                "SourceSwitchID=7 DestSwitchID=23 SourceSwitchLinkIfEngaged=Y EngageLinkActionCode=1 DisengageLinkActionCode=2",
                "SourceSwitchID=23 DestSwitchID=21 ConditionSwitchID=22 SourceSwitchLinkIfEngaged=N ConditionSwitchLinkIfEngaged=N EngageLinkActionCode=1 DisengageLinkActionCode=2",
                "SourceSwitchID=21 DestSwitchID=26 SourceSwitchLinkIfEngaged=N EngageLinkActionCode=1 DisengageLinkActionCode=2")
            + Rows("ContinuousControl", "ControlID=13 Clickable=N", "ControlID=14 Clickable=N DefaultValue=127", "ControlID=20 Clickable=N DefaultValue=63",
                "ControlID=21 Clickable=N DefaultValue=127", "ControlID=22 Clickable=N", "ControlID=25 Name=Leva Clickable=N ImageSetInstanceID=6")
            + Rows("ContinuousControlLinkage",
                "SourceControlID=21 DestControlID=13 ConditionSwitchID=22 ConditionSwitchLinkIfEngaged=Y SourceControlValueCoefficient=1",
                "SourceControlID=22 DestControlID=13 ConditionSwitchID=22 ConditionSwitchLinkIfEngaged=N SourceControlValueCoefficient=1",
                "SourceControlID=13 DestControlID=14 InvertSourceControlValue=Y SourceControlValueCoefficient=1",
                "SourceControlID=22 DestControlID=25 ConditionSwitchID=21 ConditionSwitchLinkIfEngaged=Y SourceControlValueCoefficient=1",
                "SourceControlID=20 DestControlID=25 ConditionSwitchID=22 ConditionSwitchLinkIfEngaged=Y SourceControlValueCoefficient=1",
                "SourceControlID=21 DestControlID=25 ConditionSwitchID=23 ConditionSwitchLinkIfEngaged=Y SourceControlValueCoefficient=1")
            + Rows("ContinuousControlImageSetStage", "ImageSetID=6 HighestContinuousControlValue=1 ImageSetIndex=3",
                "ImageSetID=6 HighestContinuousControlValue=64 ImageSetIndex=2", "ImageSetID=6 HighestContinuousControlValue=127 ImageSetIndex=1")
            + Rows("ImageSet", "ImageSetID=6 ImageWidthPixels=40 ImageHeightPixels=10 InstallationPackageID=1",
                "ImageSetID=21 ImageWidthPixels=20 ImageHeightPixels=10 InstallationPackageID=1 ClickableAreaRightRelativeXPosPixels=19 ClickableAreaBottomRelativeYPosPixels=9")
            + Rows("ImageSetElement", "ImageSetID=6 ImageIndexWithinSet=1 BitmapFilename=due.png", "ImageSetID=6 ImageIndexWithinSet=2 BitmapFilename=una.png",
                "ImageSetID=6 ImageIndexWithinSet=3 BitmapFilename=spenta.png", "ImageSetID=21 ImageIndexWithinSet=1 BitmapFilename=vuota.png")
            + Rows("ImageSetInstance", "ImageSetInstanceID=6 ImageSetID=6 DisplayPageID=1 LeftXPosPixels=100 TopYPosPixels=50",
                "ImageSetInstanceID=21 ImageSetID=21 DisplayPageID=1 LeftXPosPixels=100 TopYPosPixels=50", "ImageSetInstanceID=22 ImageSetID=21 DisplayPageID=1 LeftXPosPixels=120 TopYPosPixels=50")
            + Rows("Stop", "StopID=6 Name=Sesquialtera_(prima_fila) DivisionID=1 ControllingSwitchID=26 Hint_DefaultAssignmentCodeOfAssocInputOutputSwitch=2104",
                "StopID=7 Name=Sesquialtera_(due_file) DivisionID=1 ControllingSwitchID=26 Hint_DefaultAssignmentCodeOfAssocInputOutputSwitch=2105")
            + Rows("Rank", "RankID=6 Name=prima", "RankID=7 Name=due")
            + Rows("StopRank", "StopID=6 RankID=6 ActionTypeCode=1 ActionEffectCode=1 MIDINoteNumOfFirstMappedDivisionInputNode=36 NumberOfMappedDivisionInputNodes=24",
                "StopID=7 RankID=7 ActionTypeCode=1 ActionEffectCode=1 MIDINoteNumOfFirstMappedDivisionInputNode=36 NumberOfMappedDivisionInputNodes=24")
            + Rows("Pipe_SoundEngine01", [.. pipes(6, 36, 59), .. pipes(7, 48, 59)])
            // the 12 low notes of the first rank sound in both positions (control 21: always open)
            + Rows("Pipe_SoundEngine01_Layer", [.. layers(6, 36, 59, 13, 21), .. layers(7, 48, 59, 14)])
            + "</Hauptwerk>";
        string folder = Directory.CreateTempSubdirectory("ripieno-leva").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "OrganInstallationPackages", "000001"));
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Prova.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Prova.organ");
            File.WriteAllText(hw, file?.Invoke(xml) ?? xml);
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions
            { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder, AllPerspectives = true }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            Assert.True(File.Exists(Path.Combine(definitions, "Ripieno-trasparente-40x10.png")));
            return new OdfReader().Read(output); // as the player reads it: the comments too
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void EveryPositionIsAStopWithItsOwnButton()
    {
        var organ = Convert();
        var stops = organ.Manuals.SelectMany(m => m.Stops).Where(s => s.Name.StartsWith("Sesquialtera", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Sesquialtera (prima fila)", "Sesquialtera (due file)"], stops.Select(s => s.Name));

        var one = Assert.Single(stops[0].RankRefs);
        Assert.Equal((1, 24), (one.FirstAccessibleKeyNumber, one.PipeCount));
        // both ranks: the low notes of the first, then the second, no key twice
        Assert.Equal([(1, 12), (13, 12)], stops[1].RankRefs.Select(r => (r.FirstAccessibleKeyNumber, r.PipeCount)));
        Assert.Equal(12, organ.Ranks[stops[1].RankRefs[0].RankNumber - 1].Pipes.Count);

        var first = organ.Switches[stops[0].SwitchRefs[0] - 1];
        Assert.Equal("Sesquialtera (prima fila)", first.Name);
        Assert.Equal("Not", organ.Switches[stops[0].SwitchRefs[1] - 1].Function); // in GrandOrgue both can be on: two ranks win
        Assert.Equal([stops[1].SwitchRefs[0]], first.Excludes);
        Assert.Equal([stops[0].SwitchRefs[0]], organ.Switches[stops[1].SwitchRefs[0] - 1].Excludes);
    }

    [Fact]
    public void TheLeverIsDrawnInEveryPositionUnderItsButtons()
    {
        var organ = Convert();
        var elements = organ.Panels[0].Elements.Where(e => e.ElementType == PanelElementType.Switch).ToList();
        Assert.Equal(["spenta.png", "una.png", "due.png", "vuota.png", "vuota.png"], elements.Select(e => e.ImageOn!.Split('\\')[^1]));
        Assert.All(elements.Take(3), e => Assert.Equal("Ripieno-trasparente-40x10.png", e.ImageOff));
        Assert.All(elements.Take(3), e => Assert.Equal("And", organ.Switches[e.ElementIndex - 1].Function));
        Assert.All(elements.Skip(3), e => Assert.Equal("Input", organ.Switches[e.ElementIndex - 1].Function));
    }

    /// <summary>Hauptwerk 2 files of 2007 (Prib Pozitiv): the types all lower case, stop names that lost their beginning.</summary>
    [Fact]
    public void AFileWithLowerCaseTypesGivesTheSameOrgan()
    {
        static string Lower(string xml) => System.Text.RegularExpressions.Regex.Replace(xml, "ObjectType=\"(\\w+)\"><",
            m => m.Value.ToLowerInvariant().Replace("objecttype", "ObjectType"));
        var (normal, old) = (Convert(), Convert(file: xml => System.Text.RegularExpressions.Regex.Replace(Lower(xml), "</?(_General|Stop|StopRank|Switch|SwitchLinkage|Rank|KeyAction)>",
            m => m.Value.ToLowerInvariant()).Replace("<Name>prima<", "<Name>Sesquialtera (prima fila)<").Replace("<StopID>6</StopID><Name>Sesquialtera", "<StopID>6</StopID><Name>quialtera")));
        Assert.Equal(normal.Manuals.SelectMany(m => m.Stops).Select(s => (s.Name, s.RankRefs.Count)), old.Manuals.SelectMany(m => m.Stops).Select(s => (s.Name, s.RankRefs.Count)));
    }

    [Fact]
    public void ARadioGroupExcludesToo()
    {
        var organ = Convert(Rows("SwitchExclusiveSelectGroup", "GroupID=1 Name=Leva") + Rows("SwitchExclusiveSelectGroupElement", "SwitchID=6 GroupID=1", "SwitchID=7 GroupID=1"));
        Assert.All(organ.Switches.Where(s => s.Function == "Input"), s => Assert.Single(s.Excludes));
    }
}
