using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Services;

/// <summary>
/// 14 Nov 2026, user: «.ripieno» gave the idea of an organ rewritten by Ripieno, while it is the personal cache made from the
/// user's own sample set (as Hauptwerk and GrandOrgue keep theirs). The files with the old names (.ripieno, .suoni,
/// .ripieno-parziale) are renamed once at start; the saved paths (settings, home order, unpacked-organ markers) and the card
/// pictures (keyed by path) follow them. A file that cannot be renamed now (open elsewhere) is tried again at the next start.
/// </summary>
public static class PackageRename
{
    private static readonly (string Old, string New)[] Extensions =
    [
        (WholeOrganPack.OldExtension, WholeOrganPack.Extension),
        (WholeOrganPack.OldSoundsExtension, WholeOrganPack.SoundsExtension),
        (OrganImporter.OldPartialExtension, OrganImporter.PartialExtension),
    ];

    /// <summary>Renames the old package files; true when the settings files were rewritten (read them again).</summary>
    public static bool Run(PlayerSettings s, string workFolder)
    {
        var roots = s.LibraryFolders.Append(s.CacheRoot).Append(PlayerSettings.DefaultPackagesFolder).Append(PlayerSettings.OldPackagesFolder).Append(workFolder)
            .Select(Full).Where(r => r != null && Directory.Exists(r)).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var renamed = new List<(string Old, string New)>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        foreach (string root in roots)
            foreach (var (oldExt, newExt) in Extensions)
            {
                List<string> files;
                try { files = Directory.EnumerateFiles(root, "*" + oldExt, options).Where(f => f.EndsWith(oldExt, StringComparison.OrdinalIgnoreCase)).ToList(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("cartella non letta per la rinomina " + root, ex); continue; }
                foreach (string file in files)
                {
                    string now = file[..^oldExt.Length] + newExt;
                    if (renamed.Any(r => Same(r.Old, file))) continue;   // the same file under two roots
                    try
                    {
                        if (File.Exists(now)) { AudioLoadLog.AppendNote("cartelle", "non rinominato, c'è già " + now); continue; }
                        File.Move(file, now);   // same folder: a rename, the date stays (the unpacked organ's stamp still matches)
                        renamed.Add((file, now));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        AudioLoadLog.AppendError("pacchetto non rinominato " + file, ex);
                    }
                }
            }
        if (renamed.Count == 0) return false;

        foreach (var (old, now) in renamed)
        {
            DataFolderMove.RewritePaths(DataFolderMove.SettingsFolder, old, now);
            MovePictures(old, now);
        }
        RewriteMarkers(Path.Combine(workFolder, SampleCache.OpenedFolder), renamed);
        AudioLoadLog.AppendNote("cartelle", $"{renamed.Count} pacchetti rinominati con il nome di cache ({WholeOrganPack.Extension})");
        return true;
    }

    /// <summary>The marker beside each unpacked organ names its package: point it to the new name, keeping the date stamp.</summary>
    private static void RewriteMarkers(string opened, List<(string Old, string New)> renamed)
    {
        if (!Directory.Exists(opened)) return;
        foreach (string dir in Directory.EnumerateDirectories(opened))
        {
            string marker = Path.Combine(dir, WholeOrganPack.MarkerName);
            try
            {
                if (!File.Exists(marker)) continue;
                string text = File.ReadAllText(marker);
                int bar = text.LastIndexOf('|');
                string package = bar > 0 ? text[..bar] : text;
                var hit = renamed.FirstOrDefault(r => Same(r.Old, package));
                if (hit.New != null) File.WriteAllText(marker, hit.New + (bar > 0 ? text[bar..] : ""));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("segno del pacchetto non aggiornato " + marker, ex);
            }
        }
    }

    private static void MovePictures(string old, string now)
    {
        foreach (bool original in new[] { false, true })
        {
            string from = OrganPictureFiles.PathFor(old, original), to = OrganPictureFiles.PathFor(now, original);
            try { if (File.Exists(from) && !File.Exists(to)) File.Move(from, to); }
            catch (IOException ex) { AudioLoadLog.AppendError("anteprima non spostata " + old, ex); }
        }
    }

    private static string? Full(string? p)
    {
        try { return string.IsNullOrWhiteSpace(p) ? null : Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool Same(string a, string b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
}
