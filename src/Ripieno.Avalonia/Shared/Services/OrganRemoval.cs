using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Services;

/// <summary>
/// The bin under the organ on the home page, without the drawing (shared by the WPF and the Avalonia program).
/// 29 Oct 2026, user: a bin at the bottom left, never at once. 9 Nov 2026, user: a cache on disk is always on the home
/// page, so the bin on a cache deletes it from the disk; a .organ is only taken off the list.
/// </summary>
public static class OrganRemoval
{
    /// <summary>A box with one or more answers: what the program on screen asks.</summary>
    public sealed record Question(string Title, string Text, string[] Answers);

    public static bool IsCache(string path) => path.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The organ being played is not removed: said with a single «Ho capito». Null = it is not the loaded one.</summary>
    public static Question? LoadedNotice(string? loadedPath, string path, string name) =>
        string.Equals(loadedPath, path, StringComparison.OrdinalIgnoreCase)
            ? new(L.F("«{0}» è l'organo caricato", name), L.T("Caricane un altro prima di toglierlo dall'elenco."), [L.T("Ho capito")])
            : null;

    /// <summary>A .organ: off the list (0), off the list with its settings (1), or cancel.</summary>
    public static Question ListQuestion(string name) => new(L.F("Togliere «{0}» dall'elenco?", name),
        L.T("I file dell'organo non vengono cancellati: si può riaggiungere quando vuoi. Le sue impostazioni salvate (memorie, collegamenti MIDI, suono, aspetto, schermi) restano, a meno che tu non scelga di cancellarle."),
        [L.T("Togli dall'elenco"), L.T("Togli e cancella le sue impostazioni"), L.T("Annulla")]);

    /// <summary>
    /// What deleting a cache from the disk takes away: the cache and the sounds no other organ reads. <see cref="Refusal"/>
    /// set = it cannot go (not a cache, or other organs read their sounds from it), told with a single «Va bene».
    /// </summary>
    public sealed record DeletePlan(string Package, IReadOnlyList<string> LastSounds, Question? Refusal, Question? Confirm);

    public static DeletePlan Plan(string path, string name, IEnumerable<string>? organFolders = null)
    {
        // A composition (28 Nov 2026): only its small file goes, the caches it reads stay with their own organs
        if (Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path))
            return new(Path.GetFullPath(path), [], null, new(L.F("Cancellare la composizione «{0}»?", name),
                L.T("Si cancella solo la composizione: gli organi da cui prende i registri e le loro cache restano come sono."), [L.T("Sì, cancella"), L.T("No")]));
        string? package = IsCache(path) ? Path.GetFullPath(path) : null;
        if (package == null || !File.Exists(package))
            return new(path, [], Tell(L.T("Questo organo non è una cache di Ripieno"), L.T("Ripieno non cancella file che non siano sue cache: cancellalo tu da Esplora risorse.")), null);
        // The package may sit in any library folder: its light packages and sounds are looked for beside it
        // (an organ imported into another organ folder can read its sounds from this one: every folder is searched, as the
        // importer does when it attaches them)
        var roots = (organFolders ?? []).Append(Path.GetDirectoryName(package)!).Where(f => !string.IsNullOrEmpty(f))
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        IReadOnlyList<string> UsersOf(string sounds) => roots.SelectMany(r => WholeOrganPack.LightPackagesOf(r, sounds)).ToList();
        // Another organ of the same set reads its samples from this package: it cannot go before them
        var users = UsersOf(package);
        if (users.Count > 0)
            return new(package, [], Tell(L.F("«{0}» ha i suoni di altri organi", name),
                L.T("Questi organi leggono i loro suoni da questa cache: cancellala dopo averli cancellati.\n\n")
                + string.Join("\n", users.Select(u => "· " + Path.GetFileNameWithoutExtension(u)))), null);
        // Organs of one set share a package of sounds (.suoni): deleting one organ leaves it, deleting the last one takes it away
        // (a package of sounds goes with the last organ that uses it; the other packages it reads from are organs and stay)
        var used = WholeOrganPack.SamplesPackagesOf(package);
        var lastSounds = used.Where(s => s.EndsWith(WholeOrganPack.SoundsExtension, StringComparison.OrdinalIgnoreCase) && File.Exists(s)
                && UsersOf(s).All(p => string.Equals(Path.GetFullPath(p), package, StringComparison.OrdinalIgnoreCase))).ToList();
        bool keepsSounds = used.Count > lastSounds.Count;
        double gb = (new FileInfo(package).Length + lastSounds.Sum(s => new FileInfo(s).Length)) / 1073741824.0;
        string what = used.Count == 0
            ? L.F("Il file dell'organo ({0:0.0} GB) viene cancellato per sempre", gb)
            : lastSounds.Count > 0 && !keepsSounds
                ? L.F("È l'ultimo organo che usa questi suoni: vengono cancellati per sempre anche loro ({0:0.0} GB)", gb)
                : lastSounds.Count > 0
                    ? L.F("Viene cancellato questo organo e i suoni che usava solo lui ({0:0.0} GB); gli altri suoni restano, li usano altri organi", gb)
                    : L.F("Viene cancellato solo questo organo ({0:0.00} GB): i suoni restano, li usano altri organi", gb);
        // The compositions that play its stops stay silent without it: said before (30 Dec 2026)
        var players = OrganVariants.CompositionsUsing(package);
        string warning = players.Count == 0 ? "" : "\n\n" + L.T("Queste composizioni prendono i registri da qui e con i loro campioni non suoneranno più:") + "\n" + string.Join("\n", players.Select(p => "· " + p));
        return new(package, lastSounds, null, new(L.F("Cancellare «{0}» dal disco?", name),
            L.F("{0}: per riaverlo dovrai importarlo di nuovo dal suo archivio originale.", what) + warning, [L.T("Sì, cancella"), L.T("No")]));
    }

    private static Question Tell(string title, string text) => new(title, text, [L.T("Va bene")]);

    /// <summary>
    /// The whole bin, the same in both programs: the loaded organ refused, a .organ off the list (with or without its
    /// settings), a cache deleted from the disk after its own question. <paramref name="ask"/> shows a question and gives the
    /// answer's index (-1 = Esc). True = the organ is gone from the home page.
    /// </summary>
    public static async Task<bool> RunAsync(string path, string name, IEnumerable<string?> loaded, Func<Question, Task<int>> ask,
        LibraryPrefs prefs, PlayerSettings settings)
    {
        // The caches of one organ (samples, Fourier fedele, Fourier ridotto) are one card: the bin takes them all (23 Nov 2026)
        var paths = Variants(path);
        var loadedPaths = loaded.ToList();
        if (paths.SelectMany(p => loadedPaths.Select(l => LoadedNotice(l, p, name))).FirstOrDefault(q => q != null) is { } busy)
        {
            await ask(busy);
            return false;
        }
        // 9 Nov 2026, user: a cache on disk is always on the home page; the bin on a cache deletes it from the disk
        bool composition = Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path), cache = IsCache(path) || composition;
        int answer = cache ? 2 : await ask(ListQuestion(name));
        if (!cache && answer is not (0 or 1)) return false;
        if (cache)
        {
            // Samples and Fourier on the disk: the Fourier one may go alone (17 Dec 2026, user: «quando la cestini ti fa
            // scegliere se togliere solo il fourier o tutto»). The organ stays on the home page, with its settings.
            var fourier = paths.Where(p => OrganVariants.KindOf(p) != CacheKind.Samples).ToList();
            bool choice = fourier.Count > 0 && fourier.Count < paths.Count, onlyFourier = false;
            if (choice)
            {
                int which = await ask(composition ? FourierOrComposition(name) : FourierOrAll(name, SizeGb(fourier), SizeGb(paths)));
                if (which is not (0 or 1)) return false;
                onlyFourier = which == 0;
            }
            var plans = (onlyFourier ? fourier : paths).Select(p => Plan(p, name, settings.LibraryFolders.Append(settings.CacheRoot))).ToList();
            if (plans.FirstOrDefault(p => p.Refusal != null)?.Refusal is { } no) { await ask(no); return false; }
            if (!choice && await ask(plans.Count == 1 ? plans[0].Confirm! : GroupConfirm(plans, name)) != 0) return false;
            // A composition binned leaves nothing (30 Dec 2026, user: «se è cestinata la devi cestinare»): what was set on it, and on its
            // Fourier, is under their opened .organ, and one made again with the same name would find it. An organ's caches keep it for
            // when it is imported again
            var opened = composition && !onlyFourier ? plans.SelectMany(p => OpenedFolders(p.Package)).SelectMany(f => Directory.GetFiles(f, "*.organ")).ToList() : [];
            // The Fourier first: held open by another program, it stops the bin with the organ still whole
            foreach (var plan in plans.OrderBy(p => OrganVariants.KindOf(p.Package) == CacheKind.Samples))
                if (Delete(plan) is { } failed) { await ask(failed); return false; }
            foreach (string organ in opened)
            {
                LibraryPrefs.ForgetOrganSettings(settings, organ);
                LibraryPrefs.TryDelete(OrganSession.VoicingFileFor(organ));
            }
            if (onlyFourier)
            {
                // The next load opens the samples
                if (settings.LoadFor(path) is { Sound: not null and not CacheKind.Samples } load) load.Sound = CacheKind.Samples;
                settings.Save();
                return false;
            }
        }
        foreach (string p in paths) Forget(prefs, settings, p, settingsToo: answer >= 1);
        return true;
    }

    /// <summary>Every cache of the organ on the disk (just <paramref name="path"/> for a .organ or a single cache).</summary>
    public static IReadOnlyList<string> Variants(string path) =>
        Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path) ? [path, .. OrganVariants.Of(path).Existing.Where(p => p != path)]   // (whether its samples can play or not)
        : OrganImportFlow.SoundsOf(path)?.Existing is { Count: > 0 } all ? all : [path];

    private static double SizeGb(IEnumerable<string> files) => files.Where(File.Exists).Sum(f => new FileInfo(f).Length) / 1073741824.0;

    /// <summary>The bin on an organ with both its samples and its Fourier cache: only the Fourier one (0), everything (1), or cancel.</summary>
    public static Question FourierOrAll(string name, double fourierGb, double allGb) => new(L.F("Che cosa cancello di «{0}»?", name),
        L.F("Solo la Fourier ({0:0.0} GB): l'organo resta con il suo suono originale (WAV) e la Fourier si può rifare quando vuoi.\nTutto l'organo ({1:0.0} GB): viene cancellato per sempre dal disco e per riaverlo dovrai importarlo di nuovo dal suo archivio originale.", fourierGb, allGb),
        [L.T("Solo la Fourier"), L.T("Tutto l'organo"), L.T("Annulla")]);

    /// <summary>The same for a composition with its Fourier: nothing of it was imported, and its organs stay.</summary>
    public static Question FourierOrComposition(string name) => new(L.F("Che cosa cancello di «{0}»?", name),
        L.T("Solo la Fourier: la composizione resta e la Fourier si può rifare quando vuoi.\nTutta la composizione: si cancella anche la sua Fourier; gli organi da cui prende i registri e le loro cache restano come sono."),
        [L.T("Solo la Fourier"), L.T("Tutta la composizione"), L.T("Annulla")]);

    /// <summary>One question for the whole organ when it has more than one cache.</summary>
    private static Question GroupConfirm(IReadOnlyList<DeletePlan> plans, string name)
    {
        double gb = plans.Sum(p => (File.Exists(p.Package) ? new FileInfo(p.Package).Length : 0) + p.LastSounds.Sum(s => new FileInfo(s).Length)) / 1073741824.0;
        string which = string.Join(", ", plans.Select(p => OrganImportFlow.SoundLabel(OrganVariants.KindOf(p.Package))));
        return new(L.F("Cancellare «{0}» dal disco?", name),
            L.F("Vengono cancellate per sempre tutte le sue cache ({0}; {1:0.0} GB): per riaverlo dovrai importarlo di nuovo dal suo archivio originale.", which, gb),
            [L.T("Sì, cancella"), L.T("No")]);
    }

    /// <summary>The working folders in Aperti that were opened from <paramref name="package"/> (a cache or a composition).</summary>
    private static List<string> OpenedFolders(string package)
    {
        string open = Path.Combine(OrganSession.WorkFolder, SampleCache.OpenedFolder);
        return !Directory.Exists(open) ? [] : Directory.GetDirectories(open).Where(folder => Path.Combine(folder, WholeOrganPack.MarkerName) is var marker
            && File.Exists(marker) && File.ReadAllText(marker).Split('|')[0].Trim().Equals(package, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Deletes the cache, its last sounds and its opened working folder in Aperti. Null = done, else why not.</summary>
    public static Question? Delete(DeletePlan plan)
    {
        string package = plan.Package;
        try
        {
            FileLockers.DeleteWithRetry(package, seconds: 3);
            foreach (string sounds in plan.LastSounds) FileLockers.DeleteWithRetry(sounds, seconds: 3);
            foreach (string folder in OpenedFolders(package)) Directory.Delete(folder, recursive: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var holders = FileLockers.Of(package);
            string who = holders.Count > 0 ? L.F("Lo tiene aperto: {0}", string.Join(", ", holders)) : "";
            AudioLoadLog.AppendError("organo non cancellato " + package + (who.Length > 0 ? " · " + who : ""), ex);
            return Tell(L.T("Non riesco a cancellare il file"), who.Length > 0 ? who : ex.Message);
        }
    }

    /// <summary>
    /// Off the home page: hidden (a .organ) and, with <paramref name="settingsToo"/>, its saved settings forgotten;
    /// otherwise off the recent list only, or it would come back from there, its settings kept for when it is loaded again.
    /// </summary>
    public static void Forget(LibraryPrefs prefs, PlayerSettings settings, string path, bool settingsToo)
    {
        prefs.Hide(path);
        // What the bin deletes from the disk is not «taken off the list»: its name is free again
        if (!File.Exists(path)) prefs.Unhide(path);
        prefs.Save();
        if (settingsToo) LibraryPrefs.ForgetOrganSettings(settings, path);
        else settings.RecentOrgans.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        settings.Save();
    }
}
