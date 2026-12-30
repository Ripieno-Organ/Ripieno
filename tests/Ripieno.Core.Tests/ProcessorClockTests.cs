using Ripieno.Core.Io;

namespace Ripieno.Core.Tests;

/// <summary>A processor the system holds back is told from one that works as it can (27 Dec 2026).</summary>
public class ProcessorClockTests
{
    [Fact]
    public void The_kernels_files_give_the_fastest_core_and_the_highest_top()
    {
        // The laptop without its battery, full organ: every core near 800 MHz of 3600
        var held = ProcessorClock.FromSysfs([("800123\n", "3600000\n"), ("799870", "3600000"), ("812000", "3600000")]);
        Assert.Equal(new ProcessorClock.Reading(812, 3600), held);
        Assert.True(held!.Value.Held);
        // The same with the power profile on «performance»: 1500 of 3600 is still held back
        Assert.True(ProcessorClock.FromSysfs([("1500000", "3600000")])!.Value.Held);
        // A sound PC at work, and one idle core beside a busy one
        Assert.False(ProcessorClock.FromSysfs([("3400000", "3600000"), ("800000", "3600000")])!.Value.Held);
    }

    [Fact]
    public void Cores_that_say_nothing_are_no_reading()
    {
        Assert.Null(ProcessorClock.FromSysfs([]));
        Assert.Null(ProcessorClock.FromSysfs([(null, "3600000"), ("", ""), ("<unknown>", "3600000")]));
        Assert.Equal(new ProcessorClock.Reading(2000, 3600), ProcessorClock.FromSysfs([(null, null), ("2000000", "3600000")]));
    }

    [Fact]
    public void Windows_limit_counts_when_it_is_lower_than_the_current_speed()
    {
        Assert.False(ProcessorClock.FromWindows([(3400, 3600, 3600), (3400, 3600, 0)])!.Value.Held);
        Assert.True(ProcessorClock.FromWindows([(3600, 3600, 1200)])!.Value.Held);
        Assert.Null(ProcessorClock.FromWindows([]));
    }

    [Fact]
    public void This_PC_under_load_gives_a_reading_that_makes_sense_or_none()
    {
        if (ProcessorClock.UnderLoad(150) is not { } clock) return;   // a system that does not say
        Assert.InRange(clock.MaxMhz, 400, 10000);
        Assert.InRange(clock.CurrentMhz, 100, 10000);
    }
}
