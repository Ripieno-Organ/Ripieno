using System.Diagnostics;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>
/// An organ loaded the way the player loads it (same loader, same choices as its loading page), and sound engines
/// that render it offline: no audio card, blocks asked for as fast as the CPU makes them.
/// </summary>
internal sealed class OrganRig
{
    /// <summary>The rate of the card the checks stand for; `--hz` sets another (a set played at its own rate).</summary>
    public static int Rate { get; set; } = 48000;

    private readonly CheckOptions _options;

    private OrganRig(CheckOptions options, LoadedOrgan loaded)
    {
        _options = options;
        Loaded = loaded;
        Ranks = new OrganRanks(loaded.Odf);
    }

    public LoadedOrgan Loaded { get; }
    public OrganRanks Ranks { get; }

    public static OrganRig Load(CheckOptions o, Report report)
    {
        Console.WriteLine($"Caricamento di {o.OrganPath}…");
        long before = Process.GetCurrentProcess().PrivateMemorySize64;
        var clock = Stopwatch.StartNew();
        var odf = OrganLoader.ReadOdf(o.OrganPath);
        // An organ copied by "estrai" has the files of a few stops only: the others become silent pipes, not missing files
        int left = Extract.IsExtract(o.OrganPath) ? Extract.SilenceMissing(o.OrganPath, odf) : 0;
        if (left > 0) Console.WriteLine($"Organo di prova: {left} canne senza file rese mute.");
        double odfSeconds = clock.Elapsed.TotalSeconds;
        var plan = MicrophoneSelection.Plan(o.OrganPath, odf);
        double planSeconds = clock.Elapsed.TotalSeconds - odfSeconds;
        LeftOutMicrophones? leftOut = null;
        Dictionary<string, MicMode>? mics = null;
        if (plan != null)
        {
            mics = plan.Complete(o.AllMicrophones ? plan.Labels.ToDictionary(l => l, _ => MicMode.Real) : null);
            // «Lontano» against the real far microphones: all of them real in memory, to compare with
            if (o.Command == "microfoni" && (o.FarMicrophone || o.Recipe)) mics = plan.Labels.ToDictionary(l => l, _ => MicMode.Real);
            else if (o.SoloMicrophone) mics = plan.Labels.Select((l, i) => (l, i == 0 ? MicMode.Real : MicMode.Off)).ToDictionary(x => x.l, x => x.Item2);
            leftOut = MicrophoneSelection.Apply(odf, mics);
        }
        var compression = new SampleCompression(o.Compression, o.Kbps) { CacheFolder = o.CacheFolder, WholeOrganCache = o.CacheFolder != null, ReserveBytes = (long)(o.ReserveGb * 1073741824), OnDemand = o.OnDemand };
        int lastShown = -1;
        var progress = new Progress<LoadProgress>(p =>
        {
            int pct = (int)(p.Fraction * 10) * 10;
            if (pct == lastShown) return;
            lastShown = pct;
            Console.WriteLine($"  {pct}% · {p.FilesDone}/{p.FilesTotal} file · {p.BytesLoaded / 1048576} MB");
        });
        double beforeLoad = clock.Elapsed.TotalSeconds;
        var loaded = OrganLoader.Load(o.OrganPath, odf, progress, default, o.Bits >= 24, o.Mono, compression, leftOut, farMicrophone: o.FarMicrophone && !(o.Command == "microfoni" && plan != null),
            bake: o.Bake ? Temperaments.ByName(o.Temperament) : null);
        double loadSeconds = clock.Elapsed.TotalSeconds - beforeLoad;
        loaded.AnalysisTask.Wait();
        clock.Stop();
        // Where the time outside the loader's own steps goes: the .organ read, the microphone plan, Load beyond its timed steps, the background analysis waited for here
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"  fuori dai passi: file organo {odfSeconds:0.00} s, piano microfoni {planSeconds:0.00} s, Load {loadSeconds:0.00} s, attesa analisi in sottofondo {clock.Elapsed.TotalSeconds - beforeLoad - loadSeconds:0.00} s"));
        if (loaded.PackWritten is { } pack)
        {
            var writing = Stopwatch.StartNew();
            pack.Wait();
            Console.WriteLine($"  cache organo scritta: altri {writing.Elapsed.TotalSeconds:F1} s dopo il caricamento");
        }
        GC.Collect();
        long after = Process.GetCurrentProcess().PrivateMemorySize64;

        var rig = new OrganRig(o, loaded);
        int pipes = loaded.Sound.Pipes.Count(p => p != null);
        report.Section("load", new
        {
            seconds = Math.Round(clock.Elapsed.TotalSeconds, 2),
            timings = loaded.Timings?.ToString(),
            sampleMegabytes = loaded.SampleBytes / 1048576,
            processMegabytesAdded = (after - before) / 1048576,
            manuals = loaded.Odf.Manuals.Count,
            stops = loaded.Odf.Manuals.Sum(m => m.Stops.Count),
            ranks = rig.Ranks.Ranks.Count,
            pipesWithSound = pipes,
            pipesTotal = rig.Ranks.TotalPipes,
            microphones = mics,
            syntheticBlower = !loaded.Sound.OwnBlower,
            compressedFiles = loaded.CompressedFiles,
            missingFiles = loaded.MissingFiles,
            brokenFiles = loaded.BrokenFiles,
            warnings = loaded.Warnings,
            analysis = loaded.Analysis?.ToString(),
        });
        // A Fourier organ: what the loading settings page counts for the tables of its live pipes, to set beside «processo +»
        string liveLine = "";
        if (rig.Ranks.Ranks.Any(r => r.Rank.Pipes.Any(p => LiveStops.IsLive(p.SamplePath))))
        {
            long tables = MicrophoneSelection.Measure(o.OrganPath, loaded.Odf).LiveBytes(mics ?? new Dictionary<string, MicMode>());
            liveLine = $"; tabelle delle canne dal vivo, come le conta la pagina di caricamento: {tables / 1048576:N0} MB (.NET: in uso {GC.GetTotalMemory(false) / 1048576:N0} MB, impegnati {GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576:N0} MB)";
        }
        report.Text("Caricamento", [
            $"- Tempo: {clock.Elapsed.TotalSeconds:0.0} s ({loaded.Timings})",
            $"- Campioni in memoria: {loaded.SampleBytes / 1048576:N0} MB (processo +{(after - before) / 1048576:N0} MB)" + (loaded.Demand != null ? " — su richiesta: solo l'inizio di ogni campione" : "") + liveLine,
            $"- Tastiere {loaded.Odf.Manuals.Count}, registri {loaded.Odf.Manuals.Sum(m => m.Stops.Count)}, ranghi {rig.Ranks.Ranks.Count}, canne con suono {pipes} di {rig.Ranks.TotalPipes}",
            mics == null ? "- Microfoni: set con un solo microfono" : "- Microfoni: " + string.Join(", ", mics.Select(m => $"{m.Key} ({m.Value})")),
            !loaded.Sound.OwnBlower ? "- Motore: il set non ne ha uno, c'è quello sintetico di Ripieno (suona se acceso in Impostazioni)" : "- Motore: quello del set",
            loaded.Sound.Wind is { } ownWind ? "- Vento: quello dell'organo (i suoi compartimenti); " + ownWind.Describe()
                : loaded.Odf.Wind != null ? "- Vento: classico; l'organo porta i suoi dati ma nessun compartimento che cala alimenta canne" : "- Vento: classico (l'organo non porta i suoi dati)",
            loaded.Baked is { } baked ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"- Cottura dell'accordatura «{Temperaments.ByName(o.Temperament).Name}»: {baked.Samples} campioni cotti di {baked.Asked} che non erano all'altezza della loro canna, in {baked.Seconds:0.00} s{(baked.AtRead ? " di lavoro dei fili dentro la lettura" : "")}; in memoria {baked.BytesBefore / 1048576:N0} -> {baked.BytesAfter / 1048576:N0} MB")
                : o.Bake ? "- Cottura: chiesta, non fatta (l'organo è letto su richiesta, dove non si cuoce; oppure la libreria del motore non la sa fare, o la cache si sta scrivendo ora: al prossimo caricamento)" : "- Cottura: non chiesta",
            $"- File mancanti {loaded.MissingFiles.Count}, illeggibili {loaded.BrokenFiles.Count}, avvisi del file organo {loaded.Warnings.Count}",
            $"- Analisi del set: {loaded.Analysis?.ToString() ?? "non fatta"}",
            !rig.FullOrganLevel.Measured ? "- Livello: non misurato (nessun suono)"
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"- Livello: organo pieno a {OrganLevel.FullDb(rig.FullOrganLevel.Peak):+0.0;-0.0} dBFS di picco e {OrganLevel.FullRmsDb(rig.FullOrganLevel.Rms):+0.0;-0.0} dBFS di media al volume normale (-12 dB), correzione {rig.LevelTrimDb:+0.0;-0.0} dB per lo stesso volume di tutti gli organi (solo abbassando: {OrganLevel.TrimDb(rig.FullOrganLevel.Peak):+0.0;-0.0} dB){(o.Level ? ", applicata" : " (--livello la applica)")}, misura {rig.LevelSeconds:0.00} s"),
            rig.ReferenceStop is { Stop: { } stop, Level: var one }
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"- Registro di riferimento: «{stop}» da solo a {OrganLevel.FullRmsDb(one.Rms):+0.0;-0.0} dBFS di media al volume normale, {OrganLevel.FullRmsDb(rig.FullOrganLevel.Rms) - OrganLevel.FullRmsDb(one.Rms):0.0} dB sotto l'organo pieno")
                : "- Registro di riferimento: nessun Principale 8' (né altro 8') sui manuali; registri: "
                  + string.Join(" | ", rig.Loaded.Odf.Manuals.Select(m => string.Join(", ", m.Stops.Select(s => s.Name)))),
        ]);

        if (loaded.MissingFiles.Count > 0) report.Add(Verdict.Fail, "caricamento", $"{loaded.MissingFiles.Count} campioni mancanti, es. {loaded.MissingFiles[0]}");
        if (loaded.BrokenFiles.Count > 0) report.Add(Verdict.Fail, "caricamento", $"{loaded.BrokenFiles.Count} campioni illeggibili, es. {loaded.BrokenFiles[0]}");
        if (loaded.Warnings.Count > 0) report.Add(Verdict.Warn, "caricamento", $"{loaded.Warnings.Count} avvisi sul file organo, es. {loaded.Warnings[0]}");
        if (pipes == 0) report.Add(Verdict.Fail, "caricamento", "nessuna canna ha un suono");
        else report.Add(Verdict.Ok, "caricamento", $"{pipes} canne in {clock.Elapsed.TotalSeconds:0.0} s, {loaded.SampleBytes / 1048576:N0} MB");
        return rig;
    }

    /// <summary>Peak and RMS of the full organ at master volume 1 (<see cref="OrganLevel.FullOrganLevel"/>), measured once.</summary>
    public OrganLevel.FullOrgan FullOrganLevel
    {
        get
        {
            if (_fullOrgan is { } known) return known;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            // On every core and with the samples read on demand decoded for it, as the player measures it at the end of the first loading
            var full = OrganLevel.FullOrganLevel(Loaded.Odf, Loaded.Sound, Rate, Loaded.MicrophoneSimulation, mixThreads: 0, decodeOnDemand: true);
            LevelSeconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
            _fullOrgan = full;
            return full;
        }
    }
    private OrganLevel.FullOrgan? _fullOrgan;

    /// <summary>The organ's reference stop alone (<see cref="OrganLevel.ReferenceStopLevel"/>), measured once.</summary>
    public (OrganLevel.FullOrgan Level, string? Stop) ReferenceStop =>
        _referenceStop ??= OrganLevel.ReferenceStopLevel(Loaded.Odf, Loaded.Sound, Rate, Loaded.MicrophoneSimulation, mixThreads: 0, decodeOnDemand: true);
    private (OrganLevel.FullOrgan Level, string? Stop)? _referenceStop;

    /// <summary>Peak of the full organ at master volume 1, NaN when not measured.</summary>
    public double FullOrganPeak => FullOrganLevel.Peak;

    /// <summary>The correction the player gives this organ with the same level for all (<see cref="OrganLevel.PlayTrimDb"/>).</summary>
    public double LevelTrimDb => OrganLevel.PlayTrimDb(true, OrganLevel.FullDb(FullOrganLevel.Peak), OrganLevel.FullRmsDb(FullOrganLevel.Rms), null,
        ReferenceStop.Stop != null ? OrganLevel.FullRmsDb(ReferenceStop.Level.Rms) : null);

    /// <summary>How long the measure of <see cref="FullOrganPeak"/> took: what the first loading of the organ pays for it.</summary>
    public double LevelSeconds { get; private set; }

    /// <summary>An engine set as the player sets it for this organ, minus the random detune (measures must repeat).</summary>
    public SoundEngine NewEngine(int mixThreads = 1, QualityMode quality = QualityMode.Exact)
    {
        var engine = new SoundEngine(Rate) { MixThreads = mixThreads, RandomDetuneCents = _options.DetuneCents };
        engine.Quality = quality;
        engine.Polyphase = _options.Filter > 4;
        engine.FineFilter = _options.Filter > 16;
        engine.FinestFilter = _options.Filter > 32;
        if (_options.StillWind) engine.Wind.Enabled = false;
        engine.WindLanes = _options.WindLanes;
        if (_options.VolumeDb is { } volume) engine.MasterGain = (float)Math.Pow(10, volume / 20);
        if (_options.Level) engine.OrganGain = (float)Math.Pow(10, LevelTrimDb / 20);
        engine.SetTemperament(Temperaments.ByName(_options.Temperament));
        engine.SetOrgan(Loaded.Sound);
        if (Loaded.MicrophoneSimulation != null) engine.SetMicrophoneSimulation(Loaded.Sound, Loaded.MicrophoneSimulation);
        if (_options.Reverb != null) engine.SetReverb(new ReverbSettings { Enabled = true, Kind = _options.Reverb });
        if (_options.Enrichment)
        {
            // As OrganSession.Enrichment level Naturale: only what the analysis says the set lacks (reverb stays --reverb)
            engine.SimulatedStereoWidth = (float)SoundEnrichment.ChooseStereoWidth();
            engine.ExtendReleases = true;
            engine.SmoothLoops = true;
        }
        var block = new float[512 * 2];
        engine.Render(block); // takes the organ
        while (engine.ReverbBuilding || engine.MicrophoneSimulationBuilding) { engine.Render(block); Thread.Sleep(10); }
        return engine;
    }

    /// <summary>The organ model wired to <paramref name="engine"/>, drawstops in their default state.</summary>
    public OrganController NewController(SoundEngine engine)
    {
        var organ = new OrganController(Loaded.Odf, engine, engine.SetTremulant, engine.SetWindchestGain, engine.SetWindchestClosed);
        organ.ReadAhead(Loaded.Sound);
        organ.Start();
        return organ;
    }

    /// <summary>Renders <paramref name="seconds"/> into <paramref name="output"/> (appended), in blocks of 512 frames.</summary>
    public static void Render(SoundEngine engine, double seconds, List<float> output, Action<double>? beforeBlock = null)
    {
        var block = new float[512 * 2];
        int blocks = (int)Math.Ceiling(seconds * Rate / 512);
        for (int b = 0; b < blocks; b++)
        {
            beforeBlock?.Invoke((double)b * 512 / Rate);
            engine.Render(block);
            output.AddRange(block);
        }
    }

    /// <summary>Renders until every voice has died (at most <paramref name="maxSeconds"/>).</summary>
    public static void RenderUntilSilent(SoundEngine engine, double maxSeconds, List<float>? output = null)
    {
        var block = new float[512 * 2];
        for (int b = 0; b < maxSeconds * Rate / 512; b++)
        {
            engine.Render(block);
            output?.AddRange(block);
            if (engine.ActiveVoices == 0) return;
        }
    }
}
