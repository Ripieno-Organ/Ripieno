namespace Ripieno.Core.Io;

/// <summary>
/// Paths as organs and archives write them, against paths of this system (26 Dec 2026, first tests on Linux). A .organ, a
/// Hauptwerk definition and a RAR name their files the Windows way («pipe\Bourdon8\036-C.wav»), a zip with «/»: on Linux
/// and macOS «\» is a letter of the name, so such a path joined to a folder as it is names one file that does not exist.
/// </summary>
public static class OrganPath
{
    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>The path with the separators of this system, whichever it was written with.</summary>
    public static string Local(string path) =>
        Path.DirectorySeparatorChar == '\\' ? path.Replace('/', '\\') : path.Replace('\\', '/');

    /// <summary>The folders and the file of a path written with either separator.</summary>
    public static string[] Parts(string path) => path.Split(Separators);

    /// <summary>The file name of a path written with either separator.</summary>
    public static string FileName(string path) => path[(path.LastIndexOfAny(Separators) + 1)..];
}
