using System.Globalization;
using System.IO;
using System.Text;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// Writes to %AppData%\Ripieno\audio-log.txt every block that came late and
/// every change of the quality level, with what was going on (voices, threads, garbage collection,
/// driver, buffer), and every fault the engine noticed in what it played (<see cref="SoundIssue"/>:
/// clicks, notes lost, too loud), with the pipe by name: the file the user can send when the organ
/// crackles. Called from the UI timer; the audio thread only fills the engine's rings.
/// </summary>
public sealed partial class AudioLoadLog
{
    private readonly LateBlock[] _batch = new LateBlock[128];
    private SoundEngine? _engine;
    private long _cursor;
    private int _level;
    private bool _stillWind;
    private bool _realWind;
    private int _underruns;
    private readonly SoundIssue[] _issues = new SoundIssue[256];
    private long _issueCursor;
    // Weak: only to know when another organ came. 10 Nov 2026: a strong reference kept the organ unloaded alive with all its
    // samples until the next one was in, so loading another organ after Litomysl started with 7.7 GB still taken and ran out of RAM.
    private WeakReference<LoadedOrgan>? _organ;
    private bool _analysisLogged;
    private Ripieno.Core.Io.ProcessorClock.Reading? _held;
    private long _heldAt, _heldWatchFrom, _heldLook;

    /// <summary>After a late block the processor is looked at every <see cref="HeldLookMs"/> for this long: slow at every look = held back.</summary>
    private const long HeldWatchMs = 3000, HeldLookMs = 500;

    // What the status bar counts from: the late blocks of the organ loaded now, not of the one before
    private long _lateAtLoad;
    // The level going between 0 and 1, which nobody hears: counted, and written once in a while
    private int _quietChanges;
    private long _quietChangesFrom;
    private const long QuietChangesMs = 30000;
    // Since when the quality has been under the full one without a break; a reduction nobody hears is shown after this long
    private long _reducedFrom;
    private const long QuietLevelShownAfterMs = 10000;

    /// <summary>How long «PC rallentato» stays in the status bar after the last late block on a slow processor.</summary>
    private const long HeldShownMs = 15000;

    /// <summary>
    /// The PC held back while the organ was late, a moment ago: said in the status bar beside the quality, never in a box over
    /// the music (27 Dec 2026, user); null when all is well. Judged while playing: a short trial finds the processor fast.
    /// </summary>
    public Ripieno.Core.Io.ProcessorClock.Reading? HeldNow => _held != null && Environment.TickCount64 - _heldAt < HeldShownMs ? _held : null;

    public static string HeldText(Ripieno.Core.Io.ProcessorClock.Reading clock) => L.F("PC rallentato: {0} MHz su {1}", clock.CurrentMhz, clock.MaxMhz);
    public static string HeldTip => L.T("Il computer va piano: il suono può arrivare in ritardo. Controlla l'alimentatore, la batteria e il risparmio energetico.");

    /// <summary>The quality is lowered enough to be heard: only then the status bar turns red (27 Dec 2026, user: level 1, which nobody hears, frightened).</summary>
    public static bool Heard(int level) => level >= 2;
    private string[] _pipeNames = [];

    /// <summary>Drains what the engine recorded since the last call and appends it to the file.</summary>

    public void Poll(SoundEngine? engine, AudioOutput output, PlayerSettings settings, LoadedOrgan? organ = null)
    {
        if (engine == null) return;
        var text = new StringBuilder();
        if (!ReferenceEquals(engine, _engine))
        {
            // A new engine (audio started or restarted): say how it is set up
            _engine = engine;
            _cursor = 0;
            _level = 0;
            _underruns = 0;
            _issueCursor = 0;
            _lateAtLoad = 0;
            text.AppendLine(Invariant($"{Now()} audio avviato: {output.Description}{(output.Library.Length > 0 ? " (" + output.Library + ")" : "")}, qualità {Name(settings.Quality)}, core per il mix {(settings.MixThreads == 0 ? "auto" : settings.MixThreads.ToString(CultureInfo.InvariantCulture))}, polifonia {settings.MaxPolyphony}, CPU {Environment.ProcessorCount} logici"));
        }

        int n = engine.ReadLateBlocks(ref _cursor, _batch);
        for (int i = 0; i < n; i++)
        {
            var b = _batch[i];
            var when = new DateTime(b.TimeUtcTicks, DateTimeKind.Utc).ToLocalTime();
            string cause = b.GcDuringBlock ? "pausa del garbage collector" + GcDetail()
                : b.Stall ? "pausa del sistema (le voci non lo spiegano)"
                : "carico (troppe voci per questo buffer)";
            text.AppendLine(Invariant($"{when:HH:mm:ss.fff} blocco in ritardo: {b.Load * 100:0}% del tempo, {b.Frames} campioni, {b.Voices} voci, {b.Threads} thread, livello {b.Level} -> {cause}"));
        }
        // Late blocks on a processor the system holds back are the PC's, not the organ's: said beside them (ProcessorClock = owner).
        // One look is not enough (28 Dec 2026, the Xeon at full power: «PC rallentato: 1410 MHz su 3900» from a single reading,
        // with the cores between 3041 and 3700 MHz all along): it is said when every look for HeldWatchMs found it slow, and
        // taken away as soon as one finds it fast.
        long tick = Environment.TickCount64;
        if (n > 0 && _heldWatchFrom == 0 && HeldNow == null) (_heldWatchFrom, _heldLook) = (tick, 0);
        if ((_heldWatchFrom != 0 || HeldNow != null) && tick - _heldLook >= HeldLookMs)
        {
            _heldLook = tick;
            var clock = Ripieno.Core.Io.ProcessorClock.Now();
            if (clock is not { Held: true }) (_heldWatchFrom, _held) = (0, null);
            else if (_heldWatchFrom != 0 && tick - _heldWatchFrom >= HeldWatchMs)
            {
                (_held, _heldAt, _heldWatchFrom) = (clock, tick, 0);
                text.AppendLine(Invariant($"{Now()} processore frenato dal sistema: {clock.Value.CurrentMhz} MHz su {clock.Value.MaxMhz} (risparmio energetico, batteria assente o guasta, calore)"));
            }
        }

        if (engine.RealWind != _realWind)
        {
            _realWind = engine.RealWind;
            text.AppendLine($"{Now()} " + (_realWind
                ? "vento dell'organo: l'aria di ogni canna e i serbatoi vengono dai dati dell'organo (Hauptwerk); profondità e limite restano quelli delle impostazioni"
                : "vento classico (l'organo non porta i suoi dati)"));
        }
        if (engine.WindPitchHeldByLoad != _stillWind)
        {
            _stillWind = engine.WindPitchHeldByLoad;
            text.AppendLine($"{Now()} " + (_stillWind
                ? "altezza del vento tenuta ferma: il computer non reggeva (blocchi in ritardo per il carico, o qualità ridotta in modo udibile); resta ferma finché l'organo è caricato"
                : "altezza del vento di nuovo libera (altro organo)"));
        }
        int level = engine.QualityLevel;
        if (level != _level)
        {
            // Between 0 and 1 nothing is heard and it can go to and fro every second (28 Dec 2026: 64 lines in two minutes
            // and a half): the first is written, the others counted and told together
            if (!Heard(level) && !Heard(_level) && _quietChangesFrom != 0) _quietChanges++;
            else
            {
                text.AppendLine(Invariant($"{Now()} qualità: livello {_level} -> {level} ({Describe(level)}), carico medio {engine.SmoothedLoad * 100:0}%, {engine.ActiveVoices} voci, voci sfumate finora {engine.StolenVoices}"));
                if (!Heard(level) && !Heard(_level)) _quietChangesFrom = tick;
            }
            _level = level;
        }
        if (_quietChangesFrom != 0 && tick - _quietChangesFrom >= QuietChangesMs)
        {
            if (_quietChanges > 0)
                text.AppendLine(Invariant($"{Now()} qualità: altri {_quietChanges} passaggi tra i livelli 0 e 1 in {QuietChangesMs / 1000} s (non si sentono), ora livello {level}, carico medio {engine.SmoothedLoad * 100:0}%, {engine.ActiveVoices} voci"));
            (_quietChanges, _quietChangesFrom) = (0, 0);
        }

        // The simulated microphones go first when the CPU is short
        if (engine.GovernMicrophoneSimulation())
            text.AppendLine($"{Now()} " + (engine.MicrophonesShed
                ? Invariant($"microfoni simulati sospesi: carico di voci alto da {SoundEngine.MicrophoneShedSeconds:0} s, le canne che li alimentano suonano senza la loro sala, allo stesso volume")
                : Invariant($"microfoni simulati ripresi: carico tranquillo da {SoundEngine.MicrophoneResumeSeconds:0} s")));

        int underruns = output.CardUnderruns;
        if (underruns != _underruns)
        {
            text.AppendLine(Invariant($"{Now()} la scheda audio segnala {underruns - _underruns} buffer rimasti vuoti (totale {underruns})"));
            _underruns = underruns;
        }

        if (organ != null && !(_organ != null && _organ.TryGetTarget(out var logged) && ReferenceEquals(organ, logged)))
        {
            _organ = new WeakReference<LoadedOrgan>(organ);
            _analysisLogged = false;
            _lateAtLoad = Late(engine, output);
            _pipeNames = PipeNames(organ);
            text.AppendLine($"{Now()} {AppInfo.Name} {AppInfo.Version}, organo caricato: {Path.GetFileName(organ.OrganPath)}"
                + (organ.Timings == null ? "" : $", {organ.Timings}, {organ.SampleBytes / 1e9:0.00} GB in memoria, {organ.CompressedFiles} file compressi"));
        }
        // The analysis goes on in the background after the organ is playable: logged when it is in
        if (organ != null && !_analysisLogged && organ.AnalysisDone)
        {
            _analysisLogged = true;
            text.AppendLine($"{Now()} analisi del suono" + (organ.Timings == null ? "" : Invariant($" in {organ.Timings.AnalysisSeconds:0.0} s"))
                + (organ.Analysis == null ? "" : $": {organ.Analysis}")
                + (organ.AnalysesFromCache > 0 ? $" ({organ.AnalysesFromCache} misure lette dalla cache)" : ""));
            if (organ.Perspectives != null)
                text.AppendLine($"{Now()} {(organ.PerspectivesFromCache ? "(misura salvata) " : "")}{organ.Perspectives.ToLogText()}");
            if (organ.MicrophoneSimulation != null) text.AppendLine($"{Now()} {organ.MicrophoneSimulation.Description}");
            if (organ.MicrophoneSimulation?.Check != null) text.AppendLine($"{Now()} {organ.MicrophoneSimulation.Check}");
        }
        AppendIssues(engine, text);

        if (text.Length > 0) Append(text.ToString());
    }

    /// <summary>
    /// The faults the engine noticed since the last call, the same kind on the same pipe merged
    /// into one line with a count (a clicking loop or a long chord would fill the file otherwise).
    /// </summary>
    private void AppendIssues(SoundEngine engine, StringBuilder text)
    {
        int n = engine.ReadIssues(ref _issueCursor, _issues);
        if (n == 0) return;
        foreach (var group in _issues.AsSpan(0, n).ToArray().GroupBy(i => (i.Kind, i.Pipe)))
        {
            var first = group.First();
            var when = new DateTime(first.TimeUtcTicks, DateTimeKind.Utc).ToLocalTime();
            string times = group.Count() > 1 ? Invariant($" (×{group.Count()})") : "";
            text.AppendLine(Invariant($"{when:HH:mm:ss.fff} {Explain(first)}{times} — {first.Voices} voci, CPU {first.Load * 100:0}%"));
        }
    }

    private string Explain(SoundIssue i)
    {
        string pipe = (uint)i.Pipe < (uint)_pipeNames.Length ? _pipeNames[i.Pipe] : i.Pipe >= 0 ? Invariant($"canna {i.Pipe}") : "";
        return i.Kind switch
        {
            SoundIssueKind.AbruptEnd => Invariant($"clic: {pipe} si interrompe a fine campione ancora udibile ({i.Value:0} dB dal suo massimo): il set tronca quel campione, \"Allunga i rilasci troncati\" lo prolunga"),
            SoundIssueKind.VoiceCut => Invariant($"clic: voci esaurite, tagliata di colpo la coda di {pipe} ({i.Value:0} dBFS): aumenta la polifonia"),
            SoundIssueKind.NoteDropped => $"nota persa: voci esaurite, {pipe} non ha suonato: aumenta la polifonia",
            SoundIssueKind.ClickingLoop => $"clic ripetuto: il loop di {pipe} fa clic a ogni giro, \"Ammorbidisci i loop\" lo toglie",
            SoundIssueKind.LimiterHeavy => Invariant($"volume troppo alto: il limiter ha abbassato tutto di {-i.Value:0} dB per non distorcere"),
            SoundIssueKind.NonFinite => "errore del mix (valori non validi): blocco silenziato, da segnalare",
            _ => i.Kind.ToString(),
        };
    }

    /// <summary>
    /// What the last collection was: a long pause is a blocking full one (memory nearly full, or a
    /// big allocation), a short one an ephemeral one; the memory figures tell which case it was.
    /// Read when the log is written, so with several collections in between it is the latest.
    /// </summary>
    private static string GcDetail()
    {
        var gc = GC.GetGCMemoryInfo(GCKind.Any);
        var full = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        double pause = 0;
        foreach (var p in gc.PauseDurations) pause += p.TotalMilliseconds;
        const double Gb = 1024.0 * 1024 * 1024;
        string text = Invariant($" (ultima: gen {gc.Generation}, pausa {pause:0.0} ms, {(gc.Concurrent ? "in background" : "bloccante")}{(gc.Compacted ? ", compattata" : "")}; heap {gc.HeapSizeBytes / Gb:0.00} GB, memoria del PC in uso {gc.MemoryLoadBytes / Gb:0.0} di {gc.TotalAvailableMemoryBytes / Gb:0.0} GB");
        if (full.Index > 0)
        {
            double fullPause = 0;
            foreach (var p in full.PauseDurations) fullPause += p.TotalMilliseconds;
            text += Invariant($"; ultima completa bloccante n. {full.Index} di {gc.Index}, pausa {fullPause:0.0} ms");
        }
        return text + ")";
    }

    /// <summary>"Principale 8' canna 13 (Do4)" for every pipe the engine numbers.</summary>
    private static string[] PipeNames(LoadedOrgan organ)
    {
        var names = new string[organ.Sound.Pipes.Length];
        try
        {
            foreach (var rank in new OrganRanks(organ.Odf).Ranks)
                for (int k = 0; k < rank.Rank.Pipes.Count && rank.FirstGlobalPipe + k < names.Length; k++)
                {
                    int key = organ.Sound.Pipes[rank.FirstGlobalPipe + k]?.MidiKey ?? rank.FirstMidiNote + k;
                    names[rank.FirstGlobalPipe + k] = $"{rank.Rank.Name} canna {k + 1} ({NoteName(key)})";
                }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            // Names are a help for reading the log, never a reason to lose it
        }
        for (int p = 0; p < names.Length; p++) names[p] ??= Invariant($"canna {p}");
        return names;
    }

    private static readonly string[] Notes = ["Do", "Do#", "Re", "Re#", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "La#", "Si"];

    /// <summary>Italian note name, middle C (MIDI 60) = Do3.</summary>
    public static string NoteName(int midi) => midi < 0 ? "?" : Invariant($"{Notes[midi % 12]}{midi / 12 - 2}");

    /// <summary>The status bar: load, and when the governor is saving, how much (and the late blocks so far).</summary>
    public string StatusText(SoundEngine engine, AudioOutput output)
    {
        string text = Invariant($"CPU audio {engine.Load * 100:0}%");
        // Level 1 takes away releases nobody hears and can come and go every second: it is said, but only once it has
        // lasted (28 Dec 2026, user: «dirlo ma con meno frequenza»); what is heard is said at once
        int level = engine.QualityLevel;
        long tick = Environment.TickCount64;
        if (level == 0) _reducedFrom = 0;
        else if (_reducedFrom == 0) _reducedFrom = tick;
        if (Heard(level) || (level > 0 && tick - _reducedFrom >= QuietLevelShownAfterMs)) text += Invariant($" · qualità ridotta {level}/{LoadGovernor.MaxLevel}");
        // Those of the organ loaded now (28 Dec 2026: «25 ritardi» were of the organ before, this one had none)
        long late = Math.Max(0, Late(engine, output) - (ReferenceEquals(engine, _engine) ? _lateAtLoad : 0));
        if (late > 0 && AudioOutput.Filmed == null) text += Invariant($" · {late} ritardi");
        if (engine.WindPitchHeldByLoad) text += " · " + StillWindText;
        return text;
    }

    /// <summary>The driver's count is the truth when it gives one; a late block usually is the same dropout.</summary>
    private static long Late(SoundEngine engine, AudioOutput output) => Math.Max(Math.Max(engine.LateBlocks, engine.NativeLateBlocks), output.CardUnderruns);

    /// <summary>Said in the status bar while the wind's pitch is held because the PC did not keep up (WindHold = owner of the rule).</summary>
    public static string StillWindText => L.T("vento fermo");
    public static string StillWindTip => L.T("Il computer non reggeva questo organo: l'altezza del vento resta ferma finché l'organo è caricato (il volume respira ancora), così ogni canna costa molto meno.");

    public static string StatusTip(SoundEngine engine, AudioOutput output) => string.Join(Environment.NewLine,
        (engine.WindPitchHeldByLoad ? StillWindTip + Environment.NewLine : "") + $"Qualità: {Describe(engine.QualityLevel)}.",
        Invariant($"Blocchi in ritardo: {engine.LateBlocks} (pause del sistema: {engine.Stalls}); vuoti segnalati dal driver: {output.CardUnderruns}."),
        Invariant($"Voci sfumate per non crepitare: {engine.StolenVoices}."),
        engine.Detached
            ? L.F("Motore nativo: {0} pause del programma senza conseguenze sul suono (la più lunga {1} ms); tasti arrivati durante una pausa: {2}.", engine.PausesCovered, engine.LongestPauseMs, engine.KeysAfterPause)
            : L.T("Motore in .NET: una pausa del programma più lunga di un buffer si sente."),
        $"Dettagli in {FilePath}");

    /// <summary>What the status bar and the log say a level does.</summary>
    public static string Describe(int level) => level switch
    {
        0 => "piena",
        1 => "tolti solo i rilasci che non si sentono",
        2 => "code dei rilasci oltre il budget sfumate, rilasci al massimo 2 s",
        3 => "rilasci al massimo 1 s, interpolazione più leggera",
        _ => "rilasci al massimo 0,4 s, meno voci",
    };

    public static string Name(QualityMode mode) => mode switch
    {
        QualityMode.Performance => "massime prestazioni",
        QualityMode.Maximum => "massima qualità",
        _ => "automatica",
    };
}
