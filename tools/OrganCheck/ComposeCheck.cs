using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;

namespace Ripieno.OrganCheck;

/// <summary>
/// `componi`: makes a composition (28 Nov 2026) from real caches without the app, as the page «Crea composizione» does, so it
/// can be checked with `all` like any organ: the pedal stops of the first cache with a pedal, then the stops of the largest
/// manual of each cache on a keyboard of its own (cache 1 = I, cache 2 = II, ...). Prints what it measured.
/// `--piano file` (22 Dec 2026): the composition is given instead, an <see cref="OrganComposition"/> JSON whose stops are named
/// (SourceName, FromPedal) and need no index: they are found here. `--elenco`: only the stops of the caches, to write a plan.
/// </summary>
internal static class ComposeCheck
{
    public const string Usage = "uso: componi <uscita.ripienoComposizione> <cache1.ripienoCache> <cache2.ripienoCache> [...] [--registri N] [--trasponi] [--tasti 56|58|61]\n     componi <uscita.ripienoComposizione> --piano <piano.json>\n     componi --elenco <cache.ripienoCache> [...]";

    public static int Run(string[] args)
    {
        if (args.Contains("--elenco")) return List(args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)));
        int plan = Array.IndexOf(args, "--piano");
        if (plan >= 0) return args.Length > plan + 1 && OrganComposition.Is(args[1]) ? FromPlan(args[1], args[plan + 1], args) : Fail(Usage);
        var files = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        int perManual = Option(args, "--registri", 8);
        int keys = Option(args, "--tasti", 58);
        if (files.Count < 2 || !OrganComposition.Is(files[0])) { Console.WriteLine(Usage); return 2; }
        string output = Path.GetFullPath(files[0]);
        var caches = files.Skip(1).Select(Path.GetFullPath).ToList();
        string work = Work;
        var c = new OrganComposition
        {
            Name = Path.GetFileNameWithoutExtension(output),
            Missing = args.Contains("--trasponi") ? MissingNotes.Transposed : MissingNotes.Silent,
            Theme = "Classico",
        };
        c.Divisions.Add(new CompositionDivision { Name = "Pedale", Pedal = true, Keys = 30 });
        var sources = new Dictionary<string, SourceOrgan>(StringComparer.OrdinalIgnoreCase);
        bool pedalTaken = false;
        for (int i = 0; i < caches.Count; i++)
        {
            string id = $"F{i + 1:00}";
            var src = SourceOrgan.Open(id, caches[i], work);
            sources[id] = src;
            c.Sources.Add(new CompositionSource { Id = id, Cache = caches[i], OrganName = src.Odf.ChurchName });
            if (!pedalTaken && src.Odf.HasPedals && src.Odf.Manuals.Count > 0)
            {
                foreach (var (stop, s) in src.Odf.Manuals[0].Stops.Select((x, n) => (x, n)).Where(x => src.Ranks.LinksOf(x.x).Any()).Take(4))
                    c.Stops.Add(new CompositionStop { Source = id, SourceManual = 0, SourceStop = s, SourceName = stop.Name, FromPedal = true, Division = 0, Name = stop.Name });
                pedalTaken = true;
            }
            int manual = Enumerable.Range(0, src.Odf.Manuals.Count).Where(m => !src.IsPedal(m)).OrderByDescending(m => src.Odf.Manuals[m].Stops.Count).FirstOrDefault(-1);
            if (manual < 0) continue;
            c.Divisions.Add(new CompositionDivision { Name = $"Manuale {c.Divisions.Count}", Keys = keys, Tremulant = i > 0, SwellBox = i > 0 });
            int division = c.Divisions.Count - 1;
            foreach (var (stop, s) in src.Odf.Manuals[manual].Stops.Select((x, n) => (x, n)).Where(x => src.Ranks.LinksOf(x.x).Any()).Take(perManual))
                c.Stops.Add(new CompositionStop { Source = id, SourceManual = manual, SourceStop = s, SourceName = stop.Name, Division = division, Name = stop.Name });
        }
        for (int m = 1; m < c.Divisions.Count; m++) c.Couplers.Add(new CompositionCoupler { Name = $"Unione {m}-Ped", On = 0, From = m });
        for (int m = 2; m < c.Divisions.Count; m++) c.Couplers.Add(new CompositionCoupler { Name = $"Unione {m}-1", On = 1, From = m });

        return Finish(c, sources, output, args, pitchOfFirst: true);
    }

    private static string Work => Path.Combine(Path.GetTempPath(), "ripieno-check-pacchetti");

    private static int Fail(string why) { Console.WriteLine(why); return 2; }

    private static int List(IEnumerable<string> caches)
    {
        foreach (string cache in caches)
        {
            var src = SourceOrgan.Open("F01", Path.GetFullPath(cache), Work);
            Console.WriteLine($"{src.Odf.ChurchName} ({cache})");
            for (int m = 0; m < src.Odf.Manuals.Count; m++)
                Console.WriteLine($"  {(src.IsPedal(m) ? "pedale" : "manuale")} {m} {src.Odf.Manuals[m].Name}: "
                    + string.Join(" | ", src.Odf.Manuals[m].Stops.Where(s => src.Ranks.LinksOf(s).Any()).Select(s => s.Name + (src.HasSound(s) ? "" : " (senza suoni)"))));
        }
        return 0;
    }

    /// <summary>The plan's stops found by name in their caches; every name not found, or found twice, is said and nothing is written.</summary>
    private static int FromPlan(string outputPath, string planPath, string[] args)
    {
        string output = Path.GetFullPath(outputPath);
        var c = OrganComposition.Read(planPath);
        var sources = new Dictionary<string, SourceOrgan>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in c.Sources)
        {
            sources[s.Id] = SourceOrgan.Open(s.Id, s.Cache, Work);
            s.OrganName = sources[s.Id].Odf.ChurchName;
        }
        var wrong = new List<string>();
        foreach (var stop in c.Stops)
        {
            if (!sources.TryGetValue(stop.Source, out var src)) { wrong.Add($"organo {stop.Source} sconosciuto"); continue; }
            var found = Enumerable.Range(0, src.Odf.Manuals.Count).Where(m => src.IsPedal(m) == stop.FromPedal)
                .SelectMany(m => src.Odf.Manuals[m].Stops.Select((x, n) => (m, n, x)))
                .Where(f => string.Equals(f.x.Name.Trim(), stop.SourceName.Trim(), StringComparison.OrdinalIgnoreCase) && src.Ranks.LinksOf(f.x).Any()).ToList();
            // The same name on two keyboards: the plan's SourceManual tells which
            if (found.Count > 1 && found.Where(f => f.m == stop.SourceManual).ToList() is { Count: 1 } told) found = told;
            if (found.Count != 1) { wrong.Add($"«{stop.SourceName}» in {src.Odf.ChurchName}: trovato {found.Count} volte"); continue; }
            (stop.SourceManual, stop.SourceStop) = (found[0].m, found[0].n);
            if (stop.Name.Length == 0) stop.Name = stop.SourceName;
        }
        return wrong.Count > 0 ? Fail(string.Join(Environment.NewLine, wrong)) : Finish(c, sources, output, args, pitchOfFirst: false);
    }

    private static int Finish(OrganComposition c, Dictionary<string, SourceOrgan> sources, string output, string[] args, bool pitchOfFirst)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var built = CompositionBuilder.Build(c, sources);
        c.Write(output);
        using (var pack = WholeOrganPack.TryOpen(output) ?? throw new InvalidDataException("una cache non si apre"))
            CompositionMeasurer.Measure(c, built, sources, pack);
        var first = c.SourceMeasures[c.Sources[0].Id];
        if (pitchOfFirst) c.PitchHz = Math.Round(first.PitchHz, 1);
        c.Write(output);
        Console.WriteLine($"Composizione {output}: {c.Stops.Count} registri, {built.Ranks.Count} ranghi, {c.Measures.Count} campioni misurati in {clock.Elapsed.TotalSeconds:0.0} s");
        foreach (var s in c.Sources)
        {
            var m = c.SourceMeasures[s.Id];
            Console.WriteLine($"  {s.OrganName}: La {m.PitchHz:0.0} Hz ({m.Cents:+0.0;-0.0} cent), riferimento «{m.Reference}» {m.ReferenceDb:0.0} dB");
        }
        foreach (var p in built.Problems) Console.WriteLine("  ! " + p);
        if (args.Contains("--ranghi"))
            foreach (var r in built.Ranks.Where(r => r.Measured == r))
            {
                var cents = Enumerable.Range(0, r.Rank.Pipes.Count).Select(i => CompositionBuilder.SoundingCents(c, r.Rank, i)).OfType<double>().Order().ToList();
                Console.WriteLine($"    {r.Rank.Name}: H{r.Rank.HarmonicNumber} {cents.Count} canne, mediana {(cents.Count > 0 ? cents[cents.Count / 2] : double.NaN):+0.0;-0.0} cent"
                    + (CompositionBuilder.RankFootage(c, r) is { } f ? $" -> piede H{f.Harmonic}, scarto {f.Residual:+0.0;-0.0}" : ""));
            }
        foreach (var d in c.Divisions.Select((d, i) => (d, i)))
            Console.WriteLine($"  {d.d.Name}: " + string.Join(", ", c.Stops.Where(s => s.Division == d.i).Select(s => $"{s.Name} [{c.Source(s.Source)!.OrganName}]")));
        Console.WriteLine($"Corista scelto: La {c.PitchHz:0.0} Hz. Collaudo: RipienoCheck all \"{output}\"");
        return 0;
    }

    private static int Option(string[] args, string name, int fallback)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int v) ? v : fallback;
    }
}
