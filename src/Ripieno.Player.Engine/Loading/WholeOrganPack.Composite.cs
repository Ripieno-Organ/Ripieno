using Microsoft.Win32.SafeHandles;
using Ripieno.Player.Engine.Loading.Composition;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// A composition (<see cref="OrganComposition"/>, 28 Nov 2026) opened as a package: it holds no sample of its own, every key
/// of its working .organ is «source id\key in that source's cache» and is read from that cache. Nothing is copied: the
/// caches are shared with their own organs.
/// </summary>
public sealed partial class WholeOrganPack
{
    private readonly Dictionary<string, WholeOrganPack>? _bySource;

    private WholeOrganPack(string path, string name, Dictionary<string, WholeOrganPack> bySource)
    {
        // No file of its own: an empty handle that owns nothing, so Dispose has nothing to close
        _handle = new SafeFileHandle(IntPtr.Zero, ownsHandle: false);
        _sources = bySource.Values.ToList();
        _bySource = bySource;
        FilePath = path;
        OrganName = name;
        OrganFile = null;
        _attachments = new Dictionary<string, Attachment>(StringComparer.OrdinalIgnoreCase);
        _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether this package is a composition (it reads every sample from other caches).</summary>
    public bool IsComposition => _bySource != null;

    /// <summary>The composition at <paramref name="path"/> with its caches open; null when it or one of them cannot be read.</summary>
    private static WholeOrganPack? OpenComposition(string path)
    {
        OrganComposition composition;
        try { composition = OrganComposition.Read(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            EngineLog.Report("composizione non letta " + path, ex);
            return null;
        }
        var opened = new Dictionary<string, WholeOrganPack>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in composition.Sources)
        {
            var pack = TryOpen(source.Cache);
            if (pack == null)
            {
                foreach (var p in opened.Values) p.Dispose();
                EngineLog.Report("composizione senza una delle sue cache " + path, new FileNotFoundException(source.Cache));
                return null;
            }
            opened[source.Id] = pack;
        }
        return new WholeOrganPack(path, composition.Name, opened);
    }

    /// <summary>
    /// The key a composed organ uses for <paramref name="key"/> of the cache <paramref name="sourceId"/>. A «..» part would be
    /// folded away when the loader resolves the path (the source organ's .organ may sit below its samples), so it is written
    /// as «^^»; a drive's «:» as «^;».
    /// </summary>
    public static string CompositionKey(string sourceId, string key)
    {
        var parts = key.Split(['\\', '/']).Select(p => p == ".." ? "^^" : p == "." ? "^." : p.Replace(":", "^;"));
        return sourceId + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, parts);
    }

    /// <summary>The source and its own key for a key of a composed organ; null when the key names no source.</summary>
    private (WholeOrganPack Source, string Key)? SourceKey(string key)
    {
        int cut = key.IndexOfAny(['\\', '/']);
        if (cut <= 0 || !_bySource!.TryGetValue(key[..cut], out var source)) return null;
        var parts = key[(cut + 1)..].Split(['\\', '/']).Select(p => p == "^^" ? ".." : p == "^." ? "." : p.Replace("^;", ":"));
        return (source, string.Join(Path.DirectorySeparatorChar, parts));
    }

    /// <summary>
    /// What «the whole organ» is for a composition (6 Dec 2026, user: the loading page and the settings said «0,00 GB»: the
    /// composition file holds no sample): the bytes its samples take in the caches of its sources, every microphone at the
    /// highest quality, counted from their indexes. <paramref name="organPath"/> = its working .organ.
    /// </summary>
    public static long ComposedBytes(string compositionPath, string organPath)
    {
        using var pack = TryOpen(compositionPath);
        if (pack is not { IsComposition: true }) return 0;
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? ".";
        long bytes = 0;
        foreach (string file in OrganLoader.AllSampleFiles(organPath))
            if (pack.Find(KeyFor(baseDir, file)) is { } found)
                bytes += (long)found.Entry.Part1 + found.Entry.Part2 + found.Entry.Part3;
        return bytes;
    }

}
