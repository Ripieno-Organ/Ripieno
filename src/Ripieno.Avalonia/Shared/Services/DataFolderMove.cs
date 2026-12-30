using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Ripieno.Player.Services;

/// <summary>
/// 12 Nov 2026, user: the program is called just «Ripieno», no more «Virtual Organ Studio». Its two data folders
/// (%AppData%\Ripieno Virtual Organ Studio and Documenti\Ripieno Virtual Organ Studio) are renamed once at start to «Ripieno»,
/// and the paths saved in the settings that pointed into the old Documenti folder are rewritten. A rename that fails
/// (a file open in Explorer, no rights) leaves the old folder in use: nothing is lost, it is tried again at the next start.
/// </summary>
public static class DataFolderMove
{
    public const string OldName = "Ripieno Virtual Organ Studio";

    private static string? _settings, _documents;
    private static Exception? _moveError;

    /// <summary>%AppData%\Ripieno, or the old folder while it could not be renamed.</summary>
    public static string SettingsFolder => _settings ??= Pick(Environment.SpecialFolder.ApplicationData);

    /// <summary>Documenti\Ripieno, or the old folder while it could not be renamed.</summary>
    public static string DocumentsFolder => _documents ??= Pick(Environment.SpecialFolder.MyDocuments);

    /// <summary>Renames both folders when only the old one exists, then rewrites the saved paths. Call before anything is read.</summary>
    public static void Run()
    {
        string oldDocuments = Old(Environment.SpecialFolder.MyDocuments), newDocuments = New(Environment.SpecialFolder.MyDocuments);
        bool documentsMoved = TryMove(oldDocuments, newDocuments);
        bool settingsMoved = TryMove(Old(Environment.SpecialFolder.ApplicationData), New(Environment.SpecialFolder.ApplicationData));
        _settings = _documents = null;
        if (documentsMoved) RewritePaths(SettingsFolder, oldDocuments, newDocuments);
        if (_moveError != null) AudioLoadLog.AppendError("cartelle dati non rinominate, uso quelle vecchie", _moveError);
        if (documentsMoved || settingsMoved)
            AudioLoadLog.AppendNote("cartelle", $"cartelle dati rinominate da «{OldName}» a «{AppInfo.FolderName}»"
                + (documentsMoved ? " (Documenti)" : "") + (settingsMoved ? " (AppData)" : ""));
    }

    private static string Old(Environment.SpecialFolder root) => Path.Combine(Ripieno.Core.Io.UserFolders.Of(root), OldName);
    private static string New(Environment.SpecialFolder root) => Path.Combine(Ripieno.Core.Io.UserFolders.Of(root), AppInfo.FolderName);

    private static string Pick(Environment.SpecialFolder root)
    {
        string fresh = New(root), old = Old(root);
        return !Directory.Exists(fresh) && Directory.Exists(old) ? old : fresh;
    }

    private static bool TryMove(string from, string to)
    {
        if (!Directory.Exists(from) || Directory.Exists(to)) return false;
        try
        {
            Directory.Move(from, to);   // same parent folder: a rename, instant even with gigabytes of organs inside
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _moveError = ex;
            return false;
        }
    }

    /// <summary>
    /// Every .json in the settings folder (and in Repertori) that names the old Documenti folder now names the new one.
    /// Only that exact folder: other paths that contain the old name (the repo folder on the share) stay as they are.
    /// </summary>
    internal static void RewritePaths(string settingsFolder, string oldFolder, string newFolder)
    {
        if (!Directory.Exists(settingsFolder)) return;
        var files = Directory.EnumerateFiles(settingsFolder, "*.json")
            .Concat(Directory.Exists(Path.Combine(settingsFolder, "Repertori"))
                ? Directory.EnumerateFiles(Path.Combine(settingsFolder, "Repertori"), "*.json") : []);
        foreach (string file in files)
        {
            try
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                string changed = Replace(text, oldFolder, newFolder);
                if (changed != text) Ripieno.Core.Io.SafeFile.WriteAllText(file, changed);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("percorso non aggiornato in " + Path.GetFileName(file), ex);
            }
        }
    }

    /// <summary>
    /// The folder in its spellings: as the settings write it (JSON: backslashes doubled, «ò» and «'» as \u00F2 and \u0027),
    /// JSON with only the backslashes doubled, plain backslashes, forward slashes.
    /// </summary>
    internal static string Replace(string text, string oldFolder, string newFolder)
    {
        string oldSlash = oldFolder.Replace('\\', '/'), newSlash = newFolder.Replace('\\', '/');
        static string Json(string path) => System.Text.Json.JsonEncodedText.Encode(path).ToString();
        foreach (var (from, to) in new[]
                 {
                     (Json(oldFolder), Json(newFolder)),
                     (oldFolder.Replace("\\", "\\\\"), newFolder.Replace("\\", "\\\\")),
                     (oldFolder, newFolder),
                     (oldSlash, newSlash),
                 })
        {
            // Followed by a separator or the end of the string: «...Studio2» or «...Studio Vecchio» are other folders
            text = Regex.Replace(text, Regex.Escape(from) + @"(?=[\\/""]|$)", to.Replace("$", "$$"),
                RegexOptions.IgnoreCase | RegexOptions.Multiline);
        }
        return text;
    }
}
