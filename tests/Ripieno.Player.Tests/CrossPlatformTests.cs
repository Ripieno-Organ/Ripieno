using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// The pieces that differ by system (20 Nov 2026, Linux/macOS port): they run on every system of the GitHub build,
/// each where it means something.
/// </summary>
public class CrossPlatformTests
{
    [Fact]
    public void MemInfoLineIsReadInBytes()
    {
        string file = Path.Combine(Path.GetTempPath(), $"meminfo-{Guid.NewGuid():N}");
        File.WriteAllText(file, "MemTotal:       16303716 kB\nMemFree:          612340 kB\nMemAvailable:    9876543 kB\n");
        try
        {
            Assert.Equal(16303716L * 1024, SystemMemory.MemInfo("MemTotal:", file));
            Assert.Equal(9876543L * 1024, SystemMemory.MemInfo("MemAvailable:", file));
            Assert.Null(SystemMemory.MemInfo("SwapTotal:", file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void MemoryOfThisSystemIsPlausible()
    {
        long total = SystemMemory.TotalBytes(), free = SystemMemory.AvailableBytes();
        Assert.True(total > 256L << 20, $"total {total}");
        Assert.InRange(free, 1, total);
        // Where the system answers, free is not the whole RAM (the old fallback said so on Linux/macOS)
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) Assert.True(free < total);
    }

    [Fact]
    public void AutoResetSignalWakesOneWaitThenNoMore()
    {
        using var signal = new WakeSignal(manualReset: false, initiallySet: false);
        Assert.False(signal.WaitOne(5));
        // a thread of its own: with every suite running at once the shared ones came later than the 5 s below
        var setter = new Thread(() => { Thread.Sleep(20); signal.Set(); });
        setter.Start();
        Assert.True(signal.WaitOne(5000));
        setter.Join();
        Assert.False(signal.WaitOne(5));
    }

    [Fact]
    public void ManualResetSignalStaysSetUntilReset()
    {
        using var signal = new WakeSignal(manualReset: true, initiallySet: true);
        Assert.True(signal.WaitOne(0));
        Assert.True(signal.WaitOne(0));
        signal.Reset();
        Assert.False(signal.WaitOne(5));
    }

    [Fact]
    public void SignalHandleIsWhatTheEngineCanSet()
    {
        using var signal = new WakeSignal(manualReset: false, initiallySet: false);
        // Windows: always the event's handle. Elsewhere: the native engine's signal when its library is there, else none
        if (OperatingSystem.IsWindows() || NativeAudio.Available) Assert.NotEqual(0, signal.Handle);
        else Assert.Equal(0, signal.Handle);
    }
}
