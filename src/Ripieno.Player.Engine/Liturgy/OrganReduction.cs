using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// An organ reduction of a General MIDI arrangement (keyboard, bass, pad, drums: the way parish songs circulate).
/// The organist keeps the tune (the track that carries the words, or the most tune-like one), drops the drums, reads
/// the chord of every beat from everything that sounds, and writes a four-part accompaniment: three voices held under
/// the tune, the root on the pedal. Words and markers are kept, so the score shows the syllables under the reduction.
/// </summary>
public static class OrganReduction
{
    private const int DrumChannel = 10;

    /// <summary>True when the file looks like a band arrangement rather than an organ or choir score.</summary>
    public static bool LooksLikeArrangement(MidiSong song)
    {
        bool drums = false;
        var perTrack = new Dictionary<int, (int Notes, int Low, int High)>();
        foreach (var e in song.Events)
        {
            if (e.Kind != MidiSongEventKind.NoteOn) continue;
            if (e.Channel == DrumChannel) { drums = true; continue; }
            var s = perTrack.TryGetValue(e.Track, out var x) ? x : (Notes: 0, Low: 127, High: 0);
            perTrack[e.Track] = (s.Notes + 1, Math.Min(s.Low, e.Data1), Math.Max(s.High, e.Data1));
        }
        if (drums) return true;
        // Many pitched tracks with a very wide one (an arpeggiated keyboard or a bass with fills) is a band too
        return perTrack.Count >= 5 && perTrack.Values.Any(t => t.Notes > 200 && t.High - t.Low > 36);
    }

    /// <summary>The reduction: tune on track 1 (hands) with the chords under it, the bass on track 2 (feet).</summary>
    public static MidiSong Reduce(MidiSong song)
    {
        var notes = new SongNotes(song).Notes.Where(n => n.Channel != DrumChannel).ToList();
        if (notes.Count == 0) return song;
        int tuneVoice = TuneVoice(song, notes);
        var tune = notes.Where(n => Voice(n) == tuneVoice).ToList();
        tune = TopLine(tune);
        double beat = BeatSeconds(song);
        var chords = Chords(notes, beat, song.DurationSeconds);

        var written = new List<WrittenNote>();
        foreach (var n in tune) written.Add(new WrittenNote(n.Pitch, n.Start, Math.Max(0.05, n.End - n.Start - 0.02)));
        foreach (var c in chords)
        {
            if (c.Classes.Length == 0) continue;
            // The voices sit under the tune note sounding when the chord starts (or in the middle register without a tune)
            int top = tune.Where(t => t.Start <= c.Start + 0.02 && t.End > c.Start + 0.02).Select(t => t.Pitch).DefaultIfEmpty(-1).Max();
            bool tuneHere = top >= 0;
            if (!tuneHere) top = Harmony.Nearest(c.Classes, 72) + 1;   // no tune: the top voice is a chord member itself
            var voices = Harmony.VoiceUnder(c.Classes, top, tuneHere ? 3 : 3);
            if (!tuneHere) voices.Insert(0, top - 1);
            voices.RemoveAll(v => v < 40);
            double length = Math.Max(0.05, c.End - c.Start - 0.03);
            foreach (int v in voices) written.Add(new WrittenNote(v, c.Start, length));
            written.Add(new WrittenNote(Harmony.BassBelow(c.Classes[0], Math.Min(voices.Count > 0 ? voices.Min() - 5 : 55, 55)), c.Start, length, Bass: true));
        }
        var reduced = Harmony.Song(written);
        var events = reduced.Events.Select(e => e with { Tick = TickAt(song, e.Seconds) }).ToList();
        foreach (var e in song.Events)
            if (e.Kind is MidiSongEventKind.Lyric or MidiSongEventKind.Marker) events.Add(e with { Track = 1, Channel = 1 });
        events.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.Kind.CompareTo(b.Kind));
        return new MidiSong
        {
            Events = events, TrackNames = Harmony.Tracks.ToList(), Division = song.Division, Tempos = song.Tempos,
            TimeSignatures = song.TimeSignatures, KeySignatures = song.KeySignatures, BarStarts = song.BarStarts,
        };
    }

    /// <summary>A voice of the file: one channel of one track (a format 0 file has every instrument on one track).</summary>
    internal static int Voice(SongNote n) => n.Track * 16 + (n.Channel - 1);

    /// <summary>
    /// The voice of the tune: the one on the track with the words when that track holds a single voice, else a track
    /// named like a melody, else the most tune-like voice (single notes, narrow range, singing register).
    /// </summary>
    internal static int TuneVoice(MidiSong song, List<SongNote> notes)
    {
        var withNotes = notes.Select(Voice).Distinct().ToHashSet();
        var lyricTracks = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).GroupBy(e => e.Track)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
        foreach (int t in lyricTracks)
        {
            var voices = withNotes.Where(v => v / 16 == t).ToList();
            if (voices.Count == 1) return voices[0];
        }
        foreach (int v in withNotes)
            if (song.TrackNames.Count > v / 16 && IsTuneName(song.TrackNames[v / 16]) && withNotes.Count(x => x / 16 == v / 16) == 1) return v;
        // Tune-likeness: mostly one note at a time, range under two octaves, in the singing register, enough notes
        int best = -1;
        double bestScore = double.NegativeInfinity;
        foreach (int t in withNotes)
        {
            var mine = notes.Where(n => Voice(n) == t).OrderBy(n => n.Start).ToList();
            if (mine.Count < 8) continue;
            int overlaps = 0;
            for (int i = 1; i < mine.Count; i++) if (mine[i].Start < mine[i - 1].End - 0.03 && Math.Abs(mine[i].Start - mine[i - 1].Start) < 0.03) overlaps++;
            double mono = 1 - (double)overlaps / mine.Count;
            double mean = mine.Average(n => n.Pitch);
            int range = mine.Max(n => n.Pitch) - mine.Min(n => n.Pitch);
            double score = mono * 3 - Math.Max(0, range - 19) * 0.05 - Math.Abs(mean - 67) * 0.03 + Math.Min(mine.Count, 100) * 0.005;
            if (score > bestScore) { bestScore = score; best = t; }
        }
        return best < 0 ? withNotes.First() : best;
    }

    private static bool IsTuneName(string name)
    {
        string n = name.ToLowerInvariant();
        return n.Contains("melod") || n.Contains("voce") || n.Contains("voic") || n.Contains("canto") || n.Contains("vocal") || n.Contains("lead") || n.Contains("solo");
    }

    /// <summary>The highest note at each onset of the track (a doubled tune becomes one line).</summary>
    private static List<SongNote> TopLine(List<SongNote> tune)
    {
        var result = new List<SongNote>();
        foreach (var n in tune.OrderBy(n => n.Start))
        {
            if (result.Count > 0 && n.Start - result[^1].Start < 0.03)
            {
                if (n.Pitch > result[^1].Pitch) result[^1] = n;
                continue;
            }
            result.Add(n);
        }
        return result;
    }

    /// <summary>One beat in seconds: the first tempo of the file, else the melody's beat.</summary>
    internal static double BeatSeconds(MidiSong song)
    {
        if (song.Tempos.Count > 0) return Math.Clamp(song.Tempos[0].MicrosPerQuarter / 1e6, 0.25, 1.5);
        return Harmony.Beat(song);
    }

    /// <summary>A chord with its pitch classes (root first) over a span of time.</summary>
    internal readonly record struct ChordSpan(double Start, double End, int[] Classes);

    /// <summary>
    /// The chord of every beat from what sounds in it (duration-weighted; the lowest notes count double as roots),
    /// among major and minor triads and dominant sevenths; equal neighbours merge into one span.
    /// </summary>
    internal static List<ChordSpan> Chords(List<SongNote> notes, double beat, double duration)
    {
        var spans = new List<ChordSpan>();
        int[]? previous = null;
        for (double t = 0; t < duration; t += beat)
        {
            double end = t + beat;
            var weight = new double[12];
            int lowest = 128;
            foreach (var n in notes)
            {
                double overlap = Math.Min(n.End, end) - Math.Max(n.Start, t);
                if (overlap <= 0.02) continue;
                weight[n.Pitch % 12] += overlap;
                if (n.Pitch < lowest) lowest = n.Pitch;
            }
            int[]? chord = weight.Sum() <= 0 ? previous : Best(weight, lowest < 128 ? lowest % 12 : -1);
            if (chord == null) continue;
            // The same chord, or its triad gaining or losing a seventh, goes on: the hands do not restrike
            if (spans.Count > 0 && previous != null && SameTriad(chord, previous)) spans[^1] = spans[^1] with { End = end };
            else { spans.Add(new ChordSpan(t, end, chord)); previous = chord; }
        }
        return spans;
    }

    private static bool SameTriad(int[] a, int[] b) => a[0] == b[0] && a[1] == b[1] && a[2] == b[2];

    private static int[] Best(double[] weight, int bassClass)
    {
        double total = weight.Sum();
        int[] best = [];
        double bestScore = double.NegativeInfinity;
        for (int root = 0; root < 12; root++)
        {
            foreach (var shape in Shapes)
            {
                var classes = shape.Select(i => (root + i) % 12).ToArray();
                double inside = classes.Sum(c => weight[c]);
                double score = inside - (total - inside) * 1.5;
                if (bassClass == root) score += total * 0.4;
                else if (bassClass >= 0 && Array.IndexOf(classes, bassClass) < 0) score -= total * 0.3;
                if (shape.Length == 4) score -= total * 0.1;   // a seventh only when the seventh really sounds
                if (score > bestScore) { bestScore = score; best = classes; }
            }
        }
        return best;
    }

    private static readonly int[][] Shapes = [[0, 4, 7], [0, 3, 7], [0, 4, 7, 10]];

    /// <summary>The tick at a time, through the tempo map (the inverse of the reader's Seconds).</summary>
    internal static long TickAt(MidiSong song, double seconds)
    {
        double at = 0;
        long tick = 0;
        int micros = 500_000;
        foreach (var (t, m) in song.Tempos)
        {
            double reach = at + (t - tick) * micros / 1e6 / song.Division;
            if (reach >= seconds) break;
            at = reach;
            tick = t;
            micros = m;
        }
        return tick + (long)Math.Round((seconds - at) * 1e6 / micros * song.Division);
    }
}
