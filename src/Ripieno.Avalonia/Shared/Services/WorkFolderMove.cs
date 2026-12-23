using System.IO;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Services;

/// <summary>
/// 13 Nov 2026, user (looking at E:\Organi Ripieno): «perché c'è la cartella Aperti? qua ci devono essere solo i .ripieno».
/// Until then the organs opened from a package (their .organ, panel pictures and measures, in «Aperti») and the hash-named
/// cache folders of organs kept in their own folder lived beside the packages. They now live in <see cref="OrganSession.WorkFolder"/>;
/// what an older Ripieno left in an organ folder is moved there once at start, and the saved paths that pointed into it are
/// rewritten. A folder that cannot be deleted (a file open in Explorer) is tried again at the next start.
/// </summary>
public static class WorkFolderMove
{
    /// <summary>Moves the old working folders; true when the settings files were rewritten (read them again).</summary>
    public static bool Run(PlayerSettings s, string workFolder)
    {
        string target = Path.Combine(workFolder, SampleCache.OpenedFolder);
        var roots = s.LibraryFolders.Append(s.CacheRoot).Append(PlayerSettings.DefaultPackagesFolder).Append(PlayerSettings.OldPackagesFolder)
            .Select(Full).Where(r => r != null && !Same(r, workFolder)).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool rewritten = false;
        foreach (string root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                string old = Path.Combine(root, SampleCache.OpenedFolder);
                if (IsOurs(old))
                {
                    CopyMissing(old, target);
                    DataFolderMove.RewritePaths(DataFolderMove.SettingsFolder, old, target);
                    rewritten = true;
                    Directory.Delete(old, recursive: true);
                    AudioLoadLog.AppendNote("cartelle", "cartella di lavoro «Aperti» spostata da " + root + " a " + workFolder);
                }
                // The hash-named folders the cache made beside the packages: only measures, made again at the next load
                if (Directory.EnumerateFiles(root, "*" + WholeOrganPack.Extension).Any()) SampleCache.RemoveHashFolders(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("cartella di lavoro non spostata da " + root, ex);
            }
        }
        return rewritten;
    }

    /// <summary>An «Aperti» folder Ripieno made: at least one organ inside carries the marker of the package it came from.</summary>
    private static bool IsOurs(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateDirectories(folder).Any(d => File.Exists(Path.Combine(d, WholeOrganPack.MarkerName)));

    /// <summary>Copies every file not already there (another disk: a move would be a copy anyway), keeping the dates.</summary>
    private static void CopyMissing(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(to, Path.GetRelativePath(from, file));
            if (File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest);
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(file));
        }
    }

    private static string? Full(string? p)
    {
        try { return string.IsNullOrWhiteSpace(p) ? null : Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool Same(string a, string b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
}
