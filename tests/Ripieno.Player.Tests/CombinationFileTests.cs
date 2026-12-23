using System.Text;
using System.Text.Json;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>GrandOrgue's .cmb: what we write GO can read, and what GO writes we read.</summary>
public sealed class CombinationFileTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"cmb-{Guid.NewGuid():N}.cmb");

    public void Dispose() => File.Delete(_file);

    /// <summary>The setter test organ plus one ODF general, a Swell divisional read from [Divisional007] and a Great switch.</summary>
    private static GoOrgan TestOrgan()
    {
        var odf = CombinationSetterTests.TestOrgan();
        odf.Generals.Add(new GoGeneral { Name = "G1" });
        odf.Manuals[2].Divisionals.Add(new GoDivisional { Name = "D1", OdfNumber = 7 });
        odf.Switches.Add(new GoSwitch { Name = "Ventile" });
        odf.Manuals[1].SwitchRefs.Add(1);
        return odf;
    }

    private static OrganController Build() => CombinationSetterTests.Build(TestOrgan());

    private static void Draw(OrganController o, params Drawstop[] on)
    {
        foreach (var d in o.AllDrawstops) d.Set(on.Contains(d));
    }

    private static string[] Drawn(OrganController o) => o.AllDrawstops.Where(d => d.IsEngaged).Select(d => d.Name).ToArray();

    private static string SetterJson(OrganController o)
    {
        var s = o.ExportCombinations();
        return JsonSerializer.Serialize(new { s.Sequencer, s.SetterGenerals, s.Crescendo, s.CrescendoOverride });
    }

    [Fact]
    public void Our_file_has_GrandOrgue_groups_and_keys()
    {
        var o = Build();
        Draw(o, o.Manuals[1].Stops[0], o.Manuals[2].Stops[1]);
        o.Sequencer.Recall(7);
        o.Sequencer.Store();

        string text = CombinationFile.Format(o, @"C:\Organi\Prova.organ");

        Assert.StartsWith("[Divisional007]\nHasScope=N\nIsFull=N\nNumberOfCouplers=0\nNumberOfStops=0\n", text);
        Assert.Contains("[Organ]\nChurchAddress=\nChurchName=Prova\nODFPath=C:\\Organi\\Prova.organ\n", text);
        Assert.Contains("[FrameGeneral008]\n", text);
        Assert.DoesNotContain("[FrameGeneral001]", text);
        Assert.Contains("[SetterCrescendo0]\nOverrideMode=Y\n", text);
        string frame = text[text.IndexOf("[FrameGeneral008]", StringComparison.Ordinal)..];
        frame = frame[..frame.IndexOf("\n[", StringComparison.Ordinal)];
        Assert.Contains("StopManual002=1\nStopManual003=1\n", frame); // Great is ODF manual 1 (HasPedals)
        Assert.Contains("StopNumber002=1\nStopNumber003=-2\n", frame);
        Assert.Contains("NumberOfStops=5\n", frame);
        Assert.Contains("SwitchManual001=-1\nSwitchNumber001=-1\n", frame);
        Assert.Contains("NumberOfDivisionalCouplers=0\n", frame);
    }

    [Fact]
    public void A_saved_file_loads_into_a_new_organ()
    {
        var first = Build();
        Draw(first, first.Manuals[0].Stops[0], first.Switches[0]);
        first.Sequencer.Recall(3);
        first.Sequencer.Store();
        first.SetterGenerals.SetBank(4);
        Draw(first, first.Manuals[1].Couplers[0], first.Tremulants[0]);
        first.SetterGenerals.Store(12);
        first.Crescendo.SetBank(3);
        first.Crescendo.OverrideMode = false;
        first.SetterType = SetterType.Scope;
        Draw(first, first.Manuals[2].Stops[0]);
        first.Crescendo.Store(32);
        first.SetterType = SetterType.Regular;
        Draw(first, first.Manuals[1].Stops[1]);
        first.SetMode = true;
        first.RecallGeneral(1);
        first.SetMode = true;   // Set serves one memory: it went off after the store above
        first.RecallDivisional(2, 1);
        first.SetMode = false;
        CombinationFile.Save(first, _file);

        var second = Build();
        CombinationFile.Load(second, _file);

        Assert.Equal(SetterJson(first), SetterJson(second));
        Assert.Equal("Prova", CombinationFile.ReadOrganName(_file));
        Assert.Equal(0xEF, File.ReadAllBytes(_file)[0]); // UTF-8 BOM like GOConfigFileWriter
        Draw(second, second.Manuals[2].Stops[1]);
        second.RecallGeneral(1);
        Assert.Equal(["Ottava 4"], Drawn(second));
        second.Manuals[2].Stops[1].Set(true);
        second.RecallDivisional(2, 1);
        Assert.Equal(["Ottava 4"], Drawn(second)); // the divisional stored the Swell all off
    }

    /// <summary>Written by hand the way GrandOrgue saves an organ's settings (.cmb), unsorted and with other keys.</summary>
    private const string GoSample =
        "\uFEFF[Organ]\nChurchName=Prova\nODFHash=0123456789\nVolume=-15\nTemperament=Original\n" +
        "[FrameGeneral001]\nHasScope=N\nIsFull=N\nNumberOfStops=2\nStopManual001=0\nStopNumber001=1\nStopManual002=2\nStopNumber002=-1\n" +
        "NumberOfCouplers=1\nCouplerManual001=1\nCouplerNumber001=1\nNumberOfTremulants=1\nTremulantNumber001=1\n" +
        "NumberOfSwitches=1\nSwitchManual001=1\nSwitchNumber001=1\nNumberOfDivisionalCouplers=0\n" +
        "[General001]\nNumberOfStops=1\nStopManual001=1\nStopNumber001=2\nNumberOfCouplers=0\nNumberOfTremulants=0\nNumberOfSwitches=0\nNumberOfDivisionalCouplers=0\n" +
        "[Divisional007]\nNumberOfStops=1\nStop001=2\nNumberOfCouplers=0\nNumberOfTremulants=0\nNumberOfSwitches=0\n" +
        "[SetterCrescendo1]\nOverrideMode=N\n" +
        "[SetterCrescendo2_003]\nNumberOfStops=1\nStopManual001=2\nStopNumber001=2\nIsFull=Y\n" +
        "[Stop001]\nDefaultToEngaged=Y\n";

    [Fact]
    public void A_GrandOrgue_file_is_read()
    {
        File.WriteAllText(_file, GoSample, new UTF8Encoding(false));
        var o = Build();
        o.Sequencer.Recall(500);
        o.Sequencer.Store(); // the file has no frame 501: it is emptied

        CombinationFile.Load(o, _file);

        Draw(o, o.Manuals[2].Stops[0], o.Manuals[1].Stops[0]);
        o.Sequencer.Recall(0);
        // GO's .cmb load leaves what the frame does not mention (Principale) as it is
        Assert.Equal(["Subbasso 16", "Principale 8", "Sw/Gt", "Tremolo", "Ventile"], Drawn(o));
        Assert.True(o.Sequencer.IsEmpty(500));

        Draw(o);
        o.RecallGeneral(1);
        Assert.Equal(["Ottava 4"], Drawn(o));
        Draw(o);
        o.RecallDivisional(2, 1);
        Assert.Equal(["Oboe 8"], Drawn(o));

        o.Crescendo.SetBank(1);
        Assert.False(o.Crescendo.OverrideMode);
        Assert.False(o.Crescendo.IsEmpty(3));
        Assert.Equal("Prova", CombinationFile.ReadOrganName(_file));
    }

    [Fact]
    public void Protected_ODF_combinations_keep_the_ODF_state()
    {
        var odf = TestOrgan();
        odf.Generals[0].Protected = true;
        odf.Generals[0].StopRefs.Add(new GoGeneralRef { ManualIndex = 2, Index = 2, IsOn = true });
        var o = CombinationSetterTests.Build(odf);
        File.WriteAllText(_file, GoSample, new UTF8Encoding(false));

        CombinationFile.Load(o, _file);
        Draw(o);
        o.RecallGeneral(1);

        Assert.Equal(["Oboe 8"], Drawn(o));
    }
}
