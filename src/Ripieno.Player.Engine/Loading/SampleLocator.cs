using System.IO;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// Finds the samples of a .organ whose folders are not where the file says (5 Nov 2026, user: an organ with "precise"
/// folders loaded nothing). A folder the .organ names that does not exist is looked for under the folder of the .organ:
/// each missing file is the one with the same name whose folders match the written path from the end the most
/// ("…\Pipe\Principal8\036-c.wav" finds "Forcalquier\Pipe\Principal8\036-c.wav"). Only when a folder is missing is
/// anything searched: an organ laid out right costs one check per folder.
/// </summary>
public static class SampleLocator
{
    /// <summary>Above this many files the search stops: the .organ was put at the root of a big disk.</summary>
    private const int MaxFilesScanned = 400_000;

    /// <summary>
    /// Rewrites the sample paths of <paramref name="odf"/> that point into a missing folder to the file found under the
    /// .organ's folder (as full paths). Returns how many paths were redirected; what was done goes in the load warnings.
    /// </summary>
    public static int Fix(string organPath, GoOrgan odf)
    {
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        var refs = new List<(Action<string> Set, string Full)>();
        foreach (var rank in new OrganRanks(odf).Ranks.Select(r => r.Rank))
            foreach (var pipe in rank.Pipes)
            {
                if (pipe.IsDummy || pipe.IsReference) continue;
                var p = pipe;
                refs.Add((v => p.SamplePath = v, OrganLoader.Resolve(baseDir, pipe.SamplePath)));
                foreach (var a in pipe.Attacks)
                    if (!string.IsNullOrEmpty(a.SamplePath)) { var x = a; refs.Add((v => x.SamplePath = v, OrganLoader.Resolve(baseDir, a.SamplePath))); }
                foreach (var r in pipe.Releases)
                    if (!string.IsNullOrEmpty(r.SamplePath)) { var x = r; refs.Add((v => x.SamplePath = v, OrganLoader.Resolve(baseDir, r.SamplePath))); }
            }
        if (refs.Count == 0) return 0;

        // One check per folder, in parallel (the samples may be on a server)
        var folders = refs.Select(r => Path.GetDirectoryName(r.Full) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var missingFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(folders, f => { if (!Directory.Exists(f)) lock (missingFolders) missingFolders.Add(f); });
        if (missingFolders.Count == 0) return 0;

        var byName = Index(baseDir);
        var found = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        int redirected = 0, lost = 0;
        foreach (var (set, full) in refs)
        {
            if (!missingFolders.Contains(Path.GetDirectoryName(full) ?? "")) continue;
            if (!found.TryGetValue(full, out var match)) found[full] = match = Best(full, byName);
            if (match == null) { lost++; continue; }
            set(match);
            redirected++;
        }
        int distinct = found.Values.Count(v => v != null);
        odf.LoadWarnings.Add($"{missingFolders.Count} sample folder(s) named in the .organ do not exist: {distinct} file(s) found in the subfolders of {baseDir}"
                             + (lost > 0 ? $", {found.Count - distinct} not found" : "") + ".");
        return redirected;
    }

    /// <summary>Every file under the folder, by name.</summary>
    private static Dictionary<string, List<string>> Index(string baseDir)
    {
        var byName = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
            foreach (string file in Directory.EnumerateFiles(baseDir, "*", options))
            {
                string name = Path.GetFileName(file);
                if (!byName.TryGetValue(name, out var list)) byName[name] = list = new List<string>(1);
                list.Add(file);
                if (++count >= MaxFilesScanned) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EngineLog.Report("ricerca dei campioni nelle sottocartelle", ex);
        }
        return byName;
    }

    /// <summary>
    /// The file with the same name whose folders match the written path from the end the most; null when there is none
    /// or two match equally well (a wrong pipe would sound: better missing).
    /// </summary>
    internal static string? Best(string wanted, IReadOnlyDictionary<string, List<string>> byName)
    {
        if (!byName.TryGetValue(Path.GetFileName(wanted), out var candidates)) return null;
        if (candidates.Count == 1) return candidates[0];
        string[] want = Segments(wanted);
        string? best = null;
        int bestScore = -1;
        bool tie = false;
        foreach (string c in candidates)
        {
            string[] have = Segments(c);
            int score = 0;
            while (score < want.Length && score < have.Length
                   && string.Equals(want[^(score + 1)], have[^(score + 1)], StringComparison.OrdinalIgnoreCase)) score++;
            if (score > bestScore) { best = c; bestScore = score; tie = false; }
            else if (score == bestScore) tie = true;
        }
        return tie ? null : best;
    }

    private static string[] Segments(string path) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
}
