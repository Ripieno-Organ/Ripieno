using Ripieno.Conversion.Pipeline;
using Xunit;

namespace Ripieno.Conversion.Tests;

public class ConversionProgressTrackerTests
{
    [Fact]
    public void FollowsThePipelineMessages()
    {
        var t = new ConversionProgressTracker();
        t.Update("[1/11] Load Hauptwerk ODF...");
        Assert.Equal(0, t.Percent);
        Assert.StartsWith("Lettura", t.Activity);

        t.Update("[7/11] Build Stops & Ranks...");
        Assert.Equal(15, t.Percent);

        t.Update("Processing stop 38/75: 2238_Quinta 3");
        Assert.InRange(t.Percent, 50, 53);
        Assert.Equal("Registro 38 di 75: 2238_Quinta 3", t.Activity);

        t.Update("[8/11] Build Couplers...");
        Assert.Equal(90, t.Percent);
        Assert.Equal("Unioni...", t.Activity);

        t.Update("[11/11] Finalize & Validate...");
        t.Update("Writing ODF file...");
        Assert.Equal(99, t.Percent);

        t.Complete();
        Assert.Equal(100, t.Percent);
    }

    [Fact]
    public void NeverGoesBack()
    {
        var t = new ConversionProgressTracker();
        t.Update("[7/11] Build Stops & Ranks...");
        t.Update("Processing stop 70/75: x");
        t.Update("some unrelated message");
        Assert.True(t.Percent > 80);
    }
}
