using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Services;

/// <summary>
/// «Carica nuovo organo» without the drawing (7 Nov 2026, «Importa organo»; shared by the WPF and the Avalonia program):
/// which files are offered, whether a file loads at once or goes into its cache first, the importer set up with the
/// user's folders, and every word said at the end. The two programs show the pages and the questions their own way.
/// </summary>
public static class OrganImportFlow
{
    public static string ButtonText => L.T("Carica nuovo organo…");

    public static string ButtonTip => L.T("Il tuo sample set: un .organ (anche compresso), un pacchetto GrandOrgue .orgue, un organo Hauptwerk o i suoi archivi .rar / .7z / .zip. Ripieno ne crea la sua cache su questo computer; i file originali restano tuoi, conservali");

    public static string PickTitle => L.T("Carica nuovo organo: scegli il file dell'organo o tutti i suoi archivi");

    public static string MoreTitle => L.T("Gli archivi che mancano");

    public static string OriginalsNote => L.T(
        "La cache Ripieno è una copia di lavoro per questo computer, fatta dal tuo sample set. "
        + "Conserva i file originali dell'organo: sono la tua copia del set e servono per rifare la cache.");

    /// <summary>The files an import takes, as patterns (*.organ...).</summary>
    public static readonly string[] Patterns =
        ["*.organ", "*.ripienoSintesi", "*.orgue", "*.Organ_Hauptwerk_xml", "*.Organ.Hauptwerk.xml", "*.zip", "*.rar", "*.7z", "*.001", "*.CompressedArchive"];

    public static string FilesLabel => L.T("Organi e archivi");

    public static string AllFilesLabel => L.T("Tutti i file");

    /// <summary>The filter of the Windows file box: «Organi e archivi|*.organ;…|Tutti i file|*.*».</summary>
    public static string WindowsFilter => FilesLabel + "|" + string.Join(";", Patterns) + "|" + AllFilesLabel + "|*.*";

    /// <summary>The folder the file box opens on: the one of the last import, if it is still there.</summary>
    public static string? StartFolder(PlayerSettings settings) =>
        settings.ImportOrganFolder is { Length: > 0 } where && Directory.Exists(where) ? where : null;

    /// <summary>Remembers where the files were taken from, for the next time.</summary>
    public static void KeepFolder(PlayerSettings settings, IReadOnlyList<string> files)
    {
        settings.ImportOrganFolder = Path.GetDirectoryName(files[0]);
        settings.Save();
    }

    /// <summary>
    /// A plain .organ beside its samples: the same as before, it plays at once and its cache is made after the load
    /// (no import). A zipped or gzipped .organ goes through the import.
    /// </summary>
    public static bool LoadsDirectly(IReadOnlyList<string> files) => files.Count == 1 && IsPlainOrgan(files[0]);

    public static bool IsPlainOrgan(string file)
    {
        if (!file.EndsWith(".organ", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var f = File.OpenRead(file);
            int a = f.ReadByte(), b = f.ReadByte();
            return !(a == 'P' && b == 'K') && !(a == 0x1F && b == 0x8B);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>The name shown while importing: the first file that is not a later volume of an archive.</summary>
    public static string NameOf(IReadOnlyList<string> files) =>
        Path.GetFileNameWithoutExtension(files.FirstOrDefault(f => !ImportSource.IsLaterVolume(f)) ?? files[0]);

    /// <summary>
    /// The importer with the user's folders: finished caches go to the packages folder, which is made an organ folder so
    /// they show on the home page (11 Nov 2026). The two questions are asked by the program on screen.
    /// </summary>
    /// <param name="choose">Several organs in the files: which one (index), null = cancelled. Called from a worker thread.</param>
    /// <param name="chooseFolder">«Dove metto la cache?»: the folder, null = cancelled. Called from a worker thread.</param>
    /// <param name="ask">The import's other questions: the index of the answer. Called from a worker thread.</param>
    public static OrganImporter Importer(PlayerSettings settings, Func<IReadOnlyList<string>, int?> choose, Func<FolderQuestion, string?> chooseFolder,
        Func<ImportQuestion, int>? ask = null)
    {
        // The packages folder the settings name (the session's CacheFolder is set from it, but an import may come first)
        string organs = settings.CacheRoot;
        Ripieno.Player.Views.GeneralSettings.AddOrganFolder(settings, organs);
        return new OrganImporter(organs, new HauptwerkImport())
        {
            Destination = organs,
            Libraries = settings.LibraryFolders.ToList(),
            Choose = choose,
            // Asked once the organ is known (12 Nov 2026): never for an import that goes on, where the half-made package is
            ChooseFolder = chooseFolder,
            // What the import never decides alone (7 Dec 2026): a cache already there, a half-made one, unreadable samples
            Ask = ask,
        };
    }

    public static string WhichOrganTitle => L.T("Quale organo?");

    public static string WhichOrganQuestion => L.T("Nei file scelti ci sono più organi: quale importo?");

    /// <summary>The organs' labels and «Annulla»; the answer is kept only when it is one of the organs.</summary>
    public static string[] WhichOrganAnswers(IReadOnlyList<string> labels) => [.. labels, L.T("Annulla")];

    public static int? Chosen(int answer, IReadOnlyList<string> labels) => answer >= 0 && answer < labels.Count ? answer : null;

    public static string ImportTitle => L.T("Importazione");

    public static string Opening => L.T("Apro i file scelti…");

    /// <summary>Written to the log at the end of every import.</summary>
    public static void Log(IReadOnlyList<string> files, ImportResult result) =>
        AudioLoadLog.AppendNote("importazione " + string.Join(", ", files.Select(Path.GetFileName)), result.Outcome + ": " + result.Message);

    /// <summary>An organ taken off the list earlier and imported again under the same name must show up again.</summary>
    public static void ShowAgain(LibraryPrefs prefs, string package)
    {
        if (!prefs.IsHidden(package)) return;
        prefs.Unhide(package);
        prefs.Save();
    }

    public static string DoneTitle => L.T("Organo importato");

    public static string IncompleteTitle => L.T("Organo incompleto");

    /// <summary>What an incomplete organ misses and how to go on.</summary>
    public static string IncompleteMessage(ImportResult result) =>
        result.Message + (result.Missing.Count == 0 ? "" : L.T("\n\nMancano:\n• ") + string.Join("\n• ", result.Missing))
        + L.T("\n\nQuello che è già stato letto resta nella cache: aggiungi gli archivi che mancano, adesso o più tardi con «Carica nuovo organo».");

    public static string AddArchives => L.T("Aggiungi archivi…");

    public static string Later => L.T("Più tardi");

    /// <summary>The title of a failed or stopped import.</summary>
    public static string FailedTitle(ImportResult result) =>
        result.Outcome == ImportOutcome.Incomplete ? L.T("Importazione interrotta") : L.T("Importazione non riuscita");

    // ------------------------------------------------------------------ Fourier cache (23 Nov 2026)
    // The import makes only the cache of samples (2 Dec 2026, user); ONE Fourier variant, called just «Fourier», is made
    // from it in the loading settings. «Fourier ridotto» is no longer made nor offered: its label stays for old caches
    // the bin lists.

    public static string KindLabel(CacheKind kind) => kind switch
    {
        CacheKind.Samples => L.T("Suono originale (campioni)"),
        CacheKind.FourierFaithful => L.T("Fourier"),
        _ => L.T("Fourier ridotto"),
    };

    public static string KindTip(CacheKind kind) => kind switch
    {
        CacheKind.Samples => L.T("I campioni come sono: il suono originale del set"),
        _ => L.T("Ogni canna rifatta dalle sue armoniche e suonata dal vivo: cache molto più piccola, quasi uguale all'originale. Rumori ed effetti restano con i loro campioni"),
    };

    /// <summary>How to make the Fourier variant later: said whenever it could not be made.</summary>
    public static string MakeLaterHint => L.T("Puoi rifarla da «Impostazioni di caricamento…» › «Qualità del suono».");

    // «Qualità del suono» in the loading settings of the organ (23 Nov 2026)

    public static string SoundTitle => L.T("Qualità del suono");

    public static string SoundLabel(CacheKind kind) => kind == CacheKind.Samples ? L.T("WAV originale") : KindLabel(kind);

    public static string SoundMake => L.T("Crea…");

    /// <summary>The line under the three buttons: what the variant the load opens is, and what «Crea…» would do.</summary>
    public static string SoundAbout(CacheKind chosen) => (chosen switch
    {
        CacheKind.Samples => L.T("Si carica il suono originale: le registrazioni delle canne così come sono. È la cache più grande."),
        _ => L.T("Si carica la Fourier: ogni canna non è più una registrazione ma la ricetta delle sue armoniche, e Ripieno la suona dal vivo. Pesa una frazione dei campioni e suona quasi uguale."),
    }) + " " + L.T("«Crea…» fa la Fourier partendo dai campioni, che restano.");

    public static string SoundMissingSamplesWhy => L.T("Manca la cache con i campioni: la Fourier si fa solo da lì. Importa di nuovo l'organo.");

    public static string SoundMakeTitle => L.T("Creare la «Fourier»?");

    public static string SoundMakeQuestion => L.T(
        "Ripieno misura ogni canna di questo organo e ne fa la cache suonata dal vivo dalle armoniche, accanto a quella con i campioni, che resta. "
        + "Una Fourier già fatta viene rifatta nuova.\n"
        + "Ci vogliono alcuni minuti; per un organo grande anche mezz'ora o più.");

    /// <summary>
    /// The Fourier caches <paramref name="kinds"/> made from the cache of samples <paramref name="samples"/> (FourierCache:
    /// one measure of the pipes for all of them), each beside it and named after it («Nome (Fourier fedele)» on the disk).
    /// A Fourier cache that fails or is stopped leaves the samples one, which always stays.
    /// The result's package is a variant of the organ (the load picks the one chosen).
    /// </summary>
    public static Task<ImportResult> FourierAsync(PlayerSettings settings, string samples, IReadOnlyCollection<CacheKind> kinds,
        IProgress<ImportProgress>? progress, CancellationToken cancel) => Task.Run(async () =>
    {
        string work = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.FolderName,
            "Fourier", Guid.NewGuid().ToString("N")[..8]);
        var done = new List<string>();
        try
        {
            var made = FourierCache.Make(samples, kinds, work, progress, cancel);
            AudioLoadLog.AppendNote("cache Fourier " + Path.GetFileName(samples), FourierCache.LastMeasure);
            var importer = new OrganImporter(settings.CacheRoot, new HauptwerkImport())
            {
                Destination = Path.GetDirectoryName(Path.GetFullPath(samples)),
                Libraries = settings.LibraryFolders.ToList(),
            };
            ImportResult? last = null;
            foreach (var one in made)
            {
                var result = await importer.ImportAsync([one.Organ], null, progress, cancel).ConfigureAwait(false);
                if (result.Outcome != ImportOutcome.Done || result.Package == null)
                    return Failed(result.Message, done);
                string package = NameBeside(result.Package, samples, one.Kind);
                done.Add(KindLabel(one.Kind));
                last = result with
                {
                    Package = package,
                    Message = (last == null ? result.Message : last.Message) + "\n\n" + KindLabel(one.Kind) + ": "
                              + L.F("{0} canne suonate dal vivo dalle armoniche, {1} con i loro campioni.", one.Live, one.Kept),
                };
            }
            return last ?? new ImportResult(ImportOutcome.Done, samples, "", []);
        }
        catch (OperationCanceledException)
        {
            return Failed(L.T("Cache Fourier interrotta."), done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            AudioLoadLog.AppendError("cache Fourier", ex);
            return Failed(L.T("La cache Fourier non è riuscita: ") + ex.Message, done);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }, cancel);

    /// <summary>A Fourier cache not made: the samples one stays, the ones already made too, and how to make it later.</summary>
    private static ImportResult Failed(string why, IReadOnlyList<string> done) =>
        new(ImportOutcome.Failed, null, why + "\n\n" + L.T("La cache con i campioni resta.")
            + (done.Count == 0 ? "" : " " + L.F("Già fatte: {0}.", string.Join(", ", done))) + " " + MakeLaterHint, []);

    /// <summary>
    /// The Fourier cache named after the samples one plus its suffix, so the two are one organ (<see cref="OrganVariants"/>):
    /// the importer names a cache after the church, which may differ from the samples cache's file name.
    /// </summary>
    private static string NameBeside(string package, string samples, CacheKind kind)
    {
        string wanted = OrganVariants.PathOf(samples, kind);
        if (string.Equals(Path.GetFullPath(package), Path.GetFullPath(wanted), StringComparison.OrdinalIgnoreCase)) return package;
        try
        {
            File.Move(package, wanted, overwrite: true);
            return wanted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The old variant could not be replaced (in use): the new one is dropped, not left under another name
            AudioLoadLog.AppendError("cache Fourier non rinominata " + package, ex);
            try { File.Delete(package); }
            catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
            throw new IOException(L.F("«{0}» non si può sostituire: chiudi l'organo se è aperto e riprova.", Path.GetFileName(wanted)), ex);
        }
    }
}
