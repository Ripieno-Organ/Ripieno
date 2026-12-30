using System.Diagnostics;
using System.IO;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// One "Registra" press: audio and MIDI recorded together under one base name, then the
/// files the options ask for: the audio (WAV, FLAC or MP3) or an MP4 film of the console being played, MIDI, a MusicXML
/// score and its PDF (printed by Ripieno's own score editor). What is filmed comes from the page on screen (a maker of a frame
/// grabber that pushes pictures into <see cref="IVideoFrames"/>); FLAC, MP3 and the film are made by FFmpeg on every
/// system (<see cref="Ffmpeg"/>, 1 Dec 2026), fetched before the take when missing.
/// With the metronome ticking while one plays, the MIDI file and the score take its tempo and metre and start bar one
/// on its downbeat (1 Nov 2026): played to the click, the notes fall on the beats instead of on a guessed grid. The
/// click itself stays out of the files unless the metronome is set to be recorded.
/// </summary>
public sealed class RecordingSession
{
    private readonly AudioRecorder _audio;
    private readonly MidiRecorder _midi = new();
    private RecordingOptions _options = new();
    private string? _basePath;
    private string? _organName;
    private IReadOnlyList<string> _manualNames = [];
    private bool _hasPedals;
    private VideoRecorder? _video;
    private Metronome? _metronome;
    private volatile MetronomeBars? _bars;
    private IDisposable? _grabber;

    /// <summary>The size and rate of the film; the frame grabbers draw at this size.</summary>
    public const int VideoWidth = 1280, VideoHeight = 720, VideoFps = 25;

    public RecordingSession(AudioRecorder audio) => _audio = audio;

    public bool IsRecording => _audio.IsRecording || _midi.IsRecording;
    public AudioRecorder Audio => _audio;
    public MidiRecorder Midi => _midi;

    /// <summary>Starts according to <paramref name="options"/>; needs the engine's sample rate and the organ being played.</summary>
    /// <param name="film">Starts filming into the film being made (video option) and stops when disposed; null = no film.</param>
    /// <param name="hasPedals">Whether manual 0 is the pedalboard (bass staff, last in the score).</param>
    /// <param name="metronome">The engine's metronome: its first downbeat during the recording sets the bars.</param>
    public void Start(RecordingOptions options, int sampleRate, OrganController? organ, Func<IVideoFrames, IDisposable>? film = null, bool hasPedals = false,
        Metronome? metronome = null)
    {
        _options = options;
        _bars = null;
        _metronome = metronome;
        if (metronome != null) metronome.Beat += OnBeat;
        string folder = string.IsNullOrWhiteSpace(options.Folder) ? AudioRecorder.Folder : options.Folder;
        Directory.CreateDirectory(folder);
        _basePath = Path.Combine(folder, $"{AppInfo.Name} {DateTime.Now:yyyy-MM-dd HHmmss}");
        _organName = organ?.Name;
        _manualNames = organ?.Manuals.Select(m => m.Name).ToArray() ?? [];
        _hasPedals = hasPedals;
        _videoProblem = null;
        _audio.Start(sampleRate, _basePath + ".wav");
        if (options.Video && film != null) StartVideo(film);
        if (organ != null) _midi.Start(organ);
    }

    /// <summary>What a take left when it was stopped, to be made into files away from the interface.</summary>
    private sealed record Halted(TimeSpan Elapsed, string? Wav, double MidiSeconds, VideoRecorder? Video, List<string> Problems);

    /// <summary>Stops recording at once (interface thread: the film's grabber lives there); the files are made by <see cref="Produce"/>.</summary>
    private Halted Halt()
    {
        if (_metronome != null) _metronome.Beat -= OnBeat;
        _metronome = null;
        var problems = new List<string>();
        var elapsed = _audio.Elapsed;
        string? wav = _audio.Stop();
        // The card started again in the middle of the take closed the file: what is in it is kept, and said (30 Dec 2026: the take
        // came out with no sound and without a word)
        if (wav == null && _basePath != null && File.Exists(_basePath + ".wav"))
        {
            wav = _basePath + ".wav";
            problems.Add(L.T("Audio incompleto: ") + L.T("la scheda audio si è fermata o riaperta durante la registrazione."));
        }
        if (_audio.Failure != null) problems.Add(L.T("Audio incompleto: ") + _audio.Failure.Message);
        double midiSeconds = _midi.Stop();
        if (midiSeconds > 0 && elapsed == TimeSpan.Zero) elapsed = TimeSpan.FromSeconds(midiSeconds);
        if (_videoProblem != null) problems.Add(_videoProblem);
        _grabber?.Dispose();
        _grabber = null;
        var video = _video;
        _video = null;
        return new Halted(elapsed, wav, midiSeconds, video, problems);
    }

    /// <summary>Stops and makes the files here and now (the window closing). Never throws for a failed conversion.</summary>
    public RecordingResult Stop() => Produce(Halt());

    /// <summary>
    /// Stops at once and makes the files in the background (joining the film to its sound, FLAC, MP3 take a while on a long
    /// take): the interface stays free. Never throws for a failed conversion: the problem goes in the summary.
    /// </summary>
    public Task<RecordingResult> StopAsync()
    {
        var halted = Halt();
        var making = Task.Run(() => Produce(halted));
        Making = making;
        return making;
    }

    /// <summary>The files of the last take being made: Ripieno waits for it before it closes.</summary>
    public Task Making { get; private set; } = Task.CompletedTask;

    private RecordingResult Produce(Halted halted)
    {
        var (elapsed, wav, midiSeconds, video, problems) = halted;
        var files = new List<string>();
        double endSeconds = Math.Max(elapsed.TotalSeconds, midiSeconds);
        // The notes and the score first, quick to write: closing Ripieno while the film is being made does not lose them
        var written = new List<string>();
        int notes = _midi.NoteCount;
        var take = TakeOf(endSeconds);
        if (_options.Midi && _basePath != null && notes > 0)
        {
            string mid = _basePath + ".mid";
            try
            {
                MidiRecorder.Save(mid, take.Notes, take.Stops, take.Bpm, take.Beats, take.BeatUnit, _organName, _manualNames, take.End);
                written.Add(mid);
            }
            catch (IOException ex) { problems.Add(L.T("MIDI non salvato: ") + ex.Message); }
        }

        var score = new List<string>();
        if (_basePath != null && notes > 0) WriteScore(take, score, problems);

        string? mp4 = video == null ? null : FinishVideo(video, wav, elapsed.TotalSeconds, problems);

        if (wav != null)
        {
            // A film keeps no audio file beside it (11 Nov 2026, user); the WAV stays when the film failed, so nothing is lost
            bool keepWav = true;
            if (_options.Video && mp4 != null) keepWav = false;
            else if (_options.Video) problems.Add(L.T("Il video non è riuscito: tengo l'audio in WAV."));
            else if (_options.AudioFormat != RecordingFormat.Wav)
            {
                try
                {
                    files.Add(AudioEncoder.Encode(wav, _options.AudioFormat));
                    keepWav = false;
                }
                catch (InvalidOperationException ex) { problems.Add(ex.Message); }
            }
            if (keepWav) files.Insert(0, wav);
            else { try { File.Delete(wav); } catch (IOException) { } }
        }

        files.AddRange(written);
        if (mp4 != null) files.Add(mp4);
        files.AddRange(score);

        string level = double.IsNegativeInfinity(_audio.PeakDb) ? L.T("silenzio") : L.F("picco del mix {0:+0.0;-0.0} dB", _audio.PeakDb);
        string clip = _audio.ClippedSamples == 0 ? L.T("nessuna saturazione") : L.F("{0:N0} campioni saturati (distorsione): abbassa il volume", _audio.ClippedSamples);
        string summary = wav == null ? L.F("{0} note", notes) : L.F("{0} · {1} · {2} note", level, clip, notes);
        foreach (string p in problems) AudioLoadLog.AppendError("registrazione", p);
        return new RecordingResult(elapsed, files, problems, summary);
    }

    // The words of «Registra», the same in both programs

    public static string ButtonText => L.T("Registra");

    /// <summary>The button while recording: the time and a warning when the mix clips.</summary>
    public static string RecordingText(AudioRecorder recorder) =>
        L.F("Ferma reg. {0:m\\:ss}", recorder.Elapsed) + (recorder.ClippedSamples > 0 ? L.T(" · satura!") : "");

    public static string Title => L.T("Registrazione");

    public static string AudioOff => L.T("L'audio è spento: avvialo dalle Impostazioni prima di registrare.");

    public static string QuestionTitle => L.T("Cosa registro?");

    /// <summary>0 = sound only, 1 = video and sound, 2 = cancel.</summary>
    public static string[] Answers => [L.T("Solo audio"), L.T("Video e audio"), L.T("Annulla")];

    /// <summary>The answer to <see cref="Answers"/> as a take: null = cancelled.</summary>
    public static RecordingOptions? TakeOf(RecordingOptions settings, int answer) =>
        answer == 0 ? settings.Take(video: false) : answer == 1 ? settings.Take(video: true) : null;

    /// <summary>The audio format in the organist's words.</summary>
    public static string FormatText(RecordingFormat format) => format switch
    {
        RecordingFormat.Flac => L.T("l'audio senza perdita compresso (FLAC)"),
        RecordingFormat.Mp3 => L.T("l'audio compresso (MP3)"),
        _ => L.T("l'audio senza perdita (WAV)"),
    };

    /// <summary>What a recording with <paramref name="options"/> makes, in the organist's words, for the question before it starts.</summary>
    public static string Plan(RecordingOptions options)
    {
        string audio = FormatText(options.AudioFormat);
        string notes = options.Midi ? L.T(", le note suonate (MIDI) e la partitura") : L.T(" e la partitura delle note suonate");
        string folder = string.IsNullOrWhiteSpace(options.Folder) ? AudioRecorder.Folder : options.Folder;
        return L.F("«Solo audio»: registro {0}{1}.\n«Video e audio»: il VIDEO della finestra di Ripieno con il suono dentro (MP4), senza file audio a parte.\n\nSi ferma premendo di nuovo «Registra», oppure da sola se esci dalla schermata dell'organo (pagina iniziale, editor, un altro organo); le schede della console non la fermano.\n\nI file vanno in {2}. Si cambia in Impostazioni › Cartelle.", audio, notes, folder);
    }

    public static string LeftTheOrgan => L.T("Sei uscito dalla schermata dell'organo: la registrazione si è fermata qui.");

    public static string NotStartedTitle => L.T("Registrazione non avviata");

    public static string NotStarted(Exception ex) => L.F("Non riesco a creare il file: {0}", ex.Message);

    public static string MakingTitle => L.T("Preparo i file della registrazione");

    public static string FetchingFfmpegTitle => L.T("Scarico FFmpeg per video, FLAC e MP3 (una volta sola)");

    public static string FfmpegMissing(Exception ex) =>
        L.F("Per il video, il FLAC e l'MP3 serve FFmpeg, ma non sono riuscito a scaricarlo: {0}\n\n«Solo audio» in WAV funziona anche senza (Impostazioni › Registrazione e altro).", ex.Message);

    /// <summary>What goes into the MIDI file and the score: the recorded events, on the metronome's bars when it ticked.</summary>
    private sealed record Take(IReadOnlyList<NoteEvent> Notes, IReadOnlyList<StopEvent> Stops, double Bpm, int Beats, int BeatUnit, double End, bool OnTheClick);

    private Take TakeOf(double endSeconds)
    {
        var notes = _midi.Notes;
        var stops = _midi.Stops;
        var bars = _bars;
        if (bars == null || notes.Count == 0)
            return new Take(notes, stops, _options.ScoreBpm, _options.ScoreBeats, _options.ScoreBeatUnit, endSeconds, false);
        double shift = bars.Shift(notes.Min(n => n.OnSeconds));
        return new Take(MetronomeBars.Moved(notes, shift), MetronomeBars.Moved(stops, shift), bars.QuarterBpm, bars.BeatsPerBar, bars.BeatUnit,
            Math.Max(0, endSeconds + shift), true);
    }

    /// <summary>On the audio thread, at every beat: the first downbeat is kept with the tempo and metre in force then.</summary>
    private void OnBeat(int beat, bool accented)
    {
        var metronome = _metronome;
        if (beat != 0 || _bars != null || metronome == null || !_midi.IsRecording) return;
        _bars = new MetronomeBars(metronome.Bpm, metronome.BeatsPerBar, metronome.BeatUnit, _midi.ElapsedSeconds);
    }

    private string? _videoProblem;

    private void StartVideo(Func<IVideoFrames, IDisposable> film)
    {
        if (Ffmpeg.Find() is not { } ffmpeg)
        {
            _videoProblem = L.T("Video non avviato: FFmpeg non c'è.");
            return;
        }
        try
        {
            _video = new VideoRecorder(_basePath + ".mp4", VideoWidth, VideoHeight, VideoFps, ffmpeg);
            _grabber = film(_video);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _videoProblem = L.T("Video non avviato: ") + ex.Message;
            _grabber?.Dispose();
            _video?.Dispose();
            _grabber = null;
            _video = null;
        }
    }

    /// <summary>The film made with its sound; its path, or null (the reason goes in <paramref name="problems"/>; nothing half made is left).</summary>
    private static string? FinishVideo(VideoRecorder video, string? wav, double seconds, List<string> problems)
    {
        try
        {
            if (video.Finish(wav, seconds)) return video.Path;
            problems.Add(L.T("Video incompleto: ") + video.Failure!.Message);
            AudioLoadLog.AppendError("video della registrazione", video.Failure);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problems.Add(L.T("Video non salvato: ") + ex.Message);
            return null;
        }
        finally
        {
            video.Dispose();
        }
    }

    /// <summary>MusicXML from the recorded notes, then its PDF printed by the score editor.</summary>
    private void WriteScore(Take take, List<string> files, List<string> problems)
    {
        string xml = _basePath + ".musicxml";
        try
        {
            var options = new ScoreOptions(take.Bpm, take.Beats, take.BeatUnit,
                Title: _organName ?? AppInfo.Name, PedalManual: _hasPedals ? 0 : null, KeepOrigin: take.OnTheClick);
            File.WriteAllText(xml, ScoreBuilder.ToMusicXml(take.Notes, _manualNames, options), new System.Text.UTF8Encoding(false));
            files.Add(xml);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            problems.Add(L.T("Partitura non salvata: ") + ex.Message);
            return;
        }

        // the PDF printed by Ripieno's own score editor (6 Dec 2026, user: «solo Ripieno deve lavorare per questo»)
        string pdf = _basePath + ".pdf";
        try
        {
            Ripieno.Avalonia.ScoreWriter.ScoreWriterPage.WritePdfOf(xml, pdf);
            files.Add(pdf);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Xml.XmlException or InvalidOperationException)
        {
            AudioLoadLog.AppendError("PDF della partitura non creato", ex);
            problems.Add(L.T("Partitura: PDF non creato: ") + ex.Message);
        }
    }
}

public sealed record RecordingResult(TimeSpan Elapsed, IReadOnlyList<string> Files, IReadOnlyList<string> Problems, string Summary)
{
    /// <summary>Nothing made and nothing to say: no box at the end.</summary>
    public bool Empty => Files.Count == 0 && Problems.Count == 0;

    public string Title => L.F("Registrazione salvata ({0:m\\:ss})", Elapsed);

    /// <summary>Where the files are and how it went; <paramref name="why"/> = why it stopped by itself (left the organ).</summary>
    public string Message(string? why)
    {
        string files = Files.Count == 0 ? L.T("(nessun file)") : string.Join("\n", Files);
        string problems = Problems.Count == 0 ? "" : "\n\n" + string.Join("\n", Problems);
        return (why == null ? "" : why + "\n\n") + $"{files}\n\n{Summary}{problems}";
    }

    public static string OpenFolderText => L.T("Apri la cartella");

    public static string FineText => L.T("Va bene");

    /// <summary>Shows the first file in the system's file manager (selected, on Windows).</summary>
    public void ShowFolder()
    {
        if (Files.Count == 0) return;
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", $"/select,\"{Files[0]}\"");
            else SystemOpen.Try(Path.GetDirectoryName(Files[0])!);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AudioLoadLog.AppendError("cartella delle registrazioni non aperta", ex);
        }
    }
}

/// <summary>Where a frame grabber puts the pictures of a film: the MP4 being made (<see cref="VideoRecorder"/>).</summary>
public interface IVideoFrames
{
    /// <summary>A BGRA32 frame of the film's size, top-down, at <paramref name="time"/> since the start. UI thread.</summary>
    void PushFrame(ReadOnlySpan<byte> bgra32, TimeSpan time);
}
