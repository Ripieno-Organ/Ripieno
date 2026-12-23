using System.Diagnostics;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>A stop's copy written as <see cref="CompactCopy"/>, read back and measured against the copy it comes from.</summary>
internal static class Compacting
{
    /// <summary>Writes <paramref name="to"/> and tells in one line its weight, the time to read every pipe back and the error.</summary>
    public static string Write(RankCopy rank, string to, CompactOptions options, long copyBytes)
    {
        CompactCopy.Write(to, rank, options);
        var clock = Stopwatch.StartNew();
        var made = CompactCopy.Read(to);
        var errors = new (double Worst, double Mean)[rank.Pipes.Count];
        long tables = 0;
        int[] again = CompactCopy.Again(rank.Pipes);
        Parallel.For(0, rank.Pipes.Count, i =>
        {
            var pipe = made.Pipe(rank.Pipes[i].Note, again[i])!;
            // The table is what a load makes of it: its time is the time of the load
            Interlocked.Add(ref tables, LiveTable.Make(pipe, pipe.Note, made.Rate, SynthesizedSamples.Seed("x", pipe.Note), floorDb: CompactCopy.LiveFloorDb).Length);
            errors[i] = CompactCopy.Error(rank.Pipes[i], pipe, rank.Rate);
        });
        clock.Stop();
        long bytes = new FileInfo(to).Length;
        // An error above the allowed one is not the writing: say which pipe, and whether two pipes claim one note
        int worst = Array.IndexOf(errors, errors.MaxBy(e => e.Worst));
        string odd = errors[worst].Worst > -options.PrecisionDb + 20 ? $" [peggiore: nota {rank.Pipes[worst].Note}]" : "";
        var twice = rank.Pipes.GroupBy(p => p.Note).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (twice.Count > 0) odd += $" [{twice.Count} note con due canne, la seconda scritta «NNN-2»]";
        // What the live voices will cost: the harmonics made, of those under 19 kHz
        int played = rank.Pipes.Sum(p => CompactCopy.Harmonics(p, rank.Rate)), all = rank.Pipes.Sum(p => CompactCopy.Under19k(p, rank.Rate));
        // And what a lower threshold would leave, to choose it on the real stops
        string At(double db) => $"{100.0 * rank.Pipes.Sum(p => CompactCopy.Audible(p, CompactCopy.Under19k(p, rank.Rate), db)) / Math.Max(1, all):0} %";
        odd += $" [armoniche suonate {played} di {all}, {100.0 * played / Math.Max(1, all):0} %; con soglia 60 dB {At(60)}, 50 dB {At(50)}]";
        return odd.TrimStart() + Environment.NewLine + "    " + $"{Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(to)))}: {rank.Pipes.Count} canne, {copyBytes / 1048576.0:0.0} MB -> {bytes / 1048576.0:0.00} MB " +
               $"({bytes / 1024.0 / rank.Pipes.Count:0.0} KB a canna, {(double)copyBytes / bytes:0.0} volte meno), tabelle pronte in {clock.Elapsed.TotalSeconds:0.00} s ({tables / 1048576.0:0} MB in memoria), " +
               $"errore peggiore {errors.Max(e => e.Worst):0} dB, medio {errors.Average(e => e.Mean):0} dB sotto l'armonica più forte " +
               $"[precisione {options.PrecisionDb:0} dB, tolleranza {options.Tolerance:0.#}, forme una canna ogni {options.ShapeEvery}]";
    }
}
