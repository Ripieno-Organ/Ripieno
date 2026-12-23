using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>A note the organist writes: pitch, start and length in seconds, on the hands (track 1) or the feet (track 2).</summary>
public readonly record struct WrittenNote(int Pitch, double Start, double Length, bool Bass = false);

/// <summary>
/// What the organist plays besides the written hymn, as small MIDI songs built from notes: the intonation before the
/// singing, the cadence that closes, the phrases of a continuation. Everything is in the hymn's key and tempo, read
/// from the file; nothing here runs on the audio thread.
/// </summary>
public static class Harmony
{
    /// <summary>Track 1 is the hands, track 2 the feet: HymnVoicing puts the lowest on the pedal as for any file.</summary>
    public static readonly IReadOnlyList<string> Tracks = ["", "Organista", "Pedale organista"];

    /// <summary>A song from written notes; the end is padded with <paramref name="tailSeconds"/> of silence.</summary>
    public static MidiSong Song(IEnumerable<WrittenNote> notes, double tailSeconds = 0)
    {
        var events = new List<MidiSongEvent>();
        double end = 0;
        foreach (var n in notes)
        {
            if (n.Pitch is < 0 or > 127 || n.Length <= 0) continue;
            int track = n.Bass ? 2 : 1;
            events.Add(new MidiSongEvent(n.Start, MidiSongEventKind.NoteOn, track, n.Pitch, 90, track));
            events.Add(new MidiSongEvent(n.Start + n.Length, MidiSongEventKind.NoteOff, track, n.Pitch, 0, track));
            end = Math.Max(end, n.Start + n.Length);
        }
        events.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.Kind.CompareTo(b.Kind));
        if (tailSeconds > 0) events.Add(new MidiSongEvent(end + tailSeconds, MidiSongEventKind.Marker, 0, 0, 0, 0, "fine"));
        return new MidiSong { Events = events, TrackNames = Tracks.ToList() };
    }

    /// <summary>The beat of the hymn in seconds: the most common gap between melody onsets (a quarter note, usually).</summary>
    public static double Beat(MidiSong song)
    {
        var melody = VerseFinder.Melody(song);
        var gaps = melody.Where(m => m.Gap > 0.08).Select(m => Math.Round(m.Gap, 2)).ToList();
        if (gaps.Count == 0) return 0.6;
        // The mode of the rounded gaps, among the shorter half: long notes are multiples of it
        var mode = gaps.GroupBy(g => g).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        return Math.Clamp(mode, 0.25, 1.5);
    }

    /// <summary>
    /// The phrases of a verse: where the melody breathes. A phrase ends at a note at least twice the beat long, or at
    /// a gap between onsets that is twice the beat. Returns the end time of each phrase, the last one the verse's end.
    /// </summary>
    public static List<double> PhraseEnds(MidiSong song, double from, double to)
    {
        double beat = Beat(song);
        var notes = new SongNotes(song);
        var melody = VerseFinder.Melody(song).Where(m => m.Seconds >= from && m.Seconds < to).ToList();
        var ends = new List<double>();
        for (int i = 0; i < melody.Count; i++)
        {
            var m = melody[i];
            double end = m.Seconds + (m.Gap > 0 ? m.Gap : beat);
            bool longNote = m.Gap >= beat * 1.9;
            if (longNote && i < melody.Count - 1 && end - (ends.Count > 0 ? ends[^1] : from) >= beat * 3) ends.Add(Math.Min(end, to));
        }
        if (ends.Count == 0 || to - ends[^1] > beat) ends.Add(to);
        return ends;
    }

    /// <summary>
    /// The intonation, as an organist gives it: the hymn's incipit as written (five notes and six beats at least), a breath, the hymn's own close
    /// (the tail of its last phrase, so the key is heard ending where it will end), then one beat of rest in tempo:
    /// the first verse follows at once. No chord to give the note, the incipit is enough (5 Nov 2026, the user).
    /// All of it from the file, nothing generic.
    /// </summary>
    public static MidiSong Intonation(MidiSong hymn, double verseStart, double verseEnd) => Intonation(new HymnMaterial(hymn, verseStart, verseEnd));

    public static MidiSong Intonation(HymnMaterial m)
    {
        double beat = m.Beat;
        var written = new List<WrittenNote>();
        if (m.Phrases.Count == 0) return Song([new WrittenNote(60 + m.Key.Tonic, 0, beat * 2)], beat);
        var incipit = m.Incipit();
        written.AddRange(incipit);
        double at = incipit.Max(n => n.Start + n.Length) + beat * 0.5;
        if (m.Phrases.Count > 1 && incipit.Count < m.Phrases.Sum(p => p.Melody.Count + p.Accompaniment.Count))
            written.AddRange(m.Tail(beats: 6).Select(n => n with { Start = n.Start + at }));
        return Song(written, tailSeconds: beat);
    }

    /// <summary>
    /// The close an organist plays when asked to stop: the chord that was sounding (<paramref name="lastChord"/>)
    /// held a beat as a hinge, then the hymn's own final phrase (its tail, at most eight beats) as written. The
    /// cadence is the hymn's, so the ending is the one the congregation knows.
    /// </summary>
    public static MidiSong Closing(HymnMaterial m, IReadOnlyList<int> lastChord)
    {
        double beat = m.Beat;
        var written = new List<WrittenNote>();
        var tail = m.Tail(beats: 8);
        if (tail.Count == 0) return Cadence(m.Key, lastChord, beat);
        double at = 0;
        int tailBass = tail.Where(n => n.Bass && n.Start < 0.05).Select(n => n.Pitch).DefaultIfEmpty(-1).Min();
        bool sameStart = lastChord.Count > 0 && tail.Where(n => n.Start < 0.05).Select(n => n.Pitch % 12).ToHashSet().SetEquals(lastChord.Select(p => p % 12));
        if (lastChord.Count > 0 && !sameStart)
        {
            // Hold what sounds, then move: a short hinge instead of a jump
            int low = lastChord.Min();
            foreach (int p in lastChord.Where(p => p > low || lastChord.Count == 1)) written.Add(new WrittenNote(p, 0, beat - 0.03));
            written.Add(new WrittenNote(tailBass >= 0 && low >= 60 ? BassBelow(low % 12, 55) : low, 0, beat - 0.03, Bass: true));
            at = beat;
        }
        written.AddRange(tail.Select(n => n with { Start = n.Start + at }));
        // Fermata: the notes that end the hymn are held on, so the last chord is never clipped
        double finish = written.Max(n => n.Start + n.Length);
        for (int i = 0; i < written.Count; i++)
            if (written[i].Start + written[i].Length >= finish - 0.05) written[i] = written[i] with { Length = written[i].Length + beat * 1.5 };
        return Song(written, tailSeconds: beat * 0.5);
    }

    /// <summary>
    /// True when <paramref name="chord"/> sounds like an ending: the tonic is in it and nothing foreign to the tonic chord
    /// (triad, sixth, ninth) is, and the lowest note is a member of the triad. An empty chord is left alone.
    /// </summary>
    public static bool IsResolved(MusicalKey key, IReadOnlyList<int> chord)
    {
        if (chord.Count == 0) return true;
        int t = ((key.Tonic % 12) + 12) % 12;
        var allowed = new HashSet<int> { t, (t + (key.Minor ? 3 : 4)) % 12, (t + 7) % 12, (t + 2) % 12, (t + 9) % 12 };
        var pcs = chord.Select(p => ((p % 12) + 12) % 12).ToHashSet();
        int low = ((chord.Min() % 12) + 12) % 12;
        return pcs.Contains(t) && pcs.IsSubsetOf(allowed) && (low == t || low == (t + (key.Minor ? 3 : 4)) % 12 || low == (t + 7) % 12);
    }

    /// <summary>End (seconds) of the incipit: the first long note once five notes and six beats have sounded, else twelve beats.</summary>
    internal static double IncipitEnd(IReadOnlyList<(double Seconds, int Pitch, double Gap)> tune, double origin, double beat, double verseEnd)
    {
        double limit = origin + beat * 12;
        double end = Math.Min(verseEnd, origin + beat * 4);
        for (int i = 0; i < tune.Count; i++)
        {
            var m = tune[i];
            end = m.Seconds + (m.Gap > 0 ? m.Gap : beat);
            if (m.Gap >= beat * 1.9 && i >= 4 && end - origin >= beat * 6) return Math.Min(end, verseEnd);
            if (end >= limit) return Math.Min(end, verseEnd);
        }
        return Math.Min(end, verseEnd);
    }

    /// <summary>
    /// A cadence that closes, the way an organist ends a hymn: IV, the tonic over its fifth, the dominant seventh and the
    /// tonic held, slowing down chord by chord (2, 1.4, 1.6 and 5 beats). The top voice moves by step from the pitch the
    /// choir had reached down onto the tonic chord, the bass is on the pedal, voiced near <paramref name="lastChord"/>.
    /// </summary>
    public static MidiSong Cadence(MusicalKey key, IReadOnlyList<int> lastChord, double beat)
    {
        int t = ((key.Tonic % 12) + 12) % 12;
        int d = (t + 7) % 12;
        int[] tonic = key.Minor ? [t, (t + 3) % 12, (t + 7) % 12] : [t, (t + 4) % 12, (t + 7) % 12];
        int[] subdominant = key.Minor ? [(t + 5) % 12, (t + 8) % 12, t] : [(t + 5) % 12, (t + 9) % 12, t];
        int[] v7 = [d, (d + 4) % 12, (d + 7) % 12, (d + 10) % 12];
        int top = Math.Clamp(lastChord.Count > 0 ? lastChord.Max() : 60 + t, 60, 84);
        // The top voice, chord by chord: it stays where it can and moves by the smallest step otherwise
        int s1 = Nearest(subdominant, top);
        int s2 = Nearest(tonic, s1);
        int s3 = Nearest(v7, s2);
        int s4 = Nearest(tonic, s3);
        var written = new List<WrittenNote>();
        double at = 0;
        void Chord(int[] pcs, int topPitch, int bassPc, double beats, bool last)
        {
            double length = beat * beats - (last ? 0 : 0.03);
            foreach (int p in VoiceUnder(pcs, topPitch, 3)) written.Add(new WrittenNote(p, at, length));
            written.Add(new WrittenNote(topPitch, at, length));
            written.Add(new WrittenNote(BassBelow(bassPc, topPitch - 19), at, length, Bass: true));
            at += beat * beats;
        }
        Chord(subdominant, s1, (t + 5) % 12, 2.0, false);
        Chord(tonic, s2, d, 1.4, false);          // the tonic over its fifth: the leaning chord before the dominant
        Chord(v7, s3, d, 1.6, false);
        Chord(tonic, s4, t, 5.0, true);
        return Song(written, tailSeconds: beat * 0.5);
    }

    /// <summary>The track with the lowest average pitch (the bass voice), or -1.</summary>
    public static int BassTrack(MidiSong song)
    {
        var sum = new Dictionary<int, (long Sum, int N)>();
        foreach (var e in song.Events)
            if (e.Kind == MidiSongEventKind.NoteOn)
                sum[e.Track] = sum.TryGetValue(e.Track, out var s) ? (s.Sum + e.Data1, s.N + 1) : (e.Data1, 1);
        if (sum.Count < 2) return -1;
        return sum.MinBy(kv => (double)kv.Value.Sum / kv.Value.N).Key;
    }

    /// <summary>The <paramref name="count"/> chord members just below <paramref name="top"/> (top itself excluded).</summary>
    internal static List<int> VoiceUnder(int[] pitchClasses, int top, int count)
    {
        var result = new List<int>();
        for (int p = top - 1; p > top - 13 && result.Count < count; p--)
            if (Array.IndexOf(pitchClasses, ((p % 12) + 12) % 12) >= 0) result.Add(p);
        return result;
    }

    /// <summary>The member of the chord nearest to <paramref name="pitch"/> (itself when it belongs).</summary>
    internal static int Nearest(int[] pitchClasses, int pitch)
    {
        for (int d = 0; d < 7; d++)
        {
            if (Array.IndexOf(pitchClasses, ((pitch - d) % 12 + 12) % 12) >= 0) return pitch - d;
            if (Array.IndexOf(pitchClasses, ((pitch + d) % 12 + 12) % 12) >= 0) return pitch + d;
        }
        return pitch;
    }

    /// <summary>The pitch of class <paramref name="pitchClass"/> at or below <paramref name="ceiling"/>, not under C2.</summary>
    internal static int BassBelow(int pitchClass, int ceiling)
    {
        int p = ceiling;
        while (((p % 12) + 12) % 12 != ((pitchClass % 12) + 12) % 12) p--;
        while (p < 36) p += 12;
        return p;
    }
}
