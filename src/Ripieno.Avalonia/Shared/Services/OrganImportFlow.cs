using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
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

    public static string PickTitle => L.T("Carica nuovo organo: scegli uno o più organi, con tutti i loro archivi");

    /// <summary>The notice before the file window (28 Dec 2026, user), until its tick is on (<see cref="PlayerSettings.NoUnpackingNoticeOff"/>).</summary>
    public static string NoUnpackingTitle => L.T("Non serve scompattare l'organo");

    public static string NoUnpackingText =>
        L.T("Scegli direttamente i file .rar, .zip o .7z come li hai scaricati: Ripieno legge l'organo dall'archivio e ne crea la cache da solo. Finita la cache, l'organo è pronto da suonare.")
        + "\n\n" + L.T("Se l'organo è in più archivi, sceglili tutti insieme.")
        + "\n\n" + L.T("Se lo hai già scompattato va bene lo stesso: scegli il suo file .organ o quello di Hauptwerk.");

    public static string MoreTitle => L.T("Gli archivi che mancano");

    public static string OriginalsNote => L.T(
        "La cache Ripieno è una copia di lavoro per questo computer, fatta dal tuo sample set. "
        + "Conserva i file originali dell'organo: sono la tua copia del set e servono per rifare la cache.");

    /// <summary>The files an import takes, as patterns (*.organ...).</summary>
    public static readonly string[] Patterns =
        ["*.organ", "*.ripienoSintesi", "*.orgue", "*.Organ_Hauptwerk_xml", "*.Organ.Hauptwerk.xml", "*.zip", "*.rar", "*.7z", "*.001", "*.CompressedArchive",
            "*" + OrganComposition.Extension];

    public static string FilesLabel => L.T("Organi e archivi");

    public static string AllFilesLabel => L.T("Tutti i file");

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

    // ------------------------------------------------------------------ several organs in one go (27 Dec 2026)

    /// <summary>Whether <paramref name="chosen"/> (groups of the list) can become one organ: two or more, no composition among them.</summary>
    public static bool CanJoin(IReadOnlyCollection<IReadOnlyList<string>> chosen) => chosen.Count > 1 && !chosen.Any(g => OrganComposition.Is(g[0]));

    /// <summary>The list with <paramref name="chosen"/> made one organ, in the place of the first of them.</summary>
    public static List<IReadOnlyList<string>> Join(IReadOnlyList<IReadOnlyList<string>> all, IReadOnlyCollection<IReadOnlyList<string>> chosen)
    {
        var parts = all.Where(chosen.Contains).ToList();
        return all.Where(g => g == parts[0] || !chosen.Contains(g)).Select(g => g == parts[0] ? parts.SelectMany(p => p).ToList() : g).ToList();
    }

    /// <summary>The list with every file of <paramref name="chosen"/> an organ of its own (volumes of one archive stay with their first).</summary>
    public static List<IReadOnlyList<string>> Split(IReadOnlyList<IReadOnlyList<string>> all, IReadOnlyCollection<IReadOnlyList<string>> chosen) =>
        all.SelectMany(g => chosen.Contains(g) && CanSplit(g) ? g.Where(f => !ImportSource.IsLaterVolume(f)).Select(IReadOnlyList<string> (f) => [f]) : [g]).ToList();

    public static bool CanSplit(IReadOnlyList<string> group) => group.Count(f => !ImportSource.IsLaterVolume(f)) > 1;

    /// <summary>The order of work: the compositions last, when the organs they take stops from are in.</summary>
    public static List<IReadOnlyList<string>> InOrder(IReadOnlyList<IReadOnlyList<string>> all) => all.OrderBy(g => OrganComposition.Is(g[0])).ToList();

    public static string ListTitle(int count) => count == 1 ? L.T("1 organo da importare") : L.F("{0} organi da importare", count);

    public static string ListHint => L.T("Se più file sono parti dello stesso organo, toccali e poi «Unisci in un solo organo».");

    public static string JoinText => L.T("Unisci in un solo organo");

    public static string SplitText => L.T("Separa");

    public static string StartText(int count) => count == 1 ? L.T("Importa") : L.F("Importa {0} organi", count);

    /// <summary>One row of the list: the organ and, when they say more, its files.</summary>
    public static string RowText(IReadOnlyList<string> group) =>
        (OrganComposition.Is(group[0]) ? L.F("{0}  (composizione)", NameOf(group)) : NameOf(group)) + "\n" + string.Join(", ", group.Select(Path.GetFileName));

    /// <summary>The name on the import's page while organ <paramref name="number"/> of <paramref name="count"/> goes in.</summary>
    public static string BatchName(int number, int count, string name) => L.F("{0} di {1}: {2}", number, count, name);

    public static string BatchDoneTitle => L.T("Importazione finita");

    /// <summary>What is said at the end: the organs that are in, then the others, each with its reason.</summary>
    public static string BatchSummary(IReadOnlyList<string> done, IReadOnlyList<(string Name, string Why)> others, int notStarted)
    {
        var lines = new List<string>();
        if (done.Count > 0) lines.Add(L.T("Pronti nella libreria:") + "\n• " + string.Join("\n• ", done));
        if (others.Count > 0) lines.Add(L.T("Da guardare:") + "\n• " + string.Join("\n• ", others.Select(o => o.Name + ": " + o.Why)));
        if (notStarted > 0) lines.Add(L.F("Non cominciati, perché hai annullato: {0}.", notStarted));
        return string.Join("\n\n", lines);
    }

    public static string CompositionMissing(IReadOnlyList<string> organs) =>
        L.T("La composizione è nella libreria, ma suona solo quando importi anche questi organi:") + " " + string.Join(", ", organs);

    /// <summary>
    /// The importer with the user's folders: finished caches go to the packages folder, which is made an organ folder so
    /// they show on the home page (11 Nov 2026). The two questions are asked by the program on screen.
    /// </summary>
    /// <param name="choose">Several organs in the files: which one (index), null = cancelled. Called from a worker thread.</param>
    /// <param name="chooseFolder">«Dove metto la cache?»: the folder, null = cancelled. Called from a worker thread.</param>
    /// <param name="ask">The import's other questions: the index of the answer. Called from a worker thread.</param>
    /// <param name="beforeWork">Awaited between the questions and the work (<see cref="OrganImporter.BeforeWork"/>).</param>
    public static OrganImporter Importer(PlayerSettings settings, Func<IReadOnlyList<string>, int?> choose, Func<FolderQuestion, string?> chooseFolder,
        Func<ImportQuestion, int>? ask = null, Func<Task>? beforeWork = null)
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
            BeforeWork = beforeWork,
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

    /// <summary>
    /// What the answer to the import's question on the tuning (<see cref="OrganImporter.StartsAsRecorded"/>) does once the
    /// import has ended. «Come registrato» sets it as the temperament the organs just made start with; the other
    /// answer, also given by Esc, changes NOTHING: the organ is as every import left it, and one imported again keeps
    /// what it had. An import left half-made keeps its answer in <paramref name="waiting"/> (by the cache's name, while
    /// the program is open) for when its other archives complete it: that import asks nothing.
    /// </summary>
    public static void ApplyTuning(PlayerSettings settings, IDictionary<string, bool> waiting, ImportResult result, bool? answer, string? loadedOrganPath)
    {
        if (result.Package is not { } first) return;
        var names = result.Organs is { Count: > 0 } several ? several : [Path.GetFileNameWithoutExtension(first)];
        if (result.Outcome == ImportOutcome.Incomplete)
        {
            if (answer is { } given) waiting[names[0]] = given;
            return;
        }
        if (result.Outcome != ImportOutcome.Done) return;
        bool recorded = answer ?? names.Any(n => waiting.TryGetValue(n, out bool kept) && kept);
        foreach (string name in names) waiting.Remove(name);
        if (!recorded) return;
        // A set that gave several organs: their caches are beside the first, named as the result names them
        var packages = result.Organs is { Count: > 0 }
            ? names.Select(n => Path.Combine(Path.GetDirectoryName(first) ?? "", n + Path.GetExtension(first))).ToList() : [first];
        bool changed = false;
        foreach (string package in packages)
        {
            try
            {
                // Where the package unpacks to is the name its settings go by; asked without unpacking (that writes the
                // console's pictures, and this is the window's thread)
                if (WholeOrganPack.UnpackedOrganOf(package, OrganSession.WorkFolder) is not { } organ) continue;
                // The organ that plays now is not retuned under the hands (a copy made of it shares its settings)
                if (loadedOrganPath != null && string.Equals(Path.GetFullPath(organ), Path.GetFullPath(loadedOrganPath), StringComparison.OrdinalIgnoreCase)) continue;
                var audio = settings.AudioFor(organ);
                // A temperament the user chose for this organ before (imported again) stays
                if (Ripieno.Player.Engine.Sound.Temperaments.ByName(audio.Temperament) != Ripieno.Player.Engine.Sound.Temperaments.Original) continue;
                audio.Temperament = Ripieno.Player.Engine.Sound.Temperaments.AsRecordedName;
                changed = true;
            }
            // The organ is in and plays: only its starting temperament stays the usual one
            catch (Exception ex) { AudioLoadLog.AppendError("accordatura di partenza", ex); }
        }
        if (changed) settings.Save();
    }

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

    public static string OtherDisk => L.T("Scegli un altro disco…");

    public static string OtherDiskTitle => L.T("Dove continuo l'importazione?");

    public static string MovingTitle => L.T("Sposto quello che è già importato");

    /// <summary>
    /// The disk filled up during an import and the user takes another one (28 Dec 2026, clean Ubuntu on a small partition: the
    /// message sent them to the settings and they got lost): the half-made caches of <paramref name="full"/> go to
    /// <paramref name="other"/>, which becomes an organ folder, so the same import goes on there with what is already in.
    /// Null when done, else why not.
    /// </summary>
    public static string? MoveHalfMade(PlayerSettings settings, string full, string other, Func<string, long?>? freeBytes = null)
    {
        try
        {
            if (string.Equals(Path.GetFullPath(full).TrimEnd('\\', '/'), Path.GetFullPath(other).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                return L.T("È la stessa cartella di prima: scegline una su un altro disco.");
            Directory.CreateDirectory(other);
            var halves = Directory.Exists(full)
                ? Directory.EnumerateFiles(full).Where(f => f.EndsWith(OrganImporter.PartialExtension, StringComparison.OrdinalIgnoreCase)).ToList() : [];
            long need = halves.Sum(f => new FileInfo(f).Length);
            if ((freeBytes ?? Ripieno.Core.Io.Disk.FreeBytes)(other) is { } room && room < need + (64L << 20))
                return L.F("Anche lì non c'è posto: servono almeno {0}, ce ne sono {1}.", SizeText.Of(need), SizeText.Of(room));
            foreach (string half in halves) File.Move(half, Path.Combine(other, Path.GetFileName(half)), overwrite: true);
            PackageFolderChoice.KeepOther(settings, other);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AudioLoadLog.AppendError("cache a metà non spostata", ex);
            return L.F("Non riesco a spostare lì quello che è già importato: {0}", ex.Message);
        }
    }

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

    /// <summary>
    /// The sounds the loading settings of <paramref name="path"/> offer: those of a cache, and of a composition (30 Dec 2026,
    /// user: «con il fourier possiamo portare la composizione nel telefono»). Null for a plain .organ.
    /// </summary>
    public static OrganVariants? SoundsOf(string path) => OrganRemoval.IsCache(path) || OrganComposition.Is(path) ? OrganVariants.Of(path) : null;

    /// <summary>The name of a sound on its button; a composition has no recordings of its own (user: «il wav originale non c'è perché presi dagli altri organi»).</summary>
    public static string SoundLabel(CacheKind kind, bool composition) => composition && kind == CacheKind.Samples ? L.T("Campioni dei suoi organi") : SoundLabel(kind);

    public static string SoundAgain => L.T("da rifare…");

    /// <summary>Whether the Fourier of a composition was made before its last change.</summary>
    public static bool FourierIsOld(OrganVariants sounds)
    {
        if (!OrganComposition.Is(sounds.Base) || sounds.Faithful == null) return false;
        try { return OrganComposition.Read(sounds.Base) is { FourierMark: { } mark } c && mark != c.SoundMark(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) { return false; }
    }

    /// <summary>The line under the buttons for a composition: what it plays, what «Crea…» makes, and the file for the phone once there is one.</summary>
    public static string SoundAboutComposition(OrganVariants sounds, bool old) => sounds.Faithful is not { } fourier
        ? L.T("La composizione suona con i campioni degli organi da cui prende i registri. «Crea…» ne fa anche la Fourier: un file solo, più leggero, che si può copiare in un telefono o tablet Android con Ripieno. Per un telefono tieni pochi registri: gli organi già pronti ne hanno 12.")
        : old ? L.T("La Fourier è di prima dell'ultima modifica alla composizione: toccala per rifarla.")
        : L.F("Per il telefono o il tablet copia questo file nella cartella «Organi» di Ripieno per Android:\n{0}", fourier);

    /// <summary>
    /// A composition saved again under another name: its Fourier takes the new one too (the phone shows the name of the file). Not
    /// onto a name already taken: it keeps the old one, and is still its own.
    /// </summary>
    public static void FourierFollows(PlayerSettings settings, string composition)
    {
        try
        {
            if (OrganVariants.Of(composition).Faithful is not { } before) return;
            string now = FourierCache.PathFor(composition, CacheKind.FourierFaithful);
            if (string.Equals(Path.GetFileName(before), Path.GetFileName(now), StringComparison.OrdinalIgnoreCase)
                || FourierCache.NameTaken(composition, settings.LibraryFolders.Append(settings.CacheRoot)) != null) return;
            now = Path.Combine(Path.GetDirectoryName(before)!, Path.GetFileName(now));   // renamed where it is
            File.Move(before, now);
            var c = OrganComposition.Read(composition);
            c.FourierFile = now;
            c.Write(composition);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AudioLoadLog.AppendError("Fourier della composizione non rinominata " + composition, ex);
        }
    }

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

    /// <summary>What is asked before «Crea…»; a composition is told the file it makes, and that one already there is replaced.</summary>
    public static string SoundQuestion(string source) => !OrganComposition.Is(source) ? SoundMakeQuestion
        : L.F("Ripieno misura ogni canna dei registri scelti e ne fa la Fourier, suonata dal vivo dalle armoniche. La composizione resta com'è: scegli tu quale suono caricare.\nCi vogliono alcuni minuti.\n\nIl file: {0}",
              FourierCache.PathFor(source, CacheKind.FourierFaithful))
          + (File.Exists(FourierCache.PathFor(source, CacheKind.FourierFaithful)) ? "\n\n" + L.T("C'è già: viene rifatto nuovo.") : "");

    /// <summary>A composition with the name of an organ (or the reverse): said before anything is made.</summary>
    public static string NameTakenText(string cache) =>
        L.F("Un organo e una composizione hanno lo stesso nome, e una Fourier prenderebbe il posto dell'altra:\n{0}\nCambia nome alla composizione con «Modifica composizione…» e riprova.", cache);

    /// <summary>
    /// The Fourier caches <paramref name="kinds"/> made from the cache of samples <paramref name="samples"/> (FourierCache:
    /// one measure of the pipes for all of them), each beside it and named after it («Nome (Fourier fedele)» on the disk).
    /// A Fourier cache that fails or is stopped leaves the samples one, which always stays.
    /// The result's package is a variant of the organ (the load picks the one chosen).
    /// </summary>
    public static Task<ImportResult> FourierAsync(PlayerSettings settings, string samples, IReadOnlyCollection<CacheKind> kinds,
        IProgress<ImportProgress>? progress, CancellationToken cancel) => Task.Run(async () =>
    {
        string work = Path.Combine(Ripieno.Core.Io.UserFolders.LocalData, AppInfo.FolderName,
            "Fourier", Guid.NewGuid().ToString("N")[..8]);
        var done = new List<string>();
        string? target = null;
        try
        {
            var made = FourierCache.Make(samples, kinds, work, progress, cancel);
            AudioLoadLog.AppendNote("cache Fourier " + Path.GetFileName(samples), FourierCache.LastMeasure);
            ImportResult? last = null;
            foreach (var one in made)
            {
                // Beside the samples and named after them, so the two are one organ (OrganVariants)
                target = Path.GetFullPath(FourierCache.PathFor(samples, one.Kind));
                var importer = new OrganImporter(settings.CacheRoot, new HauptwerkImport())
                {
                    Destination = Path.GetDirectoryName(target), Target = target, Libraries = settings.LibraryFolders.ToList(),
                };
                var result = await importer.ImportAsync([one.Organ], null, progress, cancel).ConfigureAwait(false);
                if (result.Outcome != ImportOutcome.Done || result.Package == null)
                    return Failed(samples, result.Message, done);
                done.Add(KindLabel(one.Kind));
                last = result with
                {
                    Message = (last == null ? result.Message : last.Message) + "\n\n" + KindLabel(one.Kind) + ": "
                              + L.F("{0} canne suonate dal vivo dalle armoniche, {1} con i loro campioni.", one.Live, one.Kept),
                };
            }
            if (last?.Package is { } fourier)
            {
                if (OrganComposition.Is(samples)) FourierCache.Claim(samples, fourier); else FourierCache.Release(fourier);
            }
            return last ?? new ImportResult(ImportOutcome.Done, samples, "", []);
        }
        catch (OperationCanceledException)
        {
            return Failed(samples, L.T("Cache Fourier interrotta."), done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            AudioLoadLog.AppendError("cache Fourier", ex);
            return Failed(samples, L.T("La cache Fourier non è riuscita: ") + ex.Message, done);
        }
        finally
        {
            // Stopped or failed: nothing half made is left in the organs' folder
            if (target != null) LibraryPrefs.TryDelete(OrganImporter.PartialOf(target));
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }, cancel);

    /// <summary>A Fourier cache not made: the samples one stays, the ones already made too, and how to make it later.</summary>
    private static ImportResult Failed(string source, string why, IReadOnlyList<string> done) =>
        new(ImportOutcome.Failed, null, why + "\n\n" + (OrganComposition.Is(source) ? L.T("La composizione resta com'è.") : L.T("La cache con i campioni resta."))
            + (done.Count == 0 ? "" : " " + L.F("Già fatte: {0}.", string.Join(", ", done))) + " " + MakeLaterHint, []);
    }
