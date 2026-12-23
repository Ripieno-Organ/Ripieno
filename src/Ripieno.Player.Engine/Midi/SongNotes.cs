namespace Ripieno.Player.Engine.Midi;

/// <summary>A note of a MIDI file as a bar: from its start to its end, on its track.</summary>
public readonly record struct SongNote(double Start, double End, int Pitch, int Track, int Channel);

/// <summary>
/// The notes of a <see cref="MidiSong"/> paired into bars (note-on to note-off, the same key on the same channel and track),
/// for the scrolling score: the range of pitches to show and the notes in a window of time, found by binary search so
/// the view costs nothing per frame however long the piece is.
/// </summary>
public sealed class SongNotes
{
    public IReadOnlyList<SongNote> Notes { get; }
    public int LowestPitch { get; }
    public int HighestPitch { get; }

    /// <summary>The longest note: a window search starts this much earlier so notes still sounding are found.</summary>
    public double LongestNote { get; }

    /// <summary>
    /// Only the notes of the tracks <paramref name="played"/> accepts (19 Dec 2026, the score read while playing: the
    /// staves the organist plays, without the soloist's or the choir's).
    /// </summary>
    public SongNotes Only(Func<int, bool> played) => new(Notes.Where(n => played(n.Track)).ToList());

    private SongNotes(List<SongNote> notes)
    {
        Notes = notes;
        LowestPitch = notes.Count == 0 ? 48 : notes.Min(n => n.Pitch);
        HighestPitch = notes.Count == 0 ? 72 : notes.Max(n => n.Pitch);
        LongestNote = notes.Count == 0 ? 0 : notes.Max(n => n.End - n.Start);
    }

    public SongNotes(MidiSong song)
    {
        var open = new Dictionary<(int Track, int Channel, int Pitch), double>();
        var notes = new List<SongNote>();
        foreach (var e in song.Events)
        {
            if (e.Kind is not (MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)) continue;
            var key = (e.Track, e.Channel, e.Data1);
            if (open.Remove(key, out double start)) notes.Add(new SongNote(start, e.Seconds, e.Data1, e.Track, e.Channel));
            if (e.Kind == MidiSongEventKind.NoteOn) open[key] = e.Seconds;
        }
        // A note never released ends with the piece
        foreach (var ((track, channel, pitch), start) in open) notes.Add(new SongNote(start, Math.Max(start, song.DurationSeconds), pitch, track, channel));
        notes.Sort((a, b) => a.Start.CompareTo(b.Start));
        Notes = notes;
        LowestPitch = notes.Count == 0 ? 48 : notes.Min(n => n.Pitch);
        HighestPitch = notes.Count == 0 ? 72 : notes.Max(n => n.Pitch);
        LongestNote = notes.Count == 0 ? 0 : notes.Max(n => n.End - n.Start);
    }

    /// <summary>True when some note of the piece sounds at <paramref name="at"/> seconds (false in the rests of every voice).</summary>
    public bool Sounding(double at)
    {
        for (int i = FirstVisible(at); i < Notes.Count && Notes[i].Start <= at; i++)
            if (Notes[i].End > at) return true;
        return false;
    }

    /// <summary>Index of the first note that may still sound at <paramref name="from"/>; walk on while Start is before the window's end.</summary>
    public int FirstVisible(double from)
    {
        double start = from - LongestNote;
        int lo = 0, hi = Notes.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (Notes[mid].Start < start) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
