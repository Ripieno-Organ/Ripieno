using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// The home page's work on organs that are not loaded: «Carica nuovo organo…» (a .organ loads at once; archives, Hauptwerk
/// organs, .orgue go into their cache first), «Dove metto la cache?», «Crea tutte le cache…» and the bin. What is asked
/// and said is the WPF program's own (OrganImportFlow, PackageFolderChoice, PackageBatch, OrganRemoval, shared).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>True while an import works (the packages folder must not change under it).</summary>
    private bool _importing;

    /// <summary>«Prepara ora» on the first start: the demo organs not prepared yet, one import after the other, once the home is up.</summary>
    internal void PrepareDemosWhenOpen() => Dispatcher.UIThread.Post(async () =>
    {
        var library = _settings.LibraryFolders.Append(_settings.CacheRoot).Where(Directory.Exists).SelectMany(OrganFiles).ToList();
        foreach (var (file, _) in DemoOrgans.Pending(library))
            await ImportAsync([file], null);
    }, DispatcherPriority.Background);

    /// <summary>The answers that hold for every organ of one «Carica nuovo organo» (<see cref="ImportQuestion.SameForAll"/>), by the question's title.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _sameForAll = new();

    /// <summary>The answers on the tuning of the imports left half-made, until their other archives complete them (<see cref="OrganImportFlow.ApplyTuning"/>).</summary>
    private readonly Dictionary<string, bool> _tuningWaiting = new(StringComparer.OrdinalIgnoreCase);

    private async Task ImportOrganAsync()
    {
        if (_importing) return;
        _sameForAll.Clear();
        // Before the file window, not after a .organ is chosen: whoever gets there has already unpacked the set
        if (!_settings.NoUnpackingNoticeOff
            && !await TouchChoice.TellUntilTicked(this, OrganImportFlow.NoUnpackingTitle, OrganImportFlow.NoUnpackingText, () =>
            {
                _settings.NoUnpackingNoticeOff = true;
                _settings.Save();
            })) return;
        var files = await PickOrganFilesAsync(OrganImportFlow.PickTitle);
        if (files.Count == 0) return;
        OrganImportFlow.KeepFolder(_settings, files);
        // The import makes only the cache of samples (2 Dec 2026, user): the Fourier variants are made later from the
        // loading settings' «Qualità del suono › Crea…»
        if (OrganImportFlow.LoadsDirectly(files))
        {
            OrganImportFlow.ShowAgain(_prefs, files[0]);   // taken off the list once, chosen again by hand: back on it
            await LoadOrganAsync(files[0]);
            return;
        }
        IReadOnlyList<IReadOnlyList<string>> organs = OrganImporter.SetsOf(files);
        // Several files: the user sees how they were understood, and joins or separates them, before anything starts
        if (organs.Count > 1) organs = await ImportListBox.AskAsync(this, organs);
        if (organs.Count > 1) await ImportManyAsync(OrganImportFlow.InOrder(organs));
        else if (organs.Count == 1 && OrganComposition.Is(organs[0][0])) await TakeCompositionAsync(organs[0][0]);
        else if (organs.Count == 1) await ImportAsync(organs[0], null);
    }

    /// <summary>
    /// The organs one after the other (27 Dec 2026, user: «se uno vuole installare più organi o composizioni insieme»): the
    /// folder asked once, one that fails does not stop the others, none is loaded, one summary at the end. Every question comes
    /// first (each import opens its files, asks and waits: <see cref="OrganImporter.BeforeWork"/>), then the work goes on alone.
    /// </summary>
    internal async Task ImportManyAsync(IReadOnlyList<IReadOnlyList<string>> organs)
    {
        int real = organs.Count(o => !OrganComposition.Is(o[0]));
        string? folder = null;
        if (real > 0 && (folder = await PackageFolderChoice.AskAsync(this, _settings, L.F("{0} organi", real), null, 0)) == null) return;
        var done = new List<string>();
        var others = new List<(string, string)>();
        var cancel = NewImportCancel();
        var row = new List<WaitingImport?>();
        int at = 0;
        try
        {
            _importing = true;
            for (int i = 0; i < organs.Count && !cancel.IsCancellationRequested; i++)
            {
                if (OrganComposition.Is(organs[i][0])) { row.Add(null); continue; }
                var one = new WaitingImport(this, organs[i], folder!, cancel);
                row.Add(one);
                await OnImportPage(OrganImportFlow.BatchName(i + 1, organs.Count, OrganImportFlow.NameOf(organs[i])), one.AskAsync);
            }
            for (; at < organs.Count && !cancel.IsCancellationRequested; at++)
            {
                var files = organs[at];
                string name = OrganImportFlow.NameOf(files);
                if (row[at] is not { } import)
                {
                    var (path, why) = TakeComposition(files[0]);
                    if (why == null) done.Add(CompositionName(path!));
                    else others.Add((name, why));
                    continue;
                }
                var result = await OnImportPage(OrganImportFlow.BatchName(at + 1, organs.Count, name), import.WorkAsync);
                OrganImportFlow.Log(files, result);
                if (result.Outcome == ImportOutcome.Done)
                {
                    OrganImportFlow.ShowAgain(_prefs, result.Package!);
                    done.AddRange(result.Organs ?? [Path.GetFileNameWithoutExtension(result.Package!)]);
                    if (!result.Whole) others.Add((name, result.Message));
                }
                else others.Add((name, result.Outcome == ImportOutcome.Incomplete ? OrganImportFlow.IncompleteMessage(result) : result.Message));
            }
        }
        finally
        {
            // Those that never got their turn close their files
            _loadCancel?.Cancel();
            foreach (var import in row) if (import != null) await import.Result;
            _importing = false;
        }
        Refresh();
        ShowHome();
        await TouchChoice.Tell(this, OrganImportFlow.BatchDoneTitle, OrganImportFlow.BatchSummary(done, others, organs.Count - at));
    }

    /// <summary>One import of a row: started with its questions, then waiting for its turn to work.</summary>
    private sealed class WaitingImport
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously), _turn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Func<IProgress<ImportProgress>, Task<ImportResult>> _start;
        private Action<ImportProgress> _show = _ => { };
        private volatile bool _working;

        public WaitingImport(MainWindow window, IReadOnlyList<string> files, string folder, CancellationToken cancel) =>
            _start = progress => window.StartImportAsync(files, null, folder, progress, cancel, () => { _asked.TrySetResult(); return _turn.Task.WaitAsync(cancel); }, () => _working);

        /// <summary>The import's end, never an exception.</summary>
        public Task<ImportResult> Result { get; private set; } = Task.FromResult(new ImportResult(ImportOutcome.Incomplete, null, "", []));

        /// <summary>Opens the files and asks; ends when the import waits for its turn, or has already ended (cancelled, no organ inside).</summary>
        public async Task<bool> AskAsync(LoadingPage page)
        {
            _show = page.Show;
            Result = _start(new Progress<ImportProgress>(p => _show(p)));
            return await Task.WhenAny(_asked.Task, Result) == _asked.Task;
        }

        public Task<ImportResult> WorkAsync(LoadingPage page)
        {
            _show = page.Show;
            _working = true;
            _turn.TrySetResult();
            return Result;
        }
    }

    private CancellationToken NewImportCancel()
    {
        _loadCancel?.Cancel();
        _loadCancel = new CancellationTokenSource();
        return _loadCancel.Token;
    }

    /// <summary>The import's page on screen while <paramref name="work"/> runs.</summary>
    private async Task<T> OnImportPage<T>(string shownName, Func<LoadingPage, Task<T>> work)
    {
        var page = LoadingPage.ForImport(shownName, () => _loadCancel?.Cancel());
        _host.Child = page.View;
        page.Start();
        try { return await work(page); }
        finally { page.Stop(); }
    }

    private async Task TakeCompositionAsync(string file)
    {
        var (path, why) = TakeComposition(file);
        Refresh();
        if (why != null) await TouchChoice.Tell(this, path == null ? OrganImportFlow.FailedTitle(new ImportResult(ImportOutcome.Failed, null, why, [])) : CompositionName(path), why);
        else await LoadOrganAsync(path!);
    }

    /// <summary>A composition put in the library: where it is (null = it cannot be read) and, when it does not play yet, why.</summary>
    private (string? Path, string? Why) TakeComposition(string file)
    {
        try
        {
            string path = OrganComposition.TakeIn(file, OrganSession.WorkFolder, LibraryCaches(), out var missing);
            OrganImportFlow.ShowAgain(_prefs, path);
            _settings.TouchRecent(path, CompositionName(path));
            _settings.Save();
            return (path, missing.Count == 0 ? null : OrganImportFlow.CompositionMissing(missing));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            AudioLoadLog.AppendError("composizione non presa " + file, ex);
            return (null, ex.Message);
        }
    }

    private List<string> LibraryCaches() =>
        _settings.LibraryFolders.Append(_settings.CacheRoot).Where(Directory.Exists).SelectMany(OrganFiles).Where(IsPackage).ToList();

    /// <summary>A composition about to load whose organs came (or moved) after it: their caches are looked for by name. What is still missing is said by the load.</summary>
    private void FindSourcesOf(string composition)
    {
        try
        {
            if (OrganComposition.Read(composition).Sources.Any(s => !File.Exists(s.Cache)))
                OrganComposition.TakeIn(composition, OrganSession.WorkFolder, LibraryCaches(), out _);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            AudioLoadLog.AppendError("organi della composizione non cercati " + composition, ex);
        }
    }

    /// <summary>
    /// The system's own file window (Windows, Linux, Mac) on the organs and archives, opened where the last import took them
    /// from (see <see cref="SystemFilePicker"/>, which says what is chosen there and what in Ripieno's own window).
    /// </summary>
    private Task<IReadOnlyList<string>> PickOrganFilesAsync(string title) =>
        SystemFilePicker.Show(this, new PickRequest(title, PickMode.OpenMany, OrganImportFlow.Patterns) { Start = OrganImportFlow.StartFolder(_settings) },
            OrganImportFlow.FilesLabel, OrganImportFlow.AllFilesLabel);

    /// <summary>A folder of the import (where the organs are, where the caches go): the system's window too.</summary>
    private Task<string?> PickFolderAsync(string title, string? start) => SystemFilePicker.Folder(this, title, start);

    /// <summary>A question asked from the importer's worker thread: shown on the UI thread, the worker waits for the answer.</summary>
    private static T OnUi<T>(Func<Task<T>> ask) => Dispatcher.UIThread.InvokeAsync(ask).GetAwaiter().GetResult();

    /// <summary>
    /// One import up to its result, never an exception; the page is the caller's. <paramref name="folder"/> = where the caches of
    /// a row go (an organ already here stays in its own folder), null = asked for this organ. <paramref name="alone"/> = nobody
    /// is expected at the computer now: a question that can go unasked gets its harmless answer.
    /// </summary>
    private async Task<ImportResult> StartImportAsync(IReadOnlyList<string> files, string? resume, string? folder, IProgress<ImportProgress> progress,
        CancellationToken cancel, Func<Task>? beforeWork = null, Func<bool>? alone = null)
    {
        using var doing = LastSession.During("importa " + string.Join(", ", files.Select(Path.GetFileName)));
        var importer = OrganImportFlow.Importer(_settings,
            labels => OnUi(async () => OrganImportFlow.Chosen(
                await TouchChoice.Ask(this, OrganImportFlow.WhichOrganTitle, OrganImportFlow.WhichOrganQuestion, OrganImportFlow.WhichOrganAnswers(labels)), labels)),
            question => folder != null ? question.Current ?? folder
                : OnUi(() => PackageFolderChoice.AskAsync(this, _settings, question.Organ, question.Current, question.NeededBytes)),
            question => question.CanGoUnasked && alone?.Invoke() == true ? question.Answers.Count - 1
                : question.SameForAll ? _sameForAll.GetOrAdd(question.Title, _ => OnUi(() => TouchChoice.Ask(this, question.Title, question.Text, [.. question.Answers])))
                : OnUi(() => TouchChoice.Ask(this, question.Title, question.Text, [.. question.Answers])),
            beforeWork);
        try
        {
            var result = await importer.ImportAsync(files, resume, progress, cancel);
            OrganImportFlow.ApplyTuning(_settings, _tuningWaiting, result, importer.StartsAsRecorded, _session?.Loaded?.OrganPath);
            return result;
        }
        // (memory run out too: the files being read are let go by then, and without an answer the page stayed on
        // the loading screen for good, 7 Dec 2026)
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException) AudioLoadLog.AppendError("importazione", ex);
            return new ImportResult(ImportOutcome.Failed, null, ex.Message, []);
        }
    }

    /// <summary>The organ's cache made from the files chosen (<paramref name="resume"/> = the half-made one to complete), then loaded.</summary>
    private async Task ImportAsync(IReadOnlyList<string> files, string? resume)
    {
        var cancel = NewImportCancel();
        ImportResult result;
        try
        {
            _importing = true;
            result = await OnImportPage(OrganImportFlow.NameOf(files), page => StartImportAsync(files, resume, null, new Progress<ImportProgress>(page.Show), cancel));
        }
        finally { _importing = false; }
        OrganImportFlow.Log(files, result);
        switch (result.Outcome)
        {
            case ImportOutcome.Done:
                OrganImportFlow.ShowAgain(_prefs, result.Package!);
                Refresh();
                await TouchChoice.Tell(this, OrganImportFlow.DoneTitle, result.Message);
                await LoadOrganAsync(result.Package!);
                return;
            case ImportOutcome.Incomplete when result.Package != null:
                ShowHome();
                if (await TouchChoice.Confirm(this, OrganImportFlow.IncompleteTitle, OrganImportFlow.IncompleteMessage(result), OrganImportFlow.AddArchives, OrganImportFlow.Later)
                    && await PickOrganFilesAsync(OrganImportFlow.MoreTitle) is { Count: > 0 } more)
                    await ImportAsync(more, result.Package);
                return;
            // The disk is full: another one taken at once, what is already in moved there, and the same import goes on
            case ImportOutcome.Incomplete when result.FullFolder is { } full:
                ShowHome();
                if (!await TouchChoice.Confirm(this, OrganImportFlow.FailedTitle(result), result.Message, OrganImportFlow.OtherDisk, OrganImportFlow.Later)
                    || await PickFolderAsync(OrganImportFlow.OtherDiskTitle, null) is not { } other) return;
                string? why = null;
                await TouchChoice.WhileBusy(this, OrganImportFlow.MovingTitle, _ => why = OrganImportFlow.MoveHalfMade(_settings, full, other));
                if (why != null) await TouchChoice.Tell(this, OrganImportFlow.FailedTitle(result), why);
                else await ImportAsync(files, null);
                return;
            default:
                ShowHome();
                await TouchChoice.Tell(this, OrganImportFlow.FailedTitle(result), result.Message);
                return;
        }
    }

    /// <summary>
    /// «Crea…» on a Fourier variant in the organ's loading settings (23 Nov 2026, user: «se fai solo il wav puoi sempre
    /// dalle impostazioni far riprodurre anche i fourier»): asked, made from the cache of samples (which stays) with the
    /// import's page, then the loading settings again, the new variant chosen. Only one Fourier variant since 2 Dec 2026
    /// (<see cref="OrganVariants.FourierKinds"/>): the one already there is made new. <paramref name="keep"/> saves the choices.
    /// </summary>
    private async Task MakeVariantAsync(string organ, OrganLoad chosen, CacheKind kind, Action<OrganLoad> keep)
    {
        var variants = OrganVariants.Of(organ);
        if (_importing || !variants.CanMake(kind) || variants.Samples is not { } samples) return;
        bool composition = OrganComposition.Is(samples);
        string question;
        try
        {
            if (FourierCache.NameTaken(samples, _settings.LibraryFolders.Append(_settings.CacheRoot)) is { } taken)
            {
                await TouchChoice.Tell(this, OrganImportFlow.SoundMakeTitle, OrganImportFlow.NameTakenText(taken));
                return;
            }
            question = OrganImportFlow.SoundQuestion(samples);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AudioLoadLog.AppendError("Fourier della composizione", ex);
            await TouchChoice.Tell(this, OrganImportFlow.SoundMakeTitle, ex.Message);
            return;
        }
        if (!await TouchChoice.Confirm(this, OrganImportFlow.SoundMakeTitle, question, L.T("Crea"), L.T("Annulla"))) return;
        keep(chosen with { Sound = kind });
        _loadCancel?.Cancel();
        _loadCancel = new CancellationTokenSource();
        var cancel = _loadCancel.Token;
        var page = LoadingPage.ForImport((composition ? CompositionName(samples) : Path.GetFileNameWithoutExtension(samples)) + " (Fourier)", () => _loadCancel?.Cancel());
        _host.Child = page.View;
        page.Start();
        ImportResult result;
        try
        {
            _importing = true;
            result = await OrganImportFlow.FourierAsync(_settings, samples, OrganVariants.FourierKinds, new Progress<ImportProgress>(page.Show), cancel);
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("cache Fourier", ex);
            result = new ImportResult(ImportOutcome.Failed, null, ex.Message, []);
        }
        finally
        {
            _importing = false;
            page.Stop();
        }
        OrganImportFlow.Log([samples], result);
        Refresh();
        if (result.Outcome == ImportOutcome.Done) await TouchChoice.Tell(this, OrganImportFlow.DoneTitle, result.Message);
        else
        {
            // Not made: the choice goes back to what there is, and the user is told how to try again
            keep(chosen);
            await TouchChoice.Tell(this, OrganImportFlow.FailedTitle(result), result.Message);
        }
        await ShowLoadOptionsAsync(samples);
    }

    /// <summary>
    /// An organ in its own folder gets its cache after its first load: with more than one folder of caches the user says
    /// where, before the load (12 Nov 2026). False = cancelled, the organ is not loaded.
    /// </summary>
    private async Task<bool> AskPackageFolderAsync(string organPath)
    {
        // The session sets the folders where caches are looked for (from the settings)
        if (await SessionOrTellAsync() is null) return false;
        OrganSession.NextPackageFolder = null;   // a choice left by a load that never started does not go to another organ
        if (!PackageFolderChoice.NeedsAsking(_settings, organPath)) return true;
        if (await PackageFolderChoice.AskAsync(this, _settings, Path.GetFileNameWithoutExtension(organPath), null, 0) is not { } folder) return false;
        OrganSession.NextPackageFolder = folder;
        return true;
    }

    /// <summary>«Crea tutte le cache…» (6 Nov 2026, user: "la faccio alla sera e poi opzione spegni il pc alla fine").</summary>
    private async Task MakeAllCachesAsync()
    {
        if (PackageBatch.Running is { } running)
        {
            await TouchChoice.Wait(this, PackageBatch.WaitTitle, () => running.Fraction, running.Done, PackageBatch.WaitLeave, () => running.Status);
            return;
        }
        var s = _settings;
        int where = await TouchChoice.Ask(this, PackageBatch.WhichTitle, PackageBatch.WhichQuestion, PackageBatch.WhichAnswers);
        IReadOnlyList<string> folders = where switch
        {
            0 => s.LibraryFolders.Where(Directory.Exists).ToList(),
            1 => await PickFolderAsync(PackageBatch.PickFolderTitle, s.LibraryFolders.FirstOrDefault()) is { } f ? [f] : [],
            _ => [],
        };
        if (folders.Count == 0) return;
        var packageFolders = s.PackageFolders();
        var jobs = await Task.Run(() => PackageBatch.Jobs(folders, packageFolders));
        if (jobs.Count == 0)
        {
            await TouchChoice.Tell(this, PackageBatch.NothingTitle, PackageBatch.NothingText);
            return;
        }
        int answer = await TouchChoice.Ask(this, PackageBatch.JobsTitle(jobs), PackageBatch.JobsQuestion(jobs), PackageBatch.JobsAnswers);
        if (answer is not (0 or 1)) return;
        if (await PackageFolderChoice.AskAsync(this, s, PackageBatch.NameOf(jobs), null, 0) is not { } destination) return;
        var batch = PackageBatch.Start(jobs, [destination, .. packageFolders], shutDown: answer == 1, async (summary, shuttingDown) =>
        {
            if (shuttingDown)
                return await TouchChoice.Ask(this, PackageBatch.ShutdownTitle, summary + "\n\n" + PackageBatch.ShutdownNote, PackageBatch.ShutdownAnswers) == 0;
            await TouchChoice.Tell(this, PackageBatch.DoneTitle, summary);
            return false;
        });
        await TouchChoice.Wait(this, PackageBatch.WaitTitle, () => batch.Fraction, batch.Done, PackageBatch.WaitLeave, () => batch.Status);
        await batch.Done;
        if (_host.Child == _home) Refresh();
    }

    /// <summary>
    /// The bin under the chosen organ (29 Oct 2026, user: never at once): a .organ is taken off the list, with or without
    /// its settings; a cache is deleted from the disk after its own question (9 Nov 2026).
    /// </summary>
    private async Task RemoveSelectedAsync()
    {
        if (_selected is not { } path) return;
        string name = CardName(path);
        // The organ being played: its .organ, or the cache it was opened from
        string? playing = _session?.Loaded?.OrganPath;
        if (!await OrganRemoval.RunAsync(path, name, [playing, playing == null ? null : OrganSession.PackageOf(playing)],
                q => TouchChoice.Ask(this, q.Title, q.Text, q.Answers), _prefs, _settings))
        {
            Refresh();   // only its Fourier gone, or a bin that could not finish: the cards as the disk is now
            return;
        }
        ShowNoSelection();
        Refresh();
    }
}
