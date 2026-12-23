using System.Diagnostics;
using System.Text.Json;
using NAudio.Wave;
using Ripieno.ScoreWriter.Lyrics;
using Whisper.net;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// A stanza dictated aloud, written as text (30 Nov 2026, user: «detti la strofa a voce e ripieno la mette sulle note»):
/// the microphone recorded at 16 kHz, then Whisper (whisper.cpp through Whisper.net, MIT) on this PC, no internet once
/// the model is here. The model, «small» quantised (190 MB, good for Italian), is fetched once into
/// %LocalAppData%\Ripieno\whisper; one already fetched by Handy (the dictation program the user has) is used as it is.
/// Recording is Windows only for now (WinMM); the rest is cross-platform.
/// </summary>
internal sealed class Dictation : IDisposable
{
    private const string ModelName = "ggml-small-q5_1.bin";
    private const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + ModelName;
    public const int Rate = 16000;

    private WaveInEvent? _input;
    private readonly List<float> _samples = [];
    private readonly object _gate = new();

    public static string ModelFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ripieno", "whisper");

    /// <summary>The model to use: ours, else any Whisper model Handy has fetched, else null (to fetch).</summary>
    public static string? FoundModel()
    {
        string ours = Path.Combine(ModelFolder, ModelName);
        if (File.Exists(ours)) return ours;
        string handy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.pais.handy", "models");
        try
        {
            return Directory.Exists(handy)
                ? Directory.EnumerateFiles(handy, "ggml-*.bin").OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private const long ModelBytes = 190_000_000, SpareBytes = 100_000_000;

    /// <summary>
    /// Why the model cannot be fetched here (the disk of %LocalAppData% too full), or null. Asked before recording, so
    /// nobody sings a stanza only to hear the download fail (2 Dec 2026: C: at 0 bytes, the download failed after every take).
    /// </summary>
    public static string? SpaceProblem(long needed = ModelBytes)
    {
        if (FoundModel() != null) return null;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(ModelFolder)!);
            long free = drive.AvailableFreeSpace;
            return free >= needed + SpareBytes ? null
                : L.F("Il disco {0} è pieno ({1:0} MB liberi): per il riconoscimento vocale servono {2:0} MB, una volta sola. Libera spazio e riprova, oppure incolla il testo e premi «Dividi in sillabe».",
                    drive.Name.TrimEnd('\\'), free / 1e6, (needed + SpareBytes) / 1e6);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Fetches the model once; <paramref name="progress"/> gets 0..1. The file appears only when complete; a broken
    /// download leaves nothing behind.</summary>
    public static async Task<string> FetchModel(IProgress<double> progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(ModelFolder);
        string target = Path.Combine(ModelFolder, ModelName), part = target + ".part";
        try { File.Delete(part); } catch (IOException) { }   // a broken earlier try: its bytes count against the free space
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        using var response = await http.GetAsync(ModelUrl, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? ModelBytes;
        if (SpaceProblem(total) is { } full) throw new IOException(full);
        try
        {
            await using (var source = await response.Content.ReadAsStreamAsync(cancel))
            await using (var file = File.Create(part))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                    done += read;
                    progress.Report((double)done / total);
                }
            }
            File.Move(part, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { }
            throw;
        }
        return target;
    }

    private static Task<string>? _fetching;

    /// <summary>How far the shared download has gone (0..1), or null when none is running.</summary>
    public static double? Fetched { get; private set; }

    /// <summary>
    /// The model, fetched once and shared: started as soon as the words' box opens (3 Dec 2026, user: «lo scarico potrebbe
    /// farlo anche prima, non dopo aver dettato»), so it downloads while the stanza is being said; the take waits for it.
    /// The download goes on when the box is closed, for the next time.
    /// </summary>
    public static Task<string> Model()
    {
        if (FoundModel() is { } found) return Task.FromResult(found);
        if (_fetching is { IsCompleted: false } running) return running;
        Fetched = 0;
        var progress = new Progress<double>(f => Fetched = f);
        _fetching = Task.Run(async () =>
        {
            try { return await FetchModel(progress, CancellationToken.None); }
            finally { Fetched = null; }
        });
        return _fetching;
    }

    /// <summary>Whisper's threads: every logical core (office Xeon: 8 = 63 s, 4 = 74 s for 6 s of voice), RIPIENO_WHISPER_THREADS to try others.</summary>
    private static int Threads => int.TryParse(Environment.GetEnvironmentVariable("RIPIENO_WHISPER_THREADS"), out int n) && n > 0 ? n
        : Math.Max(1, Environment.ProcessorCount);

    public static bool CanRecord => OperatingSystem.IsWindows();

    public void Start()
    {
        lock (_gate) _samples.Clear();
        _input = new WaveInEvent { WaveFormat = new WaveFormat(Rate, 16, 1), BufferMilliseconds = 100 };
        _input.DataAvailable += (_, e) =>
        {
            lock (_gate)
                for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
                    _samples.Add(BitConverter.ToInt16(e.Buffer, i) / 32768f);
        };
        _input.StartRecording();
        StartedAt = Stopwatch.GetTimestamp();
    }

    /// <summary>When the first sample was taken (<see cref="Stopwatch.GetTimestamp"/>): the recording's clock against the music's.</summary>
    public long StartedAt { get; private set; }

    /// <summary>Stops the microphone; the sound recorded so far.</summary>
    public float[] Stop()
    {
        _input?.StopRecording();
        _input?.Dispose();
        _input = null;
        lock (_gate) return _samples.ToArray();
    }

    /// <summary>Seconds recorded so far.</summary>
    public double Seconds { get { lock (_gate) return _samples.Count / (double)Rate; } }

    /// <summary>
    /// The words heard, in Italian, with the moment each began (ms from the start of the recording): Whisper cut one word
    /// per segment, the moment is the segment's start. Whisper's own alignment (DTW on its attention) only with
    /// RIPIENO_WHISPER_DTW=1: measured 19 Dec 2026 on a spoken WAV it put the words 140-190 ms late where the segment's
    /// start was 20-110 ms off, and took 2.7 times as long; on a sung take the voice gives the moments anyway
    /// (<see cref="SungTake"/>), Whisper only the words and their order. <paramref name="hint"/> (the title) helps Whisper
    /// with the right words.
    /// </summary>
    public static async Task<List<HeardWord>> TranscribeWords(string model, float[] samples, string hint, CancellationToken cancel)
    {
        if (Environment.GetEnvironmentVariable("RIPIENO_WHISPER_DTW") == "1" && HeadsOf(model) is { } heads)
        {
            try { return await Transcribe(WhisperFactory.FromPath(model, new WhisperFactoryOptions { UseDtwTimeStamps = true, HeadsPreset = heads }), samples, hint, cancel); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }   // the plain times below
        }
        return await Transcribe(WhisperFactory.FromPath(model), samples, hint, cancel);
    }

    private static async Task<List<HeardWord>> Transcribe(WhisperFactory made, float[] samples, string hint, CancellationToken cancel)
    {
        using var factory = made;
        // every core: on a processor without AVX2 (the office Xeon) Whisper runs without its fast instructions, 40 s on 3 cores
        // await using: a plain Dispose throws «Cannot dispose while processing» when Whisper is still finishing (4 Dec 2026, seen by the user)
        await using var processor = factory.CreateBuilder().WithThreads(Threads).WithLanguage("it").WithPrompt(hint).WithTokenTimestamps().SplitOnWord().WithMaxSegmentLength(1).Build();
        var words = new List<HeardWord>();
        await foreach (var segment in processor.ProcessAsync(samples, cancel))
        {
            string text = segment.Text.Trim();
            if (text.Any(char.IsLetter)) words.Add(new(text, StartOf(segment)));
            else if (words.Count > 0 && text.Length > 0) words[^1] = words[^1] with { Word = words[^1].Word + text };   // punctuation alone
        }
        return words;
    }

    /// <summary>The word's moment: its first token with letters, as DTW placed it (in hundredths of a second), else the segment's start.</summary>
    private static double StartOf(SegmentData segment)
    {
        foreach (var token in segment.Tokens ?? [])
            if (token.Text is { } t && t.Any(char.IsLetter))
                return token.DtwTimestamp >= 0 ? token.DtwTimestamp * 10.0 : segment.Start.TotalMilliseconds;
        return segment.Start.TotalMilliseconds;
    }

    /// <summary>The attention heads DTW reads for the model, told by its file name; null = unknown, no DTW.</summary>
    private static WhisperAlignmentHeadsPreset? HeadsOf(string model)
    {
        string name = Path.GetFileNameWithoutExtension(model).ToLowerInvariant();
        bool en = name.Contains(".en");
        if (name.Contains("large-v3-turbo")) return WhisperAlignmentHeadsPreset.LargeV3Turbo;
        if (name.Contains("large-v3")) return WhisperAlignmentHeadsPreset.LargeV3;
        if (name.Contains("large-v2")) return WhisperAlignmentHeadsPreset.LargeV2;
        if (name.Contains("large")) return WhisperAlignmentHeadsPreset.LargeV1;
        if (name.Contains("medium")) return en ? WhisperAlignmentHeadsPreset.MediumEn : WhisperAlignmentHeadsPreset.Medium;
        if (name.Contains("small")) return en ? WhisperAlignmentHeadsPreset.SmallEn : WhisperAlignmentHeadsPreset.Small;
        if (name.Contains("base")) return en ? WhisperAlignmentHeadsPreset.BaseEn : WhisperAlignmentHeadsPreset.Base;
        if (name.Contains("tiny")) return en ? WhisperAlignmentHeadsPreset.TinyEn : WhisperAlignmentHeadsPreset.Tiny;
        return null;
    }

    /// <summary>Where the takes sung over the music are kept, the last ten, each a WAV and its notes (.json).</summary>
    public static string TakesFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ripieno", "dettature");

    private static readonly JsonSerializerOptions TakeJson = new() { WriteIndented = true };

    /// <summary>
    /// A take sung over the music kept with its notes (19 Dec 2026): when the words land on the wrong notes, the take can
    /// be placed again with «--dettatura» and the placement looked into without singing again. Never fails the take.
    /// </summary>
    public static void KeepTake(float[] samples, SungTake take)
    {
        try
        {
            Directory.CreateDirectory(TakesFolder);
            string stem = Path.Combine(TakesFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            using (var writer = new WaveFileWriter(stem + ".wav", new WaveFormat(Rate, 16, 1))) writer.WriteSamples(samples, 0, samples.Length);
            File.WriteAllText(stem + ".json", JsonSerializer.Serialize(take, TakeJson));
            foreach (var old in Directory.EnumerateFiles(TakesFolder, "*.wav").Order(StringComparer.Ordinal).SkipLast(10).ToList())
            {
                File.Delete(old);
                File.Delete(Path.ChangeExtension(old, ".json"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// «--dettatura»: a WAV (any format; made mono 16 kHz) written as the box writes a take; the words, each with its time,
    /// and the seconds taken go to <paramref name="report"/>. 0 = words heard, 1 = none or a failure (said in the report).
    /// </summary>
    public static async Task<int> CheckFile(string wav, string report)
    {
        var lines = new List<string>();
        int code = 1;
        try
        {
            float[] samples;
            using (var file = new WaveFileReader(wav))
            {
                var reader = file.ToSampleProvider();
                var mono = reader.WaveFormat.Channels > 1 ? new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(reader) : reader;
                var resampled = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(mono, Rate);
                var all = new List<float>();
                var buffer = new float[Rate];
                int read;
                while ((read = resampled.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read).ToArray());
                samples = all.ToArray();
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string model = await Model();
            lines.Add($"modello: {model}");
            var words = await Task.Run(() => TranscribeWords(model, samples, "", CancellationToken.None));
            clock.Stop();
            lines.Add($"voce: {samples.Length / (double)Rate:0.0} s, scritta in {clock.Elapsed.TotalSeconds:0.0} s, {Threads} thread");
            lines.Add("parole: " + string.Join(" ", words.Select(w => w.Word)));
            lines.AddRange(words.Select(w => $"{w.StartMs,8:0} ms  {w.Word}"));
            code = words.Count > 0 ? 0 : 1;
            // a take kept by «Canta con la musica»: placed on its notes again, as the box does
            string notes = Path.ChangeExtension(wav, ".json");
            if (File.Exists(notes) && JsonSerializer.Deserialize<SungTake>(File.ReadAllText(notes)) is { } take)
            {
                var placed = take.Place(samples, Rate, words);
                lines.Add("");
                lines.Add($"musica da {take.MusicAtMs:0} ms nella presa; tempi delle note {(placed.FromVoice ? "dalla voce" : "dalla partitura (voce non seguita)")}; {placed.Words} parole tenute");
                for (int j = 0; j < placed.Cues.Count; j++)
                    lines.Add($"nota {j + 1,3}: partitura {take.Notes[j].StartMs + take.MusicAtMs,8:0} ms, cantata {placed.Cues[j].Ms,8:0} ms, attacco {(placed.Cues[j].Attack is double a ? a.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-")}");
                lines.Add("sulle note: " + placed.Text);
            }
        }
        catch (Exception ex) { lines.Add("ERRORE: " + ex); }
        await File.WriteAllLinesAsync(report, lines);
        return code;
    }

    public void Dispose() => Stop();
}
