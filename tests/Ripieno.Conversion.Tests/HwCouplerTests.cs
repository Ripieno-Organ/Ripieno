using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Hauptwerk key actions that a plain coupler did not render (18 Dec 2026, audit of every server set): bass / melody
/// couplers (Prudhoe, Enigma, Pitea), actions on a few keys, actions on while their switch is off, and a keyboard's own
/// sound wired through a switch (Litomysl's «SW Unison Off», Costa Serina's short octave).
/// </summary>
public class HwCouplerTests
{
    private static string Rows(string type, params string[] rows) =>
        $"<ObjectList ObjectType=\"{type}\">" + string.Concat(rows.Select(r => $"<{type}>" + string.Concat(r.Split(' ').Select(a => a.Split('='))
            .Select(a => $"<{a[0]}>{a[1].Replace('_', ' ')}</{a[0]}>")) + $"</{type}>")) + "</ObjectList>";

    /// <summary>Pedal (keyboard 1, division 1) and Great (keyboard 2, division 2), 24 keys from 36; <paramref name="actions"/> are KeyAction rows.</summary>
    private static GoOrgan Convert(params string[] actions)
    {
        string[] pipes(int rank) => Enumerable.Range(36, 24).Select(n => $"PipeID={rank * 1000 + n} RankID={rank} NormalMIDINoteNumber={n}").ToArray();
        string xml = "<Hauptwerk FileFormat=\"Organ\" FileFormatVersion=\"4.00\">"
            + Rows("_General", "Name=Prova Display_ConsoleScreenWidthPixels=800 Display_ConsoleScreenHeightPixels=600")
            + Rows("DisplayPage", "PageID=1 Name=Console")
            + Rows("Division", "DivisionID=1 Name=Pedale InpGen_NumberOfInputs=24 InpGen_MIDINoteNumberOfFirstInput=36",
                "DivisionID=2 Name=Grand'Organo InpGen_NumberOfInputs=24 InpGen_MIDINoteNumberOfFirstInput=36")
            + Rows("Keyboard", "KeyboardID=1 Name=Pedale KeyGen_NumberOfKeys=24 KeyGen_MIDINoteNumberOfFirstKey=36 DefaultInputOutputKeyboardAsgnCode=1",
                "KeyboardID=2 Name=Grand'Organo KeyGen_NumberOfKeys=24 KeyGen_MIDINoteNumberOfFirstKey=36 DefaultInputOutputKeyboardAsgnCode=2")
            + Rows("KeyAction", ["SourceKeyboardID=1 DestDivisionID=1 ActionTypeCode=1 ActionEffectCode=1", .. actions])
            + Rows("Switch", "SwitchID=1 Name=Subbasso Clickable=Y", "SwitchID=2 Name=Principale Clickable=Y",
                "SwitchID=10 Name=Unione Clickable=Y", "SwitchID=11 Name=Ottava_corta Clickable=Y")
            + Rows("Stop", "StopID=1 Name=Subbasso DivisionID=1 ControllingSwitchID=1", "StopID=2 Name=Principale DivisionID=2 ControllingSwitchID=2")
            + Rows("Rank", "RankID=1 Name=Subbasso", "RankID=2 Name=Principale")
            + Rows("StopRank", "StopID=1 RankID=1 ActionTypeCode=1 ActionEffectCode=1 MIDINoteNumOfFirstMappedDivisionInputNode=36 NumberOfMappedDivisionInputNodes=24",
                "StopID=2 RankID=2 ActionTypeCode=1 ActionEffectCode=1 MIDINoteNumOfFirstMappedDivisionInputNode=36 NumberOfMappedDivisionInputNodes=24")
            + Rows("Pipe_SoundEngine01", [.. pipes(1), .. pipes(2)])
            + "</Hauptwerk>";
        string folder = Directory.CreateTempSubdirectory("ripieno-unioni").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "OrganInstallationPackages", "000001"));
            string definitions = Directory.CreateDirectory(Path.Combine(folder, "OrganDefinitions")).FullName;
            string hw = Path.Combine(definitions, "Prova.Organ_Hauptwerk_xml"), output = Path.Combine(definitions, "Prova.organ");
            File.WriteAllText(hw, xml);
            var result = new ConversionPipeline().ExecuteAsync(new ConversionOptions
            { HwOdfPath = hw, OutputPath = output, SampleSetBasePath = folder, AllPerspectives = true }).GetAwaiter().GetResult();
            Assert.True(File.Exists(output), string.Join("; ", result.Errors));
            return new OdfReader().Read(output); // as the player reads it: the comments too
        }
        finally { Directory.Delete(folder, true); }
    }

    private static GoManual Great(GoOrgan organ) => organ.Manuals.Single(m => m.Name == "Grand'Organo");
    private static GoManual Pedal(GoOrgan organ) => organ.Manuals.Single(m => m.Name == "Pedale");

    [Fact]
    public void ABassCouplerStaysABassCoupler()
    {
        var organ = Convert("SourceKeyboardID=2 DestDivisionID=2 ActionTypeCode=1 ActionEffectCode=1",
            "Name=Basso SourceKeyboardID=2 DestIsKeyboardNotDivision=N DestDivisionID=1 ConditionSwitchID=10 ConditionSwitchLinkIfEngaged=Y ActionTypeCode=2 ActionEffectCode=1");
        var bass = Assert.Single(Great(organ).Couplers);
        Assert.Equal("Bass", bass.CouplerType);
        Assert.Equal("And", bass.Function);
    }

    [Fact]
    public void ABassActionToTheKeyboardsOwnDivisionIsNoUnisonOff()
    {
        // Big Burea's «Ped. Bass»: pedal keyboard -> pedal division, bass type, through a switch
        var organ = Convert("SourceKeyboardID=2 DestDivisionID=2 ActionTypeCode=1 ActionEffectCode=1",
            "Name=Ped._Bass SourceKeyboardID=1 DestDivisionID=1 ConditionSwitchID=10 ConditionSwitchLinkIfEngaged=Y ActionTypeCode=2 ActionEffectCode=1");
        var c = Assert.Single(Pedal(organ).Couplers);
        Assert.False(c.UnisonOff);
        Assert.Equal("Bass", c.CouplerType);
    }

    [Fact]
    public void AnActionOnWhileItsSwitchIsOffWorksOnItsOwnKeysOnly()
    {
        var organ = Convert("SourceKeyboardID=2 DestDivisionID=2 ActionTypeCode=1 ActionEffectCode=1",
            "Name=C#1_8a SourceKeyboardID=2 DestIsKeyboardNotDivision=Y DestKeyboardID=1 ConditionSwitchID=11 ConditionSwitchLinkIfEngaged=N MIDINoteNumOfFirstSourceKey=37 NumberOfKeys=1 MIDINoteNumberIncrement=12 ActionTypeCode=1 ActionEffectCode=1");
        var c = Assert.Single(Great(organ).Couplers);
        Assert.Equal((37, 1, 12), (c.FirstMIDINoteNumber, c.NumberOfKeys, c.DestinationKeyshift));
        Assert.Equal("Not", c.Function);
        Assert.Single(c.SwitchRefs);
    }

    [Fact]
    public void AKeyboardWiredThroughAUnisonOffSwitchGetsAUnisonOff()
    {
        // Litomysl's Positive: no fixed wiring, its sound goes through «Pos Unison Off» (on while the switch is off)
        var organ = Convert("Name=Unison_Off SourceKeyboardID=2 DestDivisionID=2 ConditionSwitchID=10 ConditionSwitchLinkIfEngaged=N MIDINoteNumOfFirstSourceKey=36 NumberOfKeys=61 ActionTypeCode=1 ActionEffectCode=1");
        var off = Assert.Single(Great(organ).Couplers);
        Assert.True(off.UnisonOff);
        Assert.False(off.UnisonOffKeysOnly);
        Assert.Equal("And", off.Function);
        Assert.Empty(Pedal(organ).Couplers);
    }

    [Fact]
    public void ACouplerToAKeyboardWithStopsEndsThere()
    {
        var organ = Convert("SourceKeyboardID=2 DestDivisionID=2 ActionTypeCode=1 ActionEffectCode=1",
            "Name=Ped SourceKeyboardID=2 DestIsKeyboardNotDivision=Y DestKeyboardID=1 ConditionSwitchID=10 ConditionSwitchLinkIfEngaged=Y ActionTypeCode=1 ActionEffectCode=1");
        var c = Assert.Single(Great(organ).Couplers);
        Assert.False(c.CoupleToSubsequentUnisonIntermanualCouplers);
    }

    [Fact]
    public void ALeftOutLinkMeansOnWhileTheSwitchIsOff()
    {
        // Great American (compacted file): «Grt.uni» has no ConditionSwitchLinkIfEngaged = Hauptwerk's default N, so the
        // keyboard sounds while its «uni» tab is in and the tab is a unison off
        var organ = Convert("Name=Grt.uni SourceKeyboardID=2 DestDivisionID=2 ConditionSwitchID=10 MIDINoteNumOfFirstSourceKey=36 NumberOfKeys=61 ActionTypeCode=1 ActionEffectCode=1");
        var off = Assert.Single(Great(organ).Couplers);
        Assert.True(off.UnisonOff);
        Assert.Equal("And", off.Function);
    }

    [Fact]
    public void ASingleKeyWiredThroughASwitchIsSilencedAloneWhileTheSwitchIsOff()
    {
        // Costa Serina: the C# of the short octave sounds its own pipe only with the switch on; the other keys are fixed
        var organ = Convert("SourceKeyboardID=2 DestDivisionID=2 MIDINoteNumOfFirstSourceKey=36 NumberOfKeys=1 ActionTypeCode=1 ActionEffectCode=1",
            "SourceKeyboardID=2 DestDivisionID=2 MIDINoteNumOfFirstSourceKey=38 NumberOfKeys=22 ActionTypeCode=1 ActionEffectCode=1",
            "Name=Cs2 SourceKeyboardID=2 DestDivisionID=2 ConditionSwitchID=11 ConditionSwitchLinkIfEngaged=Y MIDINoteNumOfFirstSourceKey=37 NumberOfKeys=1 ActionTypeCode=1 ActionEffectCode=1");
        var off = Assert.Single(Great(organ).Couplers);
        Assert.True(off.UnisonOff);
        Assert.True(off.UnisonOffKeysOnly);
        Assert.Equal((37, 1), (off.FirstMIDINoteNumber, off.NumberOfKeys));
        Assert.Equal("Not", off.Function);
    }

    [Fact]
    public void ACouplerCoversOnlyTheKeysOfItsAction()
    {
        var organ = Convert("SourceKeyboardID=2 DestDivisionID=2 ActionTypeCode=1 ActionEffectCode=1",
            "Name=Pedale_al_GO SourceKeyboardID=1 DestIsKeyboardNotDivision=Y DestKeyboardID=2 ConditionSwitchID=10 ConditionSwitchLinkIfEngaged=Y MIDINoteNumOfFirstSourceKey=36 NumberOfKeys=12 ActionTypeCode=1 ActionEffectCode=1");
        var c = Assert.Single(Pedal(organ).Couplers);
        Assert.Equal((36, 12, "And"), (c.FirstMIDINoteNumber, c.NumberOfKeys, c.Function));
    }
}
