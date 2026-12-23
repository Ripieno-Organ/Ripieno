using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// 1 Dec 2026: film, FLAC and MP3 made by FFmpeg on every system. The checks that run ffmpeg pass quietly on a PC without it
/// (the CI has none); on a PC with it they make a real film and real files and look at what ffmpeg reads back.
/// </summary>
public class FfmpegRecordingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ripieno-ffmpeg-" + Guid.NewGuid().ToString("N"));

    public FfmpegRecordingTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void The_downloaded_file_is_checked_against_its_listed_hash()
    {
        const string a = "61443cdd81b6ebd2a73cc7d6c09961db53a95f6e1b15b747602d7764e3bf5323";
        const string b = "eb455e0536bf11d205e62b677a932ddcf8e04b4d1b7c85315cc77de022a4900b";
        string list = $"{a}  ffmpeg-n8.1-latest-win64-gpl-8.1.zip\n{b} *ffmpeg-n8.1-latest-linux64-gpl-8.1.tar.xz\n";
        Assert.Equal(a, Ffmpeg.ExpectedHash(list, "ffmpeg-n8.1-latest-win64-gpl-8.1.zip"));
        Assert.Equal(b, Ffmpeg.ExpectedHash(list, "ffmpeg-n8.1-latest-linux64-gpl-8.1.tar.xz"));
        Assert.Null(Ffmpeg.ExpectedHash(list, "ffmpeg-master-latest-win64-gpl.zip"));
        // the .sha256 beside one file (macOS builds)
        Assert.Equal(a, Ffmpeg.ExpectedHash($"{a}  ffmpeg.zip", "ffmpeg.zip"));
    }

    [Fact]
    public void Every_system_has_a_place_to_fetch_ffmpeg_from()
    {
        var (url, checksums) = Ffmpeg.Source();
        Assert.StartsWith("https://", url);
        Assert.True(checksums == null || checksums.StartsWith("https://", StringComparison.Ordinal));
    }

    /// <summary>
    /// The real download (about 100 MB): only when asked with RIPIENO_FFMPEG_SCARICA=1, into a folder of its own; the file
    /// must pass its SHA-256 and run.
    /// </summary>
    [Fact]
    public async Task Fetching_downloads_checks_and_runs()
    {
        if (Environment.GetEnvironmentVariable("RIPIENO_FFMPEG_SCARICA") != "1") return;
        string exe = await Ffmpeg.FetchAsync(new Progress<double>(), CancellationToken.None);
        Assert.True(File.Exists(exe));
        Assert.True(Ffmpeg.Has("libx264"));
        Assert.True(Ffmpeg.Has("libmp3lame"));
        Assert.True(Ffmpeg.Has("alac"));
        Assert.True(Ffmpeg.Has("flac"));
    }

    /// <summary>A second of a 440 Hz tone at -6 dB in the recorder's own WAV (32-bit float stereo).</summary>
    private string Tone(double seconds = 1)
    {
        string wav = Path.Combine(_folder, "presa.wav");
        int frames = (int)(48000 * seconds);
        var samples = new float[frames * 2];
        for (int i = 0; i < frames; i++) samples[2 * i] = samples[2 * i + 1] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * i / 48000f);
        using var writer = new NAudio.Wave.WaveFileWriter(wav, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
        writer.WriteSamples(samples, 0, samples.Length);
        return wav;
    }

    /// <summary>What ffmpeg says of a file's streams.</summary>
    private static string Streams(string exe, string file) => Ffmpeg.Run(exe, ["-hide_banner", "-i", file], TimeSpan.FromSeconds(30)).Errors;

    [Fact]
    public void A_film_gets_its_frames_at_a_steady_rate_and_the_sound_lossless()
    {
        if (Ffmpeg.Find() is not { } exe) return;
        string film = Path.Combine(_folder, "presa.mp4");
        using var video = new VideoRecorder(film, 320, 180, 25, exe);
        var frame = new byte[320 * 180 * 4];
        // frames late, early and twice in the same slot: the film still has one per slot, held to the end of the sound
        foreach (double t in new[] { 0.0, 0.01, 0.30, 0.31, 0.62 })
        {
            Array.Fill(frame, (byte)(t * 400));
            video.PushFrame(frame, TimeSpan.FromSeconds(t));
        }
        Assert.True(video.Finish(Tone(), 1.0), video.Failure?.Message);
        string info = Streams(exe, film);
        Assert.Contains("Video:", info);
        Assert.Contains("alac", info);
        Assert.Contains("Duration: 00:00:01", info);
        Assert.False(File.Exists(Path.ChangeExtension(film, ".video.mp4")));
    }

    [Theory]
    [InlineData(RecordingFormat.Flac, "flac")]
    [InlineData(RecordingFormat.Mp3, "mp3")]
    public void The_wav_becomes_flac_or_mp3(RecordingFormat format, string codec)
    {
        if (Ffmpeg.Find() is not { } exe) return;
        string made = AudioEncoder.Encode(Tone(), format);
        Assert.Equal(AudioEncoder.Extension(format), Path.GetExtension(made));
        string info = Streams(exe, made);
        Assert.Contains("Audio: " + codec, info);
        if (format == RecordingFormat.Flac) Assert.Contains("s32 (24 bit)", info);
    }
}
