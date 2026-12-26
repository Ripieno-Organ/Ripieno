using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// The score of a MIDI file, for the staves that scroll while it plays. Unlike a live recording the file knows its
/// beat: notes are read in quarters from its ticks (not in seconds), bar one starts at tick zero, and the file's own
/// time signature and key signature are used when it has them (otherwise 4/4 and the key guessed from the notes).
/// Time signature changes inside the piece are not followed: the first one holds for the whole score.
/// </summary>
public static class MidiScore
{
    /// <summary>Share of attacks that must sit on the sixteenth grid for it to be fine enough.</summary>
    private const double OnGridShare = 0.9;

    /// <param name="manualOf">The manual a (track, channel) plays, -1 when none: those notes get a part per track.</param>
    /// <param name="manualNames">Names of the organ's manuals (index = manual).</param>
    /// <param name="pedalManual">The manual that is the pedalboard, written last in bass clef; null = none.</param>
    public static ScoreModel Build(MidiSong song, Func<int, int, int> manualOf, IReadOnlyList<string> manualNames, int? pedalManual, string title = "")
    {
        var names = manualNames.ToList();
        bool hasWords = song.Events.Any(e => e.Kind == MidiSongEventKind.Lyric && e.Text != null);
        var trackPart = new Dictionary<int, int>();
        // Words written on an organ's own lower staff (a hand-written organ canto: the left hand carries the syllables):
        // that staff is not a sung line to lift above the organ, it stays with its sibling staff in one grand staff
        // (1 Dec 2026, «Maranathà»: bass clef on top, treble below, a third staff nearly empty)
        var lyricTracks = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric && e.Text != null).Select(e => e.Track).ToHashSet();
        int SiblingOf(int track)
        {
            if (!lyricTracks.Contains(track) || track >= song.TrackNames.Count) return track;
            string name = song.TrackNames[track];
            int cut = name.LastIndexOf(" (rigo ", StringComparison.Ordinal);
            if (cut <= 0) return track;
            int main = song.TrackNames.ToList().IndexOf(name[..cut]);
            return main >= 0 ? main : track;
        }
        var hands = HandsOf(song, manualOf, manualNames, pedalManual, hasWords);
        int handPart = names.Count;
        if (hands != null) names.AddRange(["", ""]);
        int PartOf(int track, int channel)
        {
            track = SiblingOf(track);
            int manual = manualOf(track, channel);
            if (hands != null && PedalNamed(song, track) && pedalManual is { } feet) return feet;
            if (hands != null && manual != pedalManual && hands.TryGetValue(track, out bool upper)) return upper ? handPart : handPart + 1;
            if (manual >= 0) return manual;
            if (!trackPart.TryGetValue(track, out int part))
            {
                part = names.Count;
                // A track that plays no manual is named only in a canto (it has words); a piece of music alone («Left»,
                // «Right», «Traccia 5» from the file) gets no label above the staff: it would say nothing to the reader
                bool named = hasWords && track < song.TrackNames.Count && song.TrackNames[track].Length > 0;
                names.Add(named ? song.TrackNames[track] : "");
                trackPart[track] = part;
            }
            return part;
        }

        // Note-on to note-off on the same key, channel and track; quarters stand in for the seconds a recording has
        double perQuarter = song.Division;
        var meter = song.TimeSignatures.Count > 0 ? song.TimeSignatures[0] : new MidiTimeSignature(0, 4, 4);
        // A Gregorian chant has no metre (14 Nov 2026, user: the organ under the chant was cut in tied and dotted values
        // on a 4/4 nobody sees): the whole piece is one bar, so a held chord stays one note and the chant's own bars
        // (drawn by the score view at its breaths) are the only ones
        bool chant = song.TrackNames.Contains(GabcScore.ChantPartName);
        if (chant)
        {
            long last = song.Events.Count == 0 ? 0 : song.Events.Max(e => e.Tick);
            meter = new MidiTimeSignature(0, Math.Max(1, (int)Math.Ceiling(last / perQuarter) + 1), 4);
        }
        // Short bars (a pickup at the start, the upbeat of a stanza in the middle): the music is pushed right by what each
        // lacks, so the bar lines drawn fall where the written bars start (6 Nov 2026 «Te Deum»; 3 Dec 2026 «Al tuo
        // santo altar»: the stanza's one-beat upbeat in bar 8 put every later tie a beat late, a tied note could not be picked)
        var pads = PadsOf(song);
        // Parts numbered in the file's track order, not by whose first note comes first (25 Nov 2026: the pedal staff added
        // last sat between the two organ staves, its first note beat the lower staff's)
        var partTracks = new Dictionary<int, List<int>>();
        foreach (var first in song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).GroupBy(e => e.Track).OrderBy(g => g.Key))
        {
            int part = PartOf(first.Key, first.First().Channel);
            if (!partTracks.TryGetValue(part, out var tracks)) partTracks[part] = tracks = [];
            tracks.Add(first.Key);
        }
        // A part that is one staff of a written score with several staves («Organo» and «Organo (rigo 2)» from a MusicXML part)
        // stays one staff as written: the left hand of the organ was split into a treble staff for the tenor's high notes and a
        // bass staff (3 Dec 2026, «Al tuo santo altar»: three staves for the organ, user: «basta fare uguale alla partitura originale»)
        bool StaffOfWritten(int track)
        {
            if (track >= song.TrackNames.Count) return false;
            string name = song.TrackNames[track];
            int cut = name.LastIndexOf(" (rigo ", StringComparison.Ordinal);
            return cut > 0 ? song.TrackNames.Contains(name[..cut]) : song.TrackNames.Contains(name + " (rigo 2)");
        }
        var written = partTracks.Where(kv => kv.Value.Count == 1 && StaffOfWritten(kv.Value[0])).Select(kv => kv.Key).ToHashSet();
        if (hands != null) written.UnionWith([handPart, handPart + 1]);   // each hand one staff, as organ music is printed
        var open = new Dictionary<(int Track, int Channel, int Pitch), long>();
        var trackParts = new Dictionary<int, int>();
        var notes = new List<NoteEvent>();
        long lastTick = 0;
        foreach (var e in song.Events)
        {
            lastTick = Math.Max(lastTick, e.Tick);
            if (e.Kind is not (MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)) continue;
            var key = (e.Track, e.Channel, e.Data1);
            if (open.Remove(key, out long start)) Add(e.Track, e.Channel, e.Data1, start, e.Tick);
            if (e.Kind == MidiSongEventKind.NoteOn) open[key] = e.Tick;
        }
        foreach (var ((track, channel, pitch), start) in open) Add(track, channel, pitch, start, Math.Max(start, lastTick));

        void Add(int track, int channel, int pitch, long on, long off)
        {
            int part = PartOf(track, channel);
            trackParts.TryAdd(track, part);
            notes.Add(new NoteEvent(part, names[part], pitch, pads.Shift(on) / perQuarter, pads.Shift(off) / perQuarter));
        }

        var key0 = song.KeySignatures.Count > 0 ? song.KeySignatures[0] : (MidiKeySignature?)null;
        var options = new ScoreOptions(Bpm: 60, BeatsPerBar: meter.Beats, BeatUnit: meter.BeatUnit, Title: title, Division: GridFor(notes),
            PedalManual: pedalManual, KeepOrigin: true, KeyFifths: key0?.Fifths, KeyMinor: key0?.Minor ?? false, WrittenStaves: written,
            LowerHands: hands != null ? new HashSet<int> { handPart + 1 } : null);
        var score = ScoreBuilder.Build(notes, names, options);
        var lyrics = Lyrics(song, score, trackParts, pads);
        return WithRepeats(SungLineOnTop(score, lyrics, manualNames.Count), song);
    }

    /// <summary>
    /// A piece of organ music (no words) with two or more tracks for the hands is written as organ music is printed: one
    /// staff for the right hand, one for the left, the pedal under them (6 Dec 2026, user, Bach's chorales of the Offertorio:
    /// «si suonano con organo, quindi abbiamo 2 righi … mano dx e sx e un rigo per pedaliera»; each track was a part of its
    /// own manual and a wide one took a grand staff: four staves for two hands). Returns track → upper hand, or null to keep
    /// the parts by manual (a canto with words, a staff of a written score, one track only for the hands).
    /// A track named for a hand (right/left, dessus/basse, destra/sinistra, rechts/links) goes there; the others go to the
    /// hand whose named tracks lie nearer in pitch, or when none is named, above or below the middle of the tracks.
    /// </summary>
    private static Dictionary<int, bool>? HandsOf(MidiSong song, Func<int, int, int> manualOf, IReadOnlyList<string> manualNames, int? pedalManual, bool hasWords)
    {
        // a recording of Ripieno names its tracks after the manuals (a track «Pedale» alone says nothing): it stays by manual
        if (hasWords || song.TrackNames.Contains(GabcScore.ChantPartName) || song.TrackNames.Any(n => n.Contains(" (rigo ", StringComparison.Ordinal)
            || manualNames.Where((_, i) => i != pedalManual).Contains(n, StringComparer.OrdinalIgnoreCase)))
            return null;
        var mean = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && manualOf(e.Track, e.Channel) is var m && (pedalManual == null || m != pedalManual))
            .Where(e => !(pedalManual != null && PedalNamed(song, e.Track)))
            .GroupBy(e => e.Track).ToDictionary(g => g.Key, g => g.Average(e => (double)e.Data1));
        if (mean.Count < 2) return null;
        static bool Named(string name, params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
        string NameOf(int t) => t < song.TrackNames.Count ? song.TrackNames[t] : "";
        var hands = new Dictionary<int, bool>();
        foreach (int t in mean.Keys)
        {
            if (Named(NameOf(t), "right", "dessus", "destra", "rechts")) hands[t] = true;
            else if (Named(NameOf(t), "left", "basse", "sinistra", "links")) hands[t] = false;
        }
        double? upper = hands.Where(h => h.Value).Select(h => mean[h.Key]).DefaultIfEmpty().Average() is var u && hands.Any(h => h.Value) ? u : null;
        double? lower = hands.Where(h => !h.Value).Select(h => mean[h.Key]).DefaultIfEmpty().Average() is var l && hands.Any(h => !h.Value) ? l : null;
        // the middle between the hands: the named ones when there are, else the widest gap between the tracks' pitches
        var sorted = mean.Values.OrderBy(v => v).ToList();
        int gap = Enumerable.Range(1, sorted.Count - 1).MaxBy(i => sorted[i] - sorted[i - 1]);
        double middle = upper is { } a && lower is { } b ? (a + b) / 2 : upper is { } a1 ? a1 - 6 : lower is { } b1 ? b1 + 6 : (sorted[gap - 1] + sorted[gap]) / 2;
        foreach (var (t, m) in mean)
            hands.TryAdd(t, m >= middle);
        return hands.Values.Distinct().Count() == 2 ? hands : null;
    }

    /// <summary>A track named for the feet («pedal», «pedale», «pedalb»).</summary>
    private static bool PedalNamed(MidiSong song, int track) =>
        track < song.TrackNames.Count && song.TrackNames[track].StartsWith("ped", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The written repeats and first endings shown on the score (3 Dec 2026, user: «sarebbero da riportare anche nel canto
    /// questi simboli»), as bars: the file's bars are the score's bars one by one.
    /// </summary>
    private static ScoreModel WithRepeats(ScoreModel score, MidiSong song)
    {
        if (song.Repeats.Count == 0 && song.FirstEndings.Count == 0 || song.BarStarts.Count == 0) return score;
        int BarAt(long tick)
        {
            int i = 0;
            while (i + 1 < song.BarStarts.Count && song.BarStarts[i + 1] <= tick) i++;
            return Math.Clamp(i, 0, Math.Max(0, score.Bars - 1));
        }
        return score with
        {
            RepeatStarts = song.Repeats.Where(r => r.From > 0).Select(r => BarAt(r.From)).ToHashSet(),
            RepeatEnds = song.Repeats.Select(r => BarAt(r.To - 1)).ToHashSet(),
            FirstEndings = song.FirstEndings.Select(e => (BarAt(e.From), BarAt(e.To - 1))).ToList(),
        };
    }

    /// <summary>
    /// A sung line (a track that plays no manual and carries the words) is written above the organ, as in every hymn book
    /// (8 Nov 2026, user): its staff goes first and the lyrics follow it. The music itself is untouched.
    /// </summary>
    private static ScoreModel SungLineOnTop(ScoreModel score, List<ScoreLyric> lyrics, int manualCount)
    {
        var sung = lyrics.Select(l => l.Part).Distinct()
            .Where(p => (uint)p < (uint)score.Parts.Count && !score.Parts[p].Pedal && score.Parts[p].Manual >= manualCount)
            .OrderBy(p => p).ToList();
        if (sung.Count == 0 || sung.SequenceEqual(Enumerable.Range(0, sung.Count))) return score with { Lyrics = lyrics };
        var order = sung.Concat(Enumerable.Range(0, score.Parts.Count).Where(p => !sung.Contains(p))).ToList();
        var newIndex = new int[order.Count];
        for (int i = 0; i < order.Count; i++) newIndex[order[i]] = i;
        return score with
        {
            Parts = order.Select(p => score.Parts[p]).ToList(),
            Lyrics = lyrics.Select(l => l with { Part = newIndex[l.Part] }).ToList(),
        };
    }

    /// <summary>
    /// What the score's even bars add to the file's time: at each short bar (shorter than the time signature, not the last
    /// one) the music from there on moves right by what it lacks, so it fills the end of its bar as an upbeat does.
    /// <see cref="Shift"/> takes a tick of the file to the score, <see cref="Unshift"/> back (a tick in the added room = the
    /// start of the short bar).
    /// </summary>
    private sealed class BarPads(IReadOnlyList<(long At, long Total)> steps)
    {
        public long Shift(long tick)
        {
            long total = 0;
            foreach (var (at, sum) in steps) { if (tick < at) break; total = sum; }
            return tick + total;
        }

        public double Shift(double tick) => Shift((long)Math.Round(tick)) + (tick - Math.Round(tick));

        public double Unshift(double scoreTick)
        {
            long before = 0;
            foreach (var (at, sum) in steps)
            {
                if (scoreTick < at + before) break;
                if (scoreTick < at + sum) return at;   // the room added before a short bar's music
                before = sum;
            }
            return scoreTick - before;
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MidiSong, BarPads> s_pads = new();

    /// <summary>The bar pads of <paramref name="song"/>, made once (the score view asks for every point it draws).</summary>
    private static BarPads PadsOf(MidiSong song) => s_pads.GetValue(song, MakePads);

    private static BarPads MakePads(MidiSong song)
    {
        // A Gregorian chant is one long bar; a song with no written bars has nothing to line up
        if (song.TrackNames.Contains(GabcScore.ChantPartName) || song.BarStarts.Count < 2) return new BarPads([]);
        var meter = song.TimeSignatures.Count > 0 ? song.TimeSignatures[0] : new MidiTimeSignature(0, 4, 4);
        long full = (long)Math.Round(song.Division * 4.0 * meter.Beats / Math.Max(1, meter.BeatUnit));
        var starts = song.BarStarts.Order().ToList();
        if (starts[0] != 0) return new BarPads([]);
        var steps = new List<(long, long)>();
        long total = 0;
        for (int i = 0; i + 1 < starts.Count; i++)
        {
            long length = starts[i + 1] - starts[i];
            if (length <= 0 || length >= full) continue;
            total += full - length;
            steps.Add((starts[i], total));
        }
        return new BarPads(steps);
    }

    /// <summary>
    /// The lyric events as syllables under the part their track plays (the first part when the words have a track of
    /// their own). A verse number in the event picks the line; without one, syllables at the same point stack in the
    /// order they come. A syllable ending in '-' goes on in the next one; in karaoke files a new word starts with a
    /// space instead, so a syllable without one continues the word before. '_' (a held syllable) is dropped.
    /// </summary>
    private static List<ScoreLyric> Lyrics(MidiSong song, ScoreModel score, Dictionary<int, int> trackParts, BarPads pads)
    {
        var raw = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric && e.Text != null).ToList();
        if (raw.Count == 0 || score.Parts.Count == 0) return [];
        bool spaceStartsWord = raw.Any(e => e.Text!.StartsWith(' '));
        var stacked = new Dictionary<(int Part, int Units), int>();
        var lyrics = new List<(int Part, int Units, int Verse, string Text, bool Hyphen, bool NewWord, bool Held)>();
        foreach (var e in raw)
        {
            int part = trackParts.TryGetValue(e.Track, out int manual) ? Math.Max(0, IndexOfPart(score, manual)) : 0;
            int units = (int)Math.Round(pads.Shift(e.Tick) / (double)song.Division * score.Units);
            int verse = e.Data1 > 0 ? e.Data1 - 1 : stacked.GetValueOrDefault((part, units));
            stacked[(part, units)] = verse + 1;
            string text = e.Text!.Replace("_", "");
            bool hyphen = text.TrimEnd().EndsWith('-');
            string clean = text.Trim().TrimEnd('-');
            if (clean.Length == 0) continue;
            lyrics.Add((part, units, verse, clean, hyphen, !spaceStartsWord || text.StartsWith(' '), e.Data2 == MidiSong.HeldSyllable));
        }
        // Karaoke style: a syllable continues the word when the next one on its line does not start a new word
        var result = new List<ScoreLyric>(lyrics.Count);
        foreach (var line in lyrics.GroupBy(l => (l.Part, l.Verse)))
        {
            var list = line.OrderBy(l => l.Units).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var l = list[i];
                bool joins = l.Hyphen || (spaceStartsWord && i + 1 < list.Count && !list[i + 1].NewWord);
                result.Add(new ScoreLyric(l.Part, l.Units, l.Verse, l.Text, joins, l.Held && !joins));
            }
        }
        return result.OrderBy(l => l.Units).ThenBy(l => l.Part).ThenBy(l => l.Verse).ToList();
    }

    private static int IndexOfPart(ScoreModel score, int manual)
    {
        for (int p = 0; p < score.Parts.Count; p++)
            if (score.Parts[p].Manual == manual) return p;
        return -1;
    }

    /// <summary>When a point of the score (grid units from bar one) sounds in the file, in seconds.</summary>
    public static double SecondsAt(MidiSong song, ScoreModel score, double units) =>
        song.SecondsAt(PadsOf(song).Unshift((units / score.Units + score.OriginQuarters) * song.Division));

    /// <summary>
    /// Sixteenths, unless the attacks clearly need thirty-seconds (a file written out from notation sits exactly on
    /// its grid; a played one sits on neither and stays on sixteenths).
    /// </summary>
    private static int GridFor(List<NoteEvent> notes)
    {
        if (notes.Count == 0) return 4;
        double OnGrid(int perQuarter) => notes.Count(n => Math.Abs(n.OnSeconds * perQuarter - Math.Round(n.OnSeconds * perQuarter)) < 0.05) / (double)notes.Count;
        return OnGrid(4) < OnGridShare && OnGrid(8) >= OnGridShare ? 8 : 4;
    }
}
