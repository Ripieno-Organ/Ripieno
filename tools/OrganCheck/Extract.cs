using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;

namespace Ripieno.OrganCheck;

/// <summary>
/// "estrai": a test organ to carry where the samples are not (29 Oct 2026: NEOCLASSIC's 40 GB are only on the user's
/// home PC, the simulated microphones must be measured and fixed at the office). A few stops recorded with every
/// microphone, spread over the organ, are copied with the .organ file in the same folder layout; loading the copy, the
/// pipes whose files were left behind become silent (<see cref="SilenceMissing"/>) instead of missing files.
/// </summary>
internal static class Extract
{
    /// <summary>Written next to the copied .organ: marks the copy and lists what it holds.</summary>
    public const string Marker = "organo-di-prova-ripieno.txt";

    public static bool IsExtract(string organPath) =>
        File.Exists(Path.Combine(Path.GetDirectoryName(organPath) ?? ".", Marker));

    /// <summary>Makes every pipe whose file is not there a silent one; returns how many.</summary>
    public static int SilenceMissing(string organPath, GoOrgan odf)
    {
        string baseDir = Path.GetDirectoryName(organPath) ?? ".";
        int silenced = 0;
        foreach (var pipe in odf.Ranks.SelectMany(r => r.Pipes))
        {
            if (pipe.IsDummy || pipe.IsReference || File.Exists(Resolve(baseDir, pipe.SamplePath))) continue;
            pipe.SamplePath = "DUMMY";
            pipe.Attacks.Clear();
            pipe.Releases.Clear();
            silenced++;
        }
        return silenced;
    }

    public static int Run(CheckOptions o)
    {
        string baseDir = Path.GetDirectoryName(o.OrganPath) ?? ".";
        var odf = OrganLoader.ReadOdf(o.OrganPath);
        var ranks = new OrganRanks(odf);
        var groups = PerspectiveFinder.Find(odf, ranks);
        if (groups.Count == 0)
        {
            Console.Error.WriteLine("Questo organo non ha registri con più microfoni: non serve un organo di prova.");
            return 2;
        }

        // Stops recorded with the most microphones, taken spread over the organ (every k-th), plus one of the pedal
        int most = groups.Max(g => g.Members.Count);
        var full = groups.Where(g => g.Members.Count == most).ToList();
        int stride = Math.Max(1, full.Count / 8);
        var order = Enumerable.Range(0, full.Count).OrderBy(i => i % stride).ThenBy(i => i).Select(i => full[i]).ToList();
        if (groups.FirstOrDefault(g => g.Pedal) is { } pedal && !order.Contains(pedal)) order.Insert(0, pedal);

        long budget = (long)(o.ExtractGb * 1073741824), total = 0;
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chosen = new List<string>();
        foreach (var group in order)
        {
            var mine = group.Members.SelectMany(m => FilesOf(baseDir, ranks.Ranks[m.RankIndex].Rank)).Where(f => !files.Contains(f) && File.Exists(f)).ToList();
            long bytes = mine.Sum(f => new FileInfo(f).Length);
            if (chosen.Count > 0 && total + bytes > budget) continue;
            files.UnionWith(mine);
            total += bytes;
            chosen.Add($"{group.StopName} ({string.Join(", ", group.Members.Select(m => m.Label))})");
            if (total >= budget) break;
        }

        // The same layout under --out: everything relative to the folder that holds the .organ and all its files
        string root = CommonRoot(files.Append(Path.GetFullPath(o.OrganPath)).Select(f => Path.GetDirectoryName(f)!));
        string Target(string file) => Path.Combine(o.OutDir!, Path.GetRelativePath(root, file));
        Console.WriteLine($"Copio {files.Count} file ({total / 1048576.0:N0} MB) di {chosen.Count} registri in {o.OutDir}…");
        int done = 0;
        foreach (var file in files)
        {
            string target = Target(file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            if (++done % 500 == 0) Console.WriteLine($"  {done}/{files.Count}");
        }
        string organ = Target(Path.GetFullPath(o.OrganPath));
        Directory.CreateDirectory(Path.GetDirectoryName(organ)!);
        File.Copy(o.OrganPath, organ, overwrite: true);
        File.WriteAllLines(Path.Combine(Path.GetDirectoryName(organ)!, Marker),
        [
            $"Organo di prova di RipienoCheck, estratto da {o.OrganPath} il {DateTime.Now:yyyy-MM-dd HH:mm}.",
            $"{files.Count} file, {total / 1048576.0:N0} MB. Registri con tutti i loro microfoni:",
            .. chosen.Select(c => "- " + c),
            "Le altre canne si caricano mute. Per misurare i microfoni simulati:",
            $"  RipienoCheck microfoni \"{organ}\"",
        ]);
        Console.WriteLine();
        Console.WriteLine("Fatto. Registri copiati:");
        foreach (var c in chosen) Console.WriteLine("  " + c);
        Console.WriteLine($"Organo di prova: {organ}");
        return 0;
    }

    internal static IEnumerable<string> FilesOf(string baseDir, GoRank rank)
    {
        foreach (var pipe in rank.Pipes)
        {
            if (!pipe.IsDummy && !pipe.IsReference) yield return Resolve(baseDir, pipe.SamplePath);
            foreach (var a in pipe.Attacks) if (!string.IsNullOrEmpty(a.SamplePath)) yield return Resolve(baseDir, a.SamplePath);
            foreach (var r in pipe.Releases) if (!string.IsNullOrEmpty(r.SamplePath)) yield return Resolve(baseDir, r.SamplePath);
        }
    }

    /// <summary>As the loader resolves a sample path of the ODF.</summary>
    internal static string Resolve(string baseDir, string odfPath)
    {
        string normalized = odfPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.IsPathRooted(normalized) ? normalized : Path.Combine(baseDir, normalized));
    }

    private static string CommonRoot(IEnumerable<string> folders)
    {
        string? root = null;
        foreach (var folder in folders)
        {
            string f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (root == null) { root = f; continue; }
            while (!f.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar)) is { } up ? up + Path.DirectorySeparatorChar : "";
        }
        return root ?? ".";
    }
}
