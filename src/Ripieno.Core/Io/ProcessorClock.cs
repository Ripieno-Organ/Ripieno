using System.Globalization;
using System.Runtime.InteropServices;

namespace Ripieno.Core.Io;

/// <summary>
/// How fast the processor is really going against what it can give: the one owner of the question (27 Dec 2026, user,
/// on a laptop whose battery is gone and that the maker then holds at a third of its speed: «solo se Ripieno riconosce
/// che il PC è frenato»). A PC held back by the system plays late however light the organ is, and that must be said
/// as what it is, not left to look like a fault of Ripieno.
/// Linux: the kernel's own numbers (cpufreq); Windows: the power manager's; elsewhere nothing is known.
/// </summary>
public static class ProcessorClock
{
    /// <summary>The fastest core at this moment and the most a core can give, in MHz.</summary>
    public readonly record struct Reading(int CurrentMhz, int MaxMhz)
    {
        /// <summary>Under load, well under what it can give: held back (power saving, a missing battery, heat).</summary>
        public bool Held => MaxMhz > 0 && CurrentMhz > 0 && CurrentMhz < MaxMhz * HeldShare;
    }

    /// <summary>
    /// Under this share of its top speed a processor at work is held back. A sound one with every core busy stays
    /// well above (all cores together never reach the top of one alone, but come near it for some seconds).
    /// </summary>
    public const double HeldShare = 0.6;

    /// <summary>The clock now; null where it cannot be read. Idle cores go slow by themselves: it tells something only at work.</summary>
    public static Reading? Now()
    {
        try
        {
            if (OperatingSystem.IsLinux()) return FromSysfs(LinuxCores());
            if (OperatingSystem.IsWindows()) return FromWindows();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EntryPointNotFoundException or DllNotFoundException) { }
        return null;
    }

    /// <summary>
    /// The clock with every core kept busy for <paramref name="milliseconds"/>: what the PC gives when it is asked to
    /// work. The busy threads are below the normal priority, so an organ being played is not disturbed.
    /// </summary>
    public static Reading? UnderLoad(int milliseconds = 300)
    {
        if (Now() == null) return null;
        bool stop = false;
        var busy = Enumerable.Range(0, Environment.ProcessorCount).Select(_ =>
        {
            var thread = new Thread(() => { while (!Volatile.Read(ref stop)) Thread.SpinWait(200); })
                { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Ripieno clock" };
            thread.Start();
            return thread;
        }).ToList();
        try
        {
            // the system takes some tens of ms to raise the clock; then the best of three looks
            Thread.Sleep(milliseconds / 2);
            Reading? best = null;
            for (int look = 0; look < 3; look++)
            {
                Thread.Sleep(milliseconds / 6);
                if (Now() is { } now && (best == null || now.CurrentMhz > best.Value.CurrentMhz)) best = now;
            }
            return best;
        }
        finally
        {
            Volatile.Write(ref stop, true);
            foreach (var thread in busy) thread.Join();
        }
    }

    /// <summary>
    /// From the kernel's files of each core (scaling_cur_freq and cpuinfo_max_freq, in kHz): the fastest core now and
    /// the highest top; null when no core says both.
    /// </summary>
    public static Reading? FromSysfs(IEnumerable<(string? Current, string? Max)> cores)
    {
        int current = 0, max = 0;
        foreach (var (now, top) in cores)
        {
            if (!int.TryParse(now?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int khz)
                || !int.TryParse(top?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int topKhz)) continue;
            current = Math.Max(current, khz / 1000);
            max = Math.Max(max, topKhz / 1000);
        }
        return current > 0 && max > 0 ? new Reading(current, max) : null;
    }

    private static IEnumerable<(string?, string?)> LinuxCores()
    {
        const string root = "/sys/devices/system/cpu";
        if (!Directory.Exists(root)) yield break;
        foreach (string core in Directory.EnumerateDirectories(root, "cpu*"))
        {
            string folder = Path.Combine(core, "cpufreq");
            if (!char.IsAsciiDigit(core[^1]) || !Directory.Exists(folder)) continue;
            yield return (Read(Path.Combine(folder, "scaling_cur_freq")), Read(Path.Combine(folder, "cpuinfo_max_freq")));
        }
    }

    private static string? Read(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------------ Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorPower
    {
        public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState;
    }

    private const int ProcessorInformation = 11;

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputSize, [Out] ProcessorPower[] output, uint outputSize);

    /// <summary>
    /// What Windows' power manager says of each core. Its «current» is the speed it allows now, and «limit» the top it
    /// has set (lower than the processor's own when it is holding it back): the lower of the two counts.
    /// </summary>
    private static Reading? FromWindows()
    {
        var cores = new ProcessorPower[Environment.ProcessorCount];
        if (cores.Length == 0 || CallNtPowerInformation(ProcessorInformation, IntPtr.Zero, 0, cores, (uint)(cores.Length * Marshal.SizeOf<ProcessorPower>())) != 0) return null;
        return FromWindows(cores.Select(c => ((int)c.CurrentMhz, (int)c.MaxMhz, (int)c.MhzLimit)));
    }

    /// <summary>The same from the numbers alone (current, top, limit; a limit of 0 = none said).</summary>
    public static Reading? FromWindows(IEnumerable<(int Current, int Max, int Limit)> cores)
    {
        int current = 0, max = 0;
        foreach (var (now, top, limit) in cores)
        {
            current = Math.Max(current, limit > 0 ? Math.Min(now, limit) : now);
            max = Math.Max(max, top);
        }
        return current > 0 && max > 0 ? new Reading(current, max) : null;
    }
}
