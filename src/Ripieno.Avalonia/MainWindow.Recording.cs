using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// «Registra» on the organ's pages (the WPF program's status bar button): asks «Solo audio / Video e audio» with what will
/// be recorded, then the red dot pulses and the time runs; touched again, or the organ's pages left, it stops and says
/// where the files are. The recording itself is the WPF program's RecordingSession (shared); the film is drawn from this
/// window's page (Controls/WindowFrameGrabber). Film, FLAC and MP3 are made by FFmpeg, downloaded before the take when missing.
/// </summary>
public sealed partial class MainWindow
{
    private TextBlock? _recordText;
    private Ellipse? _recordDot;
    private DispatcherTimer? _recordTimer;
    private bool _recordHooked;

    /// <summary>The «Registra» button of an organ page; one per page, the last one made shows the state.</summary>
    private Button RecordButton(OrganSession session)
    {
        _recordDot = new Ellipse { Width = 14, Height = 14, Fill = Look.Danger, VerticalAlignment = VerticalAlignment.Center };
        _recordText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var button = Look.Button(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _recordDot, _recordText } },
            clicked: () => _ = ToggleRecordingAsync(session));
        if (!_recordHooked)
        {
            _recordHooked = true;
            // Closing Ripieno while recording keeps what was recorded (no box: the window is going)
            Closing += (_, e) =>
            {
                if (e.Cancel) return;   // «Sei sicuro?» not answered yet: keep recording
                if (_session?.Recording is { IsRecording: true } recording) recording.Stop();
            };
        }
        ShowRecordState();
        return button;
    }

    private async Task ToggleRecordingAsync(OrganSession session)
    {
        var recording = session.Recording;
        if (recording.IsRecording && !_filming)
        {
            await StopRecordingAsync(null);
            return;
        }
        if (session.Engine is not { } engine)
        {
            await TouchChoice.Tell(this, RecordingSession.Title, RecordingSession.AudioOff);
            return;
        }
        // 10-11 Nov 2026 (user): what will be recorded is said first, and the answer is the choice of sound only or video and sound
        var settings = session.Settings.Recording;
        int answer = await TouchChoice.Ask(this, RecordingSession.QuestionTitle, RecordingSession.Plan(settings), RecordingSession.Answers);
        // A guided film shows the question only: its own recording is under way
        if (_filming || RecordingSession.TakeOf(settings, answer) is not { } take || recording.IsRecording) return;
        // A film, FLAC or MP3 need FFmpeg: fetched now, once, when this PC has none (1 Dec 2026, user)
        if (take.NeedsFfmpeg && !await EnsureFfmpegAsync()) return;
        if (recording.IsRecording) return;
        try
        {
            // The film follows the page shown (console, keyboards, stops): one screen, the window's own
            recording.Start(take, engine.SampleRate, session.Organ, video => new Controls.WindowFrameGrabber(() => _host, video),
                session.Loaded?.Odf.HasPedals ?? false, engine.Metronome);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("registrazione non avviata", ex);
            await TouchChoice.Tell(this, RecordingSession.NotStartedTitle, RecordingSession.NotStarted(ex));
            return;
        }
        _recordTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => ShowRecordState());
        _recordTimer.Start();
        ShowRecordState();
    }

    /// <summary>Leaving the organ's pages ends the recording (10 Nov 2026, user); <paramref name="why"/> then says so.</summary>
    private void StopRecording(string? why)
    {
        if (_session?.Recording is { IsRecording: true }) _ = StopRecordingAsync(why);
    }

    private async Task StopRecordingAsync(string? why)
    {
        if (_session?.Recording is not { IsRecording: true } recording) return;
        _recordTimer?.Stop();
        var making = recording.StopAsync();
        ShowRecordState();
        // the files are made in the background (film joined to its sound, FLAC, MP3): a box with a bar only if it takes a while
        if (!making.IsCompleted && await Task.WhenAny(making, Task.Delay(700)) != making)
            await TouchChoice.Wait(this, RecordingSession.MakingTitle, () => double.NaN, making, L.T("Nascondi"));
        var result = await making;
        if (result.Empty) return;
        if (await TouchChoice.Confirm(this, result.Title, result.Message(why), RecordingResult.OpenFolderText, RecordingResult.FineText)) result.ShowFolder();
    }

    /// <summary>
    /// FFmpeg at hand for this take: found, or downloaded now with a bar (once per PC). False = not there (the reason told):
    /// the take does not start, the organist can choose «Solo audio» in WAV, which needs nothing.
    /// </summary>
    private async Task<bool> EnsureFfmpegAsync()
    {
        if (await Task.Run(Ffmpeg.Find) != null) return true;
        var fetching = await ScoreImportFlow.Waited(this, RecordingSession.FetchingFfmpegTitle, Ffmpeg.FetchAsync);
        if (fetching == null) return false;   // «Annulla»
        if (fetching.IsCompletedSuccessfully) return true;
        var why = fetching.Exception?.InnerException ?? fetching.Exception;
        AudioLoadLog.AppendError("FFmpeg non scaricato", why!);
        await TouchChoice.Tell(this, RecordingSession.NotStartedTitle, RecordingSession.FfmpegMissing(why!));
        return false;
    }

    private bool _dotOn;

    /// <summary>The button's words and its red dot: still when idle, blinking while it records (7 Nov 2026, user).</summary>
    private void ShowRecordState()
    {
        if (_recordText == null || _recordDot == null) return;
        bool on = !_filming && _session?.Recording.IsRecording == true;
        // While recording the button shows only the time beside the blinking dot (the console's bar has no room for
        // «Ferma reg. 0:12» at 1280x720); the whole line, with the clipping warning, is its tip and turns the time red
        var recorder = _session?.Recording.Audio;
        string text = on ? recorder!.Elapsed.ToString(@"m\:ss") : RecordingSession.ButtonText;
        if (_recordText.Text != text) _recordText.Text = text;
        // ClearValue, not null: a null brush is no ink at all (the word vanished from the button)
        if (on && recorder!.ClippedSamples > 0) _recordText.Foreground = Look.Danger; else _recordText.ClearValue(TextBlock.ForegroundProperty);
        if (_recordText.Parent?.Parent is Control button) ToolTip.SetTip(button, on ? RecordingSession.RecordingText(recorder!) : null);
        _dotOn = on && !_dotOn;
        _recordDot.Opacity = !on || _dotOn ? 1 : 0.25;
    }
}
