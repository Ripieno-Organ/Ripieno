using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// What a thread that renders audio asks of Windows. On Windows 11 a process can be "power
/// throttled" (EcoQoS): its threads are parked on the efficiency cores at low clocks and their
/// timers coalesced, which on a hybrid CPU (Intel 12th gen and later) delays a mixing thread by
/// whole milliseconds. Audio must opt out, as the Windows documentation advises for latency-sensitive work.
/// </summary>
public static class AudioThreads
{
    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, int size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    /// <summary>Takes the whole process out of EcoQoS: full speed, timers honoured. True when Windows accepted.</summary>
    public static bool DisablePowerThrottling()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299)) return false;
        try
        {
            // Control bits set, state bits clear = "never throttle this", for both speed and timer resolution
            var state = new PowerThrottlingState { Version = 1, ControlMask = ExecutionSpeed | IgnoreTimerResolution, StateMask = 0 };
            return SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
        }
        catch (Exception)
        {
            return false;   // older Windows: nothing to opt out of
        }
    }
}
