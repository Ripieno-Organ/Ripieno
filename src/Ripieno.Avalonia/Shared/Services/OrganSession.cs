using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// The player's state: sound card, MIDI inputs and the organ being played. MIDI arrives on
/// the thread «Ripieno MIDI» (the notes already played natively) and clicks on the UI thread; both go through <see cref="OrganController.Sync"/>.
/// The events fire on whichever thread made the change: the UI marshals them.
/// </summary>
public sealed partial class OrganSession : IDisposable
{
    private readonly ForwardingSink _sink = new();
    private MidiBinding[] _manualMidi = [];
    private EnclosureMidiBinding[] _enclosureMidi = [];
    private Func<MidiMessage, bool>? _learner;

    /// <param name="touchUserFiles">False for tests: the user's settings are only read; no folder is made, renamed, moved
    /// or tidied (14 Nov 2026: a UI test renamed the user's real packages).</param>
    /// <param name="settings">Settings of its own (the pictures of the videos); null = the user's.</param>
    public OrganSession(bool touchUserFiles = true, PlayerSettings? settings = null)
    {
        Settings = settings ?? PlayerSettings.Load();
        if (touchUserFiles) StartupHousekeeping();
        CacheFolder = Settings.CacheRoot;
        PackageFolders = Settings.PackageFolders;
        Midi.Received += OnMidi;
        Midi.Error += message => AudioError = L.T("errore MIDI: ") + message;
        WatchAudioDevices();
    }

    /// <summary>
    /// A session that only draws <paramref name="odf"/>: silent organ, no MIDI, no card, no device watcher (an undisposed
    /// watcher crashed the CLR, 17 Nov 2026), the program's own <paramref name="settings"/>. The one way to show consoles
    /// and look previews of an organ not loaded: a composition being made (30 Nov 2026), the pages' pictures.
    /// </summary>
    public static OrganSession Drawing(Ripieno.Core.Models.Go.GoOrgan odf, PlayerSettings settings) => new(odf, settings);

    private OrganSession(Ripieno.Core.Models.Go.GoOrgan odf, PlayerSettings settings)
    {
        Settings = settings;
        CacheFolder = settings.CacheRoot;
        PackageFolders = settings.PackageFolders;
        Organ = new OrganController(odf, new SilentPipes());
        _voicingRanks = new Ripieno.Player.Engine.Model.OrganRanks(odf);   // the divisions of Controls.KeyboardVolumes; nothing is read or saved
        Organ.Start();   // as a loaded organ opens: pictures that follow a «Not» are wrong until then (Azzio's lever)
    }

    private sealed class SilentPipes : Ripieno.Player.Engine.Model.IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    private void StartupHousekeeping()
    {
        Settings.MakeDataFolders();
        ShippedCanti.Run(Settings);
        Ripieno.Player.Engine.Loading.Import.OrganImporter.SynthesisFolder = System.IO.Path.Combine(WorkFolder, "Sintesi");
        // The working files left beside the packages before 13 Nov 2026 move to the work folder (the settings files are
        // rewritten on disk, so they are read again)
        if (WorkFolderMove.Run(Settings, WorkFolder)) Settings = PlayerSettings.Load();
        // .ripieno / .suoni of before 14 Nov 2026 take the cache names (the saved paths follow them)
        if (PackageRename.Run(Settings, WorkFolder)) Settings = PlayerSettings.Load();
        // What belonged to a deleted organ goes (8 Nov 2026)
        Task.Run(() => SampleCache.Tidy(WorkFolder));
    }

    public PlayerSettings Settings { get; private set; }
    public AudioOutput Audio { get; } = new();
    public MidiInput Midi { get; } = new();
    public LoadedOrgan? Loaded { get; private set; }
    public OrganController? Organ { get; private set; }
    public string? AudioError { get; private set; }

    /// <summary>Any drawstop, key or enclosure changed: the console redraws.</summary>
    public event Action? StateChanged;
    public event Action<MidiMessage>? MidiActivity;

    private int _stateVersion;

    /// <summary>
    /// Goes up at every change except a key moving: a view caches what does not depend on the keys
    /// (stops, pistons, shoes) and redraws only the keys while this stays the same.
    /// </summary>
    public int StateVersion => Volatile.Read(ref _stateVersion);

    private void RaiseStateChanged()
    {
        Interlocked.Increment(ref _stateVersion);
        StateChanged?.Invoke();
    }

    public SoundEngine? Engine => Audio.Engine;

    // ------------------------------------------------------------------ audio / MIDI

    /// <summary>
    /// (Re)opens the sound card. When the chosen driver or device refuses (no ASIO driver, card unplugged, format
    /// refused) the sound goes to the Windows default with a notice saying so; only when that fails too the player
    /// keeps working silently and shows why.
    /// </summary>
    public void StartAudio()
    {
        lock (_audioGate)
        {
            _recoveryNotice = null;
            StartAudioCore(fallback: false);
            if (AudioError != null)
            {
                string why = AudioError;
                StartAudioCore(fallback: true);
                if (AudioError == null) _recoveryNotice = $"{why} → {Audio.Notice}";
            }
        }
    }

    private void StartAudioCore(bool fallback)
    {
        // Off Windows the driver's name is the system's audio, whatever the setting is called
        string device = fallback || string.IsNullOrWhiteSpace(Settings.AudioDevice) ? "predefinita" : Settings.AudioDevice;
        LastSession.Note(card: $"{(OperatingSystem.IsWindows() ? Settings.Driver.ToString() : "audio di sistema")} {device}");
        using var doing = LastSession.During("apre la scheda audio");
        var organ = Organ;
        if (organ != null) lock (organ.Sync) organ.ReleaseAllKeys();
        try
        {
            var engine = Audio.Start(Settings, fallback);
            Settings.Metronome.ApplyTo(engine.Metronome);
            AudioError = null;
            _sink.Target = engine;
            organ?.PlayThrough(engine);   // its pipes go straight into the engine's keys
            if (Loaded != null && organ != null)
            {
                engine.SetOrgan(Loaded.Sound);
                PushVoicing();   // a new engine knows nothing of it: the volumes of the keyboards and the voicing were lost until the next load (29 Dec 2026)
                if (Loaded.MicrophoneSimulation != null) engine.SetMicrophoneSimulation(Loaded.Sound, Loaded.MicrophoneSimulation);
                lock (organ.Sync) ResendState(organ, engine);
                ApplyOrganAudio();
                PushSavedFine();
            }
        }
        catch (Exception ex)
        {
            _sink.Target = null;
            organ?.PlayThrough(null);
            AudioError = AudioErrors.Describe(ex);
            AudioLoadLog.AppendError(fallback ? "audio non avviato (predefinito)" : "audio non avviato", ex);
        }
    }

    public void OpenMidi() => Midi.Open(Settings.MidiDevices);

    /// <summary>The volume of the loaded organ (top bar and organ settings), dB: <see cref="PlayerSettings.VolumeFor"/>.</summary>
    public double VolumeDb => Settings.VolumeFor(Loaded?.OrganPath);

    /// <summary>Raised when the volume changes, from the top bar or from the organ settings, so the other one follows.</summary>
    public event Action<double>? VolumeChanged;

    /// <summary>Sets the volume of the loaded organ, heard at once; written to disk with the settings (leaving the organ, closing).</summary>
    public void SetMasterVolume(double db)
    {
        db = Settings.SetVolume(Loaded?.OrganPath, db);
        ApplyVolume();
        VolumeChanged?.Invoke(db);   // listeners skip what they already show (also «Annulla» of the organ settings)
    }

    private void ApplyVolume()
    {
        if (Engine != null) Engine.MasterGain = (float)Math.Pow(10, VolumeDb / 20) * VolumeShoe(GeneralVolume);
    }

    /// <summary>The loaded organ's own sound settings (<see cref="PlayerSettings.AudioFor"/>), or null without an organ.</summary>
    public OrganAudio? OrganAudio => Loaded == null ? null : Settings.AudioFor(Loaded.OrganPath);

    /// <summary>Pushes the per-organ sound settings into the running engine; takes effect at once.</summary>
    public void ApplyOrganAudio()
    {
        var engine = Engine;
        var audio = OrganAudio;
        if (engine == null) return;
        ApplyVolume();
        engine.OrganGain = audio == null ? 1f : (float)Math.Pow(10, (audio.GainDb + (audio.AutoLevelOn ? _sessionTrimDb : 0)) / 20);
        engine.BrightnessDb = (float)(audio?.BrightnessDb ?? 0);
        engine.RandomDetuneCents = (float)(audio?.RandomDetuneCents ?? 1);
        engine.ReleaseTailMs = audio?.ReleaseTailMs ?? Settings.ReleaseTailMs;
        engine.PitchCents = (float)Math.Clamp(audio?.PitchCents ?? 0, -100, 100);
        engine.SetTemperament(Temperaments.ByName(audio?.Temperament, Loaded?.OrganPath, WorkFolder));
        var microphones = Loaded?.Sound.Microphones ?? [];
        for (int m = 0; m < microphones.Count; m++)
            engine.SetMicrophoneLevel(m, audio?.MicrophoneLevelsDb?.GetValueOrDefault(microphones[m]) ?? 0);
        var a = audio ?? new OrganAudio();
        string blower = BlowerChoice;
        engine.SyntheticBlowerOn = OrganBlower.VoiceOf(blower) != null;
        engine.SyntheticBlowerGain = (float)Math.Pow(10, OrganLevel.SyntheticBlowerDb(audio?.MeasuredFullDb, audio?.MeasuredTrimDb) / 20);
        engine.SetNoise(Ripieno.Core.Models.Go.GoNoiseKind.Blower, blower != OrganBlower.Off, Math.Clamp(a.BlowerDb, -24, 12));
        KeepBlowerVoice(blower);
        engine.SetNoise(Ripieno.Core.Models.Go.GoNoiseKind.StopAction, a.StopNoiseOn, StopNoiseDb(a));
        engine.SetNoise(Ripieno.Core.Models.Go.GoNoiseKind.KeyAction, a.KeyNoiseOn, Math.Clamp(a.KeyNoiseDb, -24, 12));
        engine.SimulatedStereoWidth = a.SimulatedStereoOn ? (float)Math.Clamp(a.StereoWidth, 0, 1) : 0f;
        engine.SimulatedStereoRoom = a.StereoRoom;
        engine.AllStereo = a.AllStereo;
        engine.ExtendReleases = a.ReleaseExtensionOn;
        engine.SmoothLoops = a.LoopSmoothingOn;
        engine.SwellBoxDarkens = a.SwellBoxDarkens;
        ApplyReverb(engine, a);
    }

    private string? _reverbKey;

    /// <summary>Rebuilding the room is expensive, so only when the reverb choice really changed (not on every slider).</summary>
    private void ApplyReverb(Ripieno.Player.Engine.Sound.SoundEngine engine, OrganAudio a)
    {
        string key = $"{engine.GetHashCode()}|{a.ReverbOn}|{a.ReverbRoom}|{a.ReverbIrPath}|{Math.Round(a.ReverbWetDb, 1)}";
        if (key == _reverbKey) return;
        _reverbKey = key;
        if (!a.ReverbOn) { engine.SetReverb(null); return; }

        var settings = new Ripieno.Player.Engine.Sound.ReverbSettings
        {
            Enabled = true,
            WetDb = Math.Clamp(a.ReverbWetDb, -40, 6),
        };
        settings.Kind = Ripieno.Player.Engine.Sound.ReverbSettings.FileKind;
        if (string.Equals(a.ReverbRoom, Ripieno.Player.Engine.Sound.ReverbSettings.FileKind, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(a.ReverbIrPath)) { engine.SetReverb(null); return; }
            settings.IrPath = a.ReverbIrPath;
        }
        else
        {
            // a real church always: an old synthetic room becomes the closest one (ImpulseResponseCatalog.Resolve)
            if (Ripieno.Player.Engine.Sound.ImpulseResponseCatalog.Resolve(a.ReverbRoom) is not { } room) { engine.SetReverb(null); return; }
            settings.IrPath = Ripieno.Player.Engine.Sound.ImpulseResponseCatalog.PathOf(room);
        }
        engine.SetReverb(settings);
    }

    /// <summary>
    /// The kinds of noise the loaded organ has (the settings page shows a control only for those): its set's, and the
    /// drawstop noise when Ripieno's sounds (<see cref="PlaysRipienoStopSound"/>); Ripieno's blower has a control of its own.
    /// </summary>
    public IReadOnlySet<Ripieno.Core.Models.Go.GoNoiseKind> OrganNoiseKinds
    {
        get
        {
            if (Loaded?.Sound is not { } sound) return new HashSet<Ripieno.Core.Models.Go.GoNoiseKind>();
            var kinds = sound.Pipes.Where((p, i) => p != null && p.NoiseKind != Ripieno.Core.Models.Go.GoNoiseKind.None && !sound.IsRipienos(i))
                .Select(p => p!.NoiseKind).ToHashSet();
            if (PlaysRipienoStopSound) kinds.Add(Ripieno.Core.Models.Go.GoNoiseKind.StopAction);
            return kinds;
        }
    }

    // ------------------------------------------------------------------ organ

    /// <summary>
    /// Told (on a loader thread) when the memory runs out while loading in automatic mode: every tail gets compressed.
    /// </summary>
    public Action<MemoryShortage>? TellWhenMemoryShort { get; set; }

    /// <summary>Where the organ packages and the measures live (<see cref="PlayerSettings.CacheRoot"/>, set when the settings are read or changed).</summary>
    public static string CacheFolder { get; set; } = PlayerSettings.DefaultPackagesFolder;

    /// <summary>
    /// Ripieno's own working files, never the user's business: the organs opened from a package (Aperti) with their measures,
    /// and the cache of organs kept in their own folder. %LocalAppData%\Ripieno (13 Nov 2026, user: in the organs folder «ci
    /// devono essere solo i .ripieno»; before, all this lived beside the packages).
    /// </summary>
    /// <remarks>RIPIENO_CARTELLA_LAVORO: another one, for the pictures of the videos (no composition nor cache of the user in them).</remarks>
    public static string WorkFolder { get; } = Environment.GetEnvironmentVariable("RIPIENO_CARTELLA_LAVORO") is { Length: > 0 } other ? other
        : WorkFolderChoice.Current();   // the default, or the disk the user chose for them (28 Dec 2026)

    /// <summary>Every folder where packages live, the packages folder first (12 Nov 2026: packages can live in any organ folder).</summary>
    public static Func<IReadOnlyList<string>> PackageFolders { get; set; } = () => [CacheFolder];

    /// <summary>
    /// Where the package of the next organ loaded from its own folder is made (chosen by the user before the load, 12 Nov 2026);
    /// taken by that load. Null = the packages folder.
    /// </summary>
    public static string? NextPackageFolder { get; set; }

    /// <summary>The folders a load looks for the organ's package in: the one chosen for it first, if any.</summary>
    private static IReadOnlyList<string> PackageSearch(string? first) =>
        (first != null ? [first, .. PackageFolders()] : PackageFolders()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Bytes the cache takes on disk (every organ).</summary>
    public static long CacheBytes() => SampleCache.SizeOnDisk(WorkFolder);

    /// <summary>Bytes one organ's cache takes on disk (its package and its measures), with the package (null when not made yet).</summary>
    public static (long Bytes, string? Package) CacheBytes(string organPath)
    {
        organPath = OrganFileOrSelf(organPath);
        string? package = PackageOf(organPath);
        return (SampleCache.SizeOnDisk(WorkFolder, organPath) + (package != null ? WholeBytes(package) : 0), package);
    }

    private static readonly Dictionary<(string, DateTime), long> _composedBytes = [];

    /// <summary>
    /// The bytes of the whole organ's sounds at the highest quality, the one number the settings page and the loading page
    /// say: the cache with the caches it reads from, or, for a composition, its samples in its sources' caches (counted
    /// once per version of the composition: the loading page asks on the screen's thread).
    /// </summary>
    public static long WholeBytes(string package)
    {
        if (!Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(package)) return WholeOrganPack.BytesWithSamples(package);
        var key = (package, System.IO.File.GetLastWriteTimeUtc(package));
        lock (_composedBytes) if (_composedBytes.TryGetValue(key, out long known)) return known;
        long bytes;
        try { bytes = WholeOrganPack.ComposedBytes(package, OrganFileOf(package)); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or FormatException or ArgumentException)
        {
            AudioLoadLog.AppendError("byte della composizione non contati " + package, ex);
            return 0;
        }
        lock (_composedBytes) _composedBytes[key] = bytes;
        return bytes;
    }

    /// <summary>The organ's package (.ripieno): the one it was unpacked from, else the one in the cache folder; null when there is none yet.</summary>
    public static string? PackageOf(string organPath)
    {
        organPath = OrganFileOrSelf(organPath);
        // A package that cannot be unpacked is still its own package: never read it as an .organ text
        if (IsPackage(organPath)) return System.IO.File.Exists(organPath) ? organPath : null;
        if (WholeOrganPack.PackageNextTo(organPath) is { } source) return System.IO.File.Exists(source) ? source : null;
        try
        {
            string name = new Ripieno.Core.Parsing.Go.OdfReader().Read(organPath).ChurchName;
            using var pack = WholeOrganPack.FindIn(PackageFolders(), organPath, name, out string path);
            return pack != null ? path : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static string? TakeNextPackageFolder()
    {
        string? folder = NextPackageFolder;
        NextPackageFolder = null;
        return folder;
    }

    private static bool IsPackage(string path) => path.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The .organ to read for <paramref name="path"/>: a package's own, unpacked as a load would (quick when it already is).
    /// A library card is the .ripieno itself. 9 Nov 2026 the card and the loading page, 10 Nov 2026 the cache size on the load
    /// settings page read it as an .organ text, holding the whole package and more in memory (Litomysl, 3.5 GB package: Ripieno
    /// at 6 -> 11 GB in a minute with no organ loaded, still growing during the load, which then ran out of RAM half way).
    /// </summary>
    public static string OrganFileOf(string path) =>
        IsPackage(path) ? WholeOrganPack.Unpack(path, WorkFolder)
        // A composition (28 Nov 2026) is written as a working .organ that reads its samples from the caches of its sources
        : Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path) ? Ripieno.Player.Engine.Loading.Composition.CompositionBuilder.Unpack(path, WorkFolder)
        : path;

    /// <summary><see cref="OrganFileOf"/>, or the package itself when it cannot be unpacked.</summary>
    private static string OrganFileOrSelf(string path)
    {
        try { return OrganFileOf(path); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException) { return path; }
    }

    /// <summary>Empties the measures and compressed tails of every organ; the packages (.ripieno) stay.</summary>
    public static void ClearCache() => SampleCache.Clear(WorkFolder);

    /// <summary>Empties one organ's cache.</summary>
    public static void ClearCache(string organPath)
    {
        organPath = OrganFileOrSelf(organPath);
        if (IsPackage(organPath)) return;   // not unpackable: the package is the organ, nothing else to empty
        // An organ opened from a package has nothing else to be made again from: the package stays
        string? package = WholeOrganPack.PackageNextTo(organPath) == null ? PackageOf(organPath) : null;
        SampleCache.Clear(WorkFolder, organPath);
        try { if (package != null) System.IO.File.Delete(package); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("pacchetto non cancellato " + package, ex); }
    }

    public async Task LoadAsync(string organPath, IProgress<LoadProgress> progress, CancellationToken cancel)
    {
        using var doing = LastSession.During("carica l'organo");
        // The organ before gives its memory back first: the free RAM shown with the microphones is then the real one
        await UnloadAndFreeAsync(cancel);
        LastSession.Note(organ: System.IO.Path.GetFileName(organPath));   // after the unloading, which empties the name (30 Dec 2026: «organo «»» in a report)
        AudioLoadLog.AppendMemory("prima del caricamento");
        var odf = await Task.Run(() => OrganLoader.ReadOdf(organPath), cancel);
        var plan = await Task.Run(() => MicrophoneSelection.Labels(odf), cancel);
        var load = Settings.LoadFor(organPath);
        LeftOutMicrophones? leftOut = null;
        if (plan != null)
        {
            // The loading page chose them; an organ never asked (one used before the page existed) gets the first microphone
            load.Microphones = plan.Complete(load.Microphones);
            leftOut = MicrophoneSelection.Apply(odf, load.Microphones);
        }

        bool fullResolution = load.FullResolution;
        bool mono = load.LoadStereoAsMono;
        var compression = load.Compression() with
        {
            CacheFolder = WorkFolder,
            PackageFolders = PackageSearch(TakeNextPackageFolder()),
            OnMemoryShort = TellWhenMemoryShort,
            WholeOrganCache = load.WholeOrganCache,
            // Choices saved on a PC with more cores travel with the organ's package: here they load it whole
            OnDemand = load.OnDemand && Ripieno.Player.Engine.Loading.DemandSamples.Possible,
        };
        // The background analysis outlives the load: it gets a token of its own, so unloading the organ stops it
        var work = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        LoadedOrgan loaded;
        try
        {
            loaded = await Task.Run(() => OrganLoader.Load(organPath, odf, progress, work.Token, fullResolution, mono, compression, leftOut,
                backgroundAnalysis: true, farMicrophone: load.FarMicrophone,
                // The tuning the organ will play with, into its samples (the user's choice, off by default): Sound.Baking
                bake: Settings.Baking ? Temperaments.ByName(Settings.OrganAudios.TryGetValue(organPath, out var tuned) ? tuned.Temperament : null, organPath, WorkFolder) : null), cancel);
            cancel.ThrowIfCancellationRequested();
            await MeasureLevelOnceAsync(loaded, work.Token);
            cancel.ThrowIfCancellationRequested();
        }
        catch
        {
            work.Cancel();
            throw;
        }
        _work = work;

        var organ = new OrganController(loaded.Odf, _sink,
            (t, on) => _sink.Target?.SetTremulant(t, on),
            (w, g) => _sink.Target?.SetWindchestGain(w, g),
            (w, c) => _sink.Target?.SetWindchestClosed(w, c));
        foreach (var d in organ.EveryDrawstop) d.StateChanged += moved => { SoundStopAction(moved); RaiseStateChanged(); };
        foreach (var m in organ.Manuals) m.KeyChanged += (_, _) => StateChanged?.Invoke();

        // The engine plays at the rate of this organ's samples when the card's is another (EngineRates): made again for it,
        // before the organ is given to it. Nobody is playing: the organ before is gone and this one is not there yet.
        Audio.OrganRate = EngineRates.Of(loaded.Sound);
        if (Audio.WantsAnotherEngineRate)
        {
            StartAudio();
            if (Engine is { } made)
            {
                string said = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"organo registrato a {Audio.OrganRate} Hz, scheda a {Audio.CardRate} Hz: il motore suona a {made.SampleRate} Hz");
                if (made.SampleRate != Audio.CardRate) said += " e il suono finito è portato alla frequenza della scheda una volta sola";
                AudioLoadLog.AppendNote("frequenza del motore", said);
            }
        }
        Engine?.SetOrgan(loaded.Sound);
        organ.PlayThrough(Engine);
        organ.ReadAhead(loaded.Sound);
        lock (organ.Sync)
        {
            organ.Start();
            organ.AddedCouplersInUse = Settings.ViewFor(organPath).CouplerBar;
        }
        CombinationStore.Attach(organ, organPath);

        Loaded = loaded;
        _performance.Hold();
        LoadVoicing(loaded);
        Organ = organ;
        ApplyOrganAudio();
        _ = EnrichWhenAnalysedAsync(loaded);
        _manualMidi = Settings.ManualBindingsFor(organPath, organ.Manuals.Count, loaded.Odf.HasPedals);
        _enclosureMidi = Settings.EnclosureBindingsFor(organPath, organ.EnclosureCount);
        LoadControlMidi(organPath);
        LoadVolumeMidi(organPath);
        RouteMidi();
        // An organ opened from a package is listed by its package, the file the user chose
        Settings.TouchRecent(WholeOrganPack.PackageNextTo(organPath) ?? organPath, string.IsNullOrWhiteSpace(organ.Name) ? System.IO.Path.GetFileNameWithoutExtension(organPath) : organ.Name);
        Settings.Save();
        RaiseStateChanged();
    }

    /// <summary>
    /// The sound is analysed in the background while the organ is already played: the automatic enrichment
    /// (reverb, stereo) is chosen once the analysis is in, unless another organ took its place meanwhile.
    /// </summary>
    private async Task EnrichWhenAnalysedAsync(LoadedOrgan loaded)
    {
        try { await loaded.AnalysisTask; }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            // Fire-and-forget from LoadAsync: without this the failure would surface nowhere and the organ would stay unenriched
            AudioLoadLog.AppendError("analisi del suono", ex);
            return;
        }
        if (!ReferenceEquals(Loaded, loaded)) return;
        // 15 Nov 2026, user on Strassburg: stops drawn and played at once, ~10 s later the simulated far microphone and the
        // enrichment came in under the hands = the volume rose while playing. What the analysis brings waits for a silence.
        await WaitForSilenceAsync(loaded);
        if (!ReferenceEquals(Loaded, loaded)) return;
        if (loaded.MicrophoneSimulation != null) Engine?.SetMicrophoneSimulation(loaded.Sound, loaded.MicrophoneSimulation);
        ApplyEnrichment(loaded);
        ApplyOrganAudio();
        Settings.Save();   // decided once: kept even if nothing else is saved before the program closes
        RaiseStateChanged();
        _levelWork = MeasureLevelAsync(loaded, _work?.Token ?? default);
    }

    /// <summary>
    /// Returns once no pipe has sounded for <see cref="SilenceBeforeChange"/> (or the organ is gone). A blower is no
    /// pipe: waited for, an organ with its own (Azzio) never got its enrichment nor its repairs (27 Dec 2026).
    /// </summary>
    private async Task WaitForSilenceAsync(LoadedOrgan loaded)
    {
        var quietSince = DateTime.UtcNow;
        while (ReferenceEquals(Loaded, loaded) && Engine is { } engine)
        {
            if (engine.NotesSounding > 0) quietSince = DateTime.UtcNow;
            else if (DateTime.UtcNow - quietSince >= SilenceBeforeChange) return;
            await Task.Delay(200);
        }
    }

    private static readonly TimeSpan SilenceBeforeChange = TimeSpan.FromSeconds(1.5);

    private Task? _levelWork;

    /// <summary>
    /// The level this organ plays at until it is unloaded (<see cref="OrganLevel"/>), fixed when it is loaded: the volume
    /// never moves under the player's hands (11 Nov 2026, the user: a level that arrives some seconds later is a step).
    /// </summary>
    private double _sessionTrimDb;

    /// <summary>
    /// The first time an organ is loaded its level is measured before it can be played, as the last moment of the loading
    /// (every core is free then); from the second time on the level kept with the organ's settings is there at once.
    /// </summary>
    private async Task MeasureLevelOnceAsync(LoadedOrgan loaded, CancellationToken cancel)
    {
        var audio = Settings.AudioFor(loaded.OrganPath);
        if (audio.MeasuredRmsDb == null || audio.MeasuredFullDb == null || audio.MeasuredStopWay < OrganLevel.ReferenceStopWay)
        {
            int rate = Engine?.SampleRate ?? Settings.ExpectedRate;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            // Samples read on demand: the ones the chord plays are decoded for the measure and given back (nothing plays yet)
            var (full, one) = await Task.Run(() => (
                OrganLevel.FullOrganLevel(loaded.Odf, loaded.Sound, rate, cancel: cancel, mixThreads: 0, decodeOnDemand: true),
                OrganLevel.ReferenceStopLevel(loaded.Odf, loaded.Sound, rate, cancel: cancel, mixThreads: 0, decodeOnDemand: true)), cancel);
            if (full.Measured)
            {
                Keep(audio, full, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $", misurato in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} s prima di suonare"));
                // The yardstick of one stop: half of the level played (OrganLevel.EvenTrimDb)
                audio.MeasuredStopDb = one.Stop != null ? OrganLevel.FullRmsDb(one.Level.Rms) : null;
                audio.MeasuredStopWay = OrganLevel.ReferenceStopWay;
                if (one.Stop != null) AudioLoadLog.AppendNote("livello dell'organo", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"registro di riferimento «{one.Stop}» da solo a {audio.MeasuredStopDb:+0.0;-0.0} dBFS di media al volume normale, {audio.MeasuredRmsDb - audio.MeasuredStopDb:0.0} dB sotto l'organo pieno"));
            }
        }
        _sessionTrimDb = LevelTrimDb(audio);
    }

    /// <summary>The one place that turns a measure of the full organ into what is kept with the organ (and says it in audio-log).</summary>
    private void Keep(OrganAudio audio, OrganLevel.FullOrgan full, string when)
    {
        audio.MeasuredTrimDb = Math.Round(OrganLevel.TrimDb(full.Peak), 1);
        audio.MeasuredFullDb = OrganLevel.FullDb(full.Peak);
        audio.MeasuredRmsDb = OrganLevel.FullRmsDb(full.Rms);
        AudioLoadLog.AppendNote("livello dell'organo", LevelText(audio) + when);
    }

    /// <summary>«Stesso volume per tutti gli organi» changed: the organ open takes its correction at once (asked for, not a surprise).</summary>
    public void ApplyLevelRule()
    {
        if (OrganAudio is { } audio) _sessionTrimDb = LevelTrimDb(audio);
        ApplyOrganAudio();
        VolumeChanged?.Invoke(VolumeDb);   // one volume for all, or each organ's own: the sliders show the one that counts now
    }

    /// <summary>The correction this organ plays at, dB (<see cref="OrganLevel.PlayTrimDb"/>): the same loudness for all, or the older way.</summary>
    public double LevelTrimDb(OrganAudio audio) =>
        OrganLevel.PlayTrimDb(Settings.SameLevelForAll, audio.MeasuredFullDb, audio.MeasuredRmsDb, audio.MeasuredTrimDb, audio.MeasuredStopDb);
    private string LevelText(OrganAudio audio) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"organo pieno a {audio.MeasuredFullDb:+0.0;-0.0} dBFS di picco e {audio.MeasuredRmsDb:+0.0;-0.0} dBFS di media al volume normale, correzione {LevelTrimDb(audio):+0.0;-0.0} dB ({(Settings.SameLevelForAll ? "stesso volume per tutti gli organi" : "solo abbassato se serve")})");
    /// <summary>
    /// While the organ is played its level is measured again on a slow background thread (now with the simulated
    /// microphones, and whatever the loading settings have become) and only kept for the NEXT load: the organ sounding
    /// stays at the level it was loaded with.
    /// </summary>
    private async Task MeasureLevelAsync(LoadedOrgan loaded, CancellationToken cancel)
    {
        int rate = Engine?.SampleRate ?? Settings.ExpectedRate;
        OrganLevel.FullOrgan full;
        try
        {
            full = await Task.Run(() =>
            {
                var thread = Thread.CurrentThread;
                var before = thread.Priority;
                thread.Priority = ThreadPriority.BelowNormal;   // never in the way of the organ being played
                try { return OrganLevel.FullOrganLevel(loaded.Odf, loaded.Sound, rate, loaded.MicrophoneSimulation, cancel); }
                finally { thread.Priority = before; }
            }, cancel);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("livello dell'organo", ex);
            return;
        }
        var audio = OrganAudio;
        if (!ReferenceEquals(Loaded, loaded) || audio == null || !full.Measured) return;
        // A level that hardly moved stays as it is
        if (audio.MeasuredFullDb is { } peakDb && audio.MeasuredRmsDb is { } rmsDb && OrganLevel.FullRmsDb(full.Rms) is { } newRms
            && OrganLevel.FullDb(full.Peak) is { } newPeak && Math.Abs(peakDb - newPeak) < 0.5 && Math.Abs(rmsDb - newRms) < 0.5) return;
        Keep(audio, full, " dal prossimo caricamento (ora resta com'è)");
        Settings.Save();
        RaiseStateChanged();
    }

    public void Unload()
    {
        LastSession.Note(organ: "");
        StopHymn();   // a canto on the stand goes with its organ (a psalm waiting held every page on the next one)
        StopSong();
        _song = null;
        _parkedSong = null;
        BarPieceName = "";
        var organ = Organ;
        if (organ != null) lock (organ.Sync) organ.ReleaseAllKeys();
        Engine?.AllNotesOff();
        if (Loaded != null)
        {
            Engine?.SetMicrophoneSimulation(Loaded.Sound, null);
            Engine?.ClearOrgan();
            Loaded.PackWriter?.Abandon(); // stops holding the samples; the next load makes the cache again
            Loaded.Demand?.Dispose();      // the decoders stop and the package is let go
            // Its analysis may still be walking the samples: stopped here, waited for in FreeOrganMemory
            _work?.Cancel();
            _work = null;
            _left = new WeakReference<LoadedOrgan>(Loaded);
            _leftWork = [Loaded.AnalysisTask, .. Loaded.PackWriter is { } writer ? new Task[] { writer.Finished } : [],
                .. _levelWork is { } level ? new[] { level } : []];
            _levelWork = null;
        }
        organ?.PlayThrough(null);
        Organ = null;
        Loaded = null;
        _performance.Release();
        _stopSound = null;   // the next organ's console tells its own
        RouteMidi();
        // The volume of the top bar is kept per organ but not written at every step of the slider: written on leaving it
        Settings.Save();
    }

    private readonly PerformanceHold _performance = new();
    private CancellationTokenSource? _work;
    private WeakReference<LoadedOrgan>? _left;

    /// <summary>Physical memory of this program just before the last organ loaded, the one before it freed: Ripieno with no organ.</summary>
    private long _withoutOrgan;

    /// <summary>
    /// Unloads the organ and gives all its memory back to the system, waiting for it. 13 Dec 2026, user: «quando andiamo nella
    /// home e carichiamo un organo, dal momento che scegliamo un organo devi liberare la ram»: called as soon as an organ is
    /// chosen from the home page, before its loading settings are measured, and by every load.
    /// </summary>
    public async Task UnloadAndFreeAsync(CancellationToken cancel = default)
    {
        bool had = Loaded != null;
        Unload();
        await Task.Run(FreeOrganMemory, cancel);
        _withoutOrgan = Environment.WorkingSet;
        if (had) RaiseStateChanged();
    }

    /// <summary>
    /// RAM an organ about to load may have: free now, plus all the organ loaded now gives back when it leaves (LoadAsync
    /// frees it first). Not only its sample starts: the samples played whole meanwhile and the rest it holds too (13 Dec
    /// 2026: with Buckeburg Surround Demo loaded, Litomysl at 1 GB was refused with «2,2 GB utilizzabili»). Since 0.9.132
    /// the window unloads the organ before it asks, so the second part counts only for who asks with an organ loaded.
    /// </summary>
    public long FreeForNextOrgan()
    {
        long free = SystemMemory.AvailableBytes();
        if (Loaded is not { } loaded) return free;
        long givesBack = _withoutOrgan > 0 ? Environment.WorkingSet - _withoutOrgan : 0;
        return free + Math.Max(loaded.SampleBytes, givesBack);
    }
    private Task[]? _leftWork;

    /// <summary>
    /// Gives back the memory of the organ just unloaded before the next one measures what is free: the audio
    /// thread lets go of its samples at its next block, then a full collection returns them to Windows.
    /// </summary>
    private void FreeOrganMemory()
    {
        for (int i = 0; i < 50 && Engine?.OrganPending == true; i++) Thread.Sleep(10);
        // The background work of the organ that left (analysis, package writer) holds its samples until its threads have
        // stopped: collecting before that frees nothing (10 Nov 2026, the next organ started with 7.6 GB of the old one)
        var work = Interlocked.Exchange(ref _leftWork, null); // not kept: a task holds the organ through its closure
        bool stopped = true;
        if (work != null)
        {
            try { stopped = Task.WaitAll(work, TimeSpan.FromSeconds(15)); }
            catch (AggregateException) { } // cancelled or failed: stopped all the same
        }
        Ripieno.Player.Engine.Loading.SystemMemory.GiveBack(aggressive: true);
        // A thread on its way out may hold it for an instant more, and 450 MB stayed until the next organ (29 Dec 2026, two closings
        // out of five; a dump taken then finds no holder any more): looked at again for a moment, only when it is still there
        for (int i = 0; i < 15 && StillHeld(); i++)
        {
            Thread.Sleep(200);
            Ripieno.Player.Engine.Loading.SystemMemory.GiveBack(aggressive: true);
        }
        if (StillHeld())
            AudioLoadLog.AppendNote("organo precedente ancora in memoria",
                (Engine?.OrganPending == true ? "la scheda audio non lo ha ancora lasciato; " : "")
                + (stopped ? "" : "la sua analisi non si è fermata in 15 s; ") + "qualcosa lo tiene ancora");
        _left = null;
    }

    // Apart, so that no frame waiting above keeps the organ it asks about
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private bool StillHeld() => _left?.TryGetTarget(out _) == true;

    public IReadOnlyList<MidiBinding> ManualMidi => _manualMidi;
    public IReadOnlyList<EnclosureMidiBinding> EnclosureMidi => _enclosureMidi;

    public void SetManualMidi(int manual, MidiBinding binding)
    {
        if (Loaded == null || (uint)manual >= (uint)_manualMidi.Length) return;
        var copy = _manualMidi.ToArray();
        copy[manual] = binding;
        _manualMidi = copy;
        Settings.ManualMidi[Loaded.OrganPath] = copy;
        Settings.Save();
        RouteMidi();
        Do(o => o.ReleaseAllKeys());
    }

    /// <summary>
    /// The keyboards saved in the general settings for one layout (15 Nov 2026, user: «quando vado nell'organo non sono
    /// configurate»): they now win over what each organ of that layout had kept, and reach the organ already loaded.
    /// </summary>
    public bool ApplyGlobalManualMidi(int manualCount, bool hasPedals, MidiBinding[] bindings)
    {
        string key = PlayerSettings.GlobalKey(manualCount, hasPedals);
        // One console only: the user's keyboards; the layout last chosen replaces any other
        Settings.GlobalManualMidi.Clear();
        Settings.GlobalManualMidi[key] = bindings.ToArray();
        // Every organ follows the general keyboards from now on (also those of another layout, through FromGlobal)
        Settings.ManualMidi.Clear();
        bool applied = Loaded != null && Organ != null && Settings.FromGlobal(Organ.Manuals.Count, Loaded.Odf.HasPedals) is { } mine;
        if (applied)
        {
            _manualMidi = Settings.FromGlobal(Organ!.Manuals.Count, Loaded!.Odf.HasPedals)!;
            RouteMidi();
            Do(o => o.ReleaseAllKeys());
        }
        Settings.Save();
        return applied;
    }

    /// <summary>The organ loaded forgets its own keyboards (Impostazioni organo › Tastiere › «Dimentica»): the general console again.</summary>
    public void ForgetOrganManualMidi()
    {
        if (Loaded == null || Organ == null) return;
        Settings.ManualMidi.Remove(Loaded.OrganPath);
        _manualMidi = Settings.ManualBindingsFor(Loaded.OrganPath, Organ.Manuals.Count, Loaded.Odf.HasPedals);
        Settings.Save();
        RouteMidi();
        Do(o => o.ReleaseAllKeys());
    }

    public void SetEnclosureMidi(int enclosure, EnclosureMidiBinding binding)
    {
        if (Loaded == null || (uint)enclosure >= (uint)_enclosureMidi.Length) return;
        var copy = _enclosureMidi.ToArray();
        copy[enclosure] = binding;
        _enclosureMidi = copy;
        Settings.EnclosureMidi[Loaded.OrganPath] = copy;
        Settings.Save();
    }

    /// <summary>
    /// While a "press a key" dialog is open the messages go to it first; when it returns true
    /// the organ does not play them. Called on the MIDI thread.
    /// </summary>
    public void StartLearning(Func<MidiMessage, bool> learner) { _learner = learner; RouteMidi(); }
    public void StopLearning() { _learner = null; RouteMidi(); }

    /// <summary>
    /// Tells the MIDI router (<see cref="MidiInput.Route"/>, the one owner of «which manual plays a note») the organ,
    /// its keyboards and the transposer, and whether a listener must hear the notes before they sound. Called wherever
    /// one of them changes.
    /// </summary>
    private void RouteMidi()
    {
        Midi.Route(Organ, _manualMidi, Settings.TransposeSemitones, OneKeyboardHelps());
        Midi.Hold(_learner != null || _intercept != null);
    }

    /// <summary>Runs an action on the organ under its lock, then lets the console redraw.</summary>
    public void Do(Action<OrganController> action)
    {
        var organ = Organ;
        if (organ == null) return;
        lock (organ.Sync) action(organ);
    }

    /// <summary>
    /// Sets the transposer (-12..+12 semitones). Held keys are released first: their note-offs
    /// would otherwise land on other keys and leave notes hanging, so GrandOrgue does the same.
    /// </summary>
    /// <returns>False when refused: a canto of the Liturgia or the Canti is under way (see <see cref="TransposeHeld"/>).</returns>
    public bool SetTranspose(int semitones)
    {
        semitones = Math.Clamp(semitones, -12, 12);
        if (semitones == Settings.TransposeSemitones) return true;
        if (TransposeHeld) return false;
        Settings.TransposeSemitones = semitones;
        RouteMidi();
        // The piece playing (Prove, the bar) forgets the keys it held too: its count of them would stay up and the same
        // notes would not sound again until their note-off
        Do(o => { new SongTarget(this).ReleaseAll(); o.ReleaseAllKeys(); });
        Settings.Save();
        RaiseStateChanged();
        return true;
    }

    /// <summary>
    /// The piece on the stand is a canto of the Liturgia or the Canti: the transposer never moves it (19 Dec 2026, review #5,
    /// user: «su liturgia spento … ok mai da canti»; in Prove it does, «si può voler abbassare durante le prove»). A canto
    /// has its own transposition, saved with it: the key rehearsed with the choir. The transposer is for the organist's hands.
    /// </summary>
    private bool CantoOnStand => _hymn != null && HymnOrigin is HymnOrigin.Liturgy or HymnOrigin.Canti;

    /// <summary>The semitones added to the notes of the piece that plays by itself.</summary>
    internal int SongTranspose => CantoOnStand ? 0 : Settings.TransposeSemitones;

    /// <summary>The transposer cannot change now: setting it lets every key go, and that would cut the chord of the canto under way.</summary>
    public bool TransposeHeld => CantoOnStand && StandPieceStarted;

    public void Panic()
    {
        // The piece playing by itself forgets the keys it held too (19 Dec 2026, review #12): its count of them stayed up
        // and the same notes were mute until their written release, holes in the chords of the canto going on
        Do(o =>
        {
            new SongTarget(this).ReleaseAll();
            o.ReleaseAllKeys();
            Engine?.AllNotesOff();
            // What sounds with no key held, the recorded blower, goes on (24 Dec 2026, seen in the film of the commands: it
            // stayed silent until the organ was loaded again)
            foreach (int pipe in o.SoundingPipes()) Engine?.PipeOn(pipe);
        });
    }

    private void OnMidi(MidiMessage m)
    {
        MidiActivity?.Invoke(m);
        if (_learner?.Invoke(m) == true) return;
        if (Intercept?.Invoke(m) == true) return;   // «Scrivi»: its command keys and taught keys do not sound
        // The notes and «all notes off» were played by the router on the driver's thread; what a listener held back
        // and did not take is played now
        if (!m.Played) Midi.Play(m);
        var organ = Organ;
        if (organ == null) return;
        lock (organ.Sync)
        {
            organ.RaiseNativeKeys();   // the keys the router moved: lights, recorder
            DispatchControls(organ, m);
            if (m.Kind == MidiKind.Controller && m.Data1 is not (120 or 123))
            {
                MoveVolumes(m);
                var enclosures = _enclosureMidi;
                for (int e = 0; e < enclosures.Length && e < organ.EnclosureCount; e++)
                    if (enclosures[e].Matches(m.Device, m.Channel, m.Data1))
                    {
                        organ.SetEnclosure(e, m.Data2);
                        RaiseStateChanged();
                    }
            }
        }
    }

    private static void ResendState(OrganController organ, SoundEngine engine)
    {
        foreach (var t in organ.Tremulants) engine.SetTremulant(t.Index, t.IsEngaged);
        for (int w = 0; w < organ.Odf.WindchestGroups.Count; w++)
        {
            engine.SetWindchestGain(w, organ.WindchestGain(w));
            engine.SetWindchestClosed(w, organ.WindchestClosed(w));
        }
        // The blower and the other drawn effect stops: the new engine has never heard them start
        foreach (int pipe in organ.SoundingPipes()) engine.PipeOn(pipe);
    }

    public void Dispose()
    {
        _deviceWatcher.Dispose();
        _performance.Dispose();
        Midi.Dispose();
        Audio.Dispose();
        Settings.Save();
    }

    /// <summary>The organ keeps one sink for its whole life; the engine behind it changes when audio restarts.</summary>
    private sealed class ForwardingSink : IPipeSink
    {
        public SoundEngine? Target;
        public void PipeOn(int pipe) => Target?.PipeOn(pipe);
        public void PipeOff(int pipe) => Target?.PipeOff(pipe);
    }
}
