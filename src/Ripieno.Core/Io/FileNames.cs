namespace Ripieno.Core.Io;

/// <summary>
/// The characters a file name of Ripieno never has, the same on every system (26 Dec 2026): Linux and macOS refuse only
/// «/», so a canto «Santo: «Schubert»?» would get a name there that Windows, a network folder and a USB stick cannot hold.
/// </summary>
public static class FileNames
{
    /// <summary>What Windows refuses (Path.GetInvalidFileNameChars there), on every system.</summary>
    public static readonly char[] Invalid = OperatingSystem.IsWindows()
        ? Path.GetInvalidFileNameChars()
        : [.. Enumerable.Range(0, 32).Select(i => (char)i), '"', '<', '>', '|', ':', '*', '?', '\\', '/'];
}
