// Who keeps an object alive in a RUNNING Ripieno (no dump file: dotnet-dump fails on the office PC).
// dotnet run --project tools/HeapRoots -c Release -- <pid> [type, default LoadedOrgan]
using Microsoft.Diagnostics.Runtime;

int pid = int.Parse(args[0]);
string typeName = args.Length > 1 ? args[1] : "Ripieno.Player.Engine.Loading.LoadedOrgan";
using var target = DataTarget.CreateSnapshotAndAttach(pid);
var runtime = target.ClrVersions[0].CreateRuntime();
var heap = runtime.Heap;
var targets = heap.EnumerateObjects().Where(o => o.Type?.Name == typeName).Select(o => o.Address).ToList();
Console.WriteLine($"{typeName}: {targets.Count} oggetti");
long big = heap.EnumerateObjects().Where(o => o.Type?.Name is "System.Int16[]" or "System.Single[]" or "System.Byte[]").Sum(o => (long)o.Size);
Console.WriteLine($"array campioni sul heap: {big / 1e9:0.00} GB");
var set = targets.ToHashSet();
var root = new GCRoot(heap, a => set.Contains(a));
int shown = 0;
foreach (var (r, chain) in root.EnumerateRootPaths())
{
    Console.WriteLine($"--- radice {r.RootKind} {r.Object.Type?.Name}");
    for (var l = chain; l != null; l = l.Next) Console.WriteLine("   " + heap.GetObjectType(l.Object)?.Name);
    if (++shown >= 6) break;
}
if (shown == 0) Console.WriteLine("nessuna radice: l'oggetto e' spazzatura (solo non ancora raccolto)");
