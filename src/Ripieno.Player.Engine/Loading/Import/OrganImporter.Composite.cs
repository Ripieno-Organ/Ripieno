using Ripieno.Core.Io;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>
/// Composite organs (8 Nov 2026, user: «organi composti da più sample set, esistono già»): a Hauptwerk organ made with the
/// Custom Organ Design Module (SP Great Romantic: ranks of Caen, Doesburg, Utrecht) or a GrandOrgue .organ that reads the
/// samples of several sets (SantissimoComposite: OrganInstallationPackages\002709, \Data - Giubiasco...). Their samples
/// come from the organs already in the library, from archives laid out another way than the composite expects, and from
/// the other archives of the folder the user picked the organ in.
/// </summary>
public sealed partial class OrganImporter
{
    /// <summary>The samples the last filling of the package did not find (what the folder search looks for).</summary>
    private IReadOnlyList<string> _lastMissing = [];

    /// <summary>
    /// A key that names its Hauptwerk installation package (OrganInstallationPackages\002709\…): the same key in another
    /// organ's package is the same recording, whoever made that package.
    /// </summary>
    internal static bool NamesItsPackage(string key)
    {
        var parts = OrganPath.Parts(key);
        return parts.Length >= 3 && parts[0].Equals(Packages, StringComparison.OrdinalIgnoreCase)
            && parts[1].Length == 6 && parts[1].All(char.IsAsciiDigit);
    }

    /// <summary>
    /// The packages of the library that hold samples of this organ the chosen files do not carry (the composite imported on
    /// its own, its sets already imported): only keys that name their installation package, as there the key is enough.
    /// </summary>
    private void AttachLibraryHolders(WholeOrganPack.Builder builder, IEnumerable<string> required,
        IReadOnlyDictionary<string, FileStamp> offered, string organFile)
    {
        var lacking = required.Where(k => !offered.ContainsKey(k) && NamesItsPackage(k) && !builder.HasSample(k)).ToList();
        if (lacking.Count == 0) return;
        foreach (string file in LibraryPackages())
        {
            using var pack = WholeOrganPack.OpenOwnSamples(file);
            if (pack == null || pack.OrganFile != null && pack.OrganFile.Equals(organFile, StringComparison.OrdinalIgnoreCase)) continue;
            if (lacking.RemoveAll(k => pack.Knows(k, out _)) > 0) builder.AddSampleSource(file);
            if (lacking.Count == 0) return;
        }
    }

    /// <summary>
    /// How the files of one source become keys of the organ: <see cref="KeyOf"/>, and where that names no file the organ
    /// wants, the change of folders in front that most of the source's files agree on (a GrandOrgue composite reads
    /// «OrganInstallationPackages\Data - Giubiasco\…» from an archive that holds «Giubiasco\Data - Giubiasco\…»).
    /// </summary>
    private sealed class SourceKeys
    {
        private readonly bool _hauptwerk;
        private readonly string _prefix, _stage;
        private readonly HashSet<string> _wanted;
        private readonly List<(string Strip, string Add)> _moves = [];

        public SourceKeys(ImportSource source, bool hauptwerk, string prefix, string stage, HashSet<string> wanted, TailIndex tails)
        {
            (_hauptwerk, _prefix, _stage, _wanted) = (hauptwerk, prefix, stage, wanted);
            var votes = new Dictionary<(string, string), int>();
            int lost = 0;
            foreach (var e in source.Entries)
            {
                string? k = KeyOf(e.Path, hauptwerk, prefix, stage);
                if (k != null && wanted.Contains(k)) continue;
                string p = Normal(e.Path);
                if (tails.Match(p) is not { } hit) continue;
                lost++;
                var move = (p[..^hit.Tail.Length], hit.Key[..^hit.Tail.Length]);
                votes[move] = votes.GetValueOrDefault(move) + 1;
            }
            // a move a few stray files agree on is chance, not the layout of the archive
            int least = Math.Min(3, Math.Max(1, lost));
            _moves.AddRange(votes.Where(v => v.Value >= least).OrderByDescending(v => v.Value).Select(v => v.Key));
        }

        public string? Key(string path)
        {
            string? k = KeyOf(path, _hauptwerk, _prefix, _stage);
            if (k != null && _wanted.Contains(k) || _moves.Count == 0) return k;
            string p = Normal(path);
            foreach (var (strip, add) in _moves)
                if (p.StartsWith(strip, StringComparison.OrdinalIgnoreCase) && OrganPath.Local(add + p[strip.Length..]) is var moved && _wanted.Contains(moved))
                    return moved;
            return k;
        }
    }

    /// <summary>The path of a file of a source spelled with «\», to compare it with the tails of the keys (spelled so too).</summary>
    private static string Normal(string path) => path.Replace('/', '\\').TrimStart('\\');

    /// <summary>The wanted keys by their last folders and file name; a tail two keys share answers nothing.</summary>
    private sealed class TailIndex
    {
        private readonly Dictionary<string, string?> _byTail = new(StringComparer.OrdinalIgnoreCase);

        public TailIndex(IEnumerable<string> keys)
        {
            foreach (string key in keys)
            {
                var parts = OrganPath.Parts(key);
                // at least a folder and the file: «036-C.wav» alone is in every rank
                for (int n = Math.Min(parts.Length, 2); n <= parts.Length; n++)
                {
                    string tail = string.Join('\\', parts[^n..]);
                    _byTail[tail] = _byTail.TryGetValue(tail, out var other) && !string.Equals(other, key, StringComparison.OrdinalIgnoreCase) ? null : key;
                }
            }
        }

        /// <summary>The longest tail of <paramref name="path"/> that names one wanted key.</summary>
        public (string Tail, string Key)? Match(string path)
        {
            var parts = path.Split('\\');
            for (int n = parts.Length; n >= 2; n--)
            {
                string tail = string.Join('\\', parts[^n..]);
                if (_byTail.TryGetValue(tail, out var key) && key != null) return (tail, key);
            }
            return null;
        }
    }

    /// <summary>
    /// Still incomplete after the archives of the same set: every other archive in the folders of the chosen files is
    /// looked into (a composite sits beside the archives of the sets it borrows from); one that has none of the missing
    /// files adds nothing.
    /// </summary>
    private async Task<ImportResult> FindInFolderAsync(ImportResult result, WholeOrganPack.Builder builder, string stage,
        IReadOnlyList<string> files, string temp, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        // Only sets with a name of their own (OrganInstallationPackages\002709, \Data - Giubiasco): an archive is opened for
        // them only when it has a folder of that name, so that the samples of an unrelated organ never come in
        var sets = _lastMissing.Where(k => OrganPath.Parts(k) is { Length: > 1 } p && p[0].Equals(Packages, StringComparison.OrdinalIgnoreCase))
            .Select(SetOf).Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (sets.Count == 0) return result;
        var tried = files.Select(Path.GetFullPath).Concat(Siblings(files)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = files.Select(f => Path.GetDirectoryName(Path.GetFullPath(f))!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateFiles)
            .Where(f => !tried.Contains(f) && IsArchiveName(f) && !ImportSource.IsLaterVolume(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (string archive in others)
        {
            if (result.Outcome != ImportOutcome.Incomplete) break;
            progress?.Report(new(L.F("Cerco i campioni che mancano in «{0}»…", Path.GetFileName(archive)), 0, ""));
            result = await TryArchiveAsync(archive, s => s.Entries.Any(e => Normal(e.Path).Split('\\').SkipLast(1).Any(sets.Contains)),
                result, builder, stage, temp, progress, cancel);
        }
        return result;
    }

    /// <summary>
    /// One more archive for an incomplete import: opened, the files the package lacks put in, closed. An archive that cannot
    /// be opened, or that <paramref name="worth"/> turns down from its listing, leaves the result as it was.
    /// </summary>
    private async Task<ImportResult> TryArchiveAsync(string archive, Func<ImportSource, bool>? worth, ImportResult result,
        WholeOrganPack.Builder builder, string stage, string temp, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        ImportSource? source;
        try { source = OpenFile(archive, Listing(progress, archive), cancel); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Runtime.InteropServices.COMException)
        {
            EngineLog.Report("archivio non aperto", ex);
            return result;
        }
        if (source == null) return result;
        var list = new List<ImportSource> { source };
        try
        {
            if (worth != null && !worth(source)) return result;
            var nested = TakeNested(list);
            return await FillAsync(builder, stage, null, list, nested, temp, progress, cancel);
        }
        finally { foreach (var s in list) s.Dispose(); }
    }

    /// <summary>The organs and packages of sounds of the library (where finished packages go).</summary>
    private IEnumerable<string> LibraryPackages()
    {
        // In every organ folder (12 Nov 2026: packages can live in any of them)
        return AllFolders.Where(Directory.Exists).SelectMany(Directory.EnumerateFiles).Where(f =>
            f.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase) || f.EndsWith(WholeOrganPack.SoundsExtension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What is missing, one line per sample set: «Caen (pacchetto Hauptwerk 001704): 4764 file», «Data - Giubiasco: 428 file».
    /// </summary>
    internal static List<string> MissingLines(IReadOnlyList<string> missing, IReadOnlyDictionary<int, string> names)
    {
        var lines = new List<string>();
        foreach (var g in missing.GroupBy(SetOf, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            string set = g.Key;
            if (set.Length == 6 && set.All(char.IsAsciiDigit))
                set = names.TryGetValue(int.Parse(set, System.Globalization.CultureInfo.InvariantCulture), out var name)
                    ? L.F("{0} (pacchetto Hauptwerk {1})", name, g.Key) : L.F("pacchetto Hauptwerk {0}", g.Key);
            else if (set.Length == 0) set = L.T("cartella dell'organo");
            lines.Add(L.F("{0}: {1} file", set, g.Count()));
        }
        return lines;
    }

    /// <summary>The sample set a key belongs to: the folder under OrganInstallationPackages, else the first folder.</summary>
    private static string SetOf(string key)
    {
        var parts = OrganPath.Parts(key);
        if (parts.Length > 2 && parts[0].Equals(Packages, StringComparison.OrdinalIgnoreCase)) return parts[1];
        return parts.Length > 1 ? parts[0] : "";
    }
}
