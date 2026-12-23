using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace Ripieno.Core.Synthesis;

/// <summary>
/// Where the time of a Fourier measure goes, stage by stage, summed over every pipe and every thread (25 Nov 2026: the
/// measure was «ancora lento» and nobody had timed it on a real organ). The Fourier import writes <see cref="Report"/>
/// in its log, so the pace of a real organ is read at home without a profiler.
/// </summary>
public static class CopyTimes
{
    private static readonly ConcurrentDictionary<string, long> Ticks = new(StringComparer.Ordinal);

    public readonly struct Stage(string name) : IDisposable
    {
        private readonly long start = Stopwatch.GetTimestamp();
        public void Dispose()
        {
            long spent = Stopwatch.GetTimestamp() - start;
            Ticks.AddOrUpdate(name, spent, (_, t) => t + spent);
        }
    }

    public static Stage Time(string name) => new(name);

    public static void Reset() => Ticks.Clear();

    /// <summary>«steady 12.3 s, attack 4.0 s, …»: seconds of work summed over the threads, longest first.</summary>
    public static string Report() => string.Join(", ", Ticks.OrderByDescending(t => t.Value)
        .Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Key} {t.Value / (double)Stopwatch.Frequency:F1} s")));
}
