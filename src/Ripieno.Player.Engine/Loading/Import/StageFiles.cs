using Ripieno.Core.Io;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>
/// The working folder of an import, kept in memory (11 Nov 2026, user: «qualsiasi file temporaneo deve essere in memoria …
/// destinazione cartella scelta e solo dentro .ripieno»): the organ file and the samples come from the package being built,
/// the files the import writes (the marker, the .organ a Hauptwerk conversion makes) stay here, and the folders of the organ
/// exist because the import says so. Mounted on the stage folder with <see cref="OrganFiles.Mount"/>: nothing is put on disk.
/// </summary>
public sealed class StageFiles(WholeOrganPack.Builder builder) : IVirtualFiles
{
    private readonly PackageFiles _package = new(builder);
    private readonly Dictionary<string, byte[]> _written = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase) { "" };
    private readonly object _gate = new();

    /// <summary>As the package spells its keys: with the separators of this system (so the folders of a key can be walked).</summary>
    private static string Norm(string relative) => OrganPath.Local(relative).Trim(Path.DirectorySeparatorChar);

    /// <summary>A file the import puts in the working folder (e.g. the package marker), in memory.</summary>
    public void Put(string relative, byte[] bytes)
    {
        lock (_gate) _written[Norm(relative)] = bytes;
        AddFolderOf(relative);
    }

    /// <summary>The bytes of a file written here, or null.</summary>
    public byte[]? Written(string relative)
    {
        lock (_gate) return _written.TryGetValue(Norm(relative), out var b) ? b : null;
    }

    /// <summary>Makes the folder of <paramref name="relative"/> (a file) and all its parents exist.</summary>
    public void AddFolderOf(string relative)
    {
        string? dir = Path.GetDirectoryName(Norm(relative));
        lock (_gate)
            for (; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir)) _folders.Add(dir);
    }

    public bool Exists(string relative)
    {
        lock (_gate) if (_written.ContainsKey(Norm(relative))) return true;
        return _package.Exists(Norm(relative));
    }

    public Stream? OpenRead(string relative)
    {
        if (Written(relative) is { } bytes) return new MemoryStream(bytes, writable: false);
        return _package.OpenRead(Norm(relative));
    }

    public bool DirectoryExists(string relative)
    {
        lock (_gate) return _folders.Contains(Norm(relative));
    }

    public Stream? Create(string relative)
    {
        string key = Norm(relative);
        AddFolderOf(key);
        return new Capture(bytes => { lock (_gate) _written[key] = bytes; });
    }

    /// <summary>A memory stream that hands its bytes over when closed.</summary>
    private sealed class Capture(Action<byte[]> done) : MemoryStream
    {
        private bool _closed;

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_closed)
            {
                _closed = true;
                done(ToArray());
            }
            base.Dispose(disposing);
        }
    }
}
