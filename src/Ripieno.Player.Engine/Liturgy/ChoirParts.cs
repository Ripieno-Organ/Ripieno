using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>The four parts of a choir, in the order they are shown.</summary>
public enum ChoirVoice { Soprano, Contralto, Tenore, Basso }

/// <summary>One note of a line of the score: where it starts and ends (song ticks) and its pitch.</summary>
public readonly record struct ChoirNote(long Tick, long EndTick, int Midi);

/// <summary>
/// One melodic line of the score: a staff (a track of the song), split by MusicXML voice when two parts share it
/// (soprano and alto stems up and down). <see cref="Key"/> is what the canto stores.
/// </summary>
public sealed class ChoirLine
{
    public required string Key { get; init; }
    public required int Track { get; init; }
    public required int Voice { get; init; }

    /// <summary>The staff's name, and the voice when the staff has more than one: «Organo (rigo 2) · voce 2».</summary>
    public required string Name { get; init; }

    public required IReadOnlyList<ChoirNote> Notes { get; init; }

    /// <summary>The staff belongs to the organ (its name says so): its voices are a choir part only when no singer's staff is there.</summary>
    public required bool OrganStaff { get; init; }

    public double AveragePitch => Notes.Count == 0 ? 0 : Notes.Average(n => n.Midi);
    public int Lowest => Notes.Count == 0 ? 0 : Notes.Min(n => n.Midi);
    public int Highest => Notes.Count == 0 ? 0 : Notes.Max(n => n.Midi);

    /// <summary>More than a fifth of the notes start together with another of the same line: chords, not a part one sings.</summary>
    public bool Chords => Notes.Count > 0 && Notes.GroupBy(n => n.Tick).Where(g => g.Count() > 1).Sum(g => g.Count()) * 5 > Notes.Count;
}

/// <summary>
/// The choir's parts of a canto for the «Prove» page (17 Nov 2026, user: «far suonare anche o solo la voce e le varie parti
/// soprano contralto tenore basso, oppure solo organo e soprano in base a chi devi far provare»): the lines of the score,
/// Ripieno's guess of which sings what (set by hand in «Canti»), and the music of a rehearsal - the chosen parts on
/// tracks of their own, with or without the organ, between two bars.
/// </summary>
public static class ChoirParts
{
    /// <summary>Name of the track a part is played from in a rehearsal: «Prova · Soprano».</summary>
    public static string TrackName(ChoirVoice voice) => PartPrefix + voice;

    /// <summary>
    /// The lines of <paramref name="song"/>: one per track, or per MusicXML voice of a track when <paramref name="musicXml"/>
    /// (the score the song was read from) has more than one voice on that staff. Lines without notes are left out.
    /// </summary>
    public static IReadOnlyList<ChoirLine> Lines(MidiSong song, byte[]? musicXml)
    {
        // The voice of every written note, by its place and pitch (a song note is matched to the first one not yet taken)
        var voices = new Dictionary<(long Tick, int Midi), List<(int Track, int Voice)>>();
        if (musicXml != null)
        {
            var written = MusicXmlEdit.Notes(musicXml);
            // A staff of a part is a track of the song, in the file's order: the same pitch at the same place on another
            // staff (the organ doubling the melody) keeps its own voice. Known only when the counts agree (19 Dec 2026)
            var staves = written.Select(n => (n.Part, n.Staff)).Distinct().OrderBy(s => s).ToList();
            bool known = staves.Count == song.TrackNames.Count;
            foreach (var n in written)
            {
                if (n.Rest || n.Midi < 0) continue;
                if (!voices.TryGetValue((n.Tick, n.Midi), out var list)) voices[(n.Tick, n.Midi)] = list = [];
                list.Add((known ? staves.IndexOf((n.Part, n.Staff)) : -1, n.Voice));
            }
        }
        var open = new Dictionary<(int Track, int Channel, int Pitch), Queue<(long Tick, int Voice)>>();
        var notes = new Dictionary<(int Track, int Voice), List<ChoirNote>>();
        foreach (var e in song.Events)
        {
            var key = (e.Track, e.Channel, e.Data1);
            if (e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0)
            {
                int voice = 1;
                if (voices.TryGetValue((e.Tick, e.Data1), out var list) && list.Count > 0)
                {
                    int at = Math.Max(0, list.FindIndex(v => v.Track == e.Track));
                    voice = list[at].Voice;
                    list.RemoveAt(at);
                }
                if (!open.TryGetValue(key, out var queue)) open[key] = queue = new();
                queue.Enqueue((e.Tick, voice));
            }
            else if (e.Kind == MidiSongEventKind.NoteOn || e.Kind == MidiSongEventKind.NoteOff)
            {
                // The note ends where it is written to end; the later «fine suonata» only releases a held chord
                if (e.Text == MidiSong.PlayedEnd || !open.TryGetValue(key, out var queue) || queue.Count == 0) continue;
                var (start, voice) = queue.Dequeue();
                if (!notes.TryGetValue((e.Track, voice), out var line)) notes[(e.Track, voice)] = line = [];
                line.Add(new ChoirNote(start, Math.Max(start + 1, e.Tick), e.Data1));
            }
        }
        var lines = new List<ChoirLine>();
        foreach (var group in notes.GroupBy(kv => kv.Key.Track).OrderBy(g => g.Key))
        {
            int track = group.Key;
            string name = track < song.TrackNames.Count && song.TrackNames[track].Trim().Length > 0 ? song.TrackNames[track].Trim() : $"Rigo {track + 1}";
            bool several = group.Count() > 1;
            bool organ = HymnVoicing.IsOrganName(name) || HymnVoicing.IsPedalName(name);
            foreach (var kv in group.OrderBy(kv => kv.Key.Voice))
            {
                var line = new ChoirLine
                {
                    Key = $"{track}:{kv.Key.Voice}", Track = track, Voice = kv.Key.Voice,
                    Name = several ? $"{name} · voce {kv.Key.Voice}" : name,
                    Notes = kv.Value.OrderBy(n => n.Tick).ToList(), OrganStaff = organ,
                };
                lines.Add(line);
                // Two singers written as one voice (a hymnal's staff, a MIDI track per staff): the upper and the lower
                // notes are lines of their own, beside the staff as written (19 Dec 2026: such a canto had no part at all)
                if (!line.Chords || Halves(line.Notes) is not { } halves) continue;
                lines.Add(new ChoirLine { Key = line.Key + UpperKey, Track = track, Voice = line.Voice, Name = L.F("{0} · note alte", line.Name), Notes = halves.Upper, OrganStaff = organ });
                lines.Add(new ChoirLine { Key = line.Key + LowerKey, Track = track, Voice = line.Voice, Name = L.F("{0} · note basse", line.Name), Notes = halves.Lower, OrganStaff = organ });
            }
        }
        return lines;
    }

    private const string UpperKey = "+", LowerKey = "-";

    /// <summary>
    /// The upper and the lower singer of a line written in two-note chords; null when it is an accompaniment (three notes
    /// or more struck together in more than a tenth of its chords). A note alone goes to the singer who is not holding
    /// one, to both when neither is (a unison).
    /// </summary>
    private static (List<ChoirNote> Upper, List<ChoirNote> Lower)? Halves(IReadOnlyList<ChoirNote> notes)
    {
        var groups = notes.GroupBy(n => n.Tick).OrderBy(g => g.Key).Select(g => g.OrderByDescending(n => n.Midi).ToList()).ToList();
        if (groups.Count(g => g.Count > 2) * 10 > groups.Count) return null;
        List<ChoirNote> upper = [], lower = [];
        foreach (var g in groups)
        {
            if (g.Count >= 2) { upper.Add(g[0]); lower.Add(g[^1]); continue; }
            var n = g[0];
            bool up = upper.Count > 0 && upper[^1].EndTick > n.Tick, low = lower.Count > 0 && lower[^1].EndTick > n.Tick;
            if (up && !low) lower.Add(n);
            else if (low && !up) upper.Add(n);
            else if (up) (Math.Abs(n.Midi - upper[^1].Midi) <= Math.Abs(n.Midi - lower[^1].Midi) ? upper : lower).Add(n);
            else { upper.Add(n); lower.Add(n); }
        }
        return (upper, lower);
    }

    /// <summary>
    /// Which line sings which part, as Ripieno would set it: the singers' lines (not the organ's), else the organ's voices
    /// (a hymn written for organ is the choir's four parts); lines with chords never. Ordered by pitch, top to bottom:
    /// one = soprano; two = soprano and alto (bass when the lower one sits low); three = soprano, alto or tenor, bass;
    /// four or more = soprano, alto, tenor, bass. A single melody over an organ in four voices takes alto, tenor and
    /// bass from the organ.
    /// </summary>
    public static Dictionary<ChoirVoice, string> Guess(IReadOnlyList<ChoirLine> lines)
    {
        var singable = lines.Where(l => l.Notes.Count > 0 && !l.Chords).ToList();
        var singers = singable.Where(l => !l.OrganStaff).OrderByDescending(l => l.AveragePitch).ToList();
        var organ = singable.Where(l => l.OrganStaff).OrderByDescending(l => l.AveragePitch).ToList();
        var result = new Dictionary<ChoirVoice, string>();
        if (singers.Count == 1 && organ.Count >= 4)
        {
            result[ChoirVoice.Soprano] = singers[0].Key;
            result[ChoirVoice.Contralto] = organ[1].Key;
            result[ChoirVoice.Tenore] = organ[2].Key;
            result[ChoirVoice.Basso] = organ[3].Key;
            return result;
        }
        var choir = singers.Count > 0 ? singers : organ;
        switch (choir.Count)
        {
            case 0: break;
            case 1: result[ChoirVoice.Soprano] = choir[0].Key; break;
            case 2:
                result[ChoirVoice.Soprano] = choir[0].Key;
                result[choir[1].AveragePitch < 55 ? ChoirVoice.Basso : ChoirVoice.Contralto] = choir[1].Key;
                break;
            case 3:
                result[ChoirVoice.Soprano] = choir[0].Key;
                result[choir[1].AveragePitch >= 60 ? ChoirVoice.Contralto : ChoirVoice.Tenore] = choir[1].Key;
                result[ChoirVoice.Basso] = choir[2].Key;
                break;
            default:
                result[ChoirVoice.Soprano] = choir[0].Key;
                result[ChoirVoice.Contralto] = choir[1].Key;
                result[ChoirVoice.Tenore] = choir[2].Key;
                result[ChoirVoice.Basso] = choir[^1].Key;
                break;
        }
        return result;
    }

    /// <summary>
    /// The parts of a canto: as set in «Canti» (only lines the score still has), else the guess - also when none of the
    /// lines chosen there is left (the score was written again).
    /// </summary>
    public static Dictionary<ChoirVoice, string> Of(Canto? canto, IReadOnlyList<ChoirLine> lines) =>
        FromCanto(canto, lines) is { Count: > 0 } chosen ? chosen : Guess(lines);

    /// <summary>The parts come from the choice made in «Canti», not from the guess.</summary>
    public static bool SetInCanto(Canto? canto, IReadOnlyList<ChoirLine> lines) => FromCanto(canto, lines).Count > 0;

    private static Dictionary<ChoirVoice, string> FromCanto(Canto? canto, IReadOnlyList<ChoirLine> lines)
    {
        if (canto is not { ChoirParts.Count: > 0 }) return [];
        var keys = lines.Select(l => l.Key).ToHashSet();
        var result = new Dictionary<ChoirVoice, string>();
        foreach (var (name, key) in canto.ChoirParts)
            if (Enum.TryParse<ChoirVoice>(name, ignoreCase: true, out var voice) && keys.Contains(key)) result[voice] = key;
        return result;
    }

    /// <summary>The parts written into the canto for saving (voice name -> line).</summary>
    public static Dictionary<string, string> ToCanto(IReadOnlyDictionary<ChoirVoice, string> parts) =>
        parts.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>A track of a rehearsal that plays a choir part (<see cref="TrackName"/>), not the organ's music.</summary>
    public static bool IsPartTrack(string name) => name.StartsWith(PartPrefix, StringComparison.Ordinal);

    private const string PartPrefix = "Prova · ";

    /// <summary>
    /// The music of a rehearsal: bars <paramref name="fromBar"/>..<paramref name="toBar"/> of <paramref name="song"/>, starting
    /// at time 0; the organ's notes when <paramref name="organ"/>, and every part of <paramref name="voices"/> on a track of
    /// its own named <see cref="TrackName"/> (channel 16, so nothing of the organ is mistaken for it). Words, tempo, metre
    /// and key are kept for the stand. Notes held over the last bar end with it; notes held into the first bar (a tie
    /// over the barline) sound from its start. <paramref name="fromBeat"/> and <paramref name="toBeat"/> as in <see cref="Cut"/>. Made of <see cref="WithVoices"/>, <see cref="Sounding"/> and <see cref="Cut"/>.
    /// </summary>
    public static MidiSong Rehearsal(MidiSong song, IReadOnlyList<ChoirLine> lines, IReadOnlyDictionary<ChoirVoice, string> parts,
                                     IReadOnlyCollection<ChoirVoice> voices, bool organ, int fromBar, int toBar, int fromBeat = 1, int toBeat = 0) =>
        Cut(Sounding(WithVoices(song, lines, parts, voices), organ), fromBar, toBar, fromBeat, toBeat);

    /// <summary>
    /// <paramref name="song"/> with every part of <paramref name="voices"/> on a track of its own after the song's tracks
    /// (<see cref="TrackName"/>, channel 16), as written. The lines keep the ticks of the score they were read from: the
    /// song may be its organ reduction, not a song laid out in another order (lay it out afterwards).
    /// </summary>
    public static MidiSong WithVoices(MidiSong song, IReadOnlyList<ChoirLine> lines, IReadOnlyDictionary<ChoirVoice, string> parts, IReadOnlyCollection<ChoirVoice> voices)
    {
        var names = song.TrackNames.ToList();
        var added = new List<(long Tick, int Group, MidiSongEvent Event)>();
        var byKey = lines.ToDictionary(l => l.Key);
        foreach (var voice in voices.Order())
        {
            if (!parts.TryGetValue(voice, out var lineKey) || !byKey.TryGetValue(lineKey, out var line)) continue;
            int track = names.Count;
            names.Add(TrackName(voice));
            foreach (var n in line.Notes)
            {
                added.Add((n.Tick, 2, new MidiSongEvent(song.SecondsAt(n.Tick), MidiSongEventKind.NoteOn, 16, n.Midi, 90, track, null, n.Tick)));
                added.Add((n.EndTick, 0, new MidiSongEvent(song.SecondsAt(n.EndTick), MidiSongEventKind.NoteOff, 16, n.Midi, 0, track, null, n.EndTick)));
            }
        }
        if (added.Count == 0) return song;
        // The song's own events keep their order; a part's note-off goes before them at the same tick, its note-on after
        var events = song.Events.Select(e => (e.Tick, Group: 1, Event: e)).Concat(added).OrderBy(x => x.Tick).ThenBy(x => x.Group).Select(x => x.Event).ToList();
        return Copy(song, events, names);
    }

    /// <summary>
    /// What sounds of a song with the parts on their tracks: the organ's notes only when <paramref name="organ"/>; the
    /// parts as written - a part is never held over a phrase-end rest as the accompaniment is (the choir breathes there).
    /// </summary>
    public static MidiSong Sounding(MidiSong song, bool organ)
    {
        var events = new List<MidiSongEvent>(song.Events.Count);
        foreach (var e in song.Events)
        {
            if (e.Kind is not (MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)) { events.Add(e); continue; }
            bool part = e.Track >= 0 && e.Track < song.TrackNames.Count && IsPartTrack(song.TrackNames[e.Track]);
            if (!part) { if (organ) events.Add(e); continue; }
            if (e.Text == MidiSong.PlayedEnd) continue;
            events.Add(e.Text == MidiSong.WrittenEnd ? e with { Text = null } : e);
        }
        return Copy(song, events, song.TrackNames);
    }

    private static MidiSong Copy(MidiSong song, IReadOnlyList<MidiSongEvent> events, IReadOnlyList<string> names) => new()
    {
        Events = events, TrackNames = names, Division = song.Division, Tempos = song.Tempos, TimeSignatures = song.TimeSignatures,
        KeySignatures = song.KeySignatures, BarStarts = song.BarStarts, Repeats = song.Repeats, FirstEndings = song.FirstEndings, Sections = song.Sections,
    };

    /// <summary>
    /// Bars <paramref name="fromBar"/>..<paramref name="toBar"/> of <paramref name="song"/>, starting at time 0: notes,
    /// words and markers. A note held over the last bar ends with it - the breath before, when it was being held over a
    /// phrase-end rest (<see cref="MidiSong.WrittenEnd"/>): the music goes on or starts again there. A note held into the
    /// first bar sounds from its start. With <paramref name="fromBeat"/> it starts at that beat of the first bar, which becomes
    /// an upbeat; with <paramref name="toBeat"/> it ends before that beat of the last one, 0 = the whole bar - the beats of a
    /// <see cref="CantoSection"/>, whose place in the music <see cref="CantoEdit.Span"/> knows.
    /// </summary>
    public static MidiSong Cut(MidiSong song, int fromBar, int toBar, int fromBeat = 1, int toBeat = 0)
    {
        var bars = new BarMap(song);
        fromBar = Math.Clamp(fromBar, 1, Math.Max(1, bars.Count));
        toBar = Math.Clamp(toBar, fromBar, Math.Max(1, bars.Count));
        var (from, to) = CantoEdit.Span(new CantoSection { FromBar = fromBar, FromBeat = fromBeat, ToBar = toBar, ToBeat = toBeat }, bars);
        if (to <= from) (from, to) = (bars.TickAt(fromBar), bars.TickAt(toBar + 1));   // beats of a score changed since: the whole bars
        double zero = song.SecondsAt(from);
        var events = new List<(long Tick, int Order, MidiSongEvent Event)>();
        MidiSongEvent At(long tick, MidiSongEvent e) => e with { Tick = tick - from, Seconds = song.SecondsAt(tick) - zero };

        var held = new Dictionary<(int Track, int Channel, int Pitch), int>();
        var early = new Dictionary<(int Track, int Channel, int Pitch), (int Count, MidiSongEvent On)>();   // struck before the first bar
        var overRest = new HashSet<(int Track, int Channel, int Pitch)>();   // past their written end, held over a rest
        foreach (var e in song.Events)
        {
            bool note = e.Kind is MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff;
            bool on = e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0;
            var key = (e.Track, e.Channel, e.Data1);
            if (!note)
            {
                if (e.Tick >= from && e.Tick < to && e.Kind is MidiSongEventKind.Lyric or MidiSongEventKind.Marker) events.Add((e.Tick, 1, At(e.Tick, e)));
                continue;
            }
            if (on)
            {
                if (e.Tick >= to) continue;
                if (e.Tick < from) { early[key] = (early.GetValueOrDefault(key).Count + 1, e); continue; }
                held[key] = held.GetValueOrDefault(key) + 1;
                events.Add((e.Tick, 2, At(e.Tick, e)));
                continue;
            }
            if (early.TryGetValue(key, out var before) && before.Count > 0)
            {
                early[key] = (before.Count - 1, before.On);
                if (e.Tick <= from) continue;   // over before the first bar
                held[key] = held.GetValueOrDefault(key) + 1;
                events.Add((from, 2, At(from, before.On)));
            }
            if (held.GetValueOrDefault(key) > 0)
            {
                if (e.Tick > to) continue;   // released at the end below
                // Where the score ends a note held over a breath: drawn, not a release (the «fine suonata» after it is)
                if (e.Text == MidiSong.WrittenEnd) { overRest.Add(key); events.Add((e.Tick, 0, At(e.Tick, e))); continue; }
                overRest.Remove(key);
                if (--held[key] == 0) held.Remove(key);
                events.Add((e.Tick, 0, At(e.Tick, e)));
            }
        }
        foreach (var ((track, channel, pitch), count) in held)
            for (int i = 0; i < count; i++)
                events.Add((to, 0, At(to, new MidiSongEvent(0, MidiSongEventKind.NoteOff, channel, pitch, 0, track,
                    overRest.Contains((track, channel, pitch)) ? MidiSong.PlayedEnd : null))));
        // A note-off before a note-on at the same tick: a repeated note is struck again
        events.Sort((a, b) => a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : a.Order.CompareTo(b.Order));

        static IReadOnlyList<T> Shift<T>(IEnumerable<T> items, Func<T, long> tick, Func<T, long, T> with, long from, long to) =>
            items.Where(i => tick(i) < to).GroupBy(i => Math.Max(0, tick(i) - from)).Select(g => with(g.Last(), g.Key)).OrderBy(tick).ToList();
        return new MidiSong
        {
            Events = events.Select(e => e.Event).ToList(),
            TrackNames = song.TrackNames,
            Division = song.Division,
            Tempos = Shift(song.Tempos, t => t.Tick, (t, k) => (k, t.MicrosPerQuarter), from, to),
            TimeSignatures = Shift(song.TimeSignatures, t => t.Tick, (t, k) => t with { Tick = k }, from, to),
            KeySignatures = Shift(song.KeySignatures, t => t.Tick, (t, k) => t with { Tick = k }, from, to),
            BarStarts = Enumerable.Range(fromBar, toBar - fromBar + 1).Select(b => bars.TickAt(b)).Where(t => t < to).Select(t => Math.Max(0, t - from)).ToList(),
        };
    }

    /// <summary>
    /// What the organ plays before a rehearsal starts (19 Dec 2026: the music began at once, the choir could not come in):
    /// with <paramref name="chord"/> the first notes of <paramref name="rehearsal"/> held two beats, then a beat of silence;
    /// without, one beat of silence (the breath between two rounds of «Ripeti»). Null when nothing sounds.
    /// </summary>
    public static MidiSong? Lead(MidiSong rehearsal, bool chord)
    {
        var first = rehearsal.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).ToList();
        if (first.Count == 0) return null;
        double beat = Math.Clamp(Harmony.Beat(rehearsal), 0.3, 1.5);
        long Tick(double seconds) => (long)Math.Round(seconds / beat * 480);
        var events = new List<MidiSongEvent>();
        double end = beat;
        if (chord)
        {
            // One track, so every note goes to the hands (the made-up notes of a hymn send track 2 to the feet)
            var pitches = first.TakeWhile(e => e.Tick == first[0].Tick).Select(e => e.Data1).Distinct().Order().ToList();
            foreach (int p in pitches) events.Add(new MidiSongEvent(0, MidiSongEventKind.NoteOn, 1, p, 90, 0));
            foreach (int p in pitches) events.Add(new MidiSongEvent(beat * 2, MidiSongEventKind.NoteOff, 1, p, 0, 0, null, Tick(beat * 2)));
            end = beat * 3;
        }
        events.Add(new MidiSongEvent(end, MidiSongEventKind.Marker, 0, 0, 0, 0, "", Tick(end)));
        return new MidiSong { Events = events, TrackNames = [""], Division = 480, Tempos = [(0, (int)Math.Round(beat * 1e6))] };
    }
}
