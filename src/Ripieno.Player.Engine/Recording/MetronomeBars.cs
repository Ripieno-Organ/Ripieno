namespace Ripieno.Player.Engine.Recording;

/// <summary>
/// The metronome heard while recording: its tempo (<paramref name="Bpm"/> in beat units, as the metronome counts them),
/// its metre, and when its first downbeat came (seconds on the recording's clock).
/// </summary>
public sealed record MetronomeBars(double Bpm, int BeatsPerBar, int BeatUnit, double DownbeatSeconds)
{
    /// <summary>The tempo in quarters per minute, what MIDI files and scores count (6/8 at 120 = 60 quarters).</summary>
    public double QuarterBpm => BeatUnit == 8 ? Bpm / 2 : Bpm;

    public double BarSeconds => BeatsPerBar * 60.0 / Bpm;

    /// <summary>
    /// How much to move every event so that the metronome's downbeats fall on the bar lines: bar one starts on the
    /// downbeat at or before the first note (counted back in whole bars from the first downbeat heard), so a pickup
    /// played before the first click still lands in a bar and the silence before bar one is dropped.
    /// </summary>
    public double Shift(double firstNoteSeconds)
    {
        double bar = BarSeconds;
        double back = Math.Max(0, DownbeatSeconds - firstNoteSeconds);
        double origin = DownbeatSeconds - Math.Ceiling(back / bar - 1e-9) * bar;
        return -origin;
    }

    /// <summary>The notes moved by <paramref name="shift"/> seconds (still-open notes stay open).</summary>
    public static List<NoteEvent> Moved(IEnumerable<NoteEvent> notes, double shift) =>
        notes.Select(n => n with { OnSeconds = Math.Max(0, n.OnSeconds + shift), OffSeconds = n.IsOpen ? n.OffSeconds : Math.Max(0, n.OffSeconds + shift) }).ToList();

    /// <summary>The drawstop changes moved by <paramref name="shift"/> seconds; one made before bar one counts from its start.</summary>
    public static List<StopEvent> Moved(IEnumerable<StopEvent> stops, double shift) =>
        stops.Select(s => s with { Seconds = Math.Max(0, s.Seconds + shift) }).ToList();
}
