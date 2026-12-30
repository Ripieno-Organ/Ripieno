using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Ripieno.Core.Io;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>What the Hauptwerk side of an import needs from the conversion (Ripieno.Conversion, given by the player).</summary>
public interface IHauptwerkConverter
{
    /// <summary>Every sample of the organ definition, relative to the sample-set root (OrganInstallationPackages\001632\…).</summary>
    IReadOnlyList<string> SampleFiles(string xmlPath);

    /// <summary>Converts the organ definition into <paramref name="outputOrgan"/>; null when it went well, else why not.</summary>
    Task<string?> ConvertAsync(string xmlPath, string outputOrgan, IProgress<string>? progress, CancellationToken cancel);

    /// <summary>The installation packages the organ needs, by id, with their names (a composite borrows from several sets).</summary>
    IReadOnlyDictionary<int, string> PackageNames(string xmlPath) => new Dictionary<int, string>();
}

/// <summary>Where an import is: a sentence, the share of the work done (0 to 1), a detail line.</summary>
public sealed record ImportProgress(string Step, double Fraction, string Detail, string? About = null);

public enum ImportOutcome { Done, Incomplete, Failed }

/// <param name="Package">The organ's package (Done), or the half-made one (Incomplete).</param>
/// <param name="Missing">What is still missing (Incomplete): one line per Hauptwerk package or file.</param>
public sealed record ImportResult(ImportOutcome Outcome, string? Package, string Message, IReadOnlyList<string> Missing)
{
    /// <summary>False for an organ that is in (Done) with samples that cannot be read: the message says how many.</summary>
    public bool Whole { get; init; } = true;

    /// <summary>The folder whose disk filled up and stopped the import, null for any other end: the half-made cache is in it.</summary>
    public string? FullFolder { get; init; }

    /// <summary>The names of the organs made, when one set gave more than one.</summary>
    public IReadOnlyList<string>? Organs { get; init; }
}

/// <summary>
/// «Carica nuovo organo» (7 Nov 2026, user's design): any organ the user has — a .organ (plain or compressed), a GrandOrgue
/// package .orgue, a zip, a Hauptwerk organ (installed, or in its .rar / .7z / .CompressedArchive files) — goes straight
/// into its «pacchetto Ripieno», reading each file of the archives into memory one at a time: no sample is extracted to disk.
/// Only an archive inside an archive is written out, one at a time, and deleted as soon as its files are in the package.
/// When samples are still missing, the other archives of the same set beside the chosen ones are tried (Organ_1, Organ_2…).
/// A Hauptwerk organ is converted to .organ here too, from the samples already in the package. An organ that comes in
/// several archives grows in one package, archive after archive; until every sample is in, the package is
/// «incompleto» (<c>.ripieno-parziale</c>) and does not play. Once the package is made, Ripieno needs nothing else: the
/// original files can be put away.
/// </summary>
public sealed partial class OrganImporter(string cacheRoot, IHauptwerkConverter? hauptwerk)
{
    private readonly IHauptwerkConverter? _hw = hauptwerk;
    public const string PartialExtension = ".ripienoCache-parziale";
    public const string OldPartialExtension = ".ripieno-parziale";

    /// <summary>Folders a GrandOrgue archive puts before its .organ, kept for an import resumed with another archive.</summary>
    private const string PrefixKey = "ripieno-importazione.txt";

    /// <summary>The finished package an import in progress takes the place of (a patch, or the same organ imported again).</summary>
    private const string ReplaceKey = "ripieno-sostituisce.txt";
    public const string HwExtension = ".Organ_Hauptwerk_xml";
    /// <summary>Hauptwerk 4+ packages (CompPkg) name the organ «X.Organ.Hauptwerk.xml» instead.</summary>
    private static readonly string[] HwExtensions = [HwExtension, ".Organ.Hauptwerk.xml"];
    private static string? HwSuffix(string path) => HwExtensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    private const string Packages = "OrganInstallationPackages", Definitions = "OrganDefinitions";

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".rar", ".7z", ".zip", ".orgue", ".CompressedArchive", ".001" };

    /// <summary>Where a synthesized organ (<see cref="Ripieno.Core.Synthesis.SynthesizedOrgan"/>) is unpacked; the player sets its work folder.</summary>
    public static string SynthesisFolder { get; set; } = Path.Combine(
        Ripieno.Core.Io.UserFolders.LocalData, "Ripieno", "Sintesi");

    private static readonly HashSet<string> SampleExtensions =new(StringComparer.OrdinalIgnoreCase) { ".wav", ".wv", ".hbw" };

    /// <summary>The choice among several organs found (labels); null = cancel. Called on the import's thread.</summary>
    public Func<IReadOnlyList<string>, int?>? Choose { get; init; }

    /// <summary>
    /// Awaited once every question that comes before the work is answered, with the files open and nothing written yet (27 Dec 2026):
    /// a row of imports asks everything first, then works with nobody at the computer. Null = the work starts at once.
    /// </summary>
    public Func<Task>? BeforeWork { get; init; }

    /// <summary>
    /// Where the half-made package of an import is written: straight in the folder of the packages (11 Nov 2026, user: «deve fare
    /// direttamente il .ripieno dentro e basta»), named .ripieno-parziale until it is complete. Its working files stay in memory
    /// (<see cref="StageFiles"/>); only archives inside archives are opened beside it for a moment.
    /// </summary>
    public string Folder => _chosen ?? Destination ?? cacheRoot;

    /// <summary>
    /// The working folder of an import: a name no real folder has, since it lives only in memory (<see cref="StageFiles"/>) and a
    /// real file there would win over the one in memory. Never a «~» in it (25 Dec 2026): .NET takes it for a short name of
    /// Windows (PROGRA~1) and asks the disk for the long one at every GetFullPath; with 6800 files that was 14 s of nothing.
    /// </summary>
    internal static string StageName(string name) => "{importazione in memoria} " + name.Replace('~', '-');

    private string StageFor(string name) => Path.Combine(Folder, StageName(name));

    /// <summary>Where imports were made before 11 Nov 2026: their half-made packages are still offered to go on.</summary>
    private IEnumerable<string> OldFolders => AllFolders.Select(f => Path.Combine(f, "Importazioni")).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Where finished packages go: a folder of the library (7 Nov 2026: in the cache folder, which the library does not list,
    /// an organ imported and not loaded at once could not be found again). Null = the cache folder.
    /// </summary>
    public string? Destination { get; init; }

    /// <summary>
    /// The very file to make (a Fourier cache beside its organ): written over that one alone, from the start, whatever other
    /// cache has the same church name inside (30 Dec 2026: the Fourier of «X (2)» took the place of the one of «X»). Null = as an import.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>The half-made file of <see cref="Target"/>.</summary>
    public static string PartialOf(string target) => Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + PartialExtension);

    /// <summary>
    /// The other organ folders of the library (11 Nov 2026: Litomysl, re-imported, was made again on C: while its package sat in
    /// E:\Organi Ripieno): an organ imported again replaces its package wherever it is, in that same folder.
    /// </summary>
    public IReadOnlyList<string> Libraries { get; init; } = [];

    /// <summary>
    /// «St. Maria Nordheim.ripieno»; another organ with the same name (a second temperament of the same set) gets its file
    /// name too, so it does not take the place of the first. The same organ imported again replaces its package.
    /// </summary>
    public static string PackagePathFor(string folder, string churchName, string organFile)
    {
        string baseName = SafeName(churchName.Length > 0 ? churchName : StemOf(organFile));
        string path = Path.Combine(folder, baseName + WholeOrganPack.Extension);
        using var existing = WholeOrganPack.TryOpen(path);
        if (existing != null && !string.Equals(existing.OrganFile, organFile, StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(folder, $"{baseName} ({SafeName(StemOf(organFile))}){WholeOrganPack.Extension}");
        return path;
    }

    /// <summary>Stands between an organ's name and its version in the name of the cache, «Rötha – Original».</summary>
    public const string VersionMark = " – ";

    /// <summary>
    /// What tells one organ of a set from the others, read in the names of their files (27 Dec 2026, user: the three of Rötha had
    /// almost the same name on the home page): «Rotha - Original» beside «Rotha - Divided» = «Original». Empty for the plain
    /// one («Foo» beside «Foo extended»), and when the files have no beginning in common: those are named apart already.
    /// </summary>
    internal static string VersionOf(string organ, IReadOnlyCollection<string> set)
    {
        int same = organ.Length;
        foreach (string other in set)
        {
            int n = 0;
            while (n < Math.Min(same, other.Length) && char.ToUpperInvariant(organ[n]) == char.ToUpperInvariant(other[n])) n++;
            same = n;
        }
        // back to the start of a word: «Doubled» and «Divided» share a D that says nothing
        while (same > 0 && set.Append(organ).Any(s => s.Length > same && char.IsLetterOrDigit(s[same]) && char.IsLetterOrDigit(s[same - 1]))) same--;
        return same == 0 || same == organ.Length ? "" : organ[same..].Trim(' ', '-', '_', '.', '(', ')', '[', ']', '–', ',');
    }

    /// <summary>The version of the organ being imported, when its files hold more than one.</summary>
    private string _version = "";

    private static string VersionOf(Candidate organ, List<Candidate> set) =>
        set.Count < 2 ? "" : VersionOf(StemOf(organ.Entry.Path), set.Select(c => StemOf(c.Entry.Path)).ToList());

    /// <summary>Imports waiting for more archives.</summary>
    public IReadOnlyList<string> Pending() =>
        AllFolders.Concat(OldFolders).Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*" + PartialExtension)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private sealed record Candidate(ImportSource Source, ImportEntry Entry, bool Hauptwerk)
    {
        public string Label => OrganPath.FileName(Entry.Path) + "  —  " + Source.ShownName;
    }

    public Task<ImportResult> ImportAsync(IReadOnlyList<string> files, string? resume, IProgress<ImportProgress>? progress, CancellationToken cancel) =>
        Task.Run(() => Import(files, resume, progress, cancel), cancel);

    /// <summary>The «temp-…» folders of the imports running now: every other one is what an import closed half-way left.</summary>
    private static readonly HashSet<string> LiveTemps = new(StringComparer.OrdinalIgnoreCase);

    private static string NewTemp(string folder)
    {
        string temp = Path.Combine(folder, "temp-" + Guid.NewGuid().ToString("N")[..8]);
        lock (LiveTemps) LiveTemps.Add(temp);
        return temp;
    }

    /// <summary>
    /// The inner archives an import left in the organ folders when Ripieno was closed on it (7 Dec 2026: tens of GB that
    /// stayed there for good, and organ folders hold only caches).
    /// </summary>
    private void SweepTemps()
    {
        foreach (string folder in AllFolders.Where(Directory.Exists))
        {
            try
            {
                foreach (string left in Directory.EnumerateDirectories(folder, "temp-????????"))
                {
                    string code = Path.GetFileName(left)[5..];
                    bool live;
                    lock (LiveTemps) live = LiveTemps.Contains(left);
                    if (!live && code.Length == 8 && code.All(Uri.IsHexDigit)) TryDelete(left);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { EngineLog.Report("resti di un'importazione in " + folder, ex); }
        }
    }

    private async Task<ImportResult> Import(IReadOnlyList<string> files, string? resume, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        var sources = new List<ImportSource>();
        var temp = NewTemp(Folder);
        string firstTemp = temp;
        _replace = null;
        _version = "";
        try
        {
            SweepTemps();
            progress?.Report(new(L.T("Apro i file scelti…"), 0, ""));
            foreach (string file in files.Where(f => !ImportSource.IsLaterVolume(f)))
            {
                cancel.ThrowIfCancellationRequested();
                ImportSource? source;
                try { source = OpenFile(file, Listing(progress, file), cancel); }
                // A file cut short: the end of a RAR, or the list at the end of a zip, is not there
                catch (Exception ex) when (ex is EndOfStreamException || (ex is InvalidDataException && StartsWithZip(file)))
                {
                    EngineLog.Report("archivio incompleto", ex);
                    source = null;
                }
                if (source == null) return Failed(ImportSource.WhyNotOpened(file));
                sources.Add(source);
            }
            // Archives inside the archives are NOT extracted now: each is taken out, put in the package and deleted in its turn
            var nested = TakeNested(sources);

            // Which organ: the one in the files chosen, or the import they complete
            List<Candidate> FindCandidates() =>
                sources.SelectMany(s => s.Entries.Where(e => IsOrgan(e.Path)).Select(e => new Candidate(s, e, IsHauptwerk(e.Path)))).ToList();
            var candidates = FindCandidates();
            // Half-made caches are waiting and the files show no organ: the user says what the files are (7 Dec 2026: they
            // went into the cache waiting, also when their organ sat in an inner archive and was another one)
            bool another = false;
            if (candidates.Count == 0 && resume == null && Ask != null && Pending() is { Count: > 0 } waiting)
            {
                if (SettlePending(waiting, nested.Count > 0, out string why) is not { } goOn) return Failed(why);
                if (goOn.Length > 0) resume = goOn;
                else another = true;
            }
            bool NoPending() => another || Pending().Count == 0;
            if (candidates.Count == 0 && nested.Count > 0 && resume == null && NoPending())
            {
                // The organ itself sits inside an inner archive: those must be opened to find it (the old way, all at once)
                await ExpandNestedAsync(sources, temp, progress, cancel);
                nested = [];
                candidates = FindCandidates();
            }
            // Archives with organ definitions and no samples are a patch (Hauptwerk «patch01»): they act on the package of the
            // organ already imported, which has the samples
            if (resume == null && NoPending() && candidates.Any(c => c.Hauptwerk) && !CarriesSamples(sources))
            {
                // (with no such organ yet, the definitions wait for the samples of the next archives, as ever)
                var known = candidates.Where(c => c.Hauptwerk && ExistingPackageOf(c) != null).ToList();
                if (known.Count > 0) candidates = known;
            }
            // Several organs in files that carry the samples are the same set (user, 8 Nov 2026: «sicuramente sono uniti»): all of
            // them are imported, with ONE package of sounds that each organ reads. A half-made cache of another organ changes
            // nothing (27 Dec 2026: Rötha asked «Quale organo?» only because Prudhoe had stayed half-made before it)
            if (candidates.Count > 1 && resume == null && CarriesSamples(sources)
                && candidates.All(c => StartedPartial(SafeName(StemOf(c.Entry.Path)) + PartialExtension) == null))
                return await ImportSharedAsync(candidates, sources, nested, files, temp, progress, cancel);
            string partial;
            Candidate? organ = null;
            if (candidates.Count > 0 && resume == null)
            {
                int pick = 0;
                if (candidates.Count > 1)
                {
                    if (Choose?.Invoke(candidates.Select(c => c.Label).ToList()) is not int chosen) return Failed(L.T("Importazione annullata."));
                    pick = chosen;
                }
                organ = candidates[pick];
                _version = VersionOf(organ, candidates);
                string partialName = SafeName(StemOf(organ.Entry.Path)) + PartialExtension;
                // A half-made package of this organ, in any organ folder, goes on where it is (or is thrown away, as the
                // user says); else the user says where
                string? started = Target != null ? null : StartedPartial(partialName);
                if (started != null)
                    switch (Answer(L.T("Cache lasciata a metà"),
                        L.F("C'è una cache di «{0}» lasciata a metà. Continuo da lì, con quello che è già dentro, o ricomincio da capo?", StemOf(organ.Entry.Path)),
                        L.T("Continua"), L.T("Ricomincia da capo"), L.T("Annulla")))
                    {
                        case 1: TryDelete(started); started = null; break;
                        case 2: return Failed(L.T("Importazione annullata."));
                    }
                if (started != null)
                {
                    partial = started;
                    ContinueIn(started);
                }
                else if (Target != null)
                {
                    if (!PickFolder(StemOf(organ.Entry.Path), null, sources)) return Failed(L.T("Importazione annullata."));
                    partial = PartialOf(Target);
                    TryDelete(partial);
                }
                else
                {
                    string? existing = ExistingPackageOf(organ);
                    if (existing != null && SettleExisting(existing, StemOf(organ.Entry.Path), organ.Hauptwerk && !CarriesSamples(sources)) is { } stop)
                        return Failed(stop);
                    if (_replace == false) existing = null;
                    if (!PickFolder(StemOf(organ.Entry.Path), existing, sources)) return Failed(L.T("Importazione annullata."));
                    partial = Path.Combine(Folder, partialName);
                }
            }
            else
            {
                var pending = resume != null ? [resume] : another ? [] : Pending();
                if (pending.Count == 0)
                    return Failed(L.T("Nei file scelti non c'è un organo: né un file .organ né un organo Hauptwerk (.Organ_Hauptwerk_xml o .Organ.Hauptwerk.xml)."));
                int pick = 0;
                if (pending.Count > 1)
                {
                    if (Choose?.Invoke(pending.Select(p => Path.GetFileNameWithoutExtension(p) + "  —  " + L.T("da completare")).ToList()) is not int chosen)
                        return Failed(L.T("Importazione annullata."));
                    pick = chosen;
                }
                partial = pending[pick];
                ContinueIn(partial);
            }
            // (the samples may sit in archives inside the archives, taken out of the sources above until their turn)
            AskTuning(organ is { Hauptwerk: true } && (CarriesSamples(sources) || nested.Count > 0));
            if (BeforeWork != null) await BeforeWork();
            // Archives inside archives are opened beside the package, on its disk
            if (!string.Equals(Path.GetDirectoryName(temp), Folder, StringComparison.OrdinalIgnoreCase))
                temp = NewTemp(Folder);

            string stage = StageFor(Path.GetFileNameWithoutExtension(partial));
            // The organ is already imported (or this is a patch for it): start from its package, which holds the samples,
            // so only what is new is read; it is replaced only when the work is done
            if (organ is { Hauptwerk: true } && _replace != false && !File.Exists(partial) && ExistingPackageOf(organ) is { } old)
            {
                progress?.Report(new(L.T("Parto dalla cache già fatta…"), 0, Path.GetFileName(old)));
                File.Copy(old, partial, overwrite: true);
                using var seeded = WholeOrganPack.Builder.Open(partial);
                if (seeded.HasAttachment(ReplaceKey)) seeded.RemoveAttachment(ReplaceKey);
                seeded.AddAttachment(ReplaceKey, System.Text.Encoding.UTF8.GetBytes(old), 0);
                seeded.Commit();
            }
            using var builder = WholeOrganPack.Builder.Open(partial);
            AttachSamples(builder);
            var result = await FillAsync(builder, stage, organ, sources, nested, temp, progress, cancel);
            if (result.Outcome == ImportOutcome.Incomplete)
                result = await FindMissingAsync(result, builder, stage, files, temp, progress, cancel);
            if (result.Outcome == ImportOutcome.Incomplete)
                result = await FindInFolderAsync(result, builder, stage, files, temp, progress, cancel);
            if (result.Outcome != ImportOutcome.Done) return result;
            TryDelete(stage);
            return result;
        }
        catch (OperationCanceledException)
        {
            return new(ImportOutcome.Incomplete, null, L.T("Importazione interrotta: quello che era già dentro resta, la riprendi con «Carica nuovo organo»."), []);
        }
        catch (DiskFullException ex)
        {
            return new(ImportOutcome.Incomplete, null, ex.Message, []) { FullFolder = Folder };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            EngineLog.Report("importazione organo", ex);
            return Failed(ex.Message);
        }
        finally
        {
            foreach (var s in sources) s.Dispose();
            TryDelete(temp);
            if (temp != firstTemp) TryDelete(firstTemp);
            lock (LiveTemps) { LiveTemps.Remove(temp); LiveTemps.Remove(firstTemp); }
        }
    }

    private static ImportResult Failed(string message) => new(ImportOutcome.Failed, null, message, []);

    /// <summary>The disk of the package filled up during an import: what is in stays, the import can go on once there is room.</summary>
    internal sealed class DiskFullException(string message, Exception inner) : IOException(message, inner);

    /// <summary>
    /// ERROR_DISK_FULL (112) or ERROR_HANDLE_DISK_FULL (39), also inside another exception. On Linux and macOS .NET gives the
    /// system's own number instead: ENOSPC (28).
    /// </summary>
    internal static bool IsDiskFull(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException)
            if (ex is IOException && ((ex.HResult & 0xFFFF) is 112 or 39 || !OperatingSystem.IsWindows() && ex.HResult == 28)) return true;
        return false;
    }

    /// <summary>
    /// The package of an organ shrinks the samples (bit-exact) to about half; a little margin on top. Noordbroek, 11 Nov 2026:
    /// 15.2 GB of samples made 8.7 GB of package.
    /// </summary>
    internal const double PackageShare = 0.6;

    internal static string DiskFullMessage(string packagePath, long bytesLeft)
    {
        string drive = Disk.NameOf(packagePath);
        double needGb = Math.Max(0.1, bytesLeft * PackageShare / 1e9);
        return L.F("Il disco {0} è pieno: la cache non ci sta. Servono ancora circa {1:0.0} GB. " +
               "Quello che è già dentro resta: libera spazio, oppure scegli un'altra cartella per gli organi in Impostazioni → Cartelle, " +
               "poi riprendi con «Carica nuovo organo».", drive, needGb);
    }

    /// <summary>Free bytes on the disk of <paramref name="path"/>: <see cref="Disk.FreeBytes"/> is the owner.</summary>
    public static long? FreeBytes(string path) => Disk.FreeBytes(path);

    /// <summary>
    /// Every organ of the files, on the samples they share (8 Nov 2026): the samples go into one package of sounds
    /// (<see cref="WholeOrganPack.SoundsExtension"/>, not listed in the library), each organ is a light package of its own with
    /// its .organ and pictures. The same files imported again, or another archive of the set, add to that package of sounds.
    /// </summary>
    private async Task<ImportResult> ImportSharedAsync(List<Candidate> organs, List<ImportSource> sources, List<NestedUnit> nested,
        IReadOnlyList<string> files, string temp, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        string setName = SafeName(Path.GetFileNameWithoutExtension(files.FirstOrDefault(f => !ImportSource.IsLaterVolume(f)) ?? organs[0].Entry.Path));
        // The sounds of a set imported before stay where they are, with the organs that read them; a new set goes where the user says
        string soundsName = setName + WholeOrganPack.SoundsExtension;
        if (AllFolders.Select(f => Path.Combine(f, soundsName)).FirstOrDefault(File.Exists) is { } known) _chosen = Path.GetDirectoryName(known);
        else if (!PickFolder(setName, null, sources)) return Failed(L.T("Importazione annullata."));
        AskTuning(organs.Any(o => o.Hauptwerk));
        if (BeforeWork != null) await BeforeWork();
        string sounds = Path.Combine(Folder, soundsName);
        Directory.CreateDirectory(Path.GetDirectoryName(sounds)!);
        var names = new List<string>();
        var notWhole = new List<string>();
        string? first = null;
        for (int i = 0; i < organs.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var organ = organs[i];
            _version = VersionOf(organ, organs);
            progress?.Report(new(L.F("Organo {0} di {1}…", i + 1, organs.Count), 0, Path.GetFileName(organ.Entry.Path)));
            string stage = StageFor(SafeName(StemOf(organ.Entry.Path)));
            // (the sounds first: when they do not open, no empty half-made cache of the organ is left behind)
            var shared = WholeOrganPack.Builder.Open(sounds);
            WholeOrganPack.Builder light;
            try { light = WholeOrganPack.Builder.Open(Path.Combine(Folder, SafeName(StemOf(organ.Entry.Path)) + PartialExtension)); }
            catch { shared.Dispose(); throw; }
            using var _ = light;
            light.UseSamplesOf(shared);
            // (the archives inside archives are opened for the first organ only: what the others need is in by then)
            var result = await FillAsync(light, stage, organ, sources, i == 0 ? nested : [], temp, progress, cancel);
            if (result.Outcome == ImportOutcome.Incomplete)
                result = await FindMissingAsync(result, light, stage, files, temp, progress, cancel);
            if (result.Outcome != ImportOutcome.Done)
                return i == 0 ? result : result with { Message = L.F("Già importati: {0}. «{1}»: ", string.Join(", ", names.Select(n => "«" + n + "»")), StemOf(organ.Entry.Path)) + result.Message };
            TryDelete(stage);
            first ??= result.Package;
            names.Add(Path.GetFileNameWithoutExtension(result.Package!));
            if (!result.Whole) notWhole.Add(result.Message);
        }
        return new(ImportOutcome.Done, first, string.Join("\n", notWhole.Prepend(DoneMessage(names))), []) { Whole = notWhole.Count == 0, Organs = names };
    }

    /// <summary>A half-made light package opened again (an import resumed with another archive): its samples go to the package that holds them.</summary>
    private static void AttachSamples(WholeOrganPack.Builder builder)
    {
        var paths = builder.SamplesFromPaths.Where(File.Exists).ToList();
        for (int i = 0; i < paths.Count; i++)
        {
            // a package of sounds named first is where this organ's new samples go; any other is only read
            if (i == 0 && paths[i].EndsWith(WholeOrganPack.SoundsExtension, StringComparison.OrdinalIgnoreCase))
                builder.UseSamplesOf(WholeOrganPack.Builder.Open(paths[i]));
            else builder.AddSampleSource(paths[i]);
        }
    }

    /// <summary>
    /// The packages already in the library that hold samples this organ needs, made from files of the same size (8 Nov 2026,
    /// user: an organ made later on samples already there «usa» them, nothing is merged or read again): each is added as a source
    /// of the new package, which then only gets what none of them has. The package of this same organ, to be replaced, is not one.
    /// </summary>
    private void AttachHolders(WholeOrganPack.Builder builder, IReadOnlyDictionary<string, FileStamp> wanted, string organFile, bool exactTime)
    {
        if (wanted.Count == 0) return;
        foreach (string file in LibraryPackages())
        {
            using var pack = WholeOrganPack.OpenOwnSamples(file);
            if (pack == null || pack.OrganFile != null && pack.OrganFile.Equals(organFile, StringComparison.OrdinalIgnoreCase)) continue;
            int shared = 0;
            foreach (var (key, want) in wanted)
                if (pack.Knows(key, out var stamp) && stamp.Size == want.Size && (!exactTime || stamp.Ticks == want.Ticks)) shared++;
            if (shared > 0) builder.AddSampleSource(file);
        }
    }

    private static bool CarriesSamples(List<ImportSource> sources) =>
        sources.Any(s => s.Entries.Any(e => SampleExtensions.Contains(Path.GetExtension(e.Path))));

    /// <summary>The finished package already made from the Hauptwerk organ of <paramref name="candidate"/>, or null.</summary>
    private string? ExistingPackageOf(Candidate candidate)
    {
        return PackageOf(StemOf(candidate.Entry.Path) + ".organ");
    }

    /// <summary>
    /// The finished package of the organ file <paramref name="organFile"/> (and of the organ named <paramref name="organName"/>,
    /// when given) in the packages folder or any organ folder, or null.
    /// </summary>
    private string? PackageOf(string organFile, string? organName = null)
    {
        foreach (string folder in AllFolders)
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string file in Directory.EnumerateFiles(folder, "*" + WholeOrganPack.Extension))
            {
                using var pack = WholeOrganPack.TryOpen(file);
                if (pack?.OrganFile != null && pack.OrganFile.Equals(organFile, StringComparison.OrdinalIgnoreCase)
                    && (organName == null || string.Equals(pack.OrganName, organName, StringComparison.OrdinalIgnoreCase))) return file;
            }
        }
        return null;
    }

    private static ImportSource? OpenFile(string file, Action<long, int>? listed = null, CancellationToken cancel = default)
    {
        // A synthesized organ: unpacked in the work folder, then read as an organ folder whose WAVs are made on the way
        string? shown = null;
        if (Ripieno.Core.Synthesis.SynthesizedOrgan.Is(file))
        {
            shown = Path.GetFileName(file);
            file = Ripieno.Core.Synthesis.SynthesizedOrgan.Unpack(file, SynthesisFolder);
        }
        string ext = Path.GetExtension(file);
        if (ext.Equals(".organ", StringComparison.OrdinalIgnoreCase) || IsHauptwerk(file))
        {
            // A .organ that is really a zip opens as one; else the organ stays where it is and its folder is the source
            if (ext.Equals(".organ", StringComparison.OrdinalIgnoreCase) && StartsWithZip(file)) return new ZipSource(file);
            string root = Path.GetDirectoryName(Path.GetFullPath(file))!;
            if (IsHauptwerk(file)) root = HauptwerkRoot(root) ?? root;
            var folder = new FolderSource { FilePath = file, ShownFile = shown, Synthesized = shown != null, Root = root };
            folder.Want([Path.GetRelativePath(root, Path.GetFullPath(file))], [], new HashSet<string>());
            return folder;
        }
        return ImportSource.Open(file, listed, cancel);
    }

    /// <summary>
    /// What the screen says while an archive's list of files is read (11 Nov 2026, user: «così da l'impressione che si stia
    /// impallando»: a RAR of 4 volumes on the server took 2 minutes to list): the files listed so far and the volume reached;
    /// the bar moves by volumes.
    /// </summary>
    private static Action<long, int>? Listing(IProgress<ImportProgress>? progress, string file)
    {
        if (progress == null) return null;
        int volumes = Math.Max(1, VolumeCount(file));
        string step = L.F("Apro «{0}»: leggo l'elenco dei file…", Path.GetFileName(file));
        progress.Report(new(step, 0, volumes > 1 ? L.F("{0} volumi", volumes) : ""));
        return (files, opened) =>
        {
            int volume = Math.Clamp(opened, 1, volumes);
            string detail = (files > 0 ? L.F("{0:N0} file letti", files) : L.T("inizio")) + (volumes > 1 ? L.F(" · volume {0} di {1}", volume, volumes) : "");
            progress.Report(new(step, volumes > 1 ? (volume - 1) / (double)volumes : 0, detail));
        };
    }

    /// <summary>How many volumes an archive has: name.rar + name.r00..; name.part1.rar..; name.7z.001..; else 1.</summary>
    internal static int VolumeCount(string first)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(first))!, name = Path.GetFileName(first);
        var part = System.Text.RegularExpressions.Regex.Match(name, @"^(.*\.part)0*1\.rar$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var numbered = System.Text.RegularExpressions.Regex.Match(name, @"^(.*\.)001$");
        try
        {
            if (part.Success)
                return Directory.GetFiles(dir, part.Groups[1].Value + "*.rar").Count(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"\.part\d+\.rar$", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (numbered.Success)
                return Directory.GetFiles(dir, numbered.Groups[1].Value + "*").Count(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"\.\d{3}$"));
            if (name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
                return 1 + Directory.GetFiles(dir, Path.GetFileNameWithoutExtension(name) + ".r*").Count(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"\.r\d\d$", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return 1;
    }

    private static bool StartsWithZip(string file)
    {
        using var f = File.OpenRead(file);
        return f.ReadByte() == 'P' && f.ReadByte() == 'K';
    }

    /// <summary>The folder that holds OrganDefinitions and OrganInstallationPackages, from the XML's folder.</summary>
    private static string? HauptwerkRoot(string xmlFolder)
    {
        var dir = new DirectoryInfo(xmlFolder);
        for (int i = 0; i < 3 && dir != null; i++, dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, Packages))) return dir.FullName;
        return null;
    }

    private static bool IsHauptwerk(string path) => HwSuffix(path) != null;

    private static bool IsOrgan(string path) => IsHauptwerk(path) || path.EndsWith(".organ", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Hauptwerk library the organ file sits in on disk (the folder with OrganInstallationPackages), or null.</summary>
    private static string? LibraryRootOf(string organPath)
    {
        try
        {
            for (var dir = Path.GetDirectoryName(Path.GetFullPath(organPath)); dir != null; dir = Path.GetDirectoryName(dir))
                if (Directory.Exists(Path.Combine(dir, "OrganInstallationPackages"))) return dir;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { }
        return null;
    }

    /// <summary>The Hauptwerk libraries in their usual place on every ready disk (X:\Hauptwerk\HauptwerkSampleSetsAndComponents).</summary>
    private static IEnumerable<string> KnownLibraries()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            string root;
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                root = drive.RootDirectory.FullName;
            }
            catch (IOException) { continue; }
            foreach (string dir in new[] { @"Hauptwerk\HauptwerkSampleSetsAndComponents", "HauptwerkSampleSetsAndComponents" })
            {
                string library = Path.Combine(root, dir);
                if (Directory.Exists(Path.Combine(library, "OrganInstallationPackages"))) yield return library;
            }
        }
    }

    private static string StemOf(string path)
    {
        string name = OrganPath.FileName(path);
        return HwSuffix(name) is { } suffix ? name[..^suffix.Length] : Path.GetFileNameWithoutExtension(name);
    }

    internal static string SafeName(string name)
    {
        foreach (char c in Ripieno.Core.Io.FileNames.Invalid) name = name.Replace(c, '_');
        return name.Trim().TrimEnd('.');
    }

    /// <summary>
    /// Archives inside the archives (a Hauptwerk set in a .rar holding its .CompressedArchive files): each is written to a
    /// temporary folder, opened, and deleted at the end. Only those: never a sample.
    /// </summary>
    private static async Task ExpandNestedAsync(List<ImportSource> sources, string temp, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        for (int round = 0; round < 3; round++)
        {
            var added = new List<ImportSource>();
            foreach (var source in sources.ToList())
            {
                if (source is FolderSource) continue;
                var nested = source.Entries.Where(e => IsArchiveName(e.Path)).ToList();
                if (nested.Count == 0) continue;
                string dir = Path.Combine(temp, (sources.IndexOf(source) + round * 100).ToString());
                progress?.Report(new(L.F("Apro gli archivi dentro «{0}»…", source.ShownName), 0, L.F("{0} archivi", nested.Count)));
                var written = WriteInner(source, nested, dir, source.ShownName, cancel);
                foreach (string file in written.Where(f => !ImportSource.IsLaterVolume(f) && File.Exists(f)))
                {
                    var opened = ImportSource.Open(file, Listing(progress, file));
                    if (opened != null) added.Add(opened);
                }
                // The archive now stands for its inner archives' files no more: only their content counts
                sources.Remove(source);
                added.Add(new ArchiveRemainder(source, nested));
            }
            if (added.Count == 0) return;
            sources.AddRange(added);
            await Task.Yield();
        }
    }

    /// <summary>One archive inside another (with all its volumes): taken out, imported, deleted, before the next one.</summary>
    private sealed record NestedUnit(ImportSource Outer, List<ImportEntry> Entries, string Name);

    /// <summary>
    /// Finds the archives inside the archives of <paramref name="sources"/>, grouped so that the volumes of one archive stay
    /// together; each outer source is replaced by the rest of its files. Nothing is written to disk here.
    /// </summary>
    private static List<NestedUnit> TakeNested(List<ImportSource> sources)
    {
        var units = new List<NestedUnit>();
        foreach (var source in sources.ToList())
        {
            if (source is FolderSource) continue;
            var nested = source.Entries.Where(e => IsArchiveName(e.Path)).ToList();
            if (nested.Count == 0) continue;
            foreach (var group in nested.GroupBy(e => VolumeStem(e.Path.Replace('/', '\\')), StringComparer.OrdinalIgnoreCase))
                units.Add(new NestedUnit(source, group.ToList(), OrganPath.FileName(group.Key)));
            sources.Remove(source);
            sources.Add(new ArchiveRemainder(source, nested));
        }
        return units;
    }

    /// <summary>The name of a (volume of a) split archive without the volume part: name.part2.rar, name.r00, name.7z.002 -> name.</summary>
    private static string VolumeStem(string path) =>
        Regex.Replace(path, @"(\.part\d+)?\.(rar|r\d\d|z\d\d|\d{3})$", "", RegexOptions.IgnoreCase);

    /// <summary>
    /// The sample set is not all in: archives beside the ones the user chose, with the same name but another number
    /// (Organ_1.rar, Organ_2.rar), are tried one after the other until nothing is missing.
    /// </summary>
    private async Task<ImportResult> FindMissingAsync(ImportResult result, WholeOrganPack.Builder builder, string stage,
        IReadOnlyList<string> files, string temp, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        foreach (string sibling in Siblings(files))
        {
            progress?.Report(new(L.F("Cerco i file che mancano in «{0}»…", Path.GetFileName(sibling)), 0, ""));
            result = await TryArchiveAsync(sibling, null, result, builder, stage, temp, progress, cancel);
            if (result.Outcome != ImportOutcome.Incomplete) break;
        }
        return result;
    }

    /// <summary>Archives in the folders of the chosen ones, whose name differs only by a number: the other parts of the set.</summary>
    private static List<string> Siblings(IReadOnlyList<string> files)
    {
        var have = files.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stems = files.Where(IsArchiveName).Select(SetStem).Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stems.Count == 0) return [];
        var found = new List<string>();
        foreach (string dir in files.Select(f => Path.GetDirectoryName(Path.GetFullPath(f))!).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (string f in Directory.EnumerateFiles(dir))
                if (!have.Contains(f) && IsArchiveName(f) && !ImportSource.IsLaterVolume(f) && stems.Contains(SetStem(f))) found.Add(f);
        // Numbers in order: Organ_2 before Organ_10
        return found.OrderBy(f => Regex.Replace(Path.GetFileName(f), @"\d+", m => m.Value.PadLeft(8, '0')), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The files chosen together, one group per organ (27 Dec 2026: several organs imported in one go): the volumes and the
    /// numbered parts of one set, in one folder, stay together (the rule of <see cref="Siblings"/>); any other file is an
    /// organ of its own. A set in archives of unrelated names cannot be told from the names: the user joins those.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> SetsOf(IReadOnlyList<string> files) =>
        files.Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(f => IsArchiveName(f) && SetStem(f) is { Length: > 0 } stem ? Path.GetDirectoryName(Path.GetFullPath(f)) + "|" + stem : f, StringComparer.OrdinalIgnoreCase)
            .Select(IReadOnlyList<string> (g) => g.ToList()).ToList();

    /// <summary>«Nordheim_Part2.rar» -> «nordheim»: the set an archive belongs to, whatever its part number.</summary>
    private static string SetStem(string path)
    {
        string name = Path.GetFileName(path);
        string stem = VolumeStem(name);
        stem = Path.GetFileNameWithoutExtension(stem) is { Length: > 0 } s && ArchiveExtensions.Contains(Path.GetExtension(stem)) ? s : stem;
        return Regex.Replace(stem.ToLowerInvariant(), @"[\s._-]*(part|pt|vol|volume|cd|disc|disk|parte)?[\s._-]*\d+$", "");
    }

    private static bool IsArchiveName(string path)
    {
        string name = path.Replace('/', '\\');
        return ArchiveExtensions.Contains(Path.GetExtension(name)) || Regex.IsMatch(name, @"\.(part\d+\.rar|r\d\d|\d{3})$", RegexOptions.IgnoreCase);
    }

    /// <summary>An archive whose inner archives were opened apart: its other files are still offered.</summary>
    private sealed class ArchiveRemainder : ImportSource
    {
        private readonly ImportSource _inner;
        private readonly List<ImportEntry> _entries;

        [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
        public ArchiveRemainder(ImportSource inner, IReadOnlyCollection<ImportEntry> taken)
        {
            FilePath = inner.FilePath;
            _inner = inner;
            var set = taken.Select(t => t.Index).ToHashSet();
            _entries = inner.Entries.Where(e => !set.Contains(e.Index)).ToList();
        }

        public override IReadOnlyList<ImportEntry> Entries => _entries;

        public override IReadOnlyList<string> Extract(IReadOnlyCollection<ImportEntry> wanted, Action<ImportEntry, byte[]?> got,
            Func<ImportEntry, Stream?>? toFile, CancellationToken cancel) => _inner.Extract(wanted, got, toFile, cancel);

        public override void Dispose() => _inner.Dispose();
    }

    // ------------------------------------------------------------------ keys

    /// <summary>
    /// The key a file of a source gets in the package (its path below the organ's folder), or null for a file that is not
    /// the organ's. A GrandOrgue organ: below the folder of its .organ. A Hauptwerk organ: from OrganDefinitions or
    /// OrganInstallationPackages on, whatever folders the archive puts before; a 6-digit package folder alone gets
    /// OrganInstallationPackages in front.
    /// </summary>
    private static string? KeyOf(string path, bool hauptwerk, string goPrefix, string stage)
    {
        string p = path.Replace('/', '\\').TrimStart('\\');
        string? mapped;
        if (!hauptwerk)
        {
            mapped = goPrefix.Length == 0 ? p : p.StartsWith(goPrefix, StringComparison.OrdinalIgnoreCase) ? p[goPrefix.Length..] : null;
        }
        else
        {
            var parts = p.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            int at = Array.FindLastIndex(parts, s => s.Equals(Packages, StringComparison.OrdinalIgnoreCase) || s.Equals(Definitions, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) mapped = string.Join('\\', parts[at..]);
            else
            {
                int id = Array.FindIndex(parts, s => s.Length == 6 && s.All(char.IsAsciiDigit));
                mapped = id >= 0 ? Packages + "\\" + string.Join('\\', parts[id..]) : null;
            }
        }
        if (string.IsNullOrEmpty(mapped)) return null;
        // «mapped» is spelled with «\»; the key is a path of this system below the organ's folder
        string full = Path.GetFullPath(Path.Combine(stage, OrganPath.Local(mapped)));
        string key = WholeOrganPack.KeyFor(stage, full);
        return key.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(key) ? null : key;
    }

    // ------------------------------------------------------------------ filling

    private async Task<ImportResult> FillAsync(WholeOrganPack.Builder builder, string stage, Candidate? organ, List<ImportSource> sources,
        List<NestedUnit> nested, string temp, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        // 1. The organ's own file (.organ or Hauptwerk XML): from the archive, or from the package when an import is resumed
        bool hauptwerk;
        string organKey, goPrefix = "";
        if (organ != null)
        {
            hauptwerk = organ.Hauptwerk;
            if (!hauptwerk)
            {
                string p = organ.Entry.Path.Replace('/', '\\').TrimStart('\\');
                int slash = p.LastIndexOf('\\');
                goPrefix = slash >= 0 ? p[..(slash + 1)] : "";
            }
            organKey = KeyOf(organ.Entry.Path, hauptwerk, goPrefix, stage)
                ?? (hauptwerk ? Path.Combine(Definitions, OrganPath.FileName(organ.Entry.Path)) : OrganPath.FileName(organ.Entry.Path));
            progress?.Report(new(L.F("Leggo {0}…", Path.GetFileName(organKey)), 0, ""));
            var bytes = organ.Source.ReadOne(organ.Entry, cancel) ?? throw new InvalidDataException(L.F("Non riesco a leggere {0}", organ.Entry.Path));
            bytes = Gunzipped(bytes);
            if (builder.HasAttachment(organKey)) builder.RemoveAttachment(organKey);
            builder.AddAttachment(organKey, bytes, organ.Entry.Ticks);
            if (builder.HasAttachment(PrefixKey)) builder.RemoveAttachment(PrefixKey);
            if (goPrefix.Length > 0) builder.AddAttachment(PrefixKey, System.Text.Encoding.UTF8.GetBytes(goPrefix), 0);
            builder.Commit();
        }
        else
        {
            var keys = builder.AttachmentKeys;
            string? xml = keys.FirstOrDefault(IsHauptwerk);
            hauptwerk = xml != null;
            organKey = xml ?? keys.FirstOrDefault(k => k.EndsWith(".organ", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException(L.T("L'importazione da completare non ha più il suo organo: ricominciala dal file dell'organo."));
            goPrefix = builder.HasAttachment(PrefixKey) ? System.Text.Encoding.UTF8.GetString(builder.ReadAttachment(PrefixKey)) : "";
        }
        string organPath = Path.Combine(stage, organKey);
        // The working folder is in memory (11 Nov 2026, user: nothing beside the package): the organ file comes from the
        // package, what the import writes stays in StageFiles until it goes into the package
        var stageFiles = new StageFiles(builder);
        using var stageMount = OrganFiles.Mount(stage, stageFiles);
        stageFiles.AddFolderOf(organKey);
        // An organ read here has its samples in the package: the loader must not look for them in folders
        stageFiles.Put(Path.Combine(Path.GetDirectoryName(organKey) ?? "", WholeOrganPack.MarkerName), System.Text.Encoding.UTF8.GetBytes("importazione"));
        if (hauptwerk && _hw == null) throw new InvalidOperationException(L.T("La conversione da Hauptwerk non è disponibile."));

        // 2. What the organ needs: its samples (required) and its images
        progress?.Report(new(L.T("Cerco i file dell'organo…"), 0, ""));
        IReadOnlyList<string> required;
        var images = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (hauptwerk) required = _hw!.SampleFiles(organPath);
        else
        {
            required = OrganLoader.AllSampleFiles(organPath).Select(f => WholeOrganPack.KeyFor(stage, f)).ToList();
            foreach (string f in WholeOrganPack.ImageFiles(organPath)) images.Add(WholeOrganPack.KeyFor(stage, f));
            // The numbers of the stops played live are taken like the pictures (LiveStops; none for any other organ)
            foreach (string f in LiveStops.CopyFiles(organPath)) images.Add(WholeOrganPack.KeyFor(stage, f));
        }
        var requiredSet = new HashSet<string>(required, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in sources.OfType<FolderSource>())
        {
            var packageFolders = hauptwerk
                ? required.Select(r => string.Join(Path.DirectorySeparatorChar, OrganPath.Parts(r).Take(2))).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
            folder.Want(required.Concat(images), packageFolders, ImageSet);
        }

        // 3. Every file the package lacks, archive after archive, each file in memory only for the time of coding it
        // First, the packages of the library that already hold some of these samples (same key, same size) are used as they are
        // (a Hauptwerk key carries the id of its package, so the size is enough; the paths of a GrandOrgue organ can repeat from
        // one organ to another, so there the date of the file must be the same too)
        var wantedKeys = new HashSet<string>(requiredSet, StringComparer.OrdinalIgnoreCase);
        wantedKeys.UnionWith(images);
        TailIndex? tails = null;
        var keysBySource = new Dictionary<ImportSource, SourceKeys>();
        string? KeyIn(ImportSource source, string path, bool exactOnly = false)
        {
            string prefix = ReferenceEquals(source, organ?.Source) ? goPrefix : PrefixFor(source, goPrefix);
            if (exactOnly) return KeyOf(path, hauptwerk, prefix, stage);
            if (!keysBySource.TryGetValue(source, out var keys))
                keysBySource[source] = keys = new SourceKeys(source, hauptwerk, prefix, stage, wantedKeys, tails ??= new TailIndex(wantedKeys));
            return keys.Key(path);
        }
        var wanted = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
            foreach (var e in source.Entries)
                if (KeyIn(source, e.Path) is { } k && requiredSet.Contains(k))
                    wanted[k] = new FileStamp(e.Size, e.Ticks);
        string ownOrganFile = hauptwerk ? StemOf(organKey) + ".organ" : organKey;
        AttachHolders(builder, wanted, ownOrganFile, exactTime: !hauptwerk);
        // a composite imported on its own: the sets it borrows from may already be organs of the library
        AttachLibraryHolders(builder, required, wanted, ownOrganFile);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<(ImportEntry Entry, string Key, bool Sample)> PlanOf(ImportSource source)
        {
            var list = new List<(ImportEntry, string, bool)>();
            // files where the organ expects them first, then those found under other folders
            foreach (bool exact in new[] { true, false })
                foreach (var e in source.Entries)
                {
                    string? key = KeyIn(source, e.Path, exact);
                    if (key == null) continue;
                    bool sample = requiredSet.Contains(key);
                    // a sample already in the package or in one it reads is not taken again (same size: the same file)
                    if (sample ? builder.HasSample(key, e.Size, hauptwerk ? -1 : e.Ticks) : builder.Has(key)) continue;
                    bool image = images.Contains(key) || hauptwerk && WholeOrganPack.IsImage(key) && key.StartsWith(Packages, StringComparison.OrdinalIgnoreCase);
                    if ((sample || image) && taken.Add(key)) list.Add((e, key, sample));
                }
            return list;
        }
        var plan = new List<(ImportSource Source, List<(ImportEntry Entry, string Key, bool Sample)> Files)>();
        foreach (var source in sources)
        {
            var list = PlanOf(source);
            if (list.Count > 0) plan.Add((source, list));
        }
        long total = Math.Max(1, plan.Sum(p => p.Files.Sum(f => f.Entry.Size)));
        long done = 0;
        int count = 0, all = plan.Sum(p => p.Files.Count);
        var problems = new List<string>();
        // Room for the package, before hours of work (11 Nov 2026: Noordbroek, 21 GB of samples, filled C: at 15 GB)
        long toRead = plan.Sum(p => p.Files.Where(f => !(f.Sample ? builder.HasSample(f.Key) : builder.HasAttachment(f.Key))).Sum(f => f.Entry.Size));
        if (FreeBytes(builder.FilePath) is { } free && free < toRead * PackageShare)
            throw new DiskFullException(DiskFullMessage(builder.FilePath, toRead), new IOException("spazio libero " + free));
        foreach (var (source, list) in plan) await ImportListAsync(source, list, null);

        // Each archive inside an archive: out of its outer archive, into the package, then deleted, before the next one
        foreach (var unit in nested)
        {
            cancel.ThrowIfCancellationRequested();
            string dir = Path.Combine(temp, "n" + Guid.NewGuid().ToString("N")[..8]);
            var opened = new List<ImportSource>();
            try
            {
                progress?.Report(new(L.F("Apro «{0}»…", unit.Name), total > 0 ? Math.Min(1, done / (double)total) : 0, L.F("dentro «{0}»", unit.Outer.ShownName)));
                var written = WriteInner(unit.Outer, unit.Entries, dir, unit.Name, cancel);
                foreach (string file in written.Where(f => !ImportSource.IsLaterVolume(f) && File.Exists(f)))
                    if (ImportSource.Open(file, Listing(progress, file)) is { } inner) opened.Add(inner);
                await ExpandNestedAsync(opened, dir, progress, cancel);
                foreach (var inner in opened)
                {
                    var list = PlanOf(inner);
                    if (list.Count == 0) continue;
                    total += list.Sum(f => f.Entry.Size);
                    all += list.Count;
                    await ImportListAsync(inner, list, unit.Name);
                }
            }
            finally
            {
                foreach (var s in opened) s.Dispose();
                TryDelete(dir);
            }
        }

        async Task ImportListAsync(ImportSource source, List<(ImportEntry Entry, string Key, bool Sample)> list, string? within)
        {
            string from = within ?? source.ShownName;
            // a synthesized organ makes its pipes here: say so, and which stop is being made (user, 19 Nov 2026)
            string? making = null;
            var byIndex = list.ToDictionary(f => f.Entry.Index);
            using var queue = new BlockingCollection<(string Key, FileStamp Stamp, byte[] Bytes, bool Sample)>(Environment.ProcessorCount * 2);
            // A writer that fails (11 Nov 2026: the disk filled up) stops the extraction too: before, 7-Zip waited for ever on
            // the full queue and the import stood still at 9975 of 14019 files with nothing moving
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            Exception? failure = null;
            var workers = Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount - 1)).Select(_ => Task.Run(() =>
            {
                try
                {
                    foreach (var job in queue.GetConsumingEnumerable(stop.Token))
                    {
                        if (job.Sample) builder.AddSample(job.Key, job.Stamp, job.Bytes);
                        else builder.AddAttachment(job.Key, job.Bytes, job.Stamp.Ticks);
                        long d = Interlocked.Add(ref done, job.Bytes.LongLength);
                        int c = Interlocked.Increment(ref count);
                        if (c % 25 == 0 || c == all)
                            progress?.Report(source.Synthesized
                                ? new(L.T("Genero i campioni sintetici…"), d / (double)total, (Volatile.Read(ref making) is { } stopName ? stopName + " · " : "") + L.F("{0} di {1} campioni · {2:0} di {3:0} MB", c, all, d / 1048576.0, total / 1048576.0))
                                : new(L.F("Importo da «{0}»…", from), d / (double)total, L.F("{0} di {1} file · {2:0} di {3:0} MB", c, all, d / 1048576.0, total / 1048576.0)));
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    Interlocked.CompareExchange(ref failure, ex, null);
                    stop.Cancel();
                }
            })).ToArray();
            try
            {
                problems.AddRange(source.Extract(list.Select(f => f.Entry).ToList(), (e, bytes) =>
                {
                    if (source.Synthesized) Volatile.Write(ref making, source.Making(e));
                    if (bytes == null || !byIndex.TryGetValue(e.Index, out var f)) return;
                    queue.Add((f.Key, new FileStamp(e.Size, e.Ticks), bytes, f.Sample), stop.Token);
                }, null, stop.Token));
            }
            catch (OperationCanceledException) when (failure != null) { }
            finally
            {
                queue.CompleteAdding();
                await Task.WhenAll(workers);
                // What is in stays in, also when the user stops: the import goes on from here next time
                try { builder.Commit(); }
                catch (IOException) when (failure != null) { }
            }
            if (failure != null)
            {
                EngineLog.Report("importazione: scrittura del pacchetto", failure);
                if (IsDiskFull(failure)) throw new DiskFullException(DiskFullMessage(builder.FilePath, total - Interlocked.Read(ref done)), failure);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }
        foreach (string p in problems) EngineLog.Report("file non importato", new InvalidDataException(p));

        // 4. Complete? An encrypted Hauptwerk set is told apart from a missing archive
        int unreadable = required.Count(builder.IsUnreadable);
        if (hauptwerk && unreadable > Math.Max(10, required.Count / 2))
        {
            builder.Dispose();
            TryDelete(builder.FilePath);
            return Failed(L.T("Organo protetto da Hauptwerk: i suoi campioni sono cifrati e solo Hauptwerk può leggerli, Ripieno non lo può importare."));
        }
        // The noises of Hauptwerk's own organ: nobody can add them, so they are silent and the organ plays
        if (hauptwerk)
            foreach (string noise in required.Where(r => IsHauptwerkOwnNoise(r) && !builder.HasSample(r)).ToList())
            {
                byte[] silence = SilentWav();
                builder.AddSample(noise, new FileStamp(silence.Length, 0), silence);
                EngineLog.Report("rumore del programma Hauptwerk, lasciato muto", new FileNotFoundException(noise));
            }
        var missing = required.Where(r => !builder.HasSample(r)).ToList();
        _lastMissing = missing;
        if (missing.Count > 0)
            return Incomplete(builder.FilePath, missing, required.Count, hauptwerk ? _hw!.PackageNames(organPath) : new Dictionary<int, string>());

        // Samples that cannot be read: the organ is not «pronto» (7 Dec 2026, user): said, with how many, and the user may
        // throw the cache away to make it again from good files
        string unreadableNote = "";
        if (unreadable > 0)
        {
            unreadableNote = L.F("{0} campioni su {1} non si leggono: quelle canne restano mute. Di solito sono file rovinati nell'archivio (uno scaricamento incompleto), "
                + "in un formato che Ripieno non conosce, oppure cifrati da Hauptwerk.", unreadable, required.Count);
            if (Answer(new ImportQuestion(L.T("Campioni che non si leggono"), unreadableNote + " " + L.T("Cancello la cache, così la rifai da file buoni?"),
                    [L.T("Cancella la cache"), L.T("Tienila così")]) { CanGoUnasked = true }) == 0)
            {
                builder.Dispose();
                TryDelete(builder.FilePath);
                return Failed(L.T("Cache cancellata. ") + unreadableNote + " " + L.T("Scarica di nuovo il set, o prendi i file originali, e ripeti «Carica nuovo organo»."));
            }
        }

        // The package this import takes the place of (kept in the half-made one, read before the clean-up below drops it)
        string? replaces = builder.HasAttachment(ReplaceKey) ? System.Text.Encoding.UTF8.GetString(builder.ReadAttachment(ReplaceKey)) : null;

        // 5. A Hauptwerk organ becomes a .organ here, reading the samples from the package
        string organFile = organKey;
        if (hauptwerk)
        {
            organFile = StemOf(organKey) + ".organ";
            string output = Path.Combine(stage, organFile);
            // The converter checks that the folders of the samples exist: they do, in memory
            foreach (string r in required) stageFiles.AddFolderOf(r);
            progress?.Report(new(L.T("Converto l'organo Hauptwerk…"), 1, L.T("dai campioni già nella cache")));
            string? failed;
            failed = await _hw!.ConvertAsync(organPath, output, new Progress<string>(s => progress?.Report(new(L.T("Converto l'organo Hauptwerk…"), 1, s))), cancel);
            if (failed != null) return new(ImportOutcome.Failed, builder.FilePath, L.T("Conversione non riuscita: ") + failed, []);
            if (builder.HasAttachment(organFile)) builder.RemoveAttachment(organFile); // the .organ of the package this one replaces
            builder.AddAttachment(organFile, stageFiles.Written(organFile) ?? throw new InvalidDataException(L.T("La conversione non ha scritto l'organo.")), DateTime.UtcNow.Ticks);
            // Only the images the .organ names stay; the XML is no longer needed
            var used = WholeOrganPack.ImageFiles(output).Select(f => WholeOrganPack.KeyFor(stage, f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Pictures the conversion itself made beside the .organ (the «off» of a lever position)
            foreach (string key in used)
                if (stageFiles.Written(key) is { } made)
                {
                    if (builder.HasAttachment(key)) builder.RemoveAttachment(key);
                    builder.AddAttachment(key, made, DateTime.UtcNow.Ticks);
                }
            // A patch can draw pages the old package never kept the pictures of: they come from the archive of the organ
            var noPicture = used.Where(k => !builder.HasAttachment(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            // (only when the files given have no pictures at all: a picture the big archive itself lacks is not asked for)
            if (replaces != null && noPicture.Count > 0 && !sources.Any(s => s.Entries.Any(e => WholeOrganPack.IsImage(e.Path))))
            {
                builder.Commit();
                var lines = noPicture.GroupBy(k => Path.GetDirectoryName(k) ?? "", StringComparer.OrdinalIgnoreCase)
                    .Select(g => L.F("{0} immagini in {1}", g.Count(), g.Key)).Take(8).ToList();
                return new(ImportOutcome.Incomplete, builder.FilePath,
                    L.F("Mancano {0} immagini dell'organo (le pagine con i registri): aggiungi anche l'archivio grande da cui l'hai importato, i campioni già dentro non vengono riletti.", noPicture.Count), lines);
            }
            // 15 Nov 2026, Large Dutch Composit organ: a composite draws its keys with pictures of another set of the library
            // (OrganInstallationPackages\000660\images\keys), not in the files given: taken from the library on disk
            // 15 Nov 2026, SP Modern imported from outside the library: the Hauptwerk standard knobs (package 000001) were lost;
            // the libraries in their usual place on the disks are looked at too
            var libraries = sources.Select(s => LibraryRootOf(s.FilePath)).OfType<string>().Concat(KnownLibraries())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string key in used.Where(k => !builder.HasAttachment(k)).ToList())
                foreach (string library in libraries)
                {
                    string onDisk = Path.Combine(library, key);
                    if (!File.Exists(onDisk)) continue;
                    try { builder.AddAttachment(key, File.ReadAllBytes(onDisk), File.GetLastWriteTimeUtc(onDisk).Ticks); break; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { EngineLog.Report("immagine dalla libreria " + onDisk, ex); }
                }
            foreach (string key in builder.AttachmentKeys)
                if (!key.Equals(organFile, StringComparison.OrdinalIgnoreCase) && !used.Contains(key)) builder.RemoveAttachment(key);
            organPath = output;
        }

        if (builder.HasAttachment(PrefixKey)) builder.RemoveAttachment(PrefixKey);
        if (builder.HasAttachment(ReplaceKey)) builder.RemoveAttachment(ReplaceKey);
        // 6. The package is the organ: named, indexed, moved beside the other packages
        string name = new Ripieno.Core.Parsing.Go.OdfReader().Read(organPath).ChurchName;
        builder.OrganName = name;
        builder.OrganFile = organFile;
        builder.Commit();
        builder.Dispose();
        // The organ imported again takes the place of its package; in the folder the user chose, so moved there if that is another
        string? old = replaces != null && File.Exists(replaces) ? replaces : _replace == false || Target != null ? null : PackageOf(organFile, name);
        // (a cache found only now, by the name the organ gives itself, or one opened meanwhile: asked here, with no way back)
        if (old != null) SettleExisting(old, name, patch: replaces != null, mayCancel: false);
        if (_replace == false) old = null;
        // (a cache other organs take their samples from stays where they look for it: moved to another folder, they
        // no longer loaded, 7 Dec 2026; the bin refuses to delete it for the same reason, OrganRemoval.Plan)
        bool read = old != null && AllFolders.Where(Directory.Exists).Any(f => WholeOrganPack.LightPackagesOf(f, old).Count > 0);
        // (only the file, which is the name the program shows: inside, the organ keeps the name its maker gave it)
        string shown = _version.Length > 0 && !name.Contains(_version, StringComparison.OrdinalIgnoreCase) ? name + VersionMark + _version : name;
        string finalPath = Target ?? (old != null && (read || SameFolder(old, Folder)) ? old
            : _replace == false ? FreePath(Folder, shown) : PackagePathFor(Folder, shown, organFile));
        Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
        File.Move(builder.FilePath, finalPath, overwrite: true);
        if (old != null && !string.Equals(Path.GetFullPath(old), Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase))
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { EngineLog.Report("pacchetto di prima non cancellato " + old, ex); }
        progress?.Report(new(L.T("Fatto"), 1, ""));
        return new(ImportOutcome.Done, finalPath, unreadableNote.Length > 0
            ? L.F("«{0}» è importato, ma non tutto: ", name) + unreadableNote
            : DoneMessage([name]), []) { Whole = unreadableNote.Length == 0 };
    }

    /// <summary>What is said when an organ, or every organ of one set, is imported whole.</summary>
    public static string DoneMessage(IReadOnlyList<string> names) => names.Count == 1
        ? L.F("«{0}» è pronto: Ripieno ne ha fatto la sua copia di lavoro. Conserva i file originali del set.", names[0])
        : L.F("{0} organi importati ({1}): i suoni sono salvati una volta sola e li usano tutti. "
            + "Conserva i file originali del set.", names.Count, string.Join(", ", names.Select(n => "«" + n + "»")));

    private static readonly HashSet<string> ImageSet = new(StringComparer.OrdinalIgnoreCase) { ".bmp", ".png", ".jpg", ".jpeg", ".gif", ".tif", ".tiff" };

    /// <summary>The GrandOrgue prefix in a source other than the organ's: kept when its files sit under the same folder.</summary>
    private static string PrefixFor(ImportSource source, string goPrefix) =>
        goPrefix.Length > 0 && source.Entries.Any(e => e.Path.Replace('/', '\\').TrimStart('\\').StartsWith(goPrefix, StringComparison.OrdinalIgnoreCase)) ? goPrefix : "";

    /// <summary>
    /// A noise (tremulant lever, stop, key, blower) of St. Anne's Moseley, package 000002, or the same one among Hauptwerk's
    /// «Standard Components», package 000001: both come with the Hauptwerk program. Organs
    /// made with its «custom organ» module borrow it, but no archive of theirs has it and Hauptwerk keeps it encrypted (27 Dec
    /// 2026: Prudhoe Methodist and St. Stephen's could never be completed for one lever noise); 29 Dec: with 000002 alone 11 of the
    /// 103 definitions at hand still could not, Veendam, Piteå, Big Bureå.... Only the noises: a pipe of
    /// that organ that is missing is still asked for.
    /// </summary>
    internal static bool IsHauptwerkOwnNoise(string key)
    {
        string[] parts = key.Split('\\', '/');
        return parts.Length > 3 && parts[0].Equals(Packages, StringComparison.OrdinalIgnoreCase) && parts[1] is "000001" or "000002"
            && parts[^2].EndsWith("Noise", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A tenth of a second of silence, 16 bit mono 48 kHz.</summary>
    private static byte[] SilentWav()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            const int rate = 48000, bytes = rate / 10 * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
        }
        return ms.ToArray();
    }

    private static ImportResult Incomplete(string partial, List<string> missing, int required, IReadOnlyDictionary<int, string> names)
    {
        var lines = MissingLines(missing, names);
        // a few loose files are named one by one, which says more than «3 file»
        if (lines.Count == 1 && missing.Count <= 6) lines = [.. missing];
        string sets = lines.Count > 1 ? L.F(" (l'organo usa i campioni di {0} sample set: servono gli archivi di tutti)", lines.Count) : "";
        return new(ImportOutcome.Incomplete, partial, missing.Count == 1
            ? L.F("Manca 1 campione su {0}: l'organo non si può suonare finché non aggiungi l'archivio che lo contiene.", required)
            : L.F("Mancano {0} campioni su {1}{2}: l'organo non si può suonare finché non aggiungi gli archivi che li contengono.", missing.Count, required, sets), lines);
    }

    private static byte[] Gunzipped(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes[0] != 0x1F || bytes[1] != 0x8B) return bytes;
        using var gz = new GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        return ms.ToArray();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
