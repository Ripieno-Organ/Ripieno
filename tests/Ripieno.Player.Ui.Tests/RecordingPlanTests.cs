using System.Text.Json;
using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// 10 Nov 2026, user: before recording Ripieno says what it records. 11 Nov 2026: «Registra» asks «Solo audio» or «Video e
/// audio». 1 Dec 2026: the audio format is WAV, FLAC or MP3 (FFmpeg on every system), the film on every system too.
/// </summary>
public class RecordingPlanTests
{
    [Fact]
    public void The_question_offers_sound_only_or_video_and_says_the_audio_format()
    {
        string wav = RecordingSession.Plan(new RecordingOptions { AudioFormat = RecordingFormat.Wav, Midi = false, Folder = @"C:\Reg" });
        Assert.Contains("«Solo audio»", wav);
        Assert.Contains("«Video e audio»", wav);
        Assert.Contains("WAV", wav);
        Assert.DoesNotContain("MP3", wav);
        Assert.Contains(@"C:\Reg", wav);
        Assert.Contains("se esci dalla schermata dell'organo", wav);

        string mp3 = RecordingSession.Plan(new RecordingOptions { AudioFormat = RecordingFormat.Mp3, Midi = true });
        Assert.Contains("MP3", mp3);
        Assert.DoesNotContain("WAV", mp3);
        Assert.Contains("MIDI", mp3);

        Assert.Contains("FLAC", RecordingSession.Plan(new RecordingOptions { AudioFormat = RecordingFormat.Flac }));
    }

    [Theory]
    [InlineData(RecordingFormat.Wav, false, false)]
    [InlineData(RecordingFormat.Flac, false, true)]
    [InlineData(RecordingFormat.Mp3, false, true)]
    [InlineData(RecordingFormat.Wav, true, true)]
    public void A_take_keeps_the_format_and_the_video_only_when_asked(RecordingFormat format, bool video, bool needsFfmpeg)
    {
        var saved = new RecordingOptions { AudioFormat = format, Video = !video, Midi = true, Folder = @"C:\Reg" };
        var take = saved.Take(video);
        Assert.Equal(format, take.AudioFormat);
        Assert.Equal(video, take.Video);
        Assert.Equal(needsFfmpeg, take.NeedsFfmpeg);
        Assert.True(take.Midi);
        Assert.Equal(@"C:\Reg", take.Folder);
        Assert.Equal(!video, saved.Video);   // the saved settings are not changed
    }

    [Fact]
    public void An_old_settings_file_with_MP3_ticked_keeps_MP3()
    {
        Assert.Equal(RecordingFormat.Mp3, JsonSerializer.Deserialize<RecordingOptions>("""{"Wav":false,"Mp3":true}""")!.AudioFormat);
        Assert.Equal(RecordingFormat.Wav, JsonSerializer.Deserialize<RecordingOptions>("""{"Wav":true,"Mp3":false}""")!.AudioFormat);
        // written again, the format is kept and the old box never comes back ticked
        string again = JsonSerializer.Serialize(new RecordingOptions { AudioFormat = RecordingFormat.Flac });
        Assert.Equal(RecordingFormat.Flac, JsonSerializer.Deserialize<RecordingOptions>(again)!.AudioFormat);
    }

    [Fact]
    public void Registra_answers_become_the_take()
    {
        var settings = new RecordingOptions { AudioFormat = RecordingFormat.Mp3 };
        Assert.Equal(3, RecordingSession.Answers.Length);
        Assert.False(RecordingSession.TakeOf(settings, 0)!.Video);
        Assert.True(RecordingSession.TakeOf(settings, 1)!.Video);
        Assert.Null(RecordingSession.TakeOf(settings, 2));
        Assert.Null(RecordingSession.TakeOf(settings, -1));
    }

    [Fact]
    public void A_recording_result_says_where_and_why()
    {
        var result = new RecordingResult(TimeSpan.FromSeconds(75), [@"C:\Reg\a.wav"], ["Video non avviato"], "picco");
        Assert.False(result.Empty);
        Assert.Contains("1:15", result.Title);
        string message = result.Message("Sei uscito");
        Assert.StartsWith("Sei uscito", message);
        Assert.Contains(@"C:\Reg\a.wav", message);
        Assert.Contains("Video non avviato", message);
        Assert.True(new RecordingResult(TimeSpan.Zero, [], [], "").Empty);
    }
}
