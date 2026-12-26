namespace Ripieno.Core.Io;

/// <summary>
/// Rewrites a path so that every component is spelled exactly as it is on disk.
///
/// Windows does not care about the case of a file name, so a Hauptwerk ODF happily refers to
/// "Images/Button.bmp" when the file is really "images/button.BMP". GrandOrgue compares the path
/// it was given with the one the filesystem reports (GOLoaderFilename) and logs
/// "Filename '...' not compatible with case sensitive systems" for every mismatch - hundreds of
/// warnings for a single sample set, and a set that will not load at all on Linux or macOS.
/// Fixing the spelling while writing the ODF removes both problems.
/// </summary>
public static class RealPathResolver
{
    // Directory -> (name as written -> name as stored). Sample sets have thousands of files,
    // so each directory is listed once.
    // Keyed as the file system compares names: two folders that differ only in case are two folders on Linux
    private static readonly bool CaseMatters = OperatingSystem.IsLinux() || OperatingSystem.IsAndroid();
    private static readonly Dictionary<string, Dictionary<string, string>> DirectoryCache =
        new(CaseMatters ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A file named in an organ, found whatever the case of its name (20 Nov 2026, Linux): the .organ files are written
    /// on Windows, where a name written «Pipes/Bourdon/036-C.WAV» finds «pipes/bourdon/036-c.wav»; Linux does not. The path as given
    /// when it is there (always on Windows and on macOS's usual disks, which ignore case), else every component in its
    /// on-disk spelling, else the path unchanged (the file is missing for real).
    /// </summary>
    public static string FindIgnoringCase(string absolutePath)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrEmpty(absolutePath) || File.Exists(absolutePath)) return absolutePath;
        try
        {
            string full = Path.GetFullPath(absolutePath);
            string root = Path.GetPathRoot(full) ?? string.Empty;
            if (root.Length == 0) return absolutePath;
            string current = root;
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                string next = Path.Combine(current, part);
                if (!Path.Exists(next))
                {
                    // A folder listed before the file came (an organ extracted while Ripieno runs) is listed again once
                    string real = RealName(current, part);
                    if (!Path.Exists(Path.Combine(current, real))) real = RealName(current, part, refresh: true);
                    next = Path.Combine(current, real);
                    if (!Path.Exists(next)) return absolutePath;
                }
                current = next;
            }
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return absolutePath; }
    }

    /// <summary>
    /// The same absolute path with the on-disk spelling of every component. Returns the path
    /// unchanged when it does not exist or cannot be read.
    /// </summary>
    public static string GetRealPath(string absolutePath)
    {
        if (string.IsNullOrEmpty(absolutePath)) return absolutePath;

        try
        {
            // Linux: a path spelled with another case does not exist as written; it is found first, then spelled
            absolutePath = FindIgnoringCase(absolutePath);
            if (!File.Exists(absolutePath) && !Directory.Exists(absolutePath)) return absolutePath;

            string full = Path.GetFullPath(absolutePath);
            string root = Path.GetPathRoot(full) ?? string.Empty;
            if (string.IsNullOrEmpty(root)) return absolutePath;

            var parts = full.Substring(root.Length)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Where(p => p.Length > 0)
                .ToArray();

            string current = root;
            foreach (var part in parts)
            {
                // Where case tells two names apart, the name that is there as written is the real one
                string asWritten = Path.Combine(current, part);
                current = CaseMatters && Path.Exists(asWritten) ? asWritten : Path.Combine(current, RealName(current, part));
            }
            return current;
        }
        catch (IOException) { return absolutePath; }
        catch (UnauthorizedAccessException) { return absolutePath; }
        catch (ArgumentException) { return absolutePath; }
    }

    /// <summary>On-disk spelling of one entry of <paramref name="directory"/>.</summary>
    private static string RealName(string directory, string name, bool refresh = false)
    {
        Dictionary<string, string>? entries;
        lock (DirectoryCache)
        {
            if (refresh || !DirectoryCache.TryGetValue(directory, out entries))
            {
                entries = ListDirectory(directory);
                DirectoryCache[directory] = entries;
            }
        }
        return entries.TryGetValue(name, out var real) ? real : name;
    }

    private static Dictionary<string, string> ListDirectory(string directory)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                string name = Path.GetFileName(entry);
                result[name] = name; // keyed case-insensitively, value keeps the real spelling
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return result;
    }

    /// <summary>Clears the cached directory listings (used by the tests).</summary>
    public static void ClearCache()
    {
        lock (DirectoryCache) DirectoryCache.Clear();
    }
}
