using System.IO;
using Ripieno.Core.Io;

namespace Ripieno.Player.Services;

/// <summary>
/// Ripieno among the applications and on the desktop of a Linux, the one owner (28 Dec 2026, user at the first clean Ubuntu:
/// «non so da dove riaprirlo», and an icon on the desktop as on Windows). An AppImage is a file in the downloads and nothing
/// else: at its first start Ripieno writes its own entry of the menu and its icon on the desktop, with no terminal and no
/// password; at every start the entry follows the file when it was moved or replaced by a newer one. An icon the user threw
/// away from the desktop is not put back; <see cref="Set"/> (Impostazioni) takes both away or puts them again.
/// Only for a Ripieno started from an AppImage: a build run from its folder has no file worth pointing at.
/// The menu is one standard for every desktop; the icon on the desktop is not (30 Dec 2026, user: «gestire tutte le versioni
/// linux»): each file manager has its own way to call a launcher trusted, and <see cref="TrustMarks"/> holds them all. They are
/// all written always, never by the name of the desktop: a mark nobody reads does no harm. GNOME as it comes (Fedora, Debian)
/// shows no icons on the desktop at all: there only the menu is left.
/// </summary>
internal static class LinuxLauncher
{
    private const string FileName = "ripieno.desktop";
    // Ripieno's own lines in the entry (a desktop skips every key that begins with X-)
    private const string VersionKey = "X-Ripieno-Version=", FileKey = "X-Ripieno-File=";

    /// <summary>The AppImage this Ripieno runs from (the real file, not the folder it is mounted on), null when there is none.</summary>
    public static string? AppImage =>
        OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } file && File.Exists(file) ? file : null;

    public static bool Offered => AppImage != null;

    private static string MenuFile => Path.Combine(UserFolders.LocalData, "applications", FileName);
    private static string? DesktopFile =>
        DesktopFolder(UserFolders.Of(Environment.SpecialFolder.DesktopDirectory), UserFolders.Of(Environment.SpecialFolder.UserProfile)) is { } folder
            ? Path.Combine(folder, FileName) : null;
    private static string IconFile => Path.Combine(UserFolders.LocalData, "icons", "hicolor", "256x256", "apps", "ripieno.png");

    public static string Label => L.T("Icona di Ripieno nel menu delle applicazioni e sulla Scrivania");
    public static string Tip => L.T("Ripieno si riapre dal menu delle applicazioni o dall'icona sulla Scrivania, senza cercare il file scaricato. Se sposti o aggiorni il file, l'icona lo segue al prossimo avvio.");

    public static string NewerTitle => L.T("Hai aperto una versione nuova di Ripieno");
    public static string NewerText(string version) => L.F("È ancora aperta la {0}. Passo subito alla {1}? Le icone aprono già la nuova.", AppInfo.Version, version);

    /// <summary>
    /// At every start: the first time both are made (<see cref="PlayerSettings.Launcher"/> not decided yet), afterwards they are
    /// only kept pointing at this file, unless a newer Ripieno is there already (<see cref="Follows"/>). Never throws: a desktop
    /// that refuses leaves a line in the log.
    /// </summary>
    public static void Keep(PlayerSettings settings)
    {
        if (AppImage is not { } file) return;
        try
        {
            if (settings.Launcher == null)
            {
                Write(file, desktopToo: true);
                settings.Launcher = true;
                settings.Save();
            }
            else if (settings.Launcher == true && Follows(Pointed, file, AppInfo.Version, File.Exists)) Write(file, desktopToo: File.Exists(DesktopFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            AudioLoadLog.AppendError("icona di Ripieno nel menu", ex);
        }
    }

    /// <summary>
    /// This Ripieno found another one running and is about to give way to it: when it is the newer, the menu and the icon are
    /// moved to it all the same, so the next start is the new one with nothing to do (30 Dec 2026, user: «scarico la nuova
    /// versione, la apro e ho già l'ultima con le icone»). True when it did: the running one then offers to change over.
    /// The settings are not read here: they belong to the running one. No entry in the menu = no icons wanted.
    /// </summary>
    public static bool TakeOver()
    {
        if (AppImage is not { } file || !File.Exists(MenuFile)) return false;
        try
        {
            if (!IsNewer(AppInfo.Version, Pointed.Version)) return false;
            Write(file, desktopToo: File.Exists(DesktopFile)).Wait(5000);   // the process ends right after
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The Ripieno the menu starts now: its version and its file, null where the entry does not say (made before 0.9.258).</summary>
    public static (string? Version, string? File) Pointed => File.Exists(MenuFile) ? Read(File.ReadAllLines(MenuFile)) : (null, null);

    internal static (string? Version, string? File) Read(string[] entry)
    {
        string? Of(string key) => entry.FirstOrDefault(l => l.StartsWith(key, StringComparison.Ordinal))?[key.Length..];
        return (Of(VersionKey), Of(FileKey)?.Replace(@"\\", @"\"));
    }

    /// <summary>The icon goes with <paramref name="file"/>, except when an older Ripieno is opened while the newer one is still there.</summary>
    internal static bool Follows((string? Version, string? File) pointed, string file, string version, Func<string, bool> exists) =>
        pointed.Version == null || pointed.File == null || pointed.File == file || !IsNewer(pointed.Version, version) || !exists(pointed.File);

    /// <summary>An entry without a version was made by a Ripieno before 0.9.258: any that asks is newer.</summary>
    internal static bool IsNewer(string version, string? than) =>
        than == null || (Version.TryParse(version, out var a) && Version.TryParse(than, out var b) && a > b);

    /// <summary>The user's choice in the settings: both put (again), or both taken away.</summary>
    public static void Set(PlayerSettings settings, bool on)
    {
        settings.Launcher = on;
        settings.Save();
        try
        {
            if (on && AppImage is { } file) Write(file, desktopToo: true);
            else if (!on) foreach (string? made in new[] { MenuFile, DesktopFile }) if (File.Exists(made)) File.Delete(made);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            AudioLoadLog.AppendError("icona di Ripieno nel menu", ex);
        }
    }

    /// <summary>The task ends when the icon on the desktop is marked as trusted too.</summary>
    private static Task Write(string appImage, bool desktopToo)
    {
        string icon = IconFile;
        if (Environment.GetEnvironmentVariable("APPDIR") is { Length: > 0 } inside && File.Exists(Path.Combine(inside, "ripieno.png")))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(icon)!);
            File.Copy(Path.Combine(inside, "ripieno.png"), icon, overwrite: true);
        }
        string text = Entry(appImage, File.Exists(icon) ? icon : "ripieno", AppInfo.Version);
        Put(MenuFile, text);
        if (!desktopToo || DesktopFile is not { } shown) return Task.CompletedTask;
        bool written = Put(shown, text);
        return Task.Run(() => Trust(shown, written));   // the start of the program does not wait for the system's tool
    }

    /// <summary>The folder of the icons, null when there is none: not made yet, or turned off (user-dirs.dirs then says the home itself).</summary>
    internal static string? DesktopFolder(string desktop, string home) =>
        Directory.Exists(desktop) && Path.TrimEndingDirectorySeparator(desktop) != Path.TrimEndingDirectorySeparator(home) ? desktop : null;

    /// <summary>
    /// What each file manager wants to read on a launcher before it starts it with no question (read in their sources, 30 Dec
    /// 2026): GNOME's desktop icons (Ubuntu, Zorin), LXQt (Lubuntu), Xfce since 4.18 (Mint Xfce, Xubuntu), which wants the
    /// SHA-256 of the file. Cinnamon and KDE look at the execute permission alone, MATE trusts all that lies on the desktop.
    /// </summary>
    internal static (string Key, string Value)[] TrustMarks(byte[] launcher) =>
    [
        ("metadata::trusted", "true"),
        ("metadata::trust", "true"),
        ("metadata::xfce-exe-checksum", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(launcher))),
    ];

    private static void Trust(string launcher, bool written)
    {
        try
        {
            foreach (var (key, value) in TrustMarks(File.ReadAllBytes(launcher))) SystemTool.Run("gio", "set", launcher, key, value);
            // the marks lie outside the file: a desktop that had already drawn the icon looks at it again when the file's time changes
            if (written) File.SetLastWriteTimeUtc(launcher, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("icona di Ripieno sulla Scrivania", ex);
        }
    }

    /// <summary>Writes the launcher and makes it runnable; true when its text was not there already.</summary>
    private static bool Put(string path, string text)
    {
        bool write = !File.Exists(path) || File.ReadAllText(path) != text;
        if (write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode run = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            UnixFileMode mode = File.GetUnixFileMode(path), wanted = (mode | run) & ~UnixFileMode.OtherWrite;   // GNOME refuses one that others can write
            if (mode != wanted) File.SetUnixFileMode(path, wanted);
        }
        return write;
    }

    /// <summary>The text of the launcher: the same in the menu and on the desktop.</summary>
    internal static string Entry(string appImage, string icon, string version) =>
        "[Desktop Entry]\n" +
        "Type=Application\n" +
        "Name=Ripieno\n" +
        "Comment=Virtual pipe organ and hymns for the liturgy\n" +
        "Comment[it]=Organo a canne virtuale e canti per la liturgia\n" +
        "Exec=" + Quoted(appImage) + "\n" +
        "Icon=" + icon + "\n" +
        "Terminal=false\n" +
        "Categories=AudioVideo;Audio;Music;\n" +
        "StartupWMClass=Ripieno\n" +
        VersionKey + version + "\n" +
        FileKey + appImage.Replace(@"\", @"\\") + "\n";

    /// <summary>
    /// A path as the «Exec» of a desktop entry wants it: between quotes, with a backslash before " ` $ and \, the backslash
    /// doubled once more because the value is a string of the file too, and «%» doubled (it opens a field code).
    /// </summary>
    internal static string Quoted(string path)
    {
        var text = new System.Text.StringBuilder("\"");
        foreach (char c in path)
        {
            if (c == '\\') text.Append(@"\\\\");
            else if (c is '"' or '`' or '$') text.Append(@"\\").Append(c);
            else if (c == '%') text.Append("%%");
            else text.Append(c);
        }
        return text.Append('"').ToString();
    }
}
