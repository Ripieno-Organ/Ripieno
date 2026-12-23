namespace Ripieno.Player.Engine.Recording;

/// <summary>A note played on a manual, with its times in seconds from the start of the recording.</summary>
/// <param name="OffSeconds">Negative while the key is still down.</param>
public sealed record NoteEvent(int Manual, string ManualName, int MidiNote, double OnSeconds, double OffSeconds)
{
    public bool IsOpen => OffSeconds < 0;
    public NoteEvent Closed(double offSeconds) => this with { OffSeconds = offSeconds };
}

/// <summary>A drawstop pulled or pushed, in seconds from the start of the recording.</summary>
public sealed record StopEvent(string Name, bool On, double Seconds);
