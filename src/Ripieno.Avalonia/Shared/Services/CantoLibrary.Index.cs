using System.Collections.Concurrent;
using System.IO;
using System.IO.Enumeration;
using System.Text.Json;
using Ripieno.Core.Io;
using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Services;

// The archive's index kept between runs (20 Dec 2026, user: the Canti page on the server archive opened much slower than
// with the folders - since the tags every package was opened and asked its date over the network, on the UI thread).
// Rule «computed and saved = kept»: the tags of each package with the write time they were read at, in this PC's
// %LocalAppData%\Ripieno\indice-canti.json (never beside the cantos: another PC builds its own the first time). A package
// is opened again only when its write time changed; the dates come with the listing of the folder, not one by one.
// Owner of the tags cache: CantoLibrary (this file), read by CantoLibrary.All/Known/TagsOf.
public static partial class CantoLibrary
{
    private const int IndexFormat = 1;

    private static string IndexFile => Path.Combine(OrganSession.WorkFolder, "indice-canti.json");

    // The tags of every package met, by path, with the write time they were read at; loaded from the disk at first use
    private static readonly Lazy<ConcurrentDictionary<string, (DateTime Written, CantoPackage.Tags Tags)>> Index = new(LoadIndex);
    private static volatile bool _indexChanged;
    private static readonly object IndexWrite = new();

    /// <summary>
    /// The archive's index as this PC last read it, without touching the network: null when nothing of
    /// <paramref name="root"/> is known yet (first time on this PC). Shown at once, <see cref="All(string)"/> read behind it.
    /// </summary>
    public static IReadOnlyList<CantoTagged>? Known(string root)
    {
        var rows = Index.Value.Where(kv => IsInside(kv.Key, root)).Select(kv => (kv.Key, kv.Value.Tags)).ToList();
        return rows.Count == 0 ? null : Build(root, rows);
    }

    // The walk of each archive running now: one at a time, joined by whoever asks while it runs
    private static readonly Dictionary<string, Task<IReadOnlyList<CantoTagged>>> Walks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A fresh reading of the archive (<see cref="All(string)"/>) off the screen's thread; one walk per archive at a time,
    /// a second asker gets the same task. The ONE way the windows read the archive behind what they show
    /// (21 Dec 2026: «Suona MIDI…» walked the whole server archive on the screen's thread at every press).
    /// </summary>
    public static Task<IReadOnlyList<CantoTagged>> Walk(string root)
    {
        lock (Walks)
        {
            if (Walks.TryGetValue(root, out var running) && !running.IsCompleted) return running;
            var walk = Task.Run(() => All(root));
            Walks[root] = walk;
            return walk;
        }
    }

    /// <summary>True when two readings of the index list the same packages with the same tags (the page is not drawn again).</summary>
    public static bool SameIndex(IReadOnlyList<CantoTagged> a, IReadOnlyList<CantoTagged> b) =>
        a.Count == b.Count && a.Zip(b).All(p => string.Equals(p.First.Path, p.Second.Path, StringComparison.OrdinalIgnoreCase)
            && p.First.SearchText == p.Second.SearchText && p.First.Tagged == p.Second.Tagged && p.First.MusicOnly == p.Second.MusicOnly
            && p.First.FolderMoment == p.Second.FolderMoment);

    /// <summary>The packages under <paramref name="root"/> with their write times, from the listing itself; the bin and hidden folders not entered.</summary>
    private static List<(string Path, DateTime Written)> Packages(string root, out bool listed)
    {
        listed = true;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            return new FileSystemEnumerable<(string, DateTime)>(root, (ref FileSystemEntry e) => (e.ToFullPath(), e.LastWriteTimeUtc.UtcDateTime), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && e.FileName.EndsWith(CantoPackage.Extension, StringComparison.OrdinalIgnoreCase),
                ShouldRecursePredicate = (ref FileSystemEntry e) => IsShownFolder(e.FileName.ToString()),
            }.ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { listed = false; return []; }
    }

    /// <summary>The tags of one package, its write time asked to the disk.</summary>
    internal static CantoPackage.Tags TagsOf(string path)
    {
        if (!CantoPackage.IsPackage(path)) return CantoPackage.Tags.None;
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return CantoPackage.Tags.None; }
        return TagsOf(path, written);
    }

    /// <summary>
    /// A package Ripieno has just written into: its tags are read again from it next time. The write time alone does not
    /// say it (21 Dec 2026: two writes a few milliseconds apart get the same time from the clock, the old tags came back).
    /// </summary>
    internal static void Forget(string path)
    {
        if (Index.Value.TryRemove(path, out _)) _indexChanged = true;
    }

    /// <summary>The tags of one package written at <paramref name="written"/>: from the index, the package opened only when it changed.</summary>
    private static CantoPackage.Tags TagsOf(string path, DateTime written)
    {
        var index = Index.Value;
        if (index.TryGetValue(path, out var known) && known.Written.Ticks == written.Ticks) return known.Tags;
        // Not read now: what was known of it stays, and nothing is kept, so it is asked again (30 Dec 2026: kept as «no moments»,
        // the canto was out of its moments for ever)
        if (CantoPackage.ReadTags(path) is not { } tags) return known.Tags ?? CantoPackage.Tags.None;
        index[path] = (written, tags);
        _indexChanged = true;
        return tags;
    }

    /// <summary>Forgets the packages of <paramref name="root"/> that are no longer there (deleted, moved, renamed, in the bin).</summary>
    private static void KeepOnly(string root, List<(string Path, DateTime Written)> listed)
    {
        var there = new HashSet<string>(listed.Select(p => p.Path), StringComparer.OrdinalIgnoreCase);
        var index = Index.Value;
        foreach (string path in index.Keys)
            if (!there.Contains(path) && IsInside(path, root) && index.TryRemove(path, out _)) _indexChanged = true;
    }

    // ------------------------------------------------------------------ on the disk

    private sealed record StoredIndex(int Format, Dictionary<string, StoredTags> Packages);

    private sealed record StoredTags(long Written, List<string> Moments, List<string> AlsoFor, string? Season, bool MusicOnly,
        string? Composer, string? Form, string? Collection, string? Catalogue, List<string>? Labels);

    private static ConcurrentDictionary<string, (DateTime Written, CantoPackage.Tags Tags)> LoadIndex()
    {
        try
        {
            if (File.Exists(IndexFile)) return IndexFromJson(File.ReadAllText(IndexFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AudioLoadLog.AppendError("indice dei canti non letto, lo rifaccio", ex);
        }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The index as written in the file (<see cref="IndexToJson"/>); empty when of another format.</summary>
    internal static ConcurrentDictionary<string, (DateTime Written, CantoPackage.Tags Tags)> IndexFromJson(string json)
    {
        var index = new ConcurrentDictionary<string, (DateTime, CantoPackage.Tags)>(StringComparer.OrdinalIgnoreCase);
        if (JsonSerializer.Deserialize<StoredIndex>(json) is not { Format: IndexFormat, Packages: { } packages }) return index;   // another format: read again
        foreach (var (path, t) in packages)
        {
            var card = t.Composer is null && t.Form is null && t.Collection is null && t.Catalogue is null && t.Labels is null ? null
                : new PieceCard(t.Composer ?? "", t.Form ?? "", t.Collection ?? "", t.Catalogue ?? "", t.Labels);
            index[path] = (new DateTime(t.Written, DateTimeKind.Utc), new CantoPackage.Tags(t.Moments ?? [], t.AlsoFor ?? [], t.Season, t.MusicOnly, card));
        }
        return index;
    }

    /// <summary>The text of the index file for these packages.</summary>
    internal static string IndexToJson(IEnumerable<KeyValuePair<string, (DateTime Written, CantoPackage.Tags Tags)>> packages) =>
        JsonSerializer.Serialize(new StoredIndex(IndexFormat, packages.ToDictionary(kv => kv.Key, kv =>
        {
            var (written, t) = kv.Value;
            return new StoredTags(written.Ticks, [.. t.Moments], [.. t.AlsoFor], t.Season, t.MusicOnly,
                t.Card?.Composer, t.Card?.Form, t.Card?.Collection, t.Card?.Catalogue, t.Card is { } c ? [.. c.Labels] : null);
        }, StringComparer.OrdinalIgnoreCase)));

    /// <summary>The index written to the disk when something changed since the last write.</summary>
    private static void SaveIndex()
    {
        if (!_indexChanged) return;
        lock (IndexWrite)
        {
            if (!_indexChanged) return;
            _indexChanged = false;
            string temp = Path.GetTempPath();
            // the tests' throwaway archives are not kept
            string json = IndexToJson(Index.Value.Where(kv => !kv.Key.StartsWith(temp, StringComparison.OrdinalIgnoreCase)));
            try
            {
                Directory.CreateDirectory(OrganSession.WorkFolder);
                SafeFile.WriteAllText(IndexFile, json);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("indice dei canti non salvato", ex);
                _indexChanged = true;
            }
        }
    }
}
