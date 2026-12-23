namespace Ripieno.Player.Services;

/// <summary>
/// The recording of what is played. Shared by both programs: each one hands <see cref="RecordingSession.Start"/> its
/// own frame grabber (WPF ViewFrameGrabber, Avalonia Controls/WindowFrameGrabber) for «Video e audio».
/// </summary>
public sealed partial class OrganSession
{
    /// <summary>Audio + MIDI recording of what is played, driven by the "Registra" button.</summary>
    public RecordingSession Recording => _recording ??= new RecordingSession(Audio.Recorder);
    private RecordingSession? _recording;
}
