using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Core.Tests;

/// <summary>Keys the player needs and the reader used to lose: tremulant type, Not switches, coupler ranges.</summary>
public sealed class OdfLogicDrawstopTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"odf-logic-{Guid.NewGuid():N}.organ");

    public void Dispose() => File.Delete(_file);

    private GoOrgan ReadText(string text)
    {
        File.WriteAllText(_file, text);
        return new OdfReader().Read(_file);
    }

    [Fact]
    public void TremulantType_Wave_is_read_back()
    {
        var organ = ReadText("[Organ]\nNumberOfTremulants=2\n[Tremulant001]\nName=T\nTremulantType=Wave\n[Tremulant002]\nName=S\n");

        Assert.Equal(TremulantType.Wave, organ.Tremulants[0].TremType);
        Assert.Equal(TremulantType.Synth, organ.Tremulants[1].TremType);
    }

    [Fact]
    public void A_Not_switch_keeps_its_single_reference_without_SwitchCount()
    {
        var organ = ReadText("[Organ]\nNumberOfSwitches=2\n[Switch001]\nName=A\n[Switch002]\nName=notA\nFunction=Not\nSwitch001=1\n");

        Assert.Equal([1], organ.Switches[1].SwitchRefs);

        new OdfWriter().Write(organ, _file);
        string written = File.ReadAllText(_file);
        string section = written[written.IndexOf("[Switch002]", StringComparison.Ordinal)..];
        Assert.Contains("Switch001=1", section);
        Assert.DoesNotContain("SwitchCount", section);
    }

    [Fact]
    public void A_coupler_without_range_keys_covers_every_key_like_GrandOrgue()
    {
        var organ = ReadText("[Organ]\nNumberOfManuals=1\n[Manual001]\nName=M\nNumberOfCouplers=1\nCoupler001=1\n" +
                             "[Coupler001]\nName=C\nDestinationManual=1\nDestinationKeyshift=12\n");

        var c = organ.Manuals[0].Couplers[0];
        Assert.Equal(0, c.FirstMIDINoteNumber);
        Assert.Equal(127, c.NumberOfKeys);
    }
}
