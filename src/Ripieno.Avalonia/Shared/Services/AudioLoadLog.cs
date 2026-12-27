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
    private int _underruns;
    private readonly SoundIssue[] _issues = new SoundIssue[256];
    private long _issueCursor;
    // Weak: only to know when another organ came. 10 Nov 2026: a strong reference kept the organ unloaded alive with all its
    // samples until the next one was in, so loading another organ after Litomysl started with 7.7 GB still taken and ran out of RAM.
    private WeakReference<LoadedOrgan>? _organ;
    private bool _analysisLogged;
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
            text.AppendLine(Invariant($"{Now()} audio avviato: {output.Description}, qualità {Name(settings.Quality)}, core per il mix {(settings.MixThreads == 0 ? "auto" : settings.MixThreads.ToString(CultureInfo.InvariantCulture))}, polifonia {settings.MaxPolyphony}, CPU {Environment.ProcessorCount} logici"));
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

        int level = engine.QualityLevel;
        if (level != _level)
        {
            text.AppendLine(Invariant($"{Now()} qualità: livello {_level} -> {level} ({Describe(level)}), carico medio {engine.SmoothedLoad * 100:0}%, {engine.ActiveVoices} voci, voci sfumate finora {engine.StolenVoices}"));
            _level = level;
        }

        // The simulated microphones go first when the CPU is short
        if (engine.GovernMicrophoneSimulation())
            text.AppendLine($"{Now()} " + (engine.MicrophonesShed
                ? Invariant($"microfoni simulati sospesi: carico di voci alto da {SoundEngine.MicrophoneShedSeconds:0} s, le canne che li alimentano suonano senza la loro sala, allo stesso volume")
                : Invariant($"microfoni simulati ripresi: carico tranquillo da {SoundEngine.MicrophoneResumeSeconds:0} s")));

        int underruns = output.CardUnderruns;
        if (underruns != _underruns)
        {
            text.AppendLine(Invariant($"{Now()} il driver ASIO segnala {underruns - _underruns} buffer rimasti vuoti (totale {underruns})"));
            _underruns = underruns;
        }

        if (organ != null && !(_organ != null && _organ.TryGetTarget(out var logged) && ReferenceEquals(organ, logged)))
        {
            _organ = new WeakReference<LoadedOrgan>(organ);
            _analysisLogged = false;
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
    public static string StatusText(SoundEngine engine, AudioOutput output)
    {
        string text = Invariant($"CPU audio {engine.Load * 100:0}%");
        if (engine.QualityLevel > 0) text += Invariant($" · qualità ridotta {engine.QualityLevel}/{LoadGovernor.MaxLevel}");
        // The driver's count is the truth when it gives one; a late block usually is the same dropout
        long late = Math.Max(Math.Max(engine.LateBlocks, engine.NativeLateBlocks), output.CardUnderruns);
        if (late > 0 && AudioOutput.Filmed == null) text += Invariant($" · {late} ritardi");
        return text;
    }

    public static string StatusTip(SoundEngine engine, AudioOutput output) => string.Join(Environment.NewLine,
        $"Qualità: {Describe(engine.QualityLevel)}.",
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
        _ => "automatica",
    };
}
