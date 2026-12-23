using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>A canto set up by the organist: sections by bar, played in the order written, never guessed.</summary>
public class CantoTests
{
    private sealed class Target : IMidiSongTarget
    {
        public List<int> Downs { get; } = new();
        public void Note(int track, int channel, int note, int velocity) { if (velocity > 0) Downs.Add(note); }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    /// <summary>
    /// Six bars of 4/4 at 60 BPM (4 s a bar), one quarter note a beat: bars 1-2 an introduction (48..55), bars 3-4 a
    /// verse (60..67), bars 5-6 a refrain (72..79). The last note of the verse is held over into the refrain.
    /// </summary>
    private static MidiSong Song()
    {
        var notes = new List<NoteEvent>();
        for (int i = 0; i < 24; i++)
        {
            int pitch = (i / 8) switch { 0 => 48, 1 => 60, _ => 72 } + i % 8;
            double length = i == 15 ? 3 : 0.9;   // the verse's last note rings 2 s into bar 5
            notes.Add(new NoteEvent(1, "Grand'Organo", pitch, i, i + length));
        }
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, 24);
        return MidiSong.Read(builder.Build());
    }

    private static Canto Sample() => new()
    {
        Sections =
        [
            new() { Name = "Introduzione", Kind = CantoSectionKind.Introduzione, FromBar = 1, ToBar = 2 },
            new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 3, ToBar = 4 },
            new() { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 5, ToBar = 6 },
        ],
        Intro = "Introduzione",
        Before = ["Ritornello"],
        Round = ["Strofa", "Ritornello"],
    };

    private static List<int> Downs(MidiSong song) =>
        song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => e.Data1).ToList();

    private static IEnumerable<int> Run(int from, int count = 8) => Enumerable.Range(from, count);

    [Fact]
    public void Bars_follow_the_time_signature()
    {
        var song = Song();
        var bars = new BarMap(song);
        Assert.Equal(6, bars.Count);
        Assert.Equal(0, bars.TickAt(1));
        Assert.Equal(2L * 4 * song.Division, bars.TickAt(3));
        Assert.Equal(2L * 4 * song.Division + 3 * song.Division, bars.TickAt(3, 4));
        Assert.Equal((3, 4), bars.At(bars.TickAt(3, 4)));
    }

    /// <summary>
    /// 10 Nov 2026, user (Magnificat): a hymn on an upbeat of one beat, its last bar three beats long; the next
    /// stanza's upbeat follows the held last note at once, no beat of silence between the stanzas.
    /// </summary>
    [Fact]
    public void An_upbeat_and_the_short_last_bar_make_one_bar_between_stanzas()
    {
        var notes = new List<NoteEvent>
        {
            new(1, "Grand'Organo", 62, 0, 0.9),            // upbeat, bar 1 (one beat)
        };
        for (int i = 0; i < 8; i++) notes.Add(new NoteEvent(1, "Grand'Organo", 64 + i, 1 + i, 1.9 + i));   // bars 2-3
        notes.Add(new NoteEvent(1, "Grand'Organo", 67, 9, 12));    // bar 4: a dotted half, three beats
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, 12);
        var read = MidiSong.Read(builder.Build());
        long q = read.Division;
        var song = new MidiSong
        {
            Events = read.Events, TrackNames = read.TrackNames, Division = read.Division, Tempos = read.Tempos,
            TimeSignatures = read.TimeSignatures, KeySignatures = read.KeySignatures,
            BarStarts = [0, q, 5 * q, 9 * q],   // the measures of the score (MusicXML)
        };

        var bars = new BarMap(song);
        Assert.Equal(4, bars.Count);
        Assert.Equal(12 * q, bars.TickAt(5));   // the last bar ends after its three beats

        var canto = new Canto
        {
            Sections = [new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 4 }],
            Round = ["Strofa"],
        };
        // The time of the whole bar is kept, but not empty (user: «il tempo dell'ultima battuta ci stava, era solo troppo
        // vuoto»): the last note is held through the extra beat but for half a beat of breath, then the next upbeat
        var p = CantoRender.Render(song, canto, stanzas: 2);
        var secondUpbeat = p.Song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data1 == 62).ElementAt(1);
        Assert.Equal(13 * q, secondUpbeat.Tick);
        var lastNoteEnd = p.Song.Events.First(e => e.Kind == MidiSongEventKind.NoteOff && e.Data1 == 67 && e.Tick > 9 * q);
        Assert.Equal(12 * q + q / 2, lastNoteEnd.Tick);

        // a breath chosen in the canto is the silence; the time grows only when the breath is longer than the beat
        canto.BreathBeforeStanza = 2;
        p = CantoRender.Render(song, canto, stanzas: 2);
        Assert.Equal(14 * q, p.Song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data1 == 62).ElementAt(1).Tick);
        Assert.Equal(12 * q, p.Song.Events.First(e => e.Kind == MidiSongEventKind.NoteOff && e.Data1 == 67 && e.Tick > 9 * q).Tick);
    }

    [Fact]
    public void Sections_are_played_in_the_written_order_with_the_refrain_first()
    {
        var p = CantoRender.Render(Song(), Sample(), stanzas: 2);
        // Refrain once before, then verse + refrain for each of the two stanzas
        var expected = Run(72).Concat(Run(60)).Concat(Run(72)).Concat(Run(60)).Concat(Run(72)).ToList();
        Assert.Equal(expected, Downs(p.Song));
        Assert.Equal(2, p.VerseStarts.Count);
        Assert.Equal(0, p.VerseStarts[0], 2);
        Assert.Equal(24, p.VerseStarts[1], 2);   // 3 sections of 8 s in the first stanza
        Assert.Equal(Run(48), Downs(p.Intro!));
        Assert.Null(p.Ending);
    }

    [Fact]
    public void The_attack_is_what_the_canto_says_and_nothing_is_made_up_unless_asked()
    {
        // 7 Nov 2026: the first bars of what the choir sings first (here the refrain), the marked introduction, or nothing
        var canto = Sample();
        canto.Attack = CantoAttack.Battute;
        canto.AttackBars = 1;
        var p = CantoRender.Render(Song(), canto, stanzas: 1);
        Assert.Equal(Run(72, 4), Downs(p.Intro!));
        Assert.False(p.Invent);

        canto.Attack = null;   // default: the marked introduction
        Assert.Equal(Run(48), Downs(CantoRender.Render(Song(), canto, stanzas: 1).Intro!));

        canto.Attack = CantoAttack.Nessuno;
        var none = CantoRender.Render(Song(), canto, stanzas: 1);
        Assert.Null(none.Intro);
        Assert.False(new HymnPlayer(none, 1).HasAttack);

        canto.Attack = CantoAttack.Inventato;
        var made = CantoRender.Render(Song(), canto, stanzas: 1);
        Assert.Null(made.Intro);
        Assert.True(new HymnPlayer(made, 1).HasAttack);

        canto.Attack = CantoAttack.Battute;
        canto.MusicOnly = true;   // an organ piece never has an introduction
        Assert.Null(CantoRender.Render(Song(), canto, stanzas: 1).Intro);
    }

    [Fact]
    public void An_organ_piece_drops_octave_copies_and_plays_a_trio_on_two_manuals_and_the_pedal()
    {
        // 7 Nov 2026: Mutopia files double the pedal an octave below (16') and write it under the pedal's compass
        static List<NoteEvent> Line(int from, string track, int channel) =>
            Enumerable.Range(0, 8).Select(i => new NoteEvent(channel, track, from + i % 5, i, i + 0.9)).ToList();
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Trio");
        builder.AddNoteTrack("right", 1, Line(72, "right", 1), 8);
        builder.AddNoteTrack("left", 2, Line(67, "left", 2), 8);
        builder.AddNoteTrack("", 3, Line(36, "", 3), 8);
        builder.AddNoteTrack("", 4, Line(24, "", 4), 8);   // the same pedal line an octave below
        var song = OrganPiece.Clean(MidiSong.Read(builder.Build()));

        var v = HymnVoicing.PlanOrganPiece(song, manuals: 3, hasPedals: true, main: 1, secondManual: 2);
        Assert.Equal(3, v.PlayedTracks.Count);
        Assert.Equal([0], v.ManualsFor(v.PedalTrack));
        Assert.True(song.Events.Where(e => e.Track == v.PedalTrack && e.Kind == MidiSongEventKind.NoteOn).All(e => e.Data1 >= 36));
        var hands = v.PlayedTracks.Where(t => t != v.PedalTrack).Select(t => v.ManualsFor(t)[0]).Order().ToList();
        Assert.Equal([1, 2], hands);   // the hands cross in the same range: a trio
    }

    [Fact]
    public void A_pedal_track_named_organ_pedal_is_the_feet_and_is_raised_into_the_pedalboard()
    {
        // 18 Dec 2026: Suzuki's Bach names the tracks «Organ Right / Left / Pedal», pedal on channel 3 from C 24
        Assert.True(HymnVoicing.IsPedalName("Organ Pedal"));
        Assert.True(HymnVoicing.IsPedalName("Pedale"));
        Assert.False(HymnVoicing.IsPedalName("Organ Left"));
        static List<NoteEvent> Line(int from, string track, int channel) =>
            Enumerable.Range(0, 8).Select(i => new NoteEvent(channel, track, from + i % 5, i, i + 0.9)).ToList();
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "BWV 553");
        builder.AddNoteTrack("Organ Right", 1, Line(72, "Organ Right", 1), 8);
        builder.AddNoteTrack("Organ Left", 2, Line(55, "Organ Left", 2), 8);
        builder.AddNoteTrack("Organ Pedal", 3, Line(24, "Organ Pedal", 3), 8);
        var song = OrganPiece.Clean(MidiSong.Read(builder.Build()));
        var v = HymnVoicing.PlanOrganPiece(song, manuals: 3, hasPedals: true, main: 1, secondManual: 2);
        Assert.Equal("Organ Pedal", song.TrackNames[v.PedalTrack]);
        Assert.True(song.Events.Where(e => e.Track == v.PedalTrack && e.Kind == MidiSongEventKind.NoteOn).All(e => e.Data1 >= 36));
    }

    [Fact]
    public void A_note_held_over_a_cut_ends_with_its_section()
    {
        var canto = Sample();
        canto.BreathBeforeRefrain = 1;   // a breath after the verse: the refrain does not follow on, the held note stops
        var p = CantoRender.Render(Song(), canto, stanzas: 1);
        var song = p.Song;
        // The verse starts at 8 s in the new song; its last note (67) is struck at 15 s and must be released at 16 s
        var off = song.Events.First(e => e.Kind == MidiSongEventKind.NoteOff && e.Data1 == 67);
        Assert.Equal(16, off.Seconds, 2);
        Assert.Equal(song.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn), song.Events.Count(e => e.Kind == MidiSongEventKind.NoteOff));
    }

    [Fact]
    public void A_note_tied_into_the_next_section_written_after_it_goes_on()
    {
        // 6 Nov 2026: «Introduzione 1» bar 1 + «Introduzione 2» bar 2, a chord tied over the bar line fell silent in bar 2
        var p = CantoRender.Render(Song(), Sample(), stanzas: 1);
        var off = p.Song.Events.First(e => e.Kind == MidiSongEventKind.NoteOff && e.Data1 == 67);
        Assert.Equal(18, off.Seconds, 2);   // verse then refrain as written: 67 rings 2 s into the refrain, as in the file
        var split = Sample();
        split.Sections[0] = new() { Name = "Introduzione 1", Kind = CantoSectionKind.Introduzione, FromBar = 1, ToBar = 1 };
        split.Sections.Insert(1, new() { Name = "Introduzione 2", Kind = CantoSectionKind.Introduzione, FromBar = 2, ToBar = 2 });
        Assert.Equal(Run(48), Downs(CantoRender.Render(Song(), split, stanzas: 1).Intro!));
    }

    [Fact]
    public void The_sections_are_named_where_they_begin()
    {
        var p = CantoRender.Render(Song(), Sample(), stanzas: 2);
        Assert.Equal([(0.0, "Ritornello"), (8.0, "Strofa 1"), (16.0, "Ritornello"), (24.0, "Strofa 2"), (32.0, "Ritornello")],
            p.Song.Sections.Select(s => (Math.Round(s.Seconds, 2), s.Label)).ToList());
        var split = Sample();
        split.Sections[0] = new() { Name = "Introduzione 1", Kind = CantoSectionKind.Introduzione, FromBar = 1, ToBar = 1 };
        split.Sections.Insert(1, new() { Name = "Introduzione 2", Kind = CantoSectionKind.Introduzione, FromBar = 2, ToBar = 2 });
        Assert.Equal([(0.0, "Introduzione")], CantoRender.Render(Song(), split, stanzas: 1).Intro!.Sections.ToList());
    }

    [Fact]
    public void The_stand_shows_the_intro_and_the_stanzas_as_one_score()
    {
        var p = CantoRender.Render(Song(), Sample(), stanzas: 1);
        var shown = p.Shown!;
        Assert.Equal(Run(48).Concat(Downs(p.Song)).ToList(), Downs(shown));
        Assert.Equal((0.0, "Introduzione"), shown.Sections[0]);
        Assert.Equal(8, shown.Sections[1].Seconds, 2);   // the refrain sung first, right after the 8 s intro
        Assert.Equal(p.Song.DurationSeconds + 8, shown.DurationSeconds, 2);
    }

    [Fact]
    public void Written_out_stanzas_are_played_in_turn()
    {
        var canto = new Canto
        {
            Sections =
            [
                new() { Name = "Strofa 1", FromBar = 3, ToBar = 4 },
                new() { Name = "Strofa 2", FromBar = 5, ToBar = 6 },
                new() { Name = "Strofa", FromBar = 1, ToBar = 2 },
            ],
            Round = ["Strofa"],
        };
        var p = CantoRender.Render(Song(), canto, stanzas: 3);
        Assert.Equal(Run(60).Concat(Run(72)).Concat(Run(48)).ToList(), Downs(p.Song));   // the third has no own section
    }

    [Fact]
    public void A_section_can_start_on_an_upbeat()
    {
        var canto = new Canto
        {
            Sections = [new() { Name = "Strofa", FromBar = 2, FromBeat = 4, ToBar = 3, ToBeat = 4 }],
        };
        var p = CantoRender.Render(Song(), canto, stanzas: 1);
        Assert.Equal([55, 60, 61, 62], Downs(p.Song));
    }

    [Fact]
    public void The_hymn_plays_the_intro_the_stanzas_and_the_coda_and_nothing_else()
    {
        var canto = Sample();
        canto.Before.Clear();
        canto.Round = ["Strofa"];
        canto.After = ["Ritornello"];
        var hymn = new HymnPlayer(CantoRender.Render(Song(), canto, stanzas: 12), verses: 2) { BreathSeconds = 0.5 };
        Assert.True(hymn.FromCanto);
        var target = new Target();
        hymn.Intone();
        bool more = true;
        double t = 0;
        for (; more && t < 80; t += 0.01) more = hymn.Pump(t, target);
        Assert.False(more);
        Assert.Equal(Run(48).Concat(Run(60)).Concat(Run(60)).Concat(Run(72)).ToList(), target.Downs);
    }

    [Fact]
    public void A_canto_goes_on_in_time_from_the_intro_to_the_stanzas_without_breaths()
    {
        var canto = Sample();
        canto.Before.Clear();
        canto.Round = ["Strofa"];
        var hymn = new HymnPlayer(CantoRender.Render(Song(), canto, stanzas: 12), verses: 2) { BreathSeconds = 2 };
        var downs = new List<(double Clock, int Pitch)>();
        var target = new TimedTarget(downs);
        hymn.Intone();
        bool more = true;
        for (double t = 0; more && t < 60; t += 0.005) { target.Clock = t; more = hymn.Pump(t, target); }
        // Intro 0-8 s, stanza 1 from 8 s, stanza 2 one beat after its end (17 s): the stanza ends on a held note, which goes on
        // through that beat but for the choir's half-beat breath (10 Nov 2026); never the hymn player's 2 s breath
        Assert.Equal(60, downs.First(d => d.Clock > 7.5).Pitch);
        Assert.InRange(downs.First(d => d.Clock > 7.5).Clock, 7.95, 8.1);
        Assert.InRange(downs.Where(d => d.Pitch == 60).ElementAt(1).Clock, 16.95, 17.1);
    }

    [Theory]
    [InlineData(1.0, false)]
    [InlineData(1.25, false)]
    [InlineData(0.8, true)]
    public void The_planned_length_is_what_the_canto_really_lasts(double speed, bool coda)
    {
        // 10 Nov 2026, user: the clock said 9:29 for a canto of two minutes (it counted the twelve stanzas laid out)
        var canto = Sample();
        canto.Before.Clear();
        canto.Round = ["Strofa"];
        if (coda) canto.After = ["Ritornello"];
        var hymn = new HymnPlayer(CantoRender.Render(Song(), canto, stanzas: 12), verses: 2) { Speed = speed };
        double planned = hymn.PlannedSeconds;
        hymn.Intone();
        bool more = true;
        double t = 0, step = 0.002;
        for (; more && t < 200; t += step) more = hymn.Pump(t, new Target());
        Assert.InRange(planned, t - 0.3, t + 0.3);
        Assert.Equal(planned, hymn.ElapsedSeconds, 3);
    }

    private sealed class TimedTarget(List<(double Clock, int Pitch)> downs) : IMidiSongTarget
    {
        public double Clock;
        public void Note(int track, int channel, int note, int velocity) { if (velocity > 0) downs.Add((Clock, note)); }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    [Fact]
    public void Touching_refrains_marked_bar_by_bar_are_one_refrain()
    {
        var bars = new BarMap(Song());
        var canto = new Canto();
        CantoEdit.Mark(canto, bars, 1, 1, CantoSectionKind.Introduzione);
        CantoEdit.Mark(canto, bars, 2, 2, CantoSectionKind.Introduzione);
        CantoEdit.Mark(canto, bars, 3, 3, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 4, 4, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 5, 5, CantoSectionKind.Ritornello);
        CantoEdit.Mark(canto, bars, 6, 6, CantoSectionKind.Ritornello);
        Assert.Equal(["Introduzione", "Strofa 1", "Strofa 2", "Ritornello"], canto.Sections.Select(s => s.Name));
        Assert.Equal((1, 2), (canto.Section("Introduzione")!.FromBar, canto.Section("Introduzione")!.ToBar));
        Assert.Equal((5, 6), (canto.Section("Ritornello")!.FromBar, canto.Section("Ritornello")!.ToBar));
    }

    [Fact]
    public void Marking_bars_builds_the_usual_form_and_numbers_written_out_stanzas()
    {
        var song = Song();
        var bars = new BarMap(song);
        var canto = new Canto();
        CantoEdit.Mark(canto, bars, 1, 2, CantoSectionKind.Introduzione);
        CantoEdit.Mark(canto, bars, 3, 4, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 6, 5, CantoSectionKind.Ritornello);   // tapped backwards
        Assert.Equal("Introduzione", canto.Intro);
        Assert.Equal(["Strofa", "Ritornello"], canto.Round);              // a first refrain follows every stanza
        Assert.Equal(["Ritornello"], canto.Before);                        // and is sung first (4 Dec 2026)
        Assert.Equal((5, 6), (canto.Section("Ritornello")!.FromBar, canto.Section("Ritornello")!.ToBar));

        // Bar 4 as a second stanza: the first one shrinks to bar 3, both get numbers, the order keeps the plain name
        CantoEdit.Mark(canto, bars, 4, 4, CantoSectionKind.Strofa);
        Assert.Equal(["Introduzione", "Strofa 1", "Strofa 2", "Ritornello"], canto.Sections.Select(s => s.Name));
        Assert.Equal(3, canto.Section("Strofa 1")!.ToBar);
        var p = CantoRender.Render(song, canto, stanzas: 3);
        // The refrain first; stanza 3 starts again from the first written one
        Assert.Equal(Run(72).Concat(Run(60, 4)).Concat(Run(72)).Concat(Run(64, 4)).Concat(Run(72)).Concat(Run(60, 4)).Concat(Run(72)).ToList(), Downs(p.Song));

        CantoEdit.Clear(canto, bars, 1, 2);
        Assert.Null(canto.Intro);
        CantoEdit.SetRefrainFirst(canto, true);
        Assert.Equal("Ritornello  →  Strofa 1 + Ritornello  →  Strofa 2 + Ritornello  →  …", CantoEdit.Describe(canto));
        // 13 Nov 2026: with the stanzas known, one is said once and more are counted to the last
        Assert.Equal("Ritornello  →  Strofa 1 + Ritornello", CantoEdit.Describe(canto, 1));
        Assert.Equal("Ritornello  →  Strofa 1 + Ritornello  →  Strofa 2 + Ritornello  →  Strofa 3 + Ritornello", CantoEdit.Describe(canto, 3));
        Assert.Equal("Ritornello  →  Strofa 1 + Ritornello  →  Strofa 2 + Ritornello  →  …  →  Strofa 6 + Ritornello", CantoEdit.Describe(canto, 6));
    }

    // 13 Nov 2026, user: «alleluia ne ha solo una ma in liturgia me ne fa vedere 2» - the chords under the notes are not a stanza
    [Fact]
    public void A_line_of_chords_is_not_a_sung_stanza()
    {
        Assert.True(CantoRender.IsChordLine("Fa _ Fa Dom Fa Si♭ Si♭ Dom Fa Si♭ Si♭ Mi♭ Si♭ Sol m Fa Fa"));
        Assert.False(CantoRender.IsChordLine("Al-le-lu-ia, al-le-lu-ia!"));
    }

    // 4 Dec 2026, user: «rimaneva come prima ma fai fare comunque un respiro tra la strofa e il ritornello»
    [Theory]
    [InlineData(1.0, 3.5)]   // the stanza's last note held to the bar line: it gives up half a beat, the refrain starts in time
    [InlineData(1.5, 4.5)]   // tied over into the refrain: goes on as written
    public void Stanza_and_refrain_breathe_in_time(double lastLength, double lastOff)
    {
        var notes = Enumerable.Range(0, 8).Select(i => new NoteEvent(1, "Grand'Organo", 60 + i, i, i + (i == 3 ? lastLength : 1.0))).ToList();
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, 24);
        var song = MidiSong.Read(builder.Build());
        var canto = new Canto { Round = ["Strofa", "Ritornello"] };
        var bars = new BarMap(song);
        CantoEdit.Mark(canto, bars, 1, 1, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 2, 2, CantoSectionKind.Ritornello);
        CantoEdit.SetRefrainFirst(canto, false);
        var p = CantoRender.Render(song, canto, 1).Song;
        double OnAt(int pitch) => p.Events.First(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && e.Data1 == pitch).Seconds;
        double OffAt(int pitch) => p.Events.First(e => (e.Kind == MidiSongEventKind.NoteOff || e.Kind == MidiSongEventKind.NoteOn && e.Data2 == 0) && e.Data1 == pitch).Seconds;
        Assert.Equal(4.0, OnAt(64), 3);
        Assert.Equal(lastOff, OffAt(63), 3);
    }

    [Fact]
    public void Marking_inside_a_section_splits_it()
    {
        var bars = new BarMap(Song());
        var canto = new Canto();
        CantoEdit.Mark(canto, bars, 1, 6, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 3, 4, CantoSectionKind.Ritornello);
        Assert.Equal(["Strofa 1", "Ritornello", "Strofa 2"], canto.Sections.Select(s => s.Name));
        Assert.Equal((1, 2), (canto.Sections[0].FromBar, canto.Sections[0].ToBar));
        Assert.Equal((5, 6), (canto.Sections[2].FromBar, canto.Sections[2].ToBar));
    }

    [Fact]
    public void A_refrain_can_start_on_the_upbeat_and_the_stanza_before_gives_it_that_beat()
    {
        var bars = new BarMap(Song());
        var canto = new Canto();
        CantoEdit.Mark(canto, bars, 3, 4, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 5, 6, CantoSectionKind.Ritornello);
        var rit = canto.Section("Ritornello")!;
        Assert.True(CantoEdit.ShiftStart(canto, bars, rit, -1));
        Assert.Equal((4, 4), (rit.FromBar, rit.FromBeat));
        var strofa = canto.Section("Strofa")!;
        Assert.Equal((4, 4), (strofa.ToBar, strofa.ToBeat));
        Assert.Equal([67, 72, 73], Downs(CantoRender.Render(Song(), new Canto { Sections = [rit], Round = ["Ritornello"] }, 1).Song).Take(3));
        // Back again: the stanza gets its beat back and ends with its bar
        Assert.True(CantoEdit.ShiftStart(canto, bars, rit, 1));
        Assert.Equal((4, 0), (strofa.ToBar, strofa.ToBeat));
        // The first section cannot move before the start of the music
        var first = canto.Section("Strofa")!;
        CantoEdit.Mark(canto, bars, 1, 2, CantoSectionKind.Introduzione);
        Assert.False(CantoEdit.ShiftStart(canto, bars, canto.Section("Introduzione")!, -1));
        Assert.NotNull(first);
    }

    [Fact]
    public void A_section_says_its_first_word_even_when_it_starts_on_a_later_beat()
    {
        var plain = Song();
        var bars = new BarMap(plain);
        long beat = bars.BeatLength(bars.TickAt(5));
        long at = bars.TickAt(5, 3) + beat / 2;   // «Ma» on the half beat after the 3rd beat, as in «Madonna Nera»
        var words = new[] { (at, 1, "Ma-"), (at, 2, "Sal-"), (at + beat, 1, "don-"), (at + 2 * beat, 1, "na,"), (at + 3 * beat, 1, " Ma-") }
            .Select(w => new MidiSongEvent(0, MidiSongEventKind.Lyric, 0, w.Item2, 0, 0, w.Item3, w.Item1));
        var song = new MidiSong { Events = plain.Events.Concat(words).OrderBy(e => e.Tick).ToList(), TrackNames = plain.TrackNames, Division = plain.Division, Tempos = plain.Tempos };
        var canto = new Canto();
        CantoEdit.Mark(canto, bars, 3, 4, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 5, 6, CantoSectionKind.Ritornello);
        var rit = canto.Section("Ritornello")!;
        Assert.True(CantoEdit.ShiftStart(canto, bars, rit, 2));
        Assert.Equal((5, 3), (rit.FromBar, rit.FromBeat));
        Assert.Equal("Madonna", CantoEdit.FirstWord(song, bars, rit));
        Assert.Null(CantoEdit.FirstWord(song, bars, canto.Section("Strofa")!));
    }

    [Fact]
    public void The_first_draft_has_one_stanza_per_written_verse()
    {
        var notes = new List<NoteEvent>();
        int[] tune = [60, 62, 64, 65, 67, 65, 64, 62, 60, 64, 67, 72, 67, 64, 62, 60];
        for (int v = 0; v < 3; v++)
            for (int i = 0; i < tune.Length; i++) notes.Add(new NoteEvent(1, "Grand'Organo", tune[i], v * 16 + i, v * 16 + i + 0.9));
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, 48);
        var canto = CantoEdit.Guess(MidiSong.Read(builder.Build()), "Inno.mid");
        Assert.Equal(["Strofa 1", "Strofa 2", "Strofa 3"], canto.Sections.Select(s => s.Name));
        Assert.Equal([1, 5, 9], canto.Sections.Select(s => s.FromBar));
        Assert.Equal(["Strofa"], canto.Round);
    }

    [Fact]
    public void In_a_song_for_voice_and_organ_the_organ_leaves_the_sung_line_to_the_singers()
    {
        // Track 0: the tune with its words; track 1: the organ's chords
        var events = new List<MidiSongEvent>();
        for (int i = 0; i < 8; i++)
        {
            long tick = i * 480L;
            events.Add(new MidiSongEvent(i, MidiSongEventKind.NoteOn, 1, 67 + i % 3, 80, 0, Tick: tick));
            events.Add(new MidiSongEvent(i, MidiSongEventKind.Lyric, 0, 1, 0, 0, " la", tick));
            foreach (int p in new[] { 55, 59, 62 }) events.Add(new MidiSongEvent(i, MidiSongEventKind.NoteOn, 2, p, 80, 1, Tick: tick));
        }
        var song = new MidiSong { Events = events, TrackNames = ["S.", "Organo"] };
        var v = HymnVoicing.Plan(song, ["Pedale", "Grand'Organo"], hasPedals: true);
        Assert.True(v.IsSung(0));
        Assert.Empty(v.ManualsFor(0));
        Assert.Contains(1, v.ManualsFor(1));

        // A choir file (single lines, words under the soprano) keeps every voice on the organ
        var choir = new MidiSong { Events = events.Where(e => e.Track == 0 || e.Data1 == 55).ToList(), TrackNames = ["Soprano", "Basso"] };
        Assert.False(HymnVoicing.Plan(choir, ["Pedale", "Grand'Organo"], hasPedals: true).IsSung(0));
    }

    [Fact]
    public void A_cantoRipieno_holds_the_music_and_the_canto_in_one_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ripieno-pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mid = Path.Combine(dir, "Inno.mid");
            var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
            builder.AddNoteTrack("Grand'Organo", 1, Enumerable.Range(0, 24).Select(i => new NoteEvent(1, "Grand'Organo", 60 + i % 8, i, i + 0.9)).ToList(), 24);
            File.WriteAllBytes(mid, builder.Build());

            // A loose file with no canto yet: the package plays like the bare music
            string pack = CantoPackage.FromLooseFile(mid);
            Assert.Equal(Path.Combine(dir, "Inno" + CantoPackage.Extension), pack);
            Assert.Null(Canto.Beside(pack));
            Assert.Equal(24, MusicXmlSong.LoadAny(pack).Events.Count(e => e.Kind == MidiSongEventKind.NoteOn));

            // Its canto saved inside, the music kept
            Sample().Save(pack);
            var back = Canto.Beside(pack)!;
            Assert.Equal(3, back.Sections.Count);
            Assert.Equal("Inno.cantoRipieno", back.File);
            Assert.Equal(Downs(CantoRender.Render(MidiSong.Load(mid), back, 1).Song), Downs(CantoRender.Render(MusicXmlSong.LoadAny(pack), back, 1).Song));
            Assert.True(File.Exists(mid));   // the loose file is left as it was
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Stops_saved_on_one_organ_keep_those_of_the_other_organs()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ripieno-canto-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Marcia");
            builder.AddNoteTrack("Grand'Organo", 1, Enumerable.Range(0, 8).Select(i => new NoteEvent(1, "Grand'Organo", 60 + i, i, i + 0.9)).ToList(), 8);
            string mid = Path.Combine(dir, "Marcia.mid");
            File.WriteAllBytes(mid, builder.Build());
            string pack = CantoPackage.FromLooseFile(mid, Canto.WholePiece("Marcia.mid", 2));

            Assert.True(CantoPackage.SaveRegistration(pack, "Pibrac", ["Grand Orgue|Montre 8"]));
            Assert.True(CantoPackage.SaveRegistration(pack, "Litomysl", ["Hlavní stroj|Principál 8"]));
            Assert.True(CantoPackage.SaveRegistration(pack, "Pibrac", ["Grand Orgue|Bourdon 8", "Pédale|Soubasse 16"]));   // replaced, only Pibrac

            var back = Canto.Beside(pack)!;
            Assert.Equal(["Grand Orgue|Bourdon 8", "Pédale|Soubasse 16"], back.RegistrationFor("Pibrac"));
            Assert.Equal(["Hlavní stroj|Principál 8"], back.RegistrationFor("Litomysl"));
            Assert.Null(back.RegistrationFor("Forcalquier"));
            Assert.True(back.MusicOnly);                                                                  // the rest of the canto kept
            Assert.Equal(8, MusicXmlSong.LoadAny(pack).Events.Count(e => e.Kind == MidiSongEventKind.NoteOn));   // and its music
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_canto_survives_its_file_and_belongs_to_its_own_music()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ripieno-canto-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mid = Path.Combine(dir, "Inno.mid");
            File.WriteAllBytes(mid, []);
            Sample().Save(mid);
            var back = Canto.Beside(mid);
            Assert.NotNull(back);
            Assert.Equal("Inno.mid", back!.File);
            Assert.Equal(3, back.Sections.Count);
            Assert.Equal(CantoSectionKind.Ritornello, back.Section("ritornello")!.Kind);
            Assert.Equal(["Strofa", "Ritornello"], back.Round);
            Assert.Contains("\"Ritornello\"", File.ReadAllText(Canto.PathFor(mid)));   // kinds written as words
            // The same name with another extension is another piece of music
            Assert.Null(Canto.Beside(Path.Combine(dir, "Inno.mxl")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_speed_set_in_the_canto_is_kept_and_an_old_canto_has_none()
    {
        var canto = new Canto { Speed = 0.85 };
        Assert.Equal(0.85, Canto.FromJson(canto.ToJson())!.Speed);
        Assert.Null(Canto.FromJson("{ \"Version\": 1, \"Sections\": [] }")!.Speed);
    }

    [Fact]
    public void The_stops_memorised_in_the_canto_are_kept_per_organ()
    {
        var canto = new Canto();
        canto.Registrations["Forcalquier v2 16 bit"] = ["@tastiera|Grand Orgue", "Grand Orgue|Montre 8"];
        var back = Canto.FromJson(canto.ToJson())!;
        Assert.Equal(["@tastiera|Grand Orgue", "Grand Orgue|Montre 8"], back.RegistrationFor("Forcalquier v2 16 bit")!);
        Assert.Null(back.RegistrationFor("BureaChurch"));
        Assert.Empty(Canto.FromJson("{ \"Version\": 1, \"Sections\": [] }")!.Registrations);
    }

    [Fact]
    public void The_breaths_chosen_put_silence_between_stanza_and_refrain()
    {
        var canto = Sample();
        canto.BreathBeforeRefrain = 2;     // 2 beats = 2 s at 60 BPM
        canto.BreathBeforeStanza = 1.5;    // inside the first round: refrain, 1.5 s, stanza
        var p = CantoRender.Render(Song(), canto, stanzas: 2);
        var starts = p.Song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => e.Seconds).ToList();
        Assert.Equal(8 + 1.5, starts[8], 2);              // the stanza after the first refrain
        Assert.Equal(8 + 1.5 + 8 + 2, starts[16], 2);     // the refrain after the stanza
        Assert.Equal(1.5, p.StanzaBreathSeconds!.Value, 2); // between rounds the hymn player breathes as long
        Assert.Equal(Downs(CantoRender.Render(Song(), Sample(), 2).Song), Downs(p.Song));
    }

    /// <summary>
    /// MusicXML: bar 1 a stanza with two lines of words (1: "Pri-ma", 2: "Se-con-da" on the same notes, 3: "Ter-za"),
    /// bar 2 the refrain ("Al-le").
    /// </summary>
    private static MidiSong ThreeStanzas()
    {
        static string Note(int step, params (int Verse, string Syllabic, string Text)[] words) =>
            $"<note><pitch><step>{"CDEFGAB"[step]}</step><octave>4</octave></pitch><duration>1</duration><type>quarter</type>" +
            string.Concat(words.Select(w => $"<lyric number=\"{w.Verse}\"><syllabic>{w.Syllabic}</syllabic><text>{w.Text}</text></lyric>")) + "</note>";
        string xml = "<score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">" +
            "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>" +
            Note(0, (1, "begin", "Pri"), (2, "begin", "Se"), (3, "begin", "Ter")) + Note(1, (1, "end", "ma"), (2, "end", "conda"), (3, "end", "za")) + "</measure>" +
            "<measure number=\"2\">" + Note(2, (1, "begin", "Al")) + Note(3, (1, "end", "le")) + "</measure></part></score-partwise>";
        return MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
    }

    private static Canto StanzaAndRefrain() => new()
    {
        Sections =
        [
            new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 1 },
            new CantoSection { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 2, ToBar = 2 },
        ],
        Round = ["Strofa", "Ritornello"],
    };

    [Fact]
    public void Stanza_texts_are_read_from_the_lines_under_the_stanza()
    {
        Assert.Equal(["Prima", "Seconda", "Terza"], CantoRender.StanzaTexts(ThreeStanzas(), StanzaAndRefrain()));
    }

    [Theory]
    [InlineData("Fa _ Fa Dom Fa Sib _ Sib Dom Fa Sib Sib _ Mib Sib Sol m _ Fa Fa", true)]   // Alleluia irlandese: the chords under the notes
    [InlineData("C Am F G7", true)]
    [InlineData("Al-le-lu ia, al-_ le-_ lu-ia! Al-le-lu-ia, al-_ le-_ lu-_ ia!", false)]
    [InlineData("La Si", true)]
    [InlineData("La mia anima", false)]
    [InlineData("Fa", false)]            // one word is never taken for a line of chords
    [InlineData("", false)]
    public void A_line_of_chords_is_not_a_stanza(string text, bool chords) => Assert.Equal(chords, CantoRender.IsChordLine(text));

    [Fact]
    public void A_second_line_of_chords_is_not_offered_as_a_stanza()
    {
        static string Note(int step, params (int Verse, string Text)[] words) =>
            $"<note><pitch><step>{"CDEFGAB"[step]}</step><octave>4</octave></pitch><duration>1</duration><type>quarter</type>" +
            string.Concat(words.Select(w => $"<lyric number=\"{w.Verse}\"><syllabic>single</syllabic><text>{w.Text}</text></lyric>")) + "</note>";
        string xml = "<score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">" +
            "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>" +
            Note(0, (1, "Al"), (2, "Fa")) + Note(1, (1, "le"), (2, "Dom")) + "</measure>" +
            "<measure number=\"2\">" + Note(2, (1, "lu"), (2, "Sib")) + Note(3, (1, "ia"), (2, "Fa")) + "</measure></part></score-partwise>";
        var song = MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var canto = new Canto { Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 }], Round = ["Strofa"] };
        Assert.Equal(["Al le lu ia"], CantoRender.StanzaTexts(song, canto).Select(t => t.Replace("  ", " ")));
    }

    [Fact]
    public void A_refrain_printed_once_under_the_first_stanza_is_sung_by_every_stanza()
    {
        // 19 Nov 2026, user: an imported hymn had the refrain's words only in the first stanza
        static string Note(int step, params (int Verse, string Text)[] words) =>
            $"<note><pitch><step>{"CDEFGAB"[step]}</step><octave>4</octave></pitch><duration>1</duration><type>quarter</type>" +
            string.Concat(words.Select(w => $"<lyric number=\"{w.Verse}\"><syllabic>single</syllabic><text>{w.Text}</text></lyric>")) + "</note>";
        string xml = "<score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">" +
            "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>" +
            Note(0, (1, "Uno"), (2, "Due")) + Note(1, (1, "Prima"), (2, "Seconda")) + "</measure>" +
            "<measure number=\"2\">" + Note(2, (1, "Ma")) + Note(3, (1, "dre")) + "</measure></part></score-partwise>";
        var song = MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var canto = new Canto { Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 }], Round = ["Strofa"] };
        var performance = CantoRender.Render(song, canto, 2);
        string words = string.Join(" ", performance.Song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Text!.Trim()));
        Assert.Equal("Uno Prima Ma dre Due Seconda Ma dre", words);
    }

    [Fact]
    public void A_stanza_left_out_is_not_sung_and_comes_last()
    {
        var item = new RepertoireItem { SkipStanzas = [2] };
        var order = item.StanzaOrder(3, 4);
        Assert.Equal([1, 3, 2, 4], order);
        Assert.Equal(2, item.ChosenStanzas(3));
        var performance = CantoRender.Render(ThreeStanzas(), StanzaAndRefrain(), order.Take(2).ToList());
        string words = string.Concat(performance.Song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Text));
        Assert.Equal(" Prima Alle Terza Alle", words);
    }

    /// <summary>
    /// 4/4, one quarter a division: bar 1 C D halves, bar 2 E half (with a G3 under it) then a half rest of every voice,
    /// bar 3 F whole, bar 4 a whole rest, bar 5 G whole.
    /// </summary>
    private static MidiSong PhraseRests()
    {
        static string N(char step, int octave, int beats, bool chord = false) =>
            $"<note>{(chord ? "<chord/>" : "")}<pitch><step>{step}</step><octave>{octave}</octave></pitch><duration>{beats}</duration></note>";
        static string R(int beats) => $"<note><rest/><duration>{beats}</duration></note>";
        string xml = "<score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">" +
            "<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>" +
            N('C', 4, 2) + N('D', 4, 2) + "</measure>" +
            "<measure number=\"2\">" + N('E', 4, 2) + N('G', 3, 2, chord: true) + R(2) + "</measure>" +
            "<measure number=\"3\">" + N('F', 4, 4) + "</measure>" +
            "<measure number=\"4\">" + R(4) + "</measure>" +
            "<measure number=\"5\">" + N('G', 4, 4) + "</measure></part></score-partwise>";
        return MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
    }

    private static List<(int Pitch, double Quarters, string? Text)> Offs(MidiSong song) =>
        song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOff).Select(e => (e.Data1, (double)e.Tick / song.Division, e.Text)).ToList();

    [Fact]
    public void A_phrase_end_rest_is_held_but_for_a_breath()
    {
        // 11 Nov 2026, user on «Nunc dimittis»: the note goes on to the next bar, «c'è giusto un respiro»
        var canto = new Canto { Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 5 }], Round = ["Strofa"] };
        var offs = Offs(CantoRender.Render(PhraseRests(), canto, 1).Song);
        foreach (int pitch in new[] { 64, 55 })
        {
            Assert.Contains((pitch, 6.0, MidiSong.WrittenEnd), offs);   // the score still ends it with the half
            Assert.Contains((pitch, 8.0, MidiSong.PlayedEnd), offs);    // the player lets it go the breath before bar 3
        }
        // A whole bar of rest is a written pause: kept
        Assert.Contains((65, 12.0, (string?)null), offs);
        Assert.DoesNotContain(offs, o => o.Pitch == 65 && o.Text != null);
    }

    [Fact]
    public void The_written_score_of_a_rehearsal_keeps_its_bars_and_holds_the_chord_over_a_phrase_rest()
    {
        // 19 Dec 2026, «Prove»: the organ accompanies as in the Liturgia, the choice stays by the written bars
        var source = PhraseRests();
        var written = CantoRender.Written(source, null);
        Assert.Equal(new BarMap(source).Count, new BarMap(written).Count);
        Assert.Equal(Ons(source), Ons(written));   // every note where it is written
        var offs = Offs(written);
        foreach (int pitch in new[] { 64, 55 })
        {
            Assert.Contains((pitch, 6.0, MidiSong.WrittenEnd), offs);
            Assert.Contains((pitch, 8.0, MidiSong.PlayedEnd), offs);
        }
        Assert.Contains((65, 12.0, (string?)null), offs);   // a whole bar of rest stays a pause

        // Bars 1-2 alone end on the rest: the chord is held to the end of bar 2 but for the breath, as if the canto went on
        var excerpt = ChoirParts.Cut(written, 1, 2);
        Assert.Contains((64, 8.0, MidiSong.PlayedEnd), Offs(excerpt));
        Assert.Equal(source.SecondsAt(8 * source.Division), excerpt.DurationSeconds, 6);
        // From bar 3: the chord of the rest before it is not struck again
        Assert.Equal([(65, 0.0)], Ons(ChoirParts.Cut(written, 3, 3)));
    }

    private static List<(int Pitch, double Quarters)> Ons(MidiSong song) =>
        song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).Select(e => (e.Data1, (double)e.Tick / song.Division)).ToList();

    [Fact]
    public void In_the_written_score_a_stanza_meets_the_refrain_with_a_breath_in_time()
    {
        static string Bar(int number, char step) => $"<measure number=\"{number}\">" + (number == 1 ? "<attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>" : "") +
            $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>4</duration></note></measure>";
        string xml = "<score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">" +
            Bar(1, 'C') + Bar(2, 'D') + Bar(3, 'E') + "</part></score-partwise>";
        var source = MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var canto = new Canto
        {
            // A silence chosen for the Liturgia is not added here: the bars would move
            BreathBeforeRefrain = 2,
            Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 },
                        new CantoSection { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 3, ToBar = 3 }],
            Round = ["Strofa", "Ritornello"],
        };
        var written = CantoRender.Written(source, canto);
        Assert.Equal(Ons(source), Ons(written));
        var offs = Offs(written);
        Assert.Contains((60, 4.0, (string?)null), offs);    // inside the stanza: as written
        Assert.Contains((62, 7.5, (string?)null), offs);    // half a beat of breath before the refrain
        Assert.Contains((64, 12.0, (string?)null), offs);
    }

    private sealed class Releases : IMidiSongTarget
    {
        public double Clock;
        public List<(int Pitch, double Clock)> Ups { get; } = new();
        public List<(int Pitch, double Clock)> Downs { get; } = new();
        public void Note(int track, int channel, int note, int velocity) => (velocity > 0 ? Downs : Ups).Add((note, Clock));
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    [Theory]
    [InlineData(1.0, 0.4)]
    [InlineData(2.0, 0.4)]   // faster: the breath stays as long (11 Nov 2026, user)
    [InlineData(0.5, 0.4)]
    [InlineData(1.0, 0.7)]   // set in the canto
    public void The_breath_at_a_phrase_rest_lasts_the_same_at_any_speed(double speed, double breath)
    {
        var canto = new Canto { PhraseBreathSeconds = breath, Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 5 }], Round = ["Strofa"] };
        var hymn = new HymnPlayer(CantoRender.Render(PhraseRests(), canto, 1), verses: 1);
        var player = hymn.Inner;
        player.Speed = speed;
        var target = new Releases();
        player.Play();
        for (target.Clock = 0; target.Clock < 20 / speed && !player.Finished; target.Clock += 0.001) player.Pump(target.Clock, target);
        double fAt = target.Downs.First(d => d.Pitch == 65).Clock;
        foreach (int pitch in new[] { 64, 55 })
        {
            Assert.Single(target.Ups, u => u.Pitch == pitch);   // released once, not at the written end
            Assert.Equal(breath, fAt - target.Ups.Single(u => u.Pitch == pitch).Clock, 2);
        }
    }

    [Fact]
    public void A_short_rest_is_played_as_written()
    {
        // 2 Dec 2026, user on «Al tuo santo altar»: a rest under two beats is not held, the organist releases with the singers
        string xml = "<score-partwise><part-list><score-part id=\"P1\"><part-name>Canto</part-name></score-part></part-list><part id=\"P1\">" +
            "<measure number=\"1\"><attributes><divisions>2</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>" +
            "<note><pitch><step>C</step><octave>4</octave></pitch><duration>5</duration></note><note><rest/><duration>3</duration></note></measure>" +
            "<measure number=\"2\"><note><pitch><step>D</step><octave>4</octave></pitch><duration>8</duration></note></measure></part></score-partwise>";
        var song = MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var canto = new Canto { Sections = [new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 }], Round = ["Strofa"] };
        Assert.All(Offs(CantoRender.Render(song, canto, 1).Song), o => Assert.Null(o.Text));
    }

    [Fact]
    public void An_organ_piece_keeps_its_rests()
    {
        var canto = new Canto { MusicOnly = true, Sections = [new CantoSection { Name = "Brano", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 5 }], Round = ["Brano"] };
        Assert.All(Offs(CantoRender.Render(PhraseRests(), canto, 1).Song), o => Assert.Null(o.Text));
    }
}
