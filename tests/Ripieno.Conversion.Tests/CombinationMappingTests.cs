using Ripieno.Conversion.Steps;
using Xunit;
using Kind = Ripieno.Conversion.Steps.BuildCombinationsStep.CombinationKind;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Hauptwerk says what a combination piston does through its CombinationTypeCode; getting the
/// classification wrong puts a piston on the wrong keyboard or drops it from the console.
/// </summary>
public class CombinationMappingTests
{
    [Theory]
    [InlineData(1, Kind.MasterCapture)]
    [InlineData(100, Kind.GeneralCancel)]
    [InlineData(2, Kind.General)]
    [InlineData(6, Kind.General)]
    [InlineData(101, Kind.General)]
    [InlineData(120, Kind.General)]
    [InlineData(199, Kind.General)]
    [InlineData(3, Kind.Divisional)]
    [InlineData(7, Kind.Divisional)]
    [InlineData(200, Kind.Divisional)]  // pedal cancel
    [InlineData(320, Kind.Divisional)]  // first manual, piston 20
    [InlineData(899, Kind.Divisional)]
    [InlineData(0, Kind.None)]          // no type code: a Hauptwerk template, not a piston
    [InlineData(4, Kind.None)]          // crescendo, unsupported
    [InlineData(900, Kind.None)]
    public void ClassifiesTheHauptwerkTypeCode(int code, Kind expected) =>
        Assert.Equal(expected, BuildCombinationsStep.Classify(code));

    [Theory]
    [InlineData(200, true)]   // pedal divisional cancel
    [InlineData(300, true)]
    [InlineData(800, true)]
    [InlineData(6, true)]     // generic general cancel
    [InlineData(7, true)]     // generic divisional cancel
    [InlineData(201, false)]
    [InlineData(320, false)]
    [InlineData(101, false)]
    public void RecognisesTheCancelPistons(int code, bool expected) =>
        Assert.Equal(expected, BuildCombinationsStep.IsCancel(code));

    [Fact]
    public void GeneralCancelIsNotTreatedAsAnOrganGeneral()
    {
        // 100 is GrandOrgue's own GC button, not a capturable general
        Assert.Equal(Kind.GeneralCancel, BuildCombinationsStep.Classify(100));
        Assert.NotEqual(Kind.General, BuildCombinationsStep.Classify(100));
    }
}
