using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>The read-along score follows the organist: the notes pressed are matched with the score, the tempo is theirs.</summary>
public class ReadAlongClockTests
{
    private const double Frame = 0.01;

    /// <summary>A scale of <paramref name="count"/> one-second notes at 60 BPM (score seconds = beats), C3 upwards by semitones.</summary>
    private static SongNotes Scale(int count, out double duration, int gapAt = -1)
    {
        var notes = new List<NoteEvent>();
        double t = 0;
        for (int i = 0; i < count; i++)
        {
            if (i == gapAt) t += 4;   // four seconds of written rest
            notes.Add(new NoteEvent(1, "Grand'Organo", PitchOf(i), t, t + 1));
            t += 1;
        }
        duration = t;
        return new SongNotes(MidiSong.Read(new MidiFileBuilder()
            .AddTempoTrack(60, 4, 4, "Prova", [])
            .AddNoteTrack("Grand'Organo", 1, notes, t)
            .Build()));
    }

    private static int PitchOf(int i) => 48 + i % 24;

    /// <summary>The organist plays notes <paramref name="from"/>..<paramref name="to"/> of the scale, one every <paramref name="every"/> real seconds, each held until the next.</summary>
    private static void Play(ReadAlongClock clock, int from, int to, double every)
    {
        for (int i = from; i <= to; i++)
        {
            clock.Press(PitchOf(i));
            Wait(clock, every, keyDown: true);
        }
    }

    private static void Wait(ReadAlongClock clock, double seconds, bool keyDown)
    {
        for (int f = 0; f < (int)Math.Round(seconds / Frame); f++) clock.Step(Frame, keyDown);
    }

    [Fact]
    public void Stands_still_until_a_note_of_the_start_is_played()
    {
        var clock = new ReadAlongClock(Scale(60, out double d), d, 1);
        Wait(clock, 3, keyDown: false);
        Assert.Equal(ReadAlongState.Waiting, clock.State);
        clock.Press(30);   // a note the piece never has
        Wait(clock, 1, keyDown: true);
        Assert.Equal(ReadAlongState.Waiting, clock.State);
        Assert.Equal(0, clock.Position);
        clock.Press(PitchOf(0));
        Wait(clock, 0.5, keyDown: true);
        Assert.Equal(ReadAlongState.Following, clock.State);
    }

    [Fact]
    public void Follows_an_organist_slower_than_the_canto()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1);
        Play(clock, 0, 9, every: 2);   // half the written tempo
        // note 9 starts at 9 s of the score, played at 18 s real; two seconds after it the score is at note 10
        Assert.InRange(clock.Position, 9.6, 10.0);
        Assert.InRange(clock.Rate, 0.45, 0.6);
    }

    [Fact]
    public void Follows_an_organist_faster_than_the_canto()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1);
        Play(clock, 0, 9, every: 0.5);
        Assert.InRange(clock.Position, 9.4, 10.0);
        Assert.InRange(clock.Rate, 1.6, 2.1);
    }

    [Fact]
    public void A_held_corona_makes_it_wait_at_the_next_note()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1);
        Play(clock, 0, 4, every: 1);
        // note 4 held five seconds more: the score waits at note 5, it does not run on
        Wait(clock, 5, keyDown: true);
        Assert.InRange(clock.Position, 4.9, 5.0);
        Assert.Equal(ReadAlongState.Following, clock.State);
        Play(clock, 5, 6, every: 1);
        Assert.InRange(clock.Position, 6.5, 7.0);
    }

    [Fact]
    public void Wrong_notes_move_nothing()
    {
        var clock = new ReadAlongClock(Scale(60, out double d), d, 1);
        Play(clock, 0, 3, every: 1);
        double at = clock.Position;
        clock.Press(30);
        clock.Press(31);
        Wait(clock, 0.2, keyDown: true);
        Assert.InRange(clock.Position, at, at + 0.25);
    }

    [Fact]
    public void A_later_melody_note_played_early_moves_nothing_the_melody_goes_note_by_note()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1);
        Play(clock, 0, 3, every: 1);
        // the organist jumps to note 5 (the next bar) leaving out note 4: the score stays waiting at note 4
        clock.Press(PitchOf(5));
        Wait(clock, 0.5, keyDown: true);
        Assert.InRange(clock.Position, 3.9, 4.0);
        // note 4, then 5, in order: it goes on
        clock.Press(PitchOf(4));
        Wait(clock, 1, keyDown: true);
        clock.Press(PitchOf(5));
        Wait(clock, 0.3, keyDown: true);   // the paper glides to it
        Assert.InRange(clock.Position, 5.0, 5.4);
    }

    [Fact]
    public void Silence_while_the_score_has_notes_stops_it_and_a_skipped_stanza_is_found()
    {
        var clock = new ReadAlongClock(Scale(24, out double d), d, 1);
        Play(clock, 0, 5, every: 1);
        Wait(clock, ReadAlongClock.QuietSeconds + 0.5, keyDown: false);
        Assert.Equal(ReadAlongState.Stopped, clock.State);
        // the organist goes on from note 14, leaving out 6..13
        clock.Press(PitchOf(14));
        Wait(clock, 0.1, keyDown: true);
        Assert.Equal(ReadAlongState.Following, clock.State);
        Assert.InRange(clock.Position, 14, 14.2);
    }

    [Fact]
    public void Written_rests_are_not_silence()
    {
        var clock = new ReadAlongClock(Scale(10, out double d, gapAt: 5), d, 1);
        Play(clock, 0, 4, every: 1);
        // the four-second rest after note 4: no key, still following
        Wait(clock, 3.5, keyDown: false);
        Assert.Equal(ReadAlongState.Following, clock.State);
    }

    [Fact]
    public void At_the_end_it_waits_and_the_first_note_begins_again()
    {
        var clock = new ReadAlongClock(Scale(5, out double d), d, 1);
        Play(clock, 0, 4, every: 1);
        Wait(clock, 0.5, keyDown: true);
        Assert.Equal(ReadAlongState.Finished, clock.State);
        Wait(clock, 2, keyDown: true);   // the last chord still held
        Assert.Equal(ReadAlongState.Finished, clock.State);
        clock.Press(PitchOf(0));
        Wait(clock, 0.1, keyDown: true);
        Assert.Equal(ReadAlongState.Following, clock.State);
        Assert.InRange(clock.Position, 0, 0.2);
    }

    /// <summary>
    /// A four-voice chorale of 16 chords (a chord a beat at 60 BPM), the soprano holding over two chords every other bar;
    /// the organist plays it with the notes of a chord a little apart, slowing from 0.9 to 0.6 of the tempo, a wrong note
    /// now and then: the score stays with them all the way.
    /// </summary>
    [Fact]
    public void Follows_a_chorale_with_held_voices_a_ritardando_and_slips()
    {
        int[][] chords = [[60, 55, 52, 48], [62, 55, 53, 47], [64, 55, 52, 48], [65, 57, 53, 41]];
        var notes = new List<NoteEvent>();
        var presses = new List<(double Score, int Pitch)>();
        for (int c = 0; c < 16; c++)
        {
            var chord = chords[c % 4];
            for (int v = 0; v < 4; v++)
            {
                bool heldOver = v == 0 && c % 4 == 1;   // the soprano of chord 0 goes on over chord 1
                if (heldOver) continue;
                double length = v == 0 && c % 4 == 0 ? 2 : 1;
                notes.Add(new NoteEvent(1, "Grand'Organo", chord[v] + (c / 4) * 2, c, c + length));
                presses.Add((c, chord[v] + (c / 4) * 2));
            }
        }
        var song = new SongNotes(MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Prova", []).AddNoteTrack("Grand'Organo", 1, notes, 16).Build()));
        var clock = new ReadAlongClock(song, 16, 1);
        double real = 0;
        for (int c = 0; c < 16; c++)
        {
            double beat = 1 / (0.9 - 0.3 * c / 15.0);   // real seconds for this chord
            int v = 0;
            // the bass first, the melody last: as hands land on a chord
            foreach (var (_, pitch) in presses.Where(p => p.Score == c).Reverse())
            {
                clock.Press(pitch);
                Wait(clock, 0.02, keyDown: true);
                v++;
            }
            if (c % 5 == 3) clock.Press(30 + c);   // a slip
            Wait(clock, beat - 0.02 * v, keyDown: true);
            real += beat;
            // just before the next chord the score is between this chord and the next
            Assert.InRange(clock.Position, c + 0.5, c + 1.0);
        }
        Assert.InRange(clock.Rate, 0.5, 0.75);
    }

    private static SongNotes Piece(params (int Pitch, double Start, double End)[] notes) =>
        new(MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Prova", [])
            .AddNoteTrack("Grand'Organo", 1, notes.Select(n => new NoteEvent(1, "Grand'Organo", n.Pitch, n.Start, n.End)).ToList(), notes.Max(n => n.End))
            .Build()));

    [Fact]
    public void A_wrong_bass_that_comes_later_in_the_score_moves_nothing()
    {
        // melody 72 74 76 77 79 81, bass 48 50 52 53 55 57, one a second
        int[] melody = [72, 74, 76, 77, 79, 81], bass = [48, 50, 52, 53, 55, 57];
        var notes = Piece(melody.Select((p, i) => (p, (double)i, i + 1.0)).Concat(bass.Select((p, i) => (p, (double)i, i + 1.0))).ToArray());
        var clock = new ReadAlongClock(notes, 6, 1);
        for (int i = 0; i <= 2; i++)
        {
            clock.Press(bass[i]);
            clock.Press(melody[i]);
            Wait(clock, 1, keyDown: true);
        }
        // at chord 3 the organist hits the bass of chord 4 (53 belongs to chord 3: 55 is the next one) instead of 53
        clock.Press(melody[3]);
        clock.Press(bass[4]);
        Wait(clock, 0.3, keyDown: true);
        Assert.InRange(clock.Position, 3.0, 3.5);
    }

    [Fact]
    public void An_inner_voice_carries_it_while_the_melody_holds_but_never_past_the_next_melody_note()
    {
        // the melody holds 72 for four beats while the alto walks 60 62 64 65; then the melody goes to 74
        var notes = Piece((72, 0, 4), (60, 0, 1), (62, 1, 2), (64, 2, 3), (65, 3, 4), (74, 4, 5), (67, 4, 5));
        var clock = new ReadAlongClock(notes, 5, 1);
        clock.Press(60);
        clock.Press(72);
        Wait(clock, 1.5, keyDown: true);   // slower than written: waits at the alto's next note
        Assert.InRange(clock.Position, 0.9, 1.0);
        clock.Press(62);
        Wait(clock, 1.5, keyDown: true);
        clock.Press(64);
        Wait(clock, 0.1, keyDown: true);
        Assert.InRange(clock.Position, 2.0, 2.2);
        clock.Press(65);
        Wait(clock, 4, keyDown: true);   // the alto's last note held long: the score waits at the melody's next note
        Assert.InRange(clock.Position, 3.9, 4.0);
        clock.Press(74);
        Wait(clock, 0.1, keyDown: true);
        Assert.InRange(clock.Position, 4.0, 4.2);
    }

    [Fact]
    public void An_introduction_on_the_pedal_alone_is_led_by_its_notes()
    {
        // two bars of pedal alone, then the melody comes in over it
        var notes = Piece((36, 0, 1), (38, 1, 2), (40, 2, 3), (72, 3, 4), (41, 3, 4));
        var clock = new ReadAlongClock(notes, 4, 1);
        clock.Press(36);
        Wait(clock, 1, keyDown: true);
        Assert.Equal(ReadAlongState.Following, clock.State);
        clock.Press(38);
        Wait(clock, 1, keyDown: true);
        clock.Press(40);
        Wait(clock, 1, keyDown: true);
        clock.Press(41);
        clock.Press(72);
        Wait(clock, 0.1, keyDown: true);
        Assert.InRange(clock.Position, 3.0, 3.2);
    }

    [Fact]
    public void Sounding_is_false_in_the_rests()
    {
        var notes = Scale(10, out _, gapAt: 5);
        Assert.True(notes.Sounding(4.5));
        Assert.False(notes.Sounding(6));
        Assert.True(notes.Sounding(9.5));
        Assert.False(notes.Sounding(20));
    }

    // ---- 19 Dec 2026, code review of «Apri un canto/musica»

    [Fact]
    public void A_missed_melody_note_does_not_hold_the_score_for_ever_two_notes_in_order_find_the_organist_again()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1);
        Play(clock, 0, 3, every: 1);
        clock.Press(30);                 // note 4 played wrong
        Wait(clock, 1, keyDown: true);
        clock.Press(PitchOf(5));         // one later note alone moves nothing (the rule of 1 Dec)
        Wait(clock, 1, keyDown: true);
        Assert.InRange(clock.Position, 3.9, 4.0);
        clock.Press(PitchOf(6));         // the next one after it: the organist is carrying on
        Wait(clock, 0.5, keyDown: true);
        Assert.InRange(clock.Position, 6.0, 6.6);
        Assert.Equal(ReadAlongState.Following, clock.State);
    }

    [Fact]
    public void A_melody_note_repeated_quickly_is_a_new_note()
    {
        // 72 four times, a sixth of a second each, then 74
        var notes = Piece((72, 0, 0.15), (72, 0.17, 0.32), (72, 0.34, 0.49), (72, 0.51, 1), (74, 1, 2));
        var clock = new ReadAlongClock(notes, 2, 1);
        for (int i = 0; i < 4; i++)
        {
            clock.Press(72);
            Wait(clock, 0.17, keyDown: true);
        }
        Wait(clock, 0.4, keyDown: true);
        clock.Press(74);
        Wait(clock, 0.3, keyDown: true);
        Assert.InRange(clock.Position, 1.0, 1.4);
    }

    [Fact]
    public void The_piece_is_attacked_with_the_bass_of_its_first_chord_too()
    {
        var notes = Piece((72, 0, 1), (48, 0, 1), (74, 1, 2), (50, 1, 2));
        var clock = new ReadAlongClock(notes, 2, 1);
        clock.Press(50);   // a bass that comes later: still
        Wait(clock, 0.2, keyDown: true);
        Assert.Equal(ReadAlongState.Waiting, clock.State);
        clock.Press(48);
        Wait(clock, 0.2, keyDown: true);
        Assert.Equal(ReadAlongState.Following, clock.State);
    }

    [Fact]
    public void A_pedal_solo_under_a_held_chord_carries_on_after_a_stop()
    {
        // the hands hold 72 for eight beats, the pedal walks under it
        var notes = Piece((72, 0, 8), (36, 0, 1), (38, 1, 2), (40, 2, 3), (41, 3, 4), (43, 4, 5), (45, 5, 6), (47, 6, 7), (48, 7, 8));
        var clock = new ReadAlongClock(notes, 8, 1);
        clock.Press(72);
        clock.Press(36);
        Wait(clock, 1, keyDown: true);
        clock.Press(38);
        Wait(clock, 1, keyDown: true);
        Wait(clock, ReadAlongClock.QuietSeconds + 0.5, keyDown: false);
        Assert.Equal(ReadAlongState.Stopped, clock.State);
        clock.Press(40);
        Wait(clock, 0.5, keyDown: true);
        Assert.Equal(ReadAlongState.Following, clock.State);
        Assert.InRange(clock.Position, 2.0, 2.6);
    }

    [Fact]
    public void After_a_stop_the_bass_of_the_next_chord_carries_on_from_there_at_the_same_tempo()
    {
        // four chords, then a melody that goes down to the bass note of the third one
        var notes = Piece((72, 0, 1), (48, 0, 1), (74, 1, 2), (50, 1, 2), (76, 2, 3), (52, 2, 3), (77, 3, 4), (53, 3, 4), (52, 10, 11), (50, 11, 12));
        var clock = new ReadAlongClock(notes, 12, 1);
        foreach (var (top, bass) in new[] { (72, 48), (74, 50) })
        {
            clock.Press(top);
            clock.Press(bass);
            Wait(clock, 1, keyDown: true);
        }
        Wait(clock, ReadAlongClock.QuietSeconds + 2, keyDown: false);
        Assert.Equal(ReadAlongState.Stopped, clock.State);
        clock.Press(52);
        clock.Press(76);
        Wait(clock, 1, keyDown: true);
        Assert.InRange(clock.Position, 2.5, 3.1);
        clock.Press(77);
        Wait(clock, 0.2, keyDown: true);
        Assert.InRange(clock.Position, 3, 3.4);
        Assert.InRange(clock.Rate, 0.9, 1.1);   // the pause is not the organist's tempo
    }

    [Fact]
    public void With_all_the_notes_leading_a_piece_whose_top_line_is_not_played_is_followed()
    {
        // a voice (84 86 88 89) over the organ's chords: the organist plays the organ only
        var notes = Piece((84, 0, 1), (60, 0, 1), (48, 0, 1), (86, 1, 2), (62, 1, 2), (50, 1, 2), (88, 2, 3), (64, 2, 3), (52, 2, 3), (89, 3, 4), (65, 3, 4), (53, 3, 4));
        var melody = new ReadAlongClock(notes, 4, 1);
        var all = new ReadAlongClock(notes, 4, 1, ReadAlongAdvance.AllNotes);
        foreach (var clock in new[] { melody, all })
            for (int c = 0; c < 4; c++)
            {
                clock.Press(48 + new[] { 0, 2, 4, 5 }[c]);
                clock.Press(60 + new[] { 0, 2, 4, 5 }[c]);
                Wait(clock, 1, keyDown: true);
            }
        Assert.InRange(all.Position, 3.9, 4.0);
        Assert.True(melody.Position < 1.1);   // the melody's next note never comes: the first way waits at it
    }

    [Fact]
    public void At_a_steady_pace_the_first_key_starts_it_and_wrong_notes_change_nothing()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1, ReadAlongAdvance.Steady);
        Wait(clock, 2, keyDown: false);
        Assert.Equal(0, clock.Position);
        clock.Press(30);   // any key
        Wait(clock, 5, keyDown: true);
        Assert.InRange(clock.Position, 4.8, 5.05);
        clock.Pace(0.5);
        Wait(clock, 2, keyDown: true);
        Assert.InRange(clock.Position, 5.8, 6.1);
        Wait(clock, ReadAlongClock.QuietSeconds + 0.5, keyDown: false);
        Assert.Equal(ReadAlongState.Stopped, clock.State);
        double stood = clock.Position;
        clock.Press(31);
        Wait(clock, 1, keyDown: true);
        Assert.InRange(clock.Position, stood + 0.4, stood + 0.6);
    }

    [Fact]
    public void By_hand_only_a_turn_moves_it()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1, ReadAlongAdvance.ByHand);
        Play(clock, 0, 3, every: 1);
        Assert.Equal(0, clock.Position);
        clock.Seek(8);
        Wait(clock, 2, keyDown: true);
        Assert.Equal(8, clock.Position);
    }

    [Fact]
    public void After_a_turn_the_organist_is_looked_for_from_the_new_place()
    {
        var clock = new ReadAlongClock(Scale(20, out double d), d, 1);
        Play(clock, 0, 2, every: 1);
        clock.Seek(10);
        Assert.Equal(ReadAlongState.Stopped, clock.State);
        clock.Press(PitchOf(1));   // a note of before the turn: nothing
        Wait(clock, 0.2, keyDown: true);
        Assert.Equal(10, clock.Position);
        clock.Press(PitchOf(10));
        Wait(clock, 0.5, keyDown: true);
        Assert.InRange(clock.Position, 10.4, 10.6);
    }

    [Fact]
    public void With_the_soloists_staff_left_out_the_melody_of_the_organ_leads_and_nothing_waits_for_the_voice()
    {
        // track 1: a voice moving alone between the organ's chords; track 2: the organ
        var voice = new List<NoteEvent>();
        var organ = new List<NoteEvent>();
        for (int c = 0; c < 4; c++)
        {
            voice.Add(new NoteEvent(1, "Voce", 84 + c, c, c + 0.5));
            voice.Add(new NoteEvent(1, "Voce", 90 + c, c + 0.5, c + 1));   // alone, half a beat later
            organ.Add(new NoteEvent(2, "Organo", 60 + c, c, c + 1));
            organ.Add(new NoteEvent(2, "Organo", 48 + c, c, c + 1));
        }
        var all = new SongNotes(MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Prova", [])
            .AddNoteTrack("Voce", 1, voice, 4).AddNoteTrack("Organo", 2, organ, 4).Build()));
        int organTrack = all.Notes.First(n => n.Pitch == 60).Track;
        var mine = all.Only(t => t == organTrack);
        Assert.Equal(8, mine.Notes.Count);
        var clock = new ReadAlongClock(mine, 4, 1);
        for (int c = 0; c < 4; c++)
        {
            clock.Press(48 + c);
            clock.Press(60 + c);
            Wait(clock, 1, keyDown: true);
            Assert.InRange(clock.Position, c + 0.9, c + 1.0);   // with them at every beat, never a chord behind
        }
    }
}
