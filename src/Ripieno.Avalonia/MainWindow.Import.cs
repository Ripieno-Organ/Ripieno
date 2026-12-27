using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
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

    private async Task ImportOrganAsync()
    {
        if (_importing) return;
        var files = await PickOrganFilesAsync(OrganImportFlow.PickTitle);
        if (files.Count == 0) return;
        OrganImportFlow.KeepFolder(_settings, files);
        // The import makes only the cache of samples (2 Dec 2026, user): the Fourier variants are made later from the
        // loading settings' «Qualità del suono › Crea…»
        if (OrganImportFlow.LoadsDirectly(files)) await LoadOrganAsync(files[0]);
        else await ImportAsync(files, null);
    }

    /// <summary>Ripieno's picker on the organs and archives, opened where the last import took them from.</summary>
    private async Task<IReadOnlyList<string>> PickOrganFilesAsync(string title) =>
        await TouchFilePicker.Show(this, new PickRequest(title, PickMode.OpenMany, OrganImportFlow.Patterns) { Start = OrganImportFlow.StartFolder(_settings) }) ?? [];

    private Task<string?> PickFolderAsync(string title, string? start) =>
        TouchFilePicker.Open(this, new PickRequest(title, PickMode.Folder, []) { Start = start });

    /// <summary>A question asked from the importer's worker thread: shown on the UI thread, the worker waits for the answer.</summary>
    private static T OnUi<T>(Func<Task<T>> ask) => Dispatcher.UIThread.InvokeAsync(ask).GetAwaiter().GetResult();

    /// <summary>The organ's cache made from the files chosen (<paramref name="resume"/> = the half-made one to complete), then loaded.</summary>
    private async Task ImportAsync(IReadOnlyList<string> files, string? resume)
    {
        _loadCancel?.Cancel();
        _loadCancel = new CancellationTokenSource();
        var cancel = _loadCancel.Token;
        var page = LoadingPage.ForImport(OrganImportFlow.NameOf(files), () => _loadCancel?.Cancel());
        _host.Child = page.View;
        page.Start();
        var importer = OrganImportFlow.Importer(_settings,
            labels => OnUi(async () => OrganImportFlow.Chosen(
                await TouchChoice.Ask(this, OrganImportFlow.WhichOrganTitle, OrganImportFlow.WhichOrganQuestion, OrganImportFlow.WhichOrganAnswers(labels)), labels)),
            question => OnUi(() => PackageFolderChoice.AskAsync(this, _settings, question.Organ, question.Current, question.NeededBytes)),
            question => OnUi(() => TouchChoice.Ask(this, question.Title, question.Text, [.. question.Answers])));
        ImportResult result;
        try
        {
            _importing = true;
            result = await importer.ImportAsync(files, resume, new Progress<ImportProgress>(page.Show), cancel);
        }
        // (memory run out too: the files being read are let go by then, and without an answer the page stayed on
        // the loading screen for good, 7 Dec 2026)
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("importazione", ex);
            result = new ImportResult(ImportOutcome.Failed, null, ex.Message, []);
        }
        finally
        {
            _importing = false;
            page.Stop();
        }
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
        if (!await TouchChoice.Confirm(this, OrganImportFlow.SoundMakeTitle, OrganImportFlow.SoundMakeQuestion, L.T("Crea"), L.T("Annulla"))) return;
        keep(chosen with { Sound = kind });
        _loadCancel?.Cancel();
        _loadCancel = new CancellationTokenSource();
        var cancel = _loadCancel.Token;
        var page = LoadingPage.ForImport(Path.GetFileNameWithoutExtension(samples) + " (Fourier)", () => _loadCancel?.Cancel());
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
            return;
        ShowNoSelection();
        Refresh();
    }
}
