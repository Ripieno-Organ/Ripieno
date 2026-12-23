namespace Ripieno.Core.Io;

/// <summary>Files that are not on disk but can be read as if they were (an organ being imported from an archive).</summary>
public interface IVirtualFiles
{
    /// <summary>Whether the file is there; <paramref name="relative"/> is the path below the mounted folder.</summary>
    bool Exists(string relative);

    /// <summary>The file's bytes as a seekable stream, or null when it is not there.</summary>
    Stream? OpenRead(string relative);

    /// <summary>Whether a folder is there (a folder of the organ, kept in memory during an import); false = ask the disk.</summary>
    bool DirectoryExists(string relative) => false;

    /// <summary>A file written in memory instead of on disk (the .organ a Hauptwerk import makes), or null to write on disk.</summary>
    Stream? Create(string relative) => null;
}

/// <summary>
/// File access of the readers the conversion and the import share (WAV metadata, pitch, image sizes): a folder can be
/// mounted on <see cref="IVirtualFiles"/>, so «Carica nuovo organo» (7 Nov 2026) converts a Hauptwerk organ whose samples are
/// inside an archive or a package without extracting them to disk. Anything else goes to the disk as before; a real file
/// always wins over a mounted one.
/// </summary>
public static class OrganFiles
{
    private static readonly object Gate = new();
    private static (string Root, IVirtualFiles Files)[] _mounts = [];

    /// <summary>Serves the files below <paramref name="folder"/> from <paramref name="files"/> until disposed.</summary>
    public static IDisposable Mount(string folder, IVirtualFiles files)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var mount = (root, files);
        lock (Gate) _mounts = [.. _mounts, mount];
        return new Unmount(() => { lock (Gate) _mounts = _mounts.Where(m => m != mount).ToArray(); });
    }

    private sealed class Unmount(Action action) : IDisposable
    {
        private Action? _action = action;
        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }

    private static (IVirtualFiles Files, string Relative)? Find(string path)
    {
        var mounts = Volatile.Read(ref _mounts);
        if (mounts.Length == 0 || string.IsNullOrEmpty(path)) return null;
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        foreach (var (root, files) in mounts)
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return (files, full[root.Length..]);
        return null;
    }

    /// <summary>File.Exists, or a mounted file.</summary>
    public static bool Exists(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (File.Exists(path)) return true;
        return Find(path) is { } m && m.Files.Exists(m.Relative);
    }

    /// <summary>File.OpenRead, or a mounted file; FileNotFoundException when neither has it.</summary>
    public static Stream OpenRead(string path)
    {
        if (File.Exists(path) || Find(path) is not { } m) return File.OpenRead(path);
        return m.Files.OpenRead(m.Relative) ?? throw new FileNotFoundException(L.T("File non trovato"), path);
    }

    /// <summary>Directory.Exists, or a mounted folder.</summary>
    public static bool DirectoryExists(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (Directory.Exists(path)) return true;
        return Find(path) is { } m && m.Files.DirectoryExists(m.Relative);
    }

    /// <summary>
    /// A new file to write: in memory when the folder is mounted on files that keep what is written (11 Nov 2026, user: an import
    /// must leave nothing beside the package), else on disk.
    /// </summary>
    public static Stream Create(string path)
    {
        if (Find(path) is { } m && m.Files.Create(m.Relative) is { } stream) return stream;
        return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
    }

    public static string ReadAllText(string path, System.Text.Encoding encoding)
    {
        using var reader = new StreamReader(OpenRead(path), encoding);
        return reader.ReadToEnd();
    }

    public static void WriteAllText(string path, string text, System.Text.Encoding encoding)
    {
        using var writer = new StreamWriter(Create(path), encoding);
        writer.Write(text);
    }

    public static IEnumerable<string> ReadLines(string path, System.Text.Encoding encoding)
    {
        using var reader = new StreamReader(OpenRead(path), encoding);
        while (reader.ReadLine() is { } line) yield return line;
    }
}
