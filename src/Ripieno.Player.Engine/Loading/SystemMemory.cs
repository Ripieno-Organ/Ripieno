using System.Globalization;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// Physical memory of the PC: Windows (GlobalMemoryStatusEx), Linux and Android (/proc/meminfo), macOS (sysctl + the VM
/// statistics), 20 Nov 2026. Elsewhere, or when the system does not answer, a guess from the GC: the total, which as
/// "free" is too generous, so the RAM guard of the load is only as good as the system that answers.
/// </summary>
public static class SystemMemory
{
    /// <summary>RAM of the PC; a fallback guess where it cannot be read.</summary>
    public static long TotalBytes()
    {
        try
        {
            if (OperatingSystem.IsWindows() && Windows(out var status)) return (long)status.TotalPhys;
            if ((OperatingSystem.IsLinux() || OperatingSystem.IsAndroid()) && MemInfo("MemTotal:") is long linux) return linux;
            if (OperatingSystem.IsMacOS() && MacTotal() is long mac) return mac;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException) { }
        return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    }

    /// <summary>Bytes of RAM free right now (what the system can give without paging); a fallback guess where it cannot be read.</summary>
    public static long AvailableBytes()
    {
        try
        {
            if (OperatingSystem.IsWindows() && Windows(out var status)) return (long)status.AvailPhys;
            // MemAvailable: free + the caches the kernel gives back at once (what "free -h" calls available)
            if ((OperatingSystem.IsLinux() || OperatingSystem.IsAndroid()) && MemInfo("MemAvailable:") is long linux) return linux;
            if (OperatingSystem.IsMacOS() && MacAvailable() is long mac) return mac;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException) { }
        return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    }

    /// <summary>
    /// Gives the memory of what is no longer used back to Windows, samples read on demand included. A DemandSample waiting for its
    /// finalizer (the native rest it frees) keeps its owner, and through it every sample start of its organ, alive through
    /// the first collection: only a second one, after the finalizers, frees them (13 Dec 2026: Buckeburg reloaded with all
    /// the microphones started with 2.1 GB of the old starts, and the loading page said the new ones did not fit).
    /// </summary>
    /// <param name="aggressive">Also trims what the GC keeps aside for itself (before an organ measures what is free).</param>
    public static void GiveBack(bool aggressive = false)
    {
        var mode = aggressive ? GCCollectionMode.Aggressive : GCCollectionMode.Forced;
        GC.Collect(2, mode, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, mode, blocking: true, compacting: true);
    }

    // --- Windows ---

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private static bool Windows(out MemoryStatus status)
    {
        status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status);
    }

    // --- Linux ---

    /// <summary>A line of /proc/meminfo («MemAvailable:   123456 kB») in bytes; null when missing.</summary>
    public static long? MemInfo(string key, string path = "/proc/meminfo")
    {
        foreach (var line in File.ReadLines(path))
        {
            if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
            var parts = line[key.Length..].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);   // /proc/self/status has tabs
            if (parts.Length > 0 && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long kb))
                return kb * 1024;
        }
        return null;
    }

    // --- macOS ---

    private const string LibSystem = "/usr/lib/libSystem.dylib";

    [DllImport(LibSystem)]
    private static extern unsafe int sysctlbyname(string name, void* value, nuint* size, void* newValue, nuint newSize);

    [DllImport(LibSystem)] private static extern uint mach_host_self();
    [DllImport(LibSystem)] private static extern unsafe int host_page_size(uint host, nuint* pageSize);
    [DllImport(LibSystem)] private static extern unsafe int host_statistics64(uint host, int flavor, int* info, uint* count);

    private static unsafe long? MacTotal()
    {
        ulong bytes = 0;
        nuint size = sizeof(ulong);
        return sysctlbyname("hw.memsize", &bytes, &size, null, 0) == 0 ? (long)bytes : null;
    }

    /// <summary>
    /// Free + inactive + purgeable + speculative pages (vm_statistics64: free_count, inactive_count at ints 0 and 2,
    /// purgeable_count and speculative_count at ints 22 and 23): roughly the memory Activity Monitor would give.
    /// </summary>
    private static unsafe long? MacAvailable()
    {
        const int HostVmInfo64 = 4;
        int* info = stackalloc int[64];
        uint count = 38;   // HOST_VM_INFO64_COUNT
        uint host = mach_host_self();
        nuint page = 0;
        if (host_page_size(host, &page) != 0 || page == 0) return null;
        if (host_statistics64(host, HostVmInfo64, info, &count) != 0) return null;
        long pages = (long)(uint)info[0] + (uint)info[2] + (uint)info[22] + (uint)info[23];
        return pages * (long)page;
    }
}
