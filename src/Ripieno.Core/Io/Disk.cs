namespace Ripieno.Core.Io;

/// <summary>
/// The disk a folder is on: the one owner of «how much room is there» and «what is this disk called» (28 Dec 2026, first clean
/// Ubuntu). <c>Path.GetPathRoot</c> answers the disk on Windows only: on Linux and macOS it is always «/», so the room was read
/// on the system's disk whatever the folder, and an import to a big second disk was refused as «disk / full».
/// </summary>
public static class Disk
{
    /// <summary>Free bytes on the disk of <paramref name="path"/> (there or not yet); null when it cannot be told (a network share without quota).</summary>
    public static long? FreeBytes(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            // Windows wants the root; elsewhere .NET asks the system about the very folder given, which must exist
            return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : Existing(full)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The first folder that exists going up from <paramref name="full"/>.</summary>
    public static string Existing(string full)
    {
        string? at = full;
        while (at != null && !Directory.Exists(at)) at = Path.GetDirectoryName(at);
        return at ?? Path.GetPathRoot(full) ?? full;
    }

    /// <summary>Where the disk of <paramref name="path"/> begins: «C:\», «\\server\share», on Linux and macOS its mount point.</summary>
    public static string RootOf(string path)
    {
        string full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) return Path.GetPathRoot(full) ?? full;
        try { return MountOf(full, DriveInfo.GetDrives().Select(d => d.Name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "/"; }
    }

    /// <summary>The longest of <paramref name="mounts"/> that <paramref name="full"/> is inside of, «/» when none.</summary>
    public static string MountOf(string full, IEnumerable<string> mounts)
    {
        string best = "/";
        foreach (string mount in mounts)
        {
            string m = mount.Length > 1 ? mount.TrimEnd('/') : mount;
            if (m.Length > best.Length && (full == m || full.StartsWith(m + "/", StringComparison.Ordinal))) best = m;
        }
        return best;
    }

    /// <summary>
    /// The disk of <paramref name="path"/> as a person calls it, to follow the word «disco»: «C:», «\\server\share», and where
    /// disks are folders the last part of the mount («Volume» for /run/media/utente/Volume) or «di sistema» for «/».
    /// </summary>
    public static string NameOf(string path) => NameOfRoot(RootOf(path));

    /// <summary>The same for a root already known (a disk of the list of places).</summary>
    public static string NameOfRoot(string root)
    {
        if (root.Contains('\\') || root.EndsWith(':')) return root.TrimEnd('\\');
        string trimmed = root.TrimEnd('/');
        return trimmed.Length == 0 ? L.T("di sistema") : Path.GetFileName(trimmed);
    }
}
