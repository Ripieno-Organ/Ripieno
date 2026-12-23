using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>What the virtual organist adds around the written hymn: key, voicing, intonation, cadence, continuation, words.</summary>
public class OrganistTests
{
    private sealed class Target : IMidiSongTarget
    {
        public List<(int Track, int Note, bool On)> Log { get; } = new();
        public void Note(int track, int channel, int note, int velocity) => Log.Add((track, note, velocity > 0));
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    /// <summary>A hymn in C major at 60 BPM: two phrases of 4 quarter notes each with a held last note, SATB on channels 1..4.</summary>
    private static MidiSong Hymn()
    {
        int[] sop = [60, 64, 67, 72, 71, 69, 67, 60];
        int[] alt = [55, 60, 60, 64, 62, 60, 60, 55];
        int[] ten = [52, 55, 52, 55, 55, 53, 52, 52];
        int[] bas = [48, 48, 43, 48, 43, 41, 43, 36];
        var b = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        for (int v = 0; v < 4; v++)
        {
            var notes = new List<NoteEvent>();
            int[] line = v switch { 0 => sop, 1 => alt, 2 => ten, _ => bas };
            for (int i = 0; i < 8; i++)
            {
                double at = i, len = i is 3 or 7 ? 1.9 : 0.95;
                if (i >= 4) at += 1;   // the held 4th note makes the first phrase 5 s long
                notes.Add(new NoteEvent(v, "V", line[i], at, at + len));
            }
            b.AddNoteTrack("", v + 1, notes, 10);
        }
        return MidiSong.Read(b.Build());
    }

    /// <summary>The same hymn with a middle phrase (D E F G held), three phrases of 5 s: 0-5, 5-10, 10-15.</summary>
    private static MidiSong Hymn3()
    {
        int[] sop = [60, 64, 67, 72, 74, 76, 77, 79, 71, 69, 67, 60];
        int[] alt = [55, 60, 60, 64, 65, 67, 69, 71, 62, 60, 60, 55];
        int[] ten = [52, 55, 52, 55, 57, 60, 60, 62, 55, 53, 52, 52];
        int[] bas = [48, 48, 43, 48, 50, 48, 53, 55, 43, 41, 43, 36];
        var b = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        for (int v = 0; v < 4; v++)
        {
            var notes = new List<NoteEvent>();
            int[] line = v switch { 0 => sop, 1 => alt, 2 => ten, _ => bas };
            for (int i = 0; i < 12; i++)
            {
                double at = i + i / 4, len = i % 4 == 3 ? 1.9 : 0.95;
                notes.Add(new NoteEvent(v, "V", line[i], at, at + len));
            }
            b.AddNoteTrack("", v + 1, notes, 10);
        }
        return MidiSong.Read(b.Build());
    }

    [Fact]
    public void The_key_of_the_hymn_is_found()
    {
        var key = KeyFinder.Find(Hymn());
        Assert.Equal(0, key.Tonic);
        Assert.False(key.Minor);
        Assert.Equal("Do maggiore", key.ToString());
    }

    [Fact]
    public void The_beat_and_the_phrases_are_read_from_the_melody()
    {
        var hymn = Hymn();
        Assert.Equal(1.0, Harmony.Beat(hymn), 1);
        var ends = Harmony.PhraseEnds(hymn, 0, hymn.DurationSeconds);
        Assert.Equal(2, ends.Count);
        Assert.InRange(ends[0], 4.8, 5.2);
    }

    [Fact]
    public void Choir_voices_go_to_the_main_manual_and_the_pedal_stays_silent()
    {
        // 6 Nov 2026, user: no pedal staff in the score = no pedal, every voice on one keyboard
        var voicing = HymnVoicing.Plan(Hymn(), ["Pedale", "Grand'Organo", "Positivo"], hasPedals: true);
        Assert.Equal([1], voicing.ManualsFor(1));           // soprano
        Assert.Equal([1], voicing.ManualsFor(3));           // tenor
        Assert.Equal([1], voicing.ManualsFor(4));           // bass: on the manual too
        Assert.Equal(-1, voicing.PedalTrack);
        Assert.Equal([0], HymnVoicing.Plan(Hymn(), ["Manuale"], hasPedals: false).ManualsFor(4));
        // The organist's choice saved in the canto: the bass goes to the pedal (only there)
        Assert.Equal([0], HymnVoicing.Plan(Hymn(), ["Pedale", "Grand'Organo"], hasPedals: true, pedalTrack: 4).ManualsFor(4));
    }

    [Fact]
    public void The_pedal_plays_only_a_staff_written_for_the_feet()
    {
        MidiSong Staves(params string[] names)
        {
            var b = new MidiFileBuilder().AddTempoTrack(60, 4, 4);
            for (int i = 0; i < names.Length; i++)
                b.AddNoteTrack(names[i], i + 1, [new NoteEvent(i + 1, names[i], 72 - 12 * i, 0, 1)], 2);
            return MidiSong.Read(b.Build());
        }
        string[] organ = ["Pedale", "Grand'Organo"];
        // Treble and bass staves of the organ: both hands on one keyboard
        Assert.Equal(-1, HymnVoicing.Plan(Staves("Organo", "Organo..."), organ, true).PedalTrack);
        // Three organ staves: the lowest is the pedal, alone
        var three = HymnVoicing.Plan(Staves("Organo", "Organo...", "Organo....."), organ, true);
        Assert.Equal(3, three.PedalTrack);
        Assert.Equal([0], three.ManualsFor(3));
        Assert.Equal([1], three.ManualsFor(2));
        // A staff named «Ped.»
        Assert.Equal(2, HymnVoicing.Plan(Staves("Organo", "Ped."), organ, true).PedalTrack);
        // «Nessuna» chosen in the canto
        Assert.Equal(-1, HymnVoicing.Plan(Staves("Organo", "Organo...", "Organo....."), organ, true, pedalTrack: -1).PedalTrack);
    }

    [Fact]
    public void A_track_named_like_a_manual_keeps_it()
    {
        var song = MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4)
            .AddNoteTrack("Positivo", 1, [new NoteEvent(0, "Positivo", 60, 0, 1)], 2)
            .AddNoteTrack("Pedale", 2, [new NoteEvent(0, "Pedale", 36, 0, 1)], 2).Build());
        var voicing = HymnVoicing.Plan(song, ["Pedale", "Grand'Organo", "Positivo"], hasPedals: true);
        Assert.Equal([2], voicing.ManualsFor(1));
        Assert.Equal([0], voicing.ManualsFor(2));
    }

    [Fact]
    public void The_intonation_plays_the_first_phrase_and_the_hymns_close_then_one_beat_of_rest()
    {
        var hymn = Hymn();
        var intonation = Harmony.Intonation(hymn, 0, hymn.DurationSeconds);
        var notes = new SongNotes(intonation).Notes;
        // The first phrase of the file: the soprano's 60 64 67 72
        Assert.Contains(notes, n => n.Pitch == 72 && n.Start is > 2.9 and < 3.1);
        // Four notes are not an incipit: the second phrase follows (71 69 67 60), then the hymn's own close after a breath
        var close = notes.Where(n => n.Start is > 4.9 and < 18).ToList();
        Assert.Contains(close, n => n.Pitch == 71 && n.Track == 1);
        Assert.Contains(close, n => n.Pitch == 69);
        Assert.Contains(close, n => n.Track == 2 && n.Pitch == 36);
        // It ends with the hymn's own close (on the tonic, C in the pedal), no chord added for the choir, then one beat of rest
        double lastAt = notes.Max(n => n.Start);
        var last = notes.Where(n => n.Start > lastAt - 0.05).ToList();
        Assert.Contains(last, n => n.Pitch % 12 == 0 && n.Track == 1);
        Assert.Contains(last, n => n.Track == 2 && n.Pitch == 36);
        Assert.Equal(1.0, intonation.DurationSeconds - notes.Max(n => n.End), 0.05);
    }

    [Fact]
    public void The_closing_holds_the_sounding_chord_then_plays_the_hymns_own_last_phrase()
    {
        var hymn = Hymn3();
        var material = new HymnMaterial(hymn, 0, hymn.DurationSeconds);
        Assert.Equal(3, material.Phrases.Count);
        var closing = Harmony.Closing(material, [50, 65, 69, 74]);   // the chord sounding at the end of the middle phrase
        var notes = new SongNotes(closing).Notes;
        var hinge = notes.Where(n => n.Start < 0.1).ToList();
        Assert.Contains(hinge, n => n.Pitch == 74 && n.Track == 1);
        Assert.Contains(hinge, n => n.Track == 2 && n.Pitch == 50);
        // From the second beat: the last phrase as written, 71 69 67 60 with its bass 43 41 43 36
        var tail = notes.Where(n => n.Start > 0.9).ToList();
        Assert.Equal([60, 67, 69, 71], tail.Where(n => n.Track == 1 && n.Pitch >= 60 && n.Pitch != 62).Select(n => n.Pitch).Distinct().Order().ToArray());
        Assert.Equal(36, tail.Where(n => n.Track == 2).MaxBy(n => n.Start).Pitch);
    }

    [Fact]
    public void The_fallback_cadence_is_IV_then_tonic_over_the_fifth_then_V7_then_a_held_tonic_with_the_bass_on_the_pedal()
    {
        var cadence = Harmony.Cadence(new MusicalKey(0, false), [60, 64, 67, 72], beat: 1.0);
        var notes = new SongNotes(cadence).Notes;
        IEnumerable<int> Voices(double from, double to, int track) => notes.Where(n => n.Start >= from - 0.1 && n.Start < to - 0.1 && n.Track == track).Select(n => n.Pitch % 12);
        // IV (F A C) for two beats, then C E G over a G in the pedal, then G7 (G B D F), then the held tonic
        Assert.All(Voices(0, 2, 1), pc => Assert.Contains(pc, new[] { 5, 9, 0 }));
        Assert.Equal(5, Voices(0, 2, 2).Single());
        Assert.All(Voices(2, 3.4, 1), pc => Assert.Contains(pc, new[] { 0, 4, 7 }));
        Assert.Equal(7, Voices(2, 3.4, 2).Single());
        Assert.All(Voices(3.4, 5, 1), pc => Assert.Contains(pc, new[] { 7, 11, 2, 5 }));
        Assert.Equal(7, Voices(3.4, 5, 2).Single());
        Assert.All(Voices(5, 6, 1), pc => Assert.Contains(pc, new[] { 0, 4, 7 }));
        Assert.Equal(0, Voices(5, 6, 2).Single());
        Assert.True(cadence.DurationSeconds >= 10);
        Assert.Equal(72, notes.Where(n => n.Start >= 4.9 && n.Track == 1).Max(n => n.Pitch));
    }

    [Fact]
    public void The_continuation_is_variations_on_the_hymn_itself()
    {
        var hymn = Hymn();
        var improviser = new Improviser(hymn, 0, hymn.DurationSeconds, seed: 7);
        Assert.Equal(2, improviser.PhraseCount);
        var key = improviser.Key;
        static int[] Top(IReadOnlyList<SongNote> notes) => notes.Where(n => n.Track == 1).GroupBy(n => Math.Round(n.Start, 1)).OrderBy(g => g.Key).Select(g => g.Max(n => n.Pitch)).ToArray();
        // The first round is the hymn as written, the tune on top and the file's bass on the pedal
        var first = new SongNotes(improviser.NextPhrase()).Notes;
        Assert.Equal([60, 64, 67, 72], Top(first));
        Assert.Equal([48, 48, 43, 48], first.Where(n => n.Track == 2).OrderBy(n => n.Start).Select(n => n.Pitch).ToArray());
        var second = new SongNotes(improviser.NextPhrase()).Notes;
        Assert.Equal([71, 69, 67, 60], Top(second));
        Assert.Contains(60, improviser.LastChord);
        Assert.Contains(36, improviser.LastChord);
        int tuneInPedal = 0;
        for (int i = 0; i < 10; i++)
        {
            var phrase = new SongNotes(improviser.NextPhrase()).Notes;
            Assert.NotEmpty(phrase);
            Assert.All(phrase, n => Assert.True(key.Contains(n.Pitch), $"{n.Pitch} is out of C major"));
            Assert.Contains(phrase, n => n.Track == 2);   // a bass on the pedal
            Assert.InRange(phrase.Max(n => n.End), 3, 24);
            var pedal = phrase.Where(n => n.Track == 2).OrderBy(n => n.Start).Select(n => n.Pitch).ToArray();
            if (pedal.SequenceEqual([48, 52, 55, 60]) || pedal.SequenceEqual([47, 45, 43, 36])) tuneInPedal++;
        }
        Assert.True(tuneInPedal >= 1, "the tune was never heard in the pedal");
        Assert.Equal(62, improviser.Transpose(60, 1));
        Assert.Equal(57, improviser.Transpose(60, -2));
        Assert.Equal(72, improviser.Transpose(71, 1));
        Assert.Equal(63, improviser.Transpose(61, 1));    // a chromatic note moves with its neighbour
    }

    private static double Run(HymnPlayer hymn, Target target, double from, double until, Func<bool>? stopWhen = null)
    {
        double t = from;
        for (; t < until; t += 0.01)
        {
            if (!hymn.Pump(t, target)) break;
            if (stopWhen?.Invoke() == true) break;
        }
        return t;
    }

    [Fact]
    public void Intone_plays_the_intonation_then_the_first_verse_by_itself()
    {
        // 7 Nov 2026: nothing is made up unless asked; without it «Intona» starts the verse straight away
        var plain = new HymnPlayer(Hymn(), verses: 1);
        plain.Intone();
        Assert.Equal(HymnPhase.Verse, plain.Phase);

        var hymn = new HymnPlayer(Hymn(), verses: 1) { BreathSeconds = 1, InventIntonation = true };
        var target = new Target();
        hymn.Intone();
        Assert.Equal(HymnPhase.Intoning, hymn.Phase);
        Run(hymn, target, 0, 60, () => hymn.Phase == HymnPhase.Verse);
        Assert.Equal(HymnPhase.Verse, hymn.Phase);
        Assert.True(target.Log.Count(l => l.On) >= 4 + 3);   // the phrase and the chord were sent
        double end = Run(hymn, target, 9, 60);
        Assert.Equal(HymnPhase.Finished, hymn.Phase);
        Assert.InRange(end, 15, 25);
    }

    [Fact]
    public void Closing_with_a_cadence_waits_for_the_end_of_the_phrase()
    {
        var hymn = new HymnPlayer(Hymn(), verses: 3);
        var target = new Target();
        hymn.Play();
        Run(hymn, target, 0, 2.0);
        hymn.CloseWithCadence(target);
        Assert.True(hymn.ClosePending);
        Assert.Equal(HymnPhase.Verse, hymn.Phase);
        // Only the last phrase of the verse is left at 5 s: it is the best close, the hymn ends with it (one verse of three)
        double t = Run(hymn, target, 2.0, 60);
        Assert.Equal(HymnPhase.Finished, hymn.Phase);
        Assert.InRange(t, 9.5, 11.5);
        Assert.False(hymn.ClosePending);
        Assert.Contains(target.Log, l => l.Note == 69 && l.On);
    }

    [Fact]
    public void Closing_before_the_last_phrase_plays_the_hymns_close_at_the_end_of_the_phrase()
    {
        var hymn = new HymnPlayer(Hymn3(), verses: 3);
        var target = new Target();
        hymn.Play();
        Run(hymn, target, 0, 2.0);
        hymn.CloseWithCadence(target);
        Assert.Equal(HymnPhase.Verse, hymn.Phase);
        double t = Run(hymn, target, 2.0, 60, () => hymn.Phase == HymnPhase.Cadence);
        Assert.InRange(t, 4.9, 5.4);                          // the first phrase ends at 5 s
        Run(hymn, target, t, 60);
        Assert.Equal(HymnPhase.Finished, hymn.Phase);
        Assert.DoesNotContain(target.Log, l => l.Note == 76 && l.On);   // the middle phrase (E5) never sounded
        Assert.Contains(target.Log, l => l.Note == 69 && l.On);         // the hymn's own last phrase did
    }

    [Fact]
    public void Continue_goes_on_after_the_last_verse_until_the_cadence_is_asked()
    {
        var hymn = new HymnPlayer(Hymn(), verses: 1) { BreathSeconds = 0.5, Seed = 3 };
        var target = new Target();
        hymn.Play();
        hymn.Continue();
        double t = Run(hymn, target, 0, 60, () => hymn.Phase == HymnPhase.Continuing);
        Assert.Equal(HymnPhase.Continuing, hymn.Phase);
        Assert.InRange(t, 10, 12);
        int before = target.Log.Count;
        t = Run(hymn, target, t, t + 12);
        Assert.Equal(HymnPhase.Continuing, hymn.Phase);
        Assert.True(target.Log.Count > before + 10);
        hymn.CloseWithCadence(target);
        Run(hymn, target, t, t + 30);
        Assert.Equal(HymnPhase.Finished, hymn.Phase);
    }

    [Fact]
    public void Words_come_in_stanzas_with_the_refrain_after_each()
    {
        var stanzas = HymnText.Stanzas("Rit.\nSanto, santo, santo\n\nPrima strofa\nriga due\n\nSeconda strofa\n");
        Assert.Equal(2, stanzas.Count);
        Assert.StartsWith("Prima strofa\nriga due", stanzas[0], StringComparison.Ordinal);
        Assert.EndsWith("Santo, santo, santo", stanzas[0], StringComparison.Ordinal);
        Assert.StartsWith("Seconda strofa", stanzas[1], StringComparison.Ordinal);
    }
}
