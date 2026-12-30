using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

public class MidiScoreTests
{
    private const double Quarter = 0.5; // seconds at 120 BPM

    private static NoteEvent Note(int midi, double onQuarters, double lengthQuarters) =>
        new(0, "Grand'Organo", midi, onQuarters * Quarter, (onQuarters + lengthQuarters) * Quarter);

    private static MidiSong Song(int beats, int beatUnit, params NoteEvent[] notes) =>
        MidiSong.Read(new MidiFileBuilder().AddTempoTrack(120, beats, beatUnit).AddNoteTrack("Grand'Organo", 1, notes, notes.Max(n => n.OffSeconds)).Build());

    private static ScoreModel Score(MidiSong song) => MidiScore.Build(song, (_, _) => 0, ["Grand'Organo"], pedalManual: null);

    private static IEnumerable<ScoreElement> Elements(ScoreModel score) =>
        score.Parts.SelectMany(p => p.Staves).SelectMany(s => s.Voices).SelectMany(v => v.Bars).SelectMany(b => b);

    [Fact]
    public void The_file_keeps_its_ticks_tempo_and_time_signature()
    {
        var song = Song(3, 4, Note(60, 1, 1));
        Assert.Equal(3, song.TimeSignatures[0].Beats);
        Assert.Equal(4, song.TimeSignatures[0].BeatUnit);
        var on = song.Events.First(e => e.Kind == MidiSongEventKind.NoteOn);
        Assert.Equal(song.Division, on.Tick);
        Assert.Equal(0.5, song.SecondsAt(on.Tick), 6);
    }

    [Fact]
    public void A_manual_with_the_tune_above_middle_C_and_voices_below_gets_two_staves_not_a_bass_clef()
    {
        // A reduction for organ: the tune around G4 over three voices that go down to G3 - the average is under middle C
        var score = Score(Song(4, 4, Note(67, 0, 1), Note(55, 0, 1), Note(59, 0, 1), Note(62, 0, 1), Note(69, 1, 1), Note(57, 1, 1), Note(60, 1, 1), Note(64, 1, 1),
            Note(71, 2, 1), Note(55, 2, 1), Note(62, 2, 1), Note(67, 2, 1)));
        var staves = score.Parts.Single().Staves;
        Assert.Equal(2, staves.Count);
        Assert.False(staves[0].Bass);
        Assert.True(staves[1].Bass);
    }

    [Fact]
    public void Bar_one_starts_at_tick_zero_and_follows_the_file_meter()
    {
        // A note on the second beat stays on the second beat: nothing is shifted to the first attack
        var score = Score(Song(3, 4, Note(60, 1, 1), Note(62, 3, 3)));
        Assert.Equal(3, score.BeatsPerBar);
        Assert.Equal(3 * score.Units, score.BarUnits);
        var first = Elements(score).First(e => !e.IsRest);
        Assert.Equal(score.Units, first.Start);
        Assert.Equal(2, score.Bars);
    }

    [Fact]
    public void Every_written_note_maps_back_to_the_second_it_sounds()
    {
        var song = Song(4, 4, Note(60, 0, 1), Note(64, 1.5, 0.5), Note(67, 2, 2), Note(72, 4.25, 0.25));
        var score = Score(song);
        var starts = Elements(score).Where(e => !e.IsRest && !e.TieStop).Select(e => MidiScore.SecondsAt(song, score, e.Start)).ToList();
        Assert.Equal(new[] { 0, 0.75, 1.0, 2.125 }, starts.Select(s => Math.Round(s, 6)));
    }

    [Fact]
    public void Tracks_no_manual_plays_in_a_piece_of_music_alone_get_no_name_above_the_staff()
    {
        // 8 Nov 2026: «Left», «Right», «Traccia 5» said nothing to the reader; only a canto (with words) names its tracks
        var bytes = new MidiFileBuilder().AddTempoTrack(120, 4, 4)
            .AddNoteTrack("Flauto", 1, [Note(72, 0, 1)], 1)
            .AddNoteTrack("Basso", 2, [Note(40, 0, 1)], 1).Build();
        var score = MidiScore.Build(MidiSong.Read(bytes), (_, _) => -1, ["Pedale"], pedalManual: 0);
        Assert.Equal(2, score.Parts.Count);
        Assert.All(score.Parts, p => Assert.Equal("", p.Name));
    }

    [Fact]
    public void An_accidental_lasts_to_the_bar_line_and_a_natural_cancels_it()
    {
        // C major: F#, F#, F in one bar, F# again in the next
        var score = Score(Song(4, 4, Note(66, 0, 1), Note(66, 1, 1), Note(65, 2, 1), Note(66, 4, 1)));
        var shown = Elements(score).Where(e => !e.IsRest).Select(e => e.Pitches[0].Shown).ToList();
        Assert.Equal(new[] { Accidental.Sharp, Accidental.None, Accidental.Natural, Accidental.Sharp }, shown);
    }

    [Fact]
    public void The_key_signature_says_the_flat_so_only_the_natural_is_printed()
    {
        var notes = new[] { Note(70, 0, 1), Note(71, 1, 1), Note(70, 2, 1) }; // Bb, B, Bb in F major
        var score = ScoreBuilder.Build(notes, ["GO"], new ScoreOptions(Bpm: 120, KeepOrigin: true, KeyFifths: -1));
        Assert.Equal(-1, score.Fifths);
        var shown = Elements(score).Where(e => !e.IsRest).Select(e => (e.Pitches[0].Step, e.Pitches[0].Shown)).ToList();
        Assert.Equal(new[] { ("B", Accidental.None), ("B", Accidental.Natural), ("B", Accidental.Flat) }, shown);
    }

    [Fact]
    public void A_note_tied_from_before_shows_no_accidental()
    {
        // F# held across the bar line: the tied half in bar two prints nothing
        var score = Score(Song(4, 4, Note(66, 3, 2)));
        var parts = Elements(score).Where(e => !e.IsRest).ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal(Accidental.Sharp, parts[0].Pitches[0].Shown);
        Assert.True(parts[1].TieStop);
        Assert.Equal(Accidental.None, parts[1].Pitches[0].Shown);
    }

    /// <summary>6 Dec 2026, user (Bach's chorales): two staves for the hands and one for the pedal, not a grand staff per track.</summary>
    [Fact]
    public void An_organ_piece_is_written_on_a_staff_per_hand_and_one_for_the_pedal()
    {
        NoteEvent N(int midi, double on) => new(0, "", midi, on * Quarter, (on + 1) * Quarter);
        var right = Enumerable.Range(0, 16).Select(i => N(i % 2 == 0 ? 55 : 84, i)).ToArray();   // wide: alone it took two staves
        var left = Enumerable.Range(0, 16).Select(i => N(i % 2 == 0 ? 36 : 67, i)).ToArray();
        var pedal = Enumerable.Range(0, 8).Select(i => N(36 + i, i * 2)).ToArray();
        var song = MidiSong.Read(new MidiFileBuilder().AddTempoTrack(120, 4, 4)
            .AddNoteTrack("right", 1, right, 8).AddNoteTrack("left", 2, left, 8).AddNoteTrack("pedal", 3, pedal, 8).Build());
        // as a canto plays it: every track by itself, the voicing's pedal track on the pedal (manual 0)
        int pedalTrack = song.TrackNames.ToList().IndexOf("pedal");
        var score = MidiScore.Build(song, (t, _) => t == pedalTrack ? 0 : -1, ["Pedale", "Grand'Organo"], pedalManual: 0);
        Assert.Equal(3, score.Parts.Sum(p => p.Staves.Count));
        Assert.False(score.Parts[0].Staves.Single().Bass);
        Assert.True(score.Parts[1].Staves.Single().Bass);
        Assert.True(score.Parts[^1].Pedal);
        // a recording of Ripieno (tracks named after the manuals) stays by manual
        var recording = MidiSong.Read(new MidiFileBuilder().AddTempoTrack(120, 4, 4)
            .AddNoteTrack("Grand'Organo", 1, right, 8).AddNoteTrack("Positivo", 2, left, 8).Build());
        Assert.Equal(4, MidiScore.Build(recording, (t, _) => t - 1, ["Grand'Organo", "Positivo"], pedalManual: null).Parts.Sum(p => p.Staves.Count));
    }

    /// <summary>
    /// 24 Dec 2026, user: the left hand of a MIDI file, mostly under middle C, is written in bass clef; one that plays
    /// mostly above it (the trio sonatas) and every right hand stay in treble. Bach's pieces of the repository's Canti.
    /// </summary>
    [Theory]
    [InlineData("Preludio in la maggiore BWV 536", true)]
    [InlineData("Preludio in do minore BWV 549", true)]
    [InlineData("Toccata e fuga in re minore BWV 565", true)]
    [InlineData("Wachet auf (Sveglia, ci chiama la voce) BWV 645", true)]
    [InlineData("Lobt Gott, ihr Christen allzugleich BWV 609 (2)", true)]
    [InlineData("Trio Sonata IV in e minor BWV 528, parte 1", false)]
    [InlineData("Trio Sonata V in C major BWV 529, parte 1", false)]
    [InlineData("Ich ruf' zu dir, Herr Jesu Christ BWV 639 (2)", false)]
    public void The_left_hand_is_in_bass_clef_when_most_of_it_is_under_middle_C(string piece, bool bass)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Canti"))) dir = dir.Parent;
        using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(dir!.FullName, "Canti", "Bach, " + piece + ".cantoRipieno"));
        using var midi = new MemoryStream();
        using (var entry = zip.GetEntry("musica.mid")!.Open()) entry.CopyTo(midi);
        var song = MidiSong.Read(midi.ToArray());
        int pedal = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Max(e => e.Track);   // the feet come last in all of these
        var score = MidiScore.Build(song, (t, _) => t == pedal ? 0 : -1, ["Pedale", "Grand'Organo"], pedalManual: 0);
        Assert.Equal([false, bass, true], score.Parts.Select(p => p.Staves.Single().Bass));
    }
}
