using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Core.Tests;

/// <summary>GCState, StoreInGeneral, StoreInDivisional and Protected: read, and written back only when set.</summary>
public sealed class OdfCombinationFlagsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"odf-cmbflags-{Guid.NewGuid():N}.organ");

    public void Dispose() => File.Delete(_file);

    private const string Organ =
        "[Organ]\nHasPedals=N\nNumberOfManuals=1\nNumberOfTremulants=1\nNumberOfSwitches=1\nNumberOfGenerals=1\n" +
        "[Manual001]\nName=M\nNumberOfStops=2\nStop001=1\nStop002=2\nNumberOfCouplers=1\nCoupler001=1\nNumberOfDivisionals=1\nDivisional001=1\n" +
        "[Stop001]\nName=Principale\nGCState=1\nStoreInGeneral=N\nNumberOfAccessiblePipes=0\n" +
        "[Stop002]\nName=Ottava\nNumberOfAccessiblePipes=0\n" +
        "[Coupler001]\nName=C\nDestinationManual=1\nGCState=-1\nStoreInDivisional=N\n" +
        "[Tremulant001]\nName=T\nStoreInGeneral=N\nStoreInDivisional=N\nGCState=-1\n" +
        "[Switch001]\nName=S\nGCState=1\nStoreInDivisional=N\n" +
        "[General001]\nName=G\nProtected=Y\nNumberOfStops=0\n" +
        "[Divisional001]\nName=D\nProtected=Y\nNumberOfStops=0\n";

    private GoOrgan ReadText(string text)
    {
        File.WriteAllText(_file, text);
        return new OdfReader().Read(_file);
    }

    private static void AssertFlags(GoOrgan organ)
    {
        var stop = organ.Manuals[0].Stops[0];
        Assert.Equal(1, stop.GcState);
        Assert.False(stop.StoreInGeneral);
        Assert.True(stop.StoreInDivisional);
        var plain = organ.Manuals[0].Stops[1];
        Assert.Equal(0, plain.GcState);
        Assert.True(plain.StoreInGeneral);
        Assert.True(plain.StoreInDivisional);

        var coupler = organ.Manuals[0].Couplers[0];
        Assert.Equal(-1, coupler.GcState);
        Assert.True(coupler.StoreInGeneral);
        Assert.False(coupler.StoreInDivisional);

        var trem = organ.Tremulants[0];
        Assert.Equal(-1, trem.GcState);
        Assert.False(trem.StoreInGeneral);
        Assert.False(trem.StoreInDivisional);

        var sw = organ.Switches[0];
        Assert.Equal(1, sw.GcState);
        Assert.True(sw.StoreInGeneral);
        Assert.False(sw.StoreInDivisional);

        Assert.True(organ.Generals[0].Protected);
        Assert.True(organ.Manuals[0].Divisionals[0].Protected);
        Assert.Equal(1, organ.Manuals[0].Divisionals[0].OdfNumber); // the .cmb group is [Divisional001]
    }

    [Fact]
    public void The_flags_are_read()
    {
        AssertFlags(ReadText(Organ));
    }

    [Fact]
    public void The_flags_survive_a_write_and_a_new_read()
    {
        new OdfWriter().Write(ReadText(Organ), _file);
        AssertFlags(new OdfReader().Read(_file));
    }

    [Fact]
    public void Default_flags_add_no_keys()
    {
        new OdfWriter().Write(ReadText(Organ), _file);
        string written = File.ReadAllText(_file);
        string ottava = written[written.IndexOf("[Stop002]", StringComparison.Ordinal)..];
        ottava = ottava[..ottava.IndexOf("\n[", StringComparison.Ordinal)];

        Assert.DoesNotContain("GCState", ottava);
        Assert.DoesNotContain("StoreIn", ottava);
    }
}
