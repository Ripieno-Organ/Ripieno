using System.Diagnostics;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.OrganCheck;

/// <summary>
/// "fourier" (14 Dec 2026, user: «perché non mi puoi provare a fare il fourier di un organo grande?»): the Fourier cache of a
/// samples .ripienoCache made without the app, as «Crea…» makes it (FourierCache.Make, then the importer), timed.
/// The result is written beside the samples cache under the variant's name, so the app's card finds it. A composition
/// (17 Dec 2026) becomes an organ of its own beside the cache of its first source, named after the composition.
/// </summary>
internal static class FourierMake
{
    public static int Run(string samples, CacheKind kind, string cacheRoot, bool borrow = false)
    {
        string work = Path.Combine(Path.GetTempPath(), "ripieno-check-fourier", Guid.NewGuid().ToString("N")[..8]);
        var composition = OrganComposition.Is(samples) ? OrganComposition.Read(samples) : null;
        string beside = composition?.Sources[0].Cache ?? samples;
        var clock = Stopwatch.StartNew();
        double shown = -1;
        var progress = new Progress<ImportProgress>(p =>
        {
            if (p.Fraction - shown < 0.01 && p.Fraction < 1) return;
            shown = p.Fraction;
            Console.WriteLine($"  {clock.Elapsed:hh\\:mm\\:ss} {p.Fraction:P0} {p.Step} {p.Detail}");
        });
        try
        {
            var made = FourierCache.Make(samples, kind, work, progress, CancellationToken.None, borrow);
            var measured = clock.Elapsed;
            Console.WriteLine($"Misura: {measured:hh\\:mm\\:ss}; {made.Live} canne dal vivo, {made.Kept} con i campioni");
            Console.WriteLine(FourierCache.LastMeasure);
            var importer = new OrganImporter(cacheRoot, null) { Destination = Path.GetDirectoryName(Path.GetFullPath(beside)) };
            var result = importer.ImportAsync([made.Organ], null, progress, CancellationToken.None).GetAwaiter().GetResult();
            if (result.Outcome != ImportOutcome.Done || result.Package == null)
            {
                Console.WriteLine("Importazione non riuscita: " + result.Message);
                return 2;
            }
            string wanted = composition != null ? result.Package : OrganVariants.PathOf(samples, kind);
            if (!string.Equals(Path.GetFullPath(result.Package), Path.GetFullPath(wanted), StringComparison.OrdinalIgnoreCase))
                File.Move(result.Package, wanted, overwrite: true);
            Console.WriteLine($"Fatto in {clock.Elapsed:hh\\:mm\\:ss} (importazione {clock.Elapsed - measured:hh\\:mm\\:ss}): {wanted}, {new FileInfo(wanted).Length / 1e6:N0} MB");
            return 0;
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
