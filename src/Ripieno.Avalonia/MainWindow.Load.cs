using Avalonia.Controls;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// «Carica»: the organ session (the WPF program's own OrganSession, linked) opens the sound card and the MIDI inputs the
/// first time an organ is loaded, the loading page follows the load, then the organ is played from its page.
/// </summary>
public sealed partial class MainWindow
{
    private OrganSession? _session;
    private CancellationTokenSource? _loadCancel;
    private Action? _organChanged;
    private int _stateQueued;
    private Action? _onStateMade;
    private Action _onState => _onStateMade ??= () =>   // made once: posting it allocates nothing
    {
        Volatile.Write(ref _stateQueued, 0);
        _organChanged?.Invoke();
        foreach (var refresh in _windowsChanged) refresh();   // the views on the other screens too (MainWindow.Screens.cs)
    };
    private Controls.MemoryBar? _memoryBar;
    private Controls.MetronomeView? _metronome;
    private Controls.SongBar? _songBar;

    /// <summary>The session, made at the first load: the home page alone opens no card and touches no file.</summary>
    private Task<OrganSession> SessionAsync()
    {
        if (_sessionMaking is not { IsFaulted: false, IsCanceled: false }) _sessionMaking = MakeSessionAsync();
        return _sessionMaking;
    }

    /// <summary>
    /// The session for what a button opens; null when it cannot be made, and the window has said why (27 Dec 2026: built
    /// from the sources without the audio engine, «Impostazioni» did nothing at all and said nothing, VPO-Forum).
    /// </summary>
    private async Task<OrganSession?> SessionOrTellAsync()
    {
        try { return await SessionAsync(); }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("sessione non avviata", ex);
            await Pages.TouchChoice.Tell(this, L.T("Ripieno non è pronto a suonare"), ex.Message);
            return null;
        }
    }

    /// <summary>The organ that opens by itself, when it is there and its loading was chosen once.</summary>
    private string? StartupOrgan => _settings.StartupOrgan is { } organ && File.Exists(organ) && _settings.LoadFor(organ).Chosen ? organ : null;

    /// <summary>
    /// «Apri questo organo all'avvio»: the organ of the settings loaded once the window is there, with its saved choices
    /// (lost with the WPF program, 27 Dec 2026: the box was kept and nobody read it). Without choices saved, the home page.
    /// </summary>
    internal void OpenStartupOrgan()
    {
        if (LastSession.Crashed is { } was) { AskAboutTheSuddenEnd(was); return; }
        async void Load(object? sender, EventArgs e)
        {
            Opened -= Load;
            try { await LoadStartupOrganAsync(); }
            catch (Exception ex) { AudioLoadLog.AppendError("organo all'avvio", ex); }
        }
        Opened += Load;
    }

    /// <summary>The organ of the start first (a church waits for its sound), then what is to be said once.</summary>
    private async Task LoadStartupOrganAsync()
    {
        if (StartupOrgan is { } organ && _session?.Organ == null) await LoadOrganAsync(organ);
        var left = await Task.Run(ScoreCopies.TakeUntold);
        if (left.Count == 0) return;
        await Pages.TouchChoice.Tell(this, L.T("Partitura non salvata"),
            L.T("Ripieno si è chiuso prima che queste partiture fossero salvate, ma ne ha tenuto una copia:") + "\n"
            + string.Join("\n", left.Select(k => "· " + (k.Canto ?? k.Title) + $" ({k.Saved:g})"))
            + "\n\n" + L.T("Con un organo aperto, «Editor partiture» te le fa riprendere."));
    }

    // The one session being made: two loads at once share it (8 Dec 2026: two sessions, two audio starts, no sound)
    private Task<OrganSession>? _sessionMaking;

    private async Task<OrganSession> MakeSessionAsync()
    {
        if (_session != null) return _session;
        var session = await Task.Run(() =>
        {
            // before anything else: without it no sound card is at fault, and nothing else is tried (27 Dec 2026)
            Ripieno.Player.Engine.Sound.SoundEngine.RequireNative();
            var made = _newSession();
            made.StartAudio();
            made.OpenMidi();
            return made;
        });
        // StateChanged comes from any thread (MIDI input, the song loop): the views are touched on the UI thread only,
        // one post for a burst of changes, as the WPF window's QueueRedraw
        session.StateChanged += () =>
        {
            if (Interlocked.Exchange(ref _stateQueued, 1) == 0) Dispatcher.UIThread.Post(_onState, DispatcherPriority.Render);
        };
        // One copy of the settings from now on: the session saves them (recent organs, levels)
        _settings = session.Settings;
        return _session = session;
    }

    /// <summary>
    /// The last Ripieno closed by itself (<see cref="LastSession"/>): asked once, at this start, whether to help. The organ
    /// that opens by itself waits for the answer: were it the cause, the question would never be seen.
    /// </summary>
    private void AskAboutTheSuddenEnd(LastSession.Mark was)
    {
        async void Ask(object? sender, EventArgs e)
        {
            Opened -= Ask;
            try
            {
                await Pages.ReportBox.ShowAsync(this, LastSession.Title, LastSession.Question, () => LastSession.Report(was, SelfCheck.OfThePc(_settings)), LastSession.No);
                await LoadStartupOrganAsync();
            }
            catch (Exception ex) { AudioLoadLog.AppendError("domanda sulla chiusura improvvisa", ex); }
        }
        Opened += Ask;
    }

    /// <summary>
    /// «Impostazioni di caricamento» of an organ: its files are measured (a page says how far it is), then the choices.
    /// Opened from the home page, and by itself the first time an organ is loaded.
    /// </summary>
    /// <param name="advise">The saved choices do not fit while playing: the page opens with the advised rung lit, then says why.</param>
    /// <param name="start">Choices made on the page and not kept yet, to open it with (another «Qualità del suono» chosen); null = the saved ones.</param>
    private async Task ShowLoadOptionsAsync(string path, bool thenLoad = false, bool advise = false, OrganLoad? start = null)
    {
        string name = CardName(path);
        if (!await FreeLoadedOrganAsync(path)) return;
        if (OrganComposition.Is(path)) FindSourcesOf(path);
        bool cancelled = false;
        var (measuring, report) = LoadOptionsPage.Measuring(name, () => { cancelled = true; ShowHome(); });
        _host.Child = measuring;
        int shown = -1;
        MicrophonePlan plan;
        // The organ's caches (samples, Fourier): the one the choices open is measured, so the page counts what will be
        // loaded (15 Dec 2026: with Fourier chosen it showed the gigabytes of the samples)
        var variants = await Task.Run(() => OrganImportFlow.SoundsOf(path));
        var saved = start ?? _settings.LoadFor(path).Copy();
        string measured = variants?.Resolve(saved.Sound).Path ?? path;
        try
        {
            plan = await Task.Run(() =>
            {
                string organ = OrganSession.OrganFileOf(measured);
                return MicrophoneSelection.Measure(organ, OrganLoader.ReadOdf(organ), fraction =>
                {
                    // Reported from the measuring threads, many times a second: shown once per percent
                    int p = (int)Math.Round(fraction * 100);
                    if (Interlocked.Exchange(ref shown, p) != p) Dispatcher.UIThread.Post(() => report(fraction));
                });
            });
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("impostazioni di caricamento", ex);
            if (!cancelled) ShowHome(L.T("Non riesco a leggere l'organo: ") + ex.Message);
            return;
        }
        if (cancelled) return;
        long free = FreeForOrgan();
        void Keep(OrganLoad chosen)
        {
            _settings.KeepLoad(path, chosen);
            _settings.Save();
        }
        var page = new LoadOptionsPage(path, name, plan, saved, free,
            // Chosen on the page, which said what fits (in red when not, never a block): not checked again
            load: chosen => { Keep(chosen); _ = LoadOrganAsync(path, fitChecked: true); },
            keep: chosen => { Keep(chosen); ShowHome(); },
            // A first load given up: nothing is kept, the organ asks again next time
            cancel: () => ShowHome(), thenLoad, variants,
            // «Crea…» a Fourier variant: asked, made with the import's page, then this page again with it ready and chosen
            make: (chosen, kind) => _ = MakeVariantAsync(path, chosen, kind, Keep),
            // Another variant chosen: the page again, measured on that one, with the choices as they stand (nothing kept)
            sound: chosen => _ = ShowLoadOptionsAsync(path, thenLoad, start: chosen));
        _host.Child = page.View;
        if (advise) await page.AdviseAsync(this);
    }

    /// <summary>
    /// Writes beside «campioni X GB» what the loading settings page promised for the same choice (6 Dec 2026: it promised
    /// 0.7 GB, the load took 1.9): one load at home tells whether the two agree. Samples against samples: the page counts
    /// the tables of a Fourier variant's live pipes too, the loader does not, so they are said apart (16 Dec 2026).
    /// In the background, never throws.
    /// </summary>
    private static void LogPromisedMemory(string organ, OrganLoad chosen, long loadedBytes) => _ = Task.Run(() =>
    {
        try
        {
            var (promised, tables, counted) = Ripieno.Player.LoadChoices.Promised(organ, chosen);
            long samples = promised - tables;
            double gap = loadedBytes > 0 ? 100.0 * (samples - loadedBytes) / loadedBytes : 0;
            string how = counted ? ", contati dalla cache" : ", stima indovinata: la cache non ha tutti i file";
            string live = tables > 0 ? FormattableString.Invariant($"; in più {tables / 1048576.0:0} MB di tabelle delle canne dal vivo (Fourier), non contate nei campioni") : "";
            AudioLoadLog.AppendNote("stima memoria", FormattableString.Invariant(
                $"la pagina delle impostazioni prometteva {samples / 1073741824.0:0.00} GB di campioni, caricati {loadedBytes / 1073741824.0:0.00} GB ({gap:+0.0;-0.0;0} %){how}{live}"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            AudioLoadLog.AppendError("stima memoria", ex);
        }
    });

    /// <summary>
    /// The organ loaded now leaves and gives its RAM back as soon as another is chosen from the home page, to load it or to
    /// open its loading settings (13 Dec 2026, user: «dal momento che scegliamo un organo devi liberare la ram»). Not while
    /// a load is running. Asked first, «No» lit (19 Dec 2026, review #8, user: «ok tutte e due»): a touch on a card closed the
    /// organ ready for the Mass without a word, and it came back only after a whole load. False = the organist keeps it.
    /// </summary>
    /// <param name="next">The file of the organ chosen.</param>
    private async Task<bool> FreeLoadedOrganAsync(string next)
    {
        if (_loading || _session?.Loaded is not { } loaded) return true;
        string open = CardName(loaded.OrganPath);
        string why = string.Equals(next, loaded.OrganPath, StringComparison.OrdinalIgnoreCase)
            ? L.F("«{0}» viene chiuso e caricato di nuovo: finché non ha finito non si suona.", open)
            : L.F("Per «{0}» l'organo aperto ora, «{1}», viene chiuso e la sua memoria liberata: per riaverlo va caricato di nuovo.", CardName(next), open);
        if (await TouchChoice.Ask(this, L.F("Chiudere «{0}»?", open), why, [L.F("No, tengo «{0}»", open), L.T("Sì, chiudilo")]) != 1) return false;
        // The Canti page goes with the organ, and the canto open in it (30 Dec 2026: its changes were lost without a word)
        if (_canti != null && !await _canti.CanLeave()) return false;
        if (_loading || _session?.Loaded == null) return true;
        CloseWindows();   // the views on the other screens are of the organ that goes
        await _session.UnloadAndFreeAsync();
        return true;
    }

    /// <summary>RAM an organ about to load may have (OrganSession.FreeForNextOrgan).</summary>
    private long FreeForOrgan() => _session?.FreeForNextOrgan() ?? SystemMemory.AvailableBytes();

    /// <summary>
    /// Whether the saved choices of <paramref name="path"/> fit while playing (LoadChoices.FitsWhilePlaying), measured on the
    /// organ the loading settings page measures. True when it cannot tell: the load goes on as before.
    /// </summary>
    private async Task<bool> SavedChoicesFitAsync(string path)
    {
        try
        {
            var load = _settings.LoadFor(path).Copy();
            long free = FreeForOrgan();
            return await Task.Run(() =>
            {
                var variants = OrganImportFlow.SoundsOf(path);
                // The variant the load opens, as the loading settings page measures it: a Fourier one by its own samples and tables
                return Ripieno.Player.LoadChoices.FitsWhilePlaying(variants?.Resolve(load.Sound).Path ?? path, load, free);
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            AudioLoadLog.AppendError("controllo memoria prima del caricamento", ex);
            return true;
        }
    }

    /// <param name="fitChecked">Chosen on the loading settings page just now: not checked against the RAM again.</param>
    private async Task LoadOrganAsync(string path, bool fitChecked = false)
    {
        // A demo organ to prepare: its pipes are made by the import, which then opens it
        if (Ripieno.Core.Synthesis.SynthesizedOrgan.Is(path))
        {
            if (await Pages.TouchChoice.Confirm(this, L.T("Organo dimostrativo"), DemoOrgans.Question, L.T("Prepara ora"), L.T("Più tardi")))
                await ImportAsync([path], null);
            return;
        }
        if (Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path)) FindSourcesOf(path);
        // The first time an organ is loaded its loading choices come first: the microphones, the memory
        if (!_settings.LoadFor(path).Chosen)
        {
            await ShowLoadOptionsAsync(path, thenLoad: true);
            return;
        }
        // Saved choices that no longer fit while playing (more microphones, less RAM free) are not loaded: the page opens
        // with the advised rung already lit (fewer real microphones, the others simulated), then a notice says why
        // (13 Dec 2026, user: Buckeburg with every microphone loaded from its card «non mi ha mostrato l'avviso rosso»,
        // then «meglio andare nelle impostazioni e poi avvisare, magari togliendo direttamente i microfoni», «con poca ram
        // non far caricare l'organo in queste condizioni»)
        if (_loading) return;
        // The organ chosen: the one loaded now leaves at once (after asking), so what is free is counted without it
        if (!await FreeLoadedOrganAsync(path)) return;
        if (!fitChecked && !await SavedChoicesFitAsync(path))
        {
            AudioLoadLog.AppendNote("memoria", "le scelte salvate non ci stanno suonando: apro le impostazioni di caricamento con la qualità consigliata");
            await ShowLoadOptionsAsync(path, thenLoad: true, advise: true);
            return;
        }
        var chosen = _settings.LoadFor(path).Copy();
        // the name its card shows (a renamed composition keeps its file name, 13 Dec 2026: the loading page said «nuova»)
        string name = CardName(path);
        // The cache of the sound quality chosen for this organ (WAV originale / Fourier fedele / Fourier ridotto)
        path = _settings.VariantToLoad(path);
        // With more than one folder of caches, where this organ's cache goes (MainWindow.Import.cs)
        if (!await AskPackageFolderAsync(path)) return;
        // A double tap on the card or a second click: one load at a time (8 Dec 2026: the organ was loaded twice, 9.7 GB)
        if (_loading) return;
        _loading = true;
        _load.IsEnabled = false;
        _loadCancel = new CancellationTokenSource();
        var cancel = _loadCancel.Token;
        var loading = new LoadingPage(name, () => _loadCancel?.Cancel(), _settings, path);
        _host.Child = loading.View;
        loading.Start();
        try
        {
            var session = await SessionAsync();
            loading.Speakers(session.Audio.Channels);
            // Told from a loader thread, which goes on: the loading page says it, nothing to answer (WPF, 17 Nov 2026, user)
            session.TellWhenMemoryShort = shortage => Dispatcher.UIThread.Post(() =>
            {
                AudioLoadLog.AppendMemory("memoria piena durante il caricamento, code dei rilasci compresse", shortage.LoadedBytes);
                loading.Note(L.T("L'organo intero non sta nella memoria libera: comprimo le code dei rilasci di tutte le canne, senza perdere qualità."));
            });
            // A cache is the whole organ: its .organ and pictures go to the work folder, the samples stay in it
            string organ = await Task.Run(() => OrganSession.OrganFileOf(path), cancel);
            if (OrganVariants.CompositionOf(path) is { } composition) _settings.StartAs(organ, CompositionBuilder.OrganPathOf(composition, OrganComposition.Read(composition), OrganSession.WorkFolder));
            await session.LoadAsync(organ, new Progress<LoadProgress>(loading.Show), cancel);
            cancel.ThrowIfCancellationRequested();
            AudioLoadLog.AppendMemory("organo caricato (Avalonia)", session.Loaded!.SampleBytes);
            LogPromisedMemory(organ, chosen, session.Loaded!.SampleBytes);
            // The organ's own panels read, laid out and their pictures decoded while the loading page is still shown
            string loaded = session.Loaded!.OrganPath;
            Ripieno.Player.Controls.GoPanelView.UsePrepared(await Task.Run(() => Ripieno.Player.Controls.GoPanelView.Prepare(loaded), cancel));
            ShowConsole(session);
            OpenScreens();
        }
        catch (OperationCanceledException)
        {
            _session?.Unload();
            ShowHome();
        }
        catch (MemoryShortException ex)
        {
            // The PC was about to fill up (WPF «Caricamento interrotto»): no stack trace, back to the home page
            AudioLoadLog.AppendMemory("caricamento fermato" + (ex.Shortage.PcFull ? ", RAM del PC quasi finita" : ""), ex.Shortage.LoadedBytes);
            ShowHome(ex.Message);
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("organo non caricato", ex);
            ShowHome(L.T("Non riesco a caricare l'organo: ") + ex.Message);
        }
        finally
        {
            loading.Stop();
            _loading = false;
        }
    }

    private bool _loading;

    private static string NameOf(OrganSession session) =>
        string.IsNullOrWhiteSpace(session.Organ!.Name) ? Path.GetFileNameWithoutExtension(session.Loaded!.OrganPath) : session.Organ!.Name;

    /// <summary>No sound card = said on the page, never a silent organ without a reason.</summary>
    private static string? AudioNotice(OrganSession session) =>
        session.AudioError is { } error ? L.T("Audio non avviato: ") + error : session.AudioNotice;

    private void CloseOrgan(OrganSession session)
    {
        CloseWindows();
        _organChanged = null;
        _memoryBar = null;
        _metronome = null;
        _songBar = null;
        Ripieno.Player.Controls.GoPanelView.UsePrepared(null);
        StopScoreMusicUnless(null);
        session.Unload();
        ShowHome();
    }

    /// <summary>The stops by keyboard, as buttons (the plain list); «Console» and «Tastiere» lead to the drawn ones.</summary>
    private void ShowOrgan(OrganSession session)
    {
        _host.Child = WithMemoryBar(session, OrganPage.Create(session.Organ!, NameOf(session), AudioNotice(session), session.Do, onChange => _organChanged = onChange,
            () => ShowKeyboards(session), session.Panic, () => CloseOrgan(session), ToggleMetronome, () => ShowConsole(session), session, ToggleSong,
            RecordButton(session)));
    }

    /// <summary>
    /// The organ's page on its «Console» tab (or «Partitura», where it was left): the organ's own console or the themed
    /// one, or the plain list with the keyboards beside it, as chosen in the organ's settings (<see cref="Pages.ConsolePage"/>);
    /// any frame over it closes.
    /// </summary>
    internal async void ShowConsole(OrganSession session)
    {
        // the background ready first: «Sto caricando gli sfondi» with a bar instead of a still screen (6 Dec 2026)
        if (session.Loaded != null) await Pages.GroundsReady.For(this, [Pages.ConsolePage.GroundOf(session)]);
        if (session.Organ == null) return;   // closed while the background was being made
        var play = PlayPage(session);
        CloseOverlays();
        LastSession.Note(page: "Console");
        var (console, refresh, hasOwn) = Pages.ConsolePage.Create(session);
        _console = console;
        _hasOwn = hasOwn;
        session.UseStopSound(Pages.ConsolePage.StopSoundOf(session, hasOwn));
        _organChanged = () => { refresh(); _score?.InvalidateVisual(); };
        // An organ always opens on its console, never on the score where it was left (user decision, 19 Nov)
        _consoleTab!.IsChecked = true;
        _playContent.Content = _console;
        _host.Child = play;
        _backToOrgan.IsVisible = true;
        _escBack = null;
        UpdateStatus(session);
        Dispatcher.UIThread.Post(FitTopBar, DispatcherPriority.Loaded);
        TellUnreadablePanels(session, hasOwn);
        _ = CaptureCardPicturesAsync(session, console);
    }

    private string? _panelsToldFor;

    /// <summary>Once per organ loaded: panels of its .organ not drawn are said on screen and written in the audio log.</summary>
    private void TellUnreadablePanels(OrganSession session, bool hasOwn)
    {
        string? path = session.Loaded?.OrganPath;
        if (path == null || path == _panelsToldFor) return;
        _panelsToldFor = path;
        if (Pages.ConsolePage.UnreadablePanels(session, hasOwn) is not { } text) return;
        Ripieno.Player.Services.AudioLoadLog.AppendError("pannelli dell'organo non disegnati",
            $"{path}: pannelli nell'ODF {session.Organ?.Odf.Panels.Count}, letti {Ripieno.Player.Controls.GoPanelView.PanelCount(session)}, console propria {(hasOwn ? "sì" : "no")}");
        Dispatcher.UIThread.Post(() => _ = Pages.TouchChoice.Tell(this, L.T("Console originale non letta tutta"), text), DispatcherPriority.Background);
    }

    /// <summary>
    /// «Impostazioni organo» in the frame over the console (WPF OrganSettingsOverlay): the tabs, «Annulla» puts back the
    /// sound and the look as they were, «Salva» keeps them; Esc = Annulla.
    /// </summary>
    private Pages.OrganSettingsPage? _organSettingsPage;

    internal void ShowOrganSettings(OrganSession session, bool hasOwn, Pages.OrganSettingsTab tab = Pages.OrganSettingsTab.Sound)
    {
        LastSession.Note(page: "Impostazioni organo");
        _organChanged = null;
        var snapshot = OrganSettingsSnapshot.Take(session.Settings, session.Loaded!.OrganPath);
        string voicing = session.VoicingNow();   // lives in a file of its own, not in the settings
        _organSettingsPage = new Pages.OrganSettingsPage(session, () => BackToConsole(session), hasOwn, path => _ = LoadOrganAsync(path), tab, this, framed: true);
        var page = _organSettingsPage.View;
        ShowSettingsOverlay(session, page, () =>
        {
            snapshot.Restore(session.Settings);
            session.RestoreVoicing(voicing);
            session.ApplyOrganAudio();
            session.ApplyCouplerBar();
            session.SetMasterVolume(session.VolumeDb);   // the top bar follows the volume put back
            session.Settings.Save();
            BackToConsole(session);
        });
    }

    /// <summary>Back from the organ's settings: the console, and the other windows, in the look chosen there (WPF LookChanged).</summary>
    private void BackToConsole(OrganSession session)
    {
        ShowConsole(session);
        FollowLook(session);
    }
    /// <summary>The keyboards of the organ to play by touch; «Registri» goes back to the stops.</summary>
    private void ShowKeyboards(OrganSession session)
    {
        string name = NameOf(session);
        // The keyboards chosen for this organ, as the WPF keyboards screen shows them: the kit in perspective when it is on,
        // else the keyboards and pedalboard drawn from above; at the size chosen for them
        var view = session.Settings.ViewFor(session.Loaded!.OrganPath);
        var keyboards = new Controls.KeyboardsView(session, Ripieno.Player.Themes.ConsoleKit.Keys(view), Ripieno.Player.Themes.ConsoleKit.Pedals(view))
        {
            Scale = view.KeyboardScale,
        };
        _organChanged = keyboards.Refresh;
        _host.Child = WithMemoryBar(session, Look.Page(name, keyboards, Look.Button(L.T("Brano"), clicked: ToggleSong), Look.Button(L.T("Metronomo"), clicked: ToggleMetronome),
            Look.Button(L.T("Console"), clicked: () => ShowConsole(session)), Look.Button(L.T("Registri"), clicked: () => ShowOrgan(session)),
            RecordButton(session), Look.Button(L.T("Silenzio"), clicked: session.Panic), Look.Button(L.T("Chiudi l'organo"), primary: true, clicked: () => CloseOrgan(session))));
    }

    /// <summary>The registration bar (Set, memories, sequence, crescendo) at the foot of a page of the organ, as in the WPF program.</summary>
    private Control WithMemoryBar(OrganSession session, Control page)
    {
        _memoryBar ??= new Controls.MemoryBar(session);
        (_memoryBar.Parent as Panel)?.Children.Remove(_memoryBar);
        // The metronome stands at the right of the page when asked, and keeps beating while the pages change
        _metronome ??= new Controls.MetronomeView(session) { IsVisible = false };
        (_metronome.Parent as Panel)?.Children.Remove(_metronome);
        // «Suona MIDI…» above the registration bar when asked («Brano»): always there, it took the room the pages need at 1280x720
        _songBar ??= new Controls.SongBar(session) { IsVisible = false, MayPlay = () => MayOpen(session, Ripieno.Player.Views.Door.BarMusic) };
        (_songBar.Parent as Panel)?.Children.Remove(_songBar);
        var dock = new DockPanel();
        DockPanel.SetDock(_memoryBar, Dock.Bottom);
        DockPanel.SetDock(_songBar, Dock.Bottom);
        DockPanel.SetDock(_metronome, Dock.Right);
        dock.Children.Add(_memoryBar);
        dock.Children.Add(_songBar);
        dock.Children.Add(_metronome);
        dock.Children.Add(page);
        return dock;
    }

    private void ToggleSong()
    {
        if (_songBar != null) _songBar.IsVisible = !_songBar.IsVisible;
    }

    private void ToggleMetronome()
    {
        if (_metronome != null) _metronome.IsVisible = !_metronome.IsVisible;
    }

    /// <summary>
    /// A page that Esc leaves, as its «‹ Torna…» button does (WPF rule since 23 Oct 2026: Esc = back); kept with the page
    /// itself, so Esc does nothing once another page has taken its place.
    /// </summary>
    private (Control Page, Action Back)? _escBack;

    /// <summary>The page shown now (the shots check that Esc changes it).</summary>
    internal Control? Shown => _host.Child;

    /// <summary>The sequencer's number typed while the bar waits for it (digits, Enter, Esc), then Esc = back.</summary>
    protected override void OnKeyDown(global::Avalonia.Input.KeyEventArgs e)
    {
        if (_memoryBar?.HandleKey(e.Key) == true) e.Handled = true;
        else if (TurnKey(e.Key)) e.Handled = true;
        else if (e.Key == global::Avalonia.Input.Key.Escape && _escBack is { } back && _host.Child == back.Page)
        {
            _escBack = null;
            e.Handled = true;
            back.Back();
        }
        else base.OnKeyDown(e);
    }

    protected override void OnKeyUp(global::Avalonia.Input.KeyEventArgs e)
    {
        if (_computerKeys?.KeyUp(e.Key) == true) e.Handled = true;
        else base.OnKeyUp(e);
    }


    private ComputerKeyboard? _computerKeys;

    private ComputerKeyboard ComputerKeys(OrganSession session)
    {
        if (_computerKeys != null) return _computerKeys;
        var keys = _computerKeys = new ComputerKeyboard(session);
        Deactivated += (_, _) => keys.ReleaseAll();   // a key let go in another window must not leave its note sounding
        return keys;
    }

    private void ShowHome(string? message = null)
    {
        LastSession.Note(page: "Pagina iniziale");
        StopRecording(RecordingSession.LeftTheOrgan);
        _host.Child = _home;
        _load.IsEnabled = _loadOptions.IsEnabled = _remove.IsEnabled = _startup.IsEnabled = _selected != null;
        _backToOrgan.IsVisible = _session?.Organ != null;
        if (message != null) _ = TouchChoice.Tell(this, Ripieno.Player.AppInfo.Name, message);
        Refresh();
    }
}
