using System.Collections.Concurrent;
using System.Diagnostics.Tracing;

namespace Ripieno.OrganCheck;

/// <summary>
/// Who allocates while the organ plays (perf --chi-alloca): the runtime tells the type of an object about every
/// 100 KB allocated ("allocation tick"), small objects and big ones apart. Summed by type it says what fills the
/// collector's heap, without a profiler (16 Nov 2026: «Su richiesta» allocated 130 MB/s and nobody knew what).
/// </summary>
internal sealed class AllocationWatch : EventListener
{
    // Static: the base constructor already calls OnEventSourceCreated, before this object's fields exist
    private static readonly ConcurrentDictionary<string, long> Bytes = new();
    private static volatile bool _on;

    protected override void OnEventSourceCreated(EventSource source)
    {
        // Keyword 0x1 = GC; verbose is the level the allocation ticks are sent at
        if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (!_on || e.EventName == null || !e.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal) || e.Payload == null || e.PayloadNames == null) return;
        string type = "?";
        long amount = 0;
        bool large = false;
        for (int i = 0; i < e.PayloadNames.Count; i++)
        {
            switch (e.PayloadNames[i])
            {
                case "TypeName": type = e.Payload[i] as string ?? "?"; break;
                case "AllocationAmount64": amount = Convert.ToInt64(e.Payload[i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "AllocationKind": large = Convert.ToInt32(e.Payload[i], System.Globalization.CultureInfo.InvariantCulture) != 0; break;
            }
        }
        Bytes.AddOrUpdate((large ? "[grande] " : "") + type, amount, (_, sum) => sum + amount);
    }

    public void Start()
    {
        Bytes.Clear();
        _on = true;
    }

    /// <summary>Stops counting; the types that allocated most, in MB/s over <paramref name="seconds"/>.</summary>
    public IReadOnlyList<(string Type, double MBps)> Stop(double seconds, int top = 12)
    {
        _on = false;
        return Bytes.OrderByDescending(p => p.Value).Take(top).Select(p => (p.Key, p.Value / 1048576.0 / seconds)).ToList();
    }
}
