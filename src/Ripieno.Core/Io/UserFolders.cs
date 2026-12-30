namespace Ripieno.Core.Io;

/// <summary>
/// The user's own folders, the one owner of the question (27 Dec 2026, first real Linux). .NET answers "" for a folder that is
/// not there yet (~/.local/share, Documents on a new Linux): joined to a name it became a folder inside the program's.
/// Here the path is always whole, there or not.
/// </summary>
public static class UserFolders
{
    /// <summary>Where <paramref name="folder"/> is, or will be once somebody makes it.</summary>
    public static string Of(Environment.SpecialFolder folder) => Trial is { } home
        ? folder == Environment.SpecialFolder.UserProfile ? home : Path.Combine(home, folder.ToString())
        : Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

    /// <summary>
    /// RIPIENO_CASA_DI_PROVA: another home for this run, settings and organs and cantos of its own (30 Dec 2026), so that the
    /// real window is tried on a PC in use without reading or writing anything of its user; null = the user's own folders.
    /// </summary>
    public static string? Trial { get; } = Environment.GetEnvironmentVariable("RIPIENO_CASA_DI_PROVA") is { Length: > 0 } home ? Path.GetFullPath(home) : null;

    public static string Documents => Of(Environment.SpecialFolder.MyDocuments);

    /// <summary>%LocalAppData%, ~/.local/share: Ripieno's working files.</summary>
    public static string LocalData => Of(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The downloads: on Linux the folder has the name of the user's language (Scaricati, Téléchargements), written in user-dirs.dirs.</summary>
    public static string Downloads
    {
        get
        {
            string home = Of(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsLinux())
            {
                try
                {
                    string dirs = Path.Combine(Of(Environment.SpecialFolder.ApplicationData), "user-dirs.dirs");
                    if (File.Exists(dirs) && DownloadsIn(File.ReadLines(dirs), home) is { } named) return named;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return Path.Combine(home, "Downloads");
        }
    }

    /// <summary>XDG_DOWNLOAD_DIR of a user-dirs.dirs («"$HOME/Scaricati"» or a whole path), null when it is not said.</summary>
    public static string? DownloadsIn(IEnumerable<string> lines, string home)
    {
        const string key = "XDG_DOWNLOAD_DIR=";
        string? value = lines.Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(key, StringComparison.Ordinal))?[key.Length..].Trim('"');
        if (string.IsNullOrEmpty(value)) return null;
        if (value.StartsWith("$HOME", StringComparison.Ordinal)) return home + value["$HOME".Length..];
        return value.StartsWith('/') ? value : null;
    }
}
