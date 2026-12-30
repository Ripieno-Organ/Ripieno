using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

public class PerformanceHoldTests
{
    [Fact]
    public void One_holder_that_goes_when_released()
    {
        if (!OperatingSystem.IsLinux()) return;
        string log = Path.Combine(Path.GetTempPath(), "ripieno-hold-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var hold = new PerformanceHold("sh", ["-c", "echo on >> \"$0\"; cat; echo off >> \"$0\"", log]);
            hold.Hold();
            hold.Hold();
            Assert.True(SpinWait.SpinUntil(() => File.Exists(log) && File.ReadAllText(log).Contains("on"), 5000));
            Assert.Equal("on\n", File.ReadAllText(log));
            hold.Release();
            Assert.True(SpinWait.SpinUntil(() => File.ReadAllText(log) == "on\noff\n", 5000));
            hold.Release();   // nothing left to give back
        }
        finally { File.Delete(log); }
    }

    [Fact]
    public void The_status_bar_is_red_only_for_a_quality_that_is_heard()
    {
        Assert.False(AudioLoadLog.Heard(0));
        Assert.False(AudioLoadLog.Heard(1));
        Assert.True(AudioLoadLog.Heard(2));
    }

    [Fact]
    public void A_system_without_the_tool_plays_all_the_same()
    {
        using var hold = new PerformanceHold("ripieno-no-such-tool", []);
        hold.Hold();
        hold.Release();
    }
}
