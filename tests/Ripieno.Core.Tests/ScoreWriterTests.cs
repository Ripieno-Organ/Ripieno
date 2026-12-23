using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Lyrics;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Core.Tests;

/// <summary>«Scrivi», the organ score writer: values from how long a key is held, chords from the organ, MusicXML.</summary>
public class ScoreWriterTests
{
    private const double Beat = 750; // 80 quarters a minute

    private static (TimedEntry Entry, List<TimedValue> Written) Timed(bool shortValues = false)
    {
        var entry = new TimedEntry { Bpm = 80, ShortValues = shortValues };
        var written = new List<TimedValue>();
        entry.Written += written.Add;
        return (entry, written);
    }

    [Fact]
    public void Legato_notes_end_when_the_next_key_goes_down()
    {
        var (e, w) = Timed();
        e.KeyDown(60, 0, 0);
        e.KeyDown(62, 0, 2 * Beat - 20);   // the next key a little before the first goes up
        e.KeyUp(60, 2 * Beat);             // already written: this release changes nothing
        e.KeyUp(62, 3 * Beat);
        Assert.Equal((DurationType.Half, 0), (w[0].Type, w[0].Dots));
        Assert.Equal((DurationType.Quarter, 0), (w[1].Type, w[1].Dots));
    }

    [Fact]
    public void A_note_let_go_is_written_at_once_with_the_last_stage_reached()
    {
        var (e, w) = Timed();
        e.KeyDown(60, 1, 0);
        e.KeyUp(60, 0.7 * Beat);           // the quarter not reached yet: a croma
        Assert.Equal((DurationType.Eighth, 1), (w[0].Type, w[0].Staff));
        e.KeyDown(62, 1, 2 * Beat);
        e.KeyUp(62, 2.85 * Beat);          // a quarter held a little short is still a quarter
        Assert.Equal(DurationType.Quarter, w[1].Type);
        e.KeyDown(64, 1, 4 * Beat);
        e.KeyUp(64, 12 * Beat);            // past the last stage: a semibreve
        Assert.Equal(DurationType.Whole, w[2].Type);
    }

    [Fact]
    public void Keys_pressed_together_are_one_chord()
    {
        var (e, w) = Timed();
        e.KeyDown(60, 0, 0);
        e.KeyDown(67, 0, 30);
        e.KeyDown(64, 0, 50);
        e.KeyUp(60, Beat); e.KeyUp(64, Beat);
        Assert.Empty(w);                   // one key still held
        e.KeyUp(67, Beat);
        Assert.Single(w);
        Assert.Equal([60, 64, 67], w[0].Midis);
    }

    [Fact]
    public void The_same_key_tapped_again_at_once_gives_the_note_a_dot()
    {
        var (e, w) = Timed();
        var dotted = new List<TimedValue>();
        e.Dotted += dotted.Add;
        e.KeyDown(60, 0, 0);
        e.KeyUp(60, 0.9 * Beat);
        e.KeyDown(60, 0, 0.9 * Beat + 150);
        e.KeyUp(60, 0.9 * Beat + 270);
        Assert.Single(w);
        Assert.Equal((DurationType.Quarter, 1), (dotted.Single().Type, dotted.Single().Dots));
        // pressed again later, or held: a new note of the same pitch, no dot
        e.KeyDown(60, 0, 2 * Beat);
        e.KeyUp(60, 2.9 * Beat);
        e.KeyDown(60, 0, 2.9 * Beat + 100);
        e.KeyUp(60, 3.8 * Beat);
        Assert.Equal(3, w.Count);
        Assert.Single(dotted);
    }

    [Fact]
    public void A_rest_is_as_long_as_its_key_is_held_or_until_the_next_note_for_a_piston()
    {
        var (e, w) = Timed();
        e.RestDown(-1, 0);
        e.RestDown(-1, 300);               // the computer key repeating while held
        e.RestUp(1.7 * Beat);
        Assert.True(w[0].IsRest);
        Assert.Equal(DurationType.Half, w[0].Type);
        e.RestDown(-1, 3 * Beat, releases: false);
        e.KeyDown(62, 0, 4 * Beat);
        Assert.True(w[1].IsRest);
        Assert.Equal(DurationType.Quarter, w[1].Type);
    }

    [Fact]
    public void The_stages_of_the_two_groups()
    {
        var (g1, _) = Timed();
        Assert.Equal([DurationType.Eighth, DurationType.Quarter, DurationType.Half, DurationType.Whole], g1.Stages.Select(s => s.Type));
        Assert.Equal(0, g1.StageAt(0));
        Assert.Equal(1, g1.StageAt(0.8 * Beat));
        Assert.Equal(3, g1.StageAt(10 * Beat));
        var (g2, _) = Timed(shortValues: true);
        Assert.Equal([DurationType.ThirtySecond, DurationType.Sixteenth], g2.Stages.Select(s => s.Type));
    }

    [Fact]
    public void A_time_equal_to_the_bar_before_takes_the_change_away()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig { Symbol = TimeSymbol.Common }, 3));
        ed.SelectMeasure(2, 0);
        ed.SetTime(new TimeSig { Beats = 2, BeatType = 4 });
        Assert.NotNull(ed.Score.Measures[2].Time);
        ed.SelectMeasure(2, 0);
        ed.SetTime(new TimeSig());   // 4/4 after C: same metre, no change shown
        Assert.Null(ed.Score.Measures[2].Time);
        Assert.Equal(1920 * 4 / 4, ed.Score.LengthOf(2));
    }

    [Fact]
    public void While_writing_a_time_goes_on_the_bar_of_the_write_place_not_on_the_last_note_written()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 3));
        foreach (int midi in new[] { 60, 62, 64, 65 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        Assert.True(ed.InputMode);
        Assert.Equal(1, ed.Cursor.Measure);
        ed.SetTime(new TimeSig { Beats = 3, BeatType = 4 });
        Assert.Equal(4, ed.Score.TimeAt(0).Beats);
        Assert.Equal(3, ed.Score.Measures[1].Time?.Beats);
    }

    [Fact]
    public void Delete_on_a_chosen_bar_takes_away_only_its_last_note()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 62, 64, 65 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        ed.SelectMeasure(0, 0);
        ed.Delete();
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal(3, v1.Count(e => !e.IsRest));
        Assert.True(v1[^1].IsRest);
    }

    [Fact]
    public void Backspace_while_writing_takes_away_only_the_last_note()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 62, 64 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        ed.DeleteBack();
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal(2, v1.Count(e => !e.IsRest));
        Assert.Equal(60, v1[0].Notes[0].Pitch.Midi);
    }

    [Fact]
    public void Backspace_on_written_rests_takes_back_the_last_one_and_keeps_the_others()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.SetDuration(DurationType.Quarter);
        ed.EnterRest(); ed.EnterRest(); ed.EnterRest();
        ed.DeleteBack();
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal(1920, VoiceOps.Total(v1));
        Assert.Equal(2, v1.Count(e => e.Ticks == 480));   // two quarter rests kept, the rest of the bar joined in one
        Assert.Equal(960, ed.Cursor.Tick);
    }

    [Fact]
    public void A_value_number_writes_a_note_and_with_shift_a_rest()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Quarter, false);
        ed.EnterValue(DurationType.Quarter, false);
        ed.EnterValue(DurationType.Half, true);
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal([false, false, true], v1.Take(3).Select(e => e.IsRest));
        Assert.Equal(v1[0].Notes[0].Pitch.Midi, v1[1].Notes[0].Pitch.Midi);   // the pitch of the last one
        Assert.Equal(960, v1[2].Ticks);
    }

    [Fact]
    public void Dot_before_the_number_or_after_the_note_dots_it()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.DotKey();                                    // dot on first, then the value: a dotted quarter
        ed.EnterValue(DurationType.Quarter, false);
        Assert.Equal(0, ed.CurDots);                    // the dot served that one note
        ed.EnterValue(DurationType.Eighth, false);      // plain eighth
        ed.EnterValue(DurationType.Quarter, false);
        ed.DotKey();                                    // the note first, then the dot: the quarter just written is dotted
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal([1, 0, 1], v1.Take(3).Select(e => e.Dots));
        Assert.Equal(new EventRef(0, 0, 0, 1920 - 240), ed.Cursor);   // 720 + 240 + 720, after the dotted note
    }

    [Fact]
    public void The_write_place_is_where_the_next_number_writes()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        Assert.Equal(new EventRef(0, 0, 0, 0), ed.WritePlace);          // empty score: the start
        ed.EnterValue(DurationType.Quarter, false);
        Assert.Equal(480, ed.WritePlace!.Value.Tick);                    // after the note written
        ed.EnterValue(DurationType.Quarter, false);
        ed.ExitInput(); ed.ExitInput();
        ed.SelectMeasure(0, 0);
        ed.ExitInput();
        Assert.True(ed.WritePlace == null || ed.Score.Measures[0].Staves[0].V1[0].IsRest == false);
    }

    [Fact]
    public void The_mark_moved_before_writing_sets_the_pitch_of_the_note()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        int start = ed.WriteDiatonic!.Value;
        Assert.True(ed.MoveWritePitch(3));
        Assert.Equal(start + 3, ed.WriteDiatonic);
        ed.EnterValue(DurationType.Quarter, false);
        Assert.Equal(start + 3, ed.Score.Measures[0].Staves[0].V1[0].Notes[0].Pitch.Diatonic);
    }

    [Fact]
    public void Tie_over_the_bar_line_between_two_existing_notes_overwrites_nothing()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 60, 60, 60, 60, 62 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        // 4 quarters of bar 1, then 60 and 62 in bar 2; the last of bar 1 chosen, still writing
        ed.SetCursorAt(0, 0, 1440);
        Assert.True(ed.WritePlace != null);
        ed.ToggleTie();
        var b2 = ed.Score.Measures[1].Staves[0].V1;
        Assert.Equal([60, 62], b2.Take(2).Select(e => e.Notes[0].Pitch.Midi));   // the next notes untouched
        Assert.True(ed.Score.Measures[0].Staves[0].V1[3].Notes[0].Tie);
        Assert.False(ed.TieHasNoTarget());                                       // 60 -> 60: the tie is drawn
    }

    [Fact]
    public void Clearing_a_bar_with_the_contralto_chosen_leaves_the_soprano_alone()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Quarter, false);           // soprano (voice 1)
        ed.SetVoice(1);
        ed.SetCursorAt(0, 0, 0);
        ed.EnterValue(DurationType.Quarter, false);           // contralto (voice 2)
        ed.ClearMeasure();
        var sm = ed.Score.Measures[0].Staves[0];
        Assert.Equal(1, sm.V1.Count(e => !e.IsRest));         // the soprano note stays
        Assert.True(sm.Voice(1).Count == 0 || sm.Voice(1).All(e => e.IsRest));
    }

    [Fact]
    public void Choosing_a_bar_with_the_contralto_chosen_stays_in_the_contralto()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Quarter, false);            // a soprano note
        ed.SetVoice(1);
        ed.SelectMeasure(0, 0);                                 // the contralto's bar is empty
        Assert.Equal(1, ed.WritePlace!.Value.Voice);
        ed.EnterValue(DurationType.Half, false);
        var sm = ed.Score.Measures[0].Staves[0];
        Assert.Equal(1, sm.V1.Count(e => !e.IsRest));           // the soprano is as it was
        Assert.Equal(1, sm.Voice(1).Count(e => !e.IsRest));     // the note went to the contralto
    }

    [Fact]
    public void The_player_tells_where_it_has_got_to_for_the_running_bar()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 4));
        ed.EnterValue(DurationType.Whole, false);
        ed.EnterValue(DurationType.Whole, false);                 // two bars of notes: a score of rests plays nothing
        var sc = ed.Score;
        sc.Tempo = 240;                                           // a quarter every 250 ms: a bar is 1 s
        var player = new Ripieno.ScoreWriter.Playback.ScorePlayer();
        Assert.Null(player.Position);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        player.Play(sc, 0, _ => { });
        // Waited for, not a fixed time: beside the other tests the player's thread may start some tenths late
        var at = player.Position;
        while (at is not { Tick: >= 480 } && clock.Elapsed.TotalSeconds < 5) { Thread.Sleep(5); at = player.Position; }
        double most = clock.Elapsed.TotalMilliseconds / Ripieno.ScoreWriter.Playback.ScorePlayer.MsPerTick(sc);
        player.Stop();
        Assert.NotNull(at);
        Assert.Equal(0, at!.Value.Measure);
        Assert.InRange(at.Value.Tick, 480, Math.Min(1920, most)); // after the first beat of bar 1, never ahead of the clock
    }

    [Fact]
    public void Alt_number_adds_the_note_of_the_mark_to_the_chord_and_alt_letter_the_letter()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Half, false);                    // a half note on the mark
        int first = ed.Score.Measures[0].Staves[0].V1[0].Notes[0].Pitch.Diatonic;
        ed.MoveWritePitch(2);                                        // the mark a third higher
        ed.AddWritePitchToChord();                                   // Alt + a number
        ed.EnterStep(4, true);                                       // Alt + G: a sol above
        var chord = ed.Score.Measures[0].Staves[0].V1[0];
        Assert.Equal(DurationType.Half, chord.Type);                 // the chord keeps its value
        Assert.Equal(3, chord.Notes.Count);
        Assert.Equal(first + 2, chord.Notes[1].Pitch.Diatonic);
        Assert.Equal(4, ((chord.Notes[2].Pitch.Diatonic % 7) + 7) % 7);
        Assert.Equal(960, ed.Cursor.Tick);                           // the cursor did not move on
    }

    [Fact]
    public void Shift_and_a_number_at_once_adds_a_third_above_the_chord()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Quarter, false);
        int first = ed.Score.Measures[0].Staves[0].V1[0].Notes[0].Pitch.Diatonic;
        ed.StartChordMark();                                         // Shift pressed
        ed.AddWritePitchToChord();                                   // Shift + a number, the mark not moved
        ed.StartChordMark();
        ed.AddWritePitchToChord();
        var chord = ed.Score.Measures[0].Staves[0].V1[0];
        Assert.Equal([first, first + 2, first + 4], chord.Notes.Select(n => n.Pitch.Diatonic));   // a triad
    }

    [Fact]
    public void A_note_is_added_under_an_existing_chord_chosen_with_a_touch()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Quarter, false);
        ed.EnterValue(DurationType.Quarter, false);
        ed.ExitInput();
        var target = new EventRef(0, 0, 0, 0);
        ed.Select(target, 0, false);                                  // the first note touched, out of note input
        int note = ed.Score.Measures[0].Staves[0].V1[0].Notes[0].Pitch.Diatonic;
        ed.StartChordMark();                                          // Shift pressed: a third above
        Assert.True(ed.MoveChordMark(-4));                            // Shift + down 4 times: a third below
        ed.AddWritePitchToChord();                                    // Shift + a number
        Assert.Equal([note - 2, note], ed.Score.Measures[0].Staves[0].V1[0].Notes.Select(n => n.Pitch.Diatonic));
        Assert.Equal(1, ed.Score.Measures[0].Staves[0].V1[1].Notes.Count);   // the next note untouched
    }

    [Fact]
    public void A_chord_stops_at_what_a_hand_can_play_and_shift_backspace_takes_the_last_note_back()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.EnterValue(DurationType.Quarter, false);
        string? said = null;
        ed.Refused += why => said = why;
        for (int i = 0; i < 6; i++) { ed.StartChordMark(); ed.AddWritePitchToChord(); }
        var chord = ed.Score.Measures[0].Staves[0].V1[0];
        int span = chord.Notes.Max(n => n.Pitch.Diatonic) - chord.Notes.Min(n => n.Pitch.Diatonic);
        Assert.True(chord.Notes.Count <= Editor.ChordMaxNotes && span <= Editor.ChordMaxSpan);
        Assert.NotNull(said);                                         // the reason was told
        int before = chord.Notes.Count, top = chord.Notes.Max(n => n.Pitch.Diatonic);
        Assert.True(ed.RemoveLastChordNote());                        // Shift + Backspace
        Assert.Equal(before - 1, chord.Notes.Count);
        Assert.DoesNotContain(chord.Notes, n => n.Pitch.Diatonic == top);
    }

    [Fact]
    public void A_dot_rewrites_the_value_just_written_in_one_undo_step()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        var quarter = new TimedValue(0, [60], DurationType.Quarter, 0);
        ed.EnterTimed(quarter);
        Assert.True(ed.DotLastTimed(quarter with { Dots = 1 }));
        ed.EnterTimed(new TimedValue(0, [62], DurationType.Eighth, 0));
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal((DurationType.Quarter, 1), (v1[0].Type, v1[0].Dots));
        Assert.Equal(720, VoiceOps.Starts(v1)[1]);
        ed.Undo(); ed.Undo();
        Assert.True(ed.Score.Measures[0].Staves[0].V1.All(e => e.IsRest));
    }

    [Fact]
    public void A_half_held_past_the_bar_line_becomes_two_tied_quarters()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 62, 64 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        ed.EnterTimed(new TimedValue(0, [65], DurationType.Half, 0));
        var last = ed.Score.Measures[0].Staves[0].V1[^1];
        var next = ed.Score.Measures[1].Staves[0].V1[0];
        Assert.Equal((DurationType.Quarter, 65, true), (last.Type, last.Notes[0].Pitch.Midi, last.Notes[0].Tie));
        Assert.Equal((DurationType.Quarter, 65), (next.Type, next.Notes[0].Pitch.Midi));
    }

    [Fact]
    public void A_bar_is_chosen_whole_emptied_and_canc_puts_the_cursor_back()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 62, 64, 65 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        ed.EnterTimed(new TimedValue(0, [67], DurationType.Quarter, 0));
        // Canc writing by playing: the G goes and the next note takes its place
        ed.DeleteBack();
        ed.EnterTimed(new TimedValue(0, [69], DurationType.Quarter, 0));
        Assert.Equal(69, ed.Score.Measures[1].Staves[0].V1[0].Notes[0].Pitch.Midi);
        ed.SelectMeasure(0, 0);
        Assert.Equal(4, ed.SelectedEvents().Count);
        ed.ClearMeasure();
        var v1 = ed.Score.Measures[0].Staves[0].V1;
        Assert.True(v1.Single().IsMeasureRest);
    }

    private static (PartsEntry Entry, List<(int Part, TimedValue Value)> Written) Parts(params int[] parts)
    {
        var rules = new TimedEntry { Bpm = 80 };
        var entry = new PartsEntry(rules);
        var written = new List<(int, TimedValue)>();
        entry.Written += (part, v) => written.Add((part, v));
        entry.Start(parts);
        return (entry, written);
    }

    private static List<(DurationType Type, int Pitch)> Of(List<(int Part, TimedValue Value)> w, int part) =>
        w.Where(x => x.Part == part).Select(x => (x.Value.Type, x.Value.IsRest ? -1 : x.Value.Midis[0])).ToList();

    [Fact]
    public void Soprano_and_contralto_written_together_each_with_its_own_time()
    {
        var (e, w) = Parts(0, 1);
        e.KeyDown(65, false, 0);           // the contralto's key lands first
        e.KeyDown(72, false, 15);
        e.KeyDown(74, false, Beat);        // the soprano moves (legato) while the contralto holds
        e.KeyUp(72, Beat + 20);
        e.KeyUp(74, 2 * Beat);
        e.KeyUp(65, 2 * Beat);
        Assert.Equal([(DurationType.Quarter, 72), (DurationType.Quarter, 74)], Of(w, 0));
        Assert.Equal([(DurationType.Half, 65)], Of(w, 1));
    }

    [Fact]
    public void A_part_silent_while_another_sounds_gets_a_rest_but_thinking_time_is_no_rest()
    {
        var (e, w) = Parts(0, 1);
        e.KeyDown(72, false, 0);           // the soprano alone for two beats
        e.KeyUp(72, 2 * Beat);
        e.KeyDown(74, false, 2 * Beat);
        e.KeyDown(65, false, 2 * Beat + 10);
        e.KeyUp(74, 3 * Beat); e.KeyUp(65, 3 * Beat);
        Assert.Equal([(DurationType.Half, -1), (DurationType.Quarter, 65)], Of(w, 1));
        // five seconds with nothing pressed, then both again: no rests
        e.KeyDown(76, false, 3 * Beat + 5000);
        e.KeyDown(67, false, 3 * Beat + 5010);
        e.KeyUp(76, 4 * Beat + 5000); e.KeyUp(67, 4 * Beat + 5000);
        Assert.DoesNotContain(w.Skip(4), x => x.Value.IsRest);
    }

    [Fact]
    public void Pedal_keys_go_to_the_pedal_part_and_extra_keys_make_a_chord()
    {
        var (e, w) = Parts(0, PartsEntry.Pedal);
        e.KeyDown(36, true, 0);
        e.KeyDown(72, false, 5);
        e.KeyDown(67, false, 10);           // two manual keys for one manual part: a chord
        e.KeyUp(36, Beat); e.KeyUp(72, Beat); e.KeyUp(67, Beat);
        Assert.Equal([(DurationType.Quarter, 36)], Of(w, PartsEntry.Pedal));
        Assert.Equal([67, 72], w.Single(x => x.Part == 0).Value.Midis);
    }

    [Fact]
    public void A_part_gets_its_dot_from_its_key_tapped_again()
    {
        var (e, w) = Parts(0, 1);
        var dotted = new List<int>();
        e.Dotted += (part, _) => dotted.Add(part);
        e.KeyDown(72, false, 0); e.KeyDown(65, false, 5);
        e.KeyUp(72, 0.9 * Beat);           // the soprano's quarter, while the contralto holds
        e.KeyDown(72, false, 0.9 * Beat + 150);
        e.KeyUp(72, 0.9 * Beat + 260);     // tapped again at once: its dot
        e.KeyUp(65, 2 * Beat);
        Assert.Equal([0], dotted);
        Assert.Equal([(DurationType.Quarter, 72)], Of(w, 0));
        Assert.Equal([(DurationType.Half, 65)], Of(w, 1));
    }

    [Fact]
    public void Organ_keys_held_together_write_one_chord_on_the_staff_of_their_keyboard()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 4));
        ed.ToggleInputMode();
        ed.MidiKeyDown(48, 1);
        ed.MidiKeyDown(52, 1);
        ed.MidiKeyUp(48); ed.MidiKeyUp(52);
        ed.MidiKeyDown(55, 1);
        var v1 = ed.Score.Measures[0].Staves[1].V1;
        Assert.Equal([48, 52], v1[0].Notes.Select(n => n.Pitch.Midi));
        Assert.Equal([55], v1[1].Notes.Select(n => n.Pitch.Midi));
    }

    [Fact]
    public void Command_keys_rest_and_dot_last_one_value_and_the_tie_binds_same_pitches_until_pressed_again()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 4));
        ed.ToggleInputMode();
        var keys = new KeyboardCommands();
        keys.Press(KeyboardCommands.Command.Rest, ed);
        keys.Press(KeyboardCommands.Command.Quarter, ed);        // a quarter rest at once
        Assert.False(keys.RestArmed);
        keys.Press(KeyboardCommands.Command.Dot, ed);
        keys.Press(KeyboardCommands.Command.Tie, ed);
        ed.MidiKeyDown(60, 0); ed.MidiKeyUp(60); keys.Written(ed);  // dotted quarter
        ed.MidiKeyDown(60, 0); ed.MidiKeyUp(60); keys.Written(ed);  // plain quarter, same pitch: tied to it
        keys.Press(KeyboardCommands.Command.Tie, ed);
        ed.MidiKeyDown(62, 0); ed.MidiKeyUp(62); keys.Written(ed);  // tie off: not tied
        var v = ed.Score.Measures[0].Staves[0].V1;
        Assert.True(v[0].IsRest);
        Assert.Equal((DurationType.Quarter, 1), (v[1].Type, v[1].Dots));
        Assert.Equal((DurationType.Quarter, 0), (v[2].Type, v[2].Dots));
        Assert.True(v[1].Notes[0].Tie);
        Assert.False(v[2].Notes[0].Tie);
    }

    [Theory]
    [InlineData("amore", "a-mo-re")]
    [InlineData("Maria", "Ma-ri-a")]
    [InlineData("gloria", "glo-ria")]
    [InlineData("Signore", "Si-gno-re")]
    [InlineData("acqua", "ac-qua")]
    [InlineData("pasta", "pa-sta")]
    [InlineData("parte", "par-te")]
    [InlineData("cinque", "cin-que")]
    [InlineData("aiuto", "a-iu-to")]
    [InlineData("poeta", "po-e-ta")]
    [InlineData("tuoi", "tuoi")]
    [InlineData("figlio", "fi-glio")]
    [InlineData("Dio", "Di-o")]
    [InlineData("già", "già")]
    [InlineData("cielo", "cie-lo")]
    [InlineData("nostro", "no-stro")]
    [InlineData("Alleluia", "Al-le-lu-ia")]
    [InlineData("Osanna", "O-san-na")]
    [InlineData("eccelso", "ec-cel-so")]
    [InlineData("l'amore,", "l'a-mo-re,")]
    public void Italian_words_are_cut_into_sung_syllables(string word, string expected) =>
        Assert.Equal(expected, Ripieno.ScoreWriter.Lyrics.ItalianSyllables.HyphenateWord(word));

    [Fact]
    public void A_whole_dictated_line_is_cut_word_by_word() =>
        Assert.Equal("A-ve Ma-ri-a, pie-na di gra-zia", Ripieno.ScoreWriter.Lyrics.ItalianSyllables.Hyphenate("Ave Maria, piena di grazia"));

    [Fact]
    public void Words_sung_over_the_music_go_on_the_notes_nearest_to_when_they_were_sung()
    {
        // eight quarters at 750 ms; «Ave» on beats 1-2, beat 3 left empty, «Maria» from beat 4, «piena» on 7-8
        double[] onsets = [0, 750, 1500, 2250, 3000, 3750, 4500, 5250];
        HeardWord[] words = [new("Ave", 40), new("Maria,", 2200), new("piena", 4560)];
        Assert.Equal("A-ve _ Ma-ri-a, pie-na", Ripieno.ScoreWriter.Lyrics.SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void Sung_words_never_go_back_and_late_words_still_find_their_notes()
    {
        double[] onsets = [0, 500, 1000, 1500];
        // the second word heard early (on top of the first): it goes after it, in order
        HeardWord[] words = [new("Dio", 0), new("mio", 100)];
        Assert.Equal("Di-o mi-o", Ripieno.ScoreWriter.Lyrics.SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void A_few_tenths_of_a_second_late_move_no_syllable_off_its_note()
    {
        // one syllable a quarter; Whisper hears every word 300 ms late: still one syllable per note, no gap
        double[] onsets = [0, 750, 1500, 2250, 3000, 3750];
        HeardWord[] words = [new("Ave", 300), new("Maria", 1800), new("piena", 3750 + 300)];
        Assert.Equal("A-ve Ma-ri-a pie-na", SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void A_syllable_held_over_two_notes_leaves_the_second_one_empty()
    {
        // «San-to» on two quarters, «to» held over the third, «sei» on the fourth
        double[] onsets = [0, 750, 1500, 2250];
        HeardWord[] words = [new("Santo", 0), new("sei", 2250)];
        Assert.Equal("San-to _ sei", SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void Another_stanza_follows_the_notes_of_the_first()
    {
        // stanza 1: a syllable, a held note, two syllables, a note without words, a syllable
        bool[] model = [true, false, true, true, false, true];
        Assert.Equal("Tu _ sei pa-_-ce", SungLyrics.LikeFirstStanza(model, "Tu sei pace"));
        Assert.Equal("Glo-_-ria Di-_-o", SungLyrics.LikeFirstStanza(model, "Gloria Dio"));
    }

    private const string MioSignore1 = "Mio Si-gno-re, glo-ria‿a te! Tu ri-sor-to sei per noi, vi-vo se-me la Pa-squa, Di-o dèl-la vi-ta!";

    [Fact]
    public void A_stanza_is_fitted_to_the_syllables_of_the_first_as_a_singer_does()
    {
        // «Mio Signore, gloria a te!» p.150, stanza 3 as printed under the music: 27 notes in stanza 1
        var fit = StanzaFit.Fit("Mio Signore, grazie a te! Tu, fratello, sei con noi nella festa del tuo dono, Dio dell'amore!", 27, MioSignore1);
        Assert.Equal(27, fit.Count);
        string text = string.Concat(fit.Select(p => p.Text + (p.Continues ? "-" : " "))).TrimEnd();
        Assert.Equal("Mio Si-gno-re, gra-zie‿a te! Tu, fra-tel-lo, sei con noi nel-la fe-sta del tuo do-no, Di-o dell'a-mo-re!", text);
    }

    [Fact]
    public void Words_are_joined_only_while_there_are_too_many_syllables()
    {
        // already 27: nothing joined, «tu-o» and «gra-zie a» stay apart
        var fit = StanzaFit.Fit("Mio Signore, grazie a te! Tu, fratello, sei con noi nella festa del tuo dono, Dio dell'amore!", 29, MioSignore1);
        Assert.Equal(29, fit.Count);
        Assert.DoesNotContain(fit, p => p.Text.Contains(StanzaFit.Elision));
    }

    [Fact]
    public void The_first_stanza_says_which_notes_take_a_syllable()
    {
        var ed = new Editor(Score.Create(4, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 62, 64, 65 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        ed.ExitInput(); ed.ExitInput();
        Assert.True(ed.EnsureLyricStart());
        ed.SetLyricsFromSelection(0, "A- _ ve Ma");
        Assert.Equal([true, false, true, true], ed.SyllablePattern());
        Assert.Null(ed.SyllablePattern(1));
    }

    [Fact]
    public void The_onsets_of_the_notes_count_from_the_bar_of_the_first_one()
    {
        var ed = new Editor(Score.Create(4, "Prova", "", 0, new TimeSig(), 3));
        ed.EnterTimed(new TimedValue(0, [60], DurationType.Whole, 0));
        ed.EnterTimed(new TimedValue(0, [], DurationType.Quarter, 0));
        ed.EnterTimed(new TimedValue(0, [62], DurationType.Half, 0));
        ed.EnterTimed(new TimedValue(0, [64], DurationType.Quarter, 0));
        ed.ExitInput(); ed.ExitInput();
        Assert.True(ed.EnsureLyricStart());
        double ms = Ripieno.ScoreWriter.Playback.ScorePlayer.MsPerTick(ed.Score);
        Assert.Equal([0, 2400 * ms, 3360 * ms], ed.LyricNotesHeard().Select(n => n.StartMs));
    }

    [Fact]
    public void The_notes_after_a_fermata_are_heard_as_late_as_the_player_holds_it()
    {
        // four quarters, the second under a fermata: the third and fourth come when the player plays them
        var ed = new Editor(Score.Create(4, "Prova", "", 0, new TimeSig(), 2));
        foreach (int midi in new[] { 60, 62, 64, 65 }) ed.EnterTimed(new TimedValue(0, [midi], DurationType.Quarter, 0));
        ed.ExitInput(); ed.ExitInput();
        Assert.True(ed.EnsureLyricStart());
        ed.Score.Measures[0].Staves[ed.Selected!.Value.Staff].V1[1].Fermata = true;
        double ms = Ripieno.ScoreWriter.Playback.ScorePlayer.MsPerTick(ed.Score);
        double held = 480 * Ripieno.ScoreWriter.Playback.ScorePlayer.FermataStretch;
        var notes = ed.LyricNotesHeard();
        Assert.Equal([0, 480 * ms, (480 + held) * ms, (960 + held) * ms], notes.Select(n => n.StartMs), new RoundedEquality());
        Assert.Equal([60, 62, 64, 65], notes.Select(n => n.Midi));
    }

    private sealed class RoundedEquality : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) < 0.01;
        public int GetHashCode(double x) => 0;
    }

    [Fact]
    public void A_steady_lag_on_short_notes_moves_no_syllable()
    {
        // eighths of 400 ms, every word heard 350 ms late (the program, the sound card, Whisper): one syllable a note
        double[] onsets = [0, 400, 800, 1200, 1600, 2000, 2400];
        HeardWord[] words = [new("Santo", 350), new("santo", 1150), new("sei", 1950), new("tu", 2750)];
        Assert.Equal("San-to san-to sei _ tu", SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void Two_words_sung_on_one_note_meet_there()
    {
        // «glo-ria‿a te»: four syllables on three notes, «a» sung with «ria»
        double[] onsets = [0, 600, 1200];
        HeardWord[] words = [new("gloria", 0), new("a", 650), new("te", 1200)];
        Assert.Equal("glo-ria‿a te", SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void One_word_heard_far_off_does_not_drag_the_line()
    {
        // «pie-na» said by Whisper three seconds late: it stays on the notes after «Maria», no run of empty notes
        double[] onsets = [0, 500, 1000, 1500, 2000, 2500, 3000, 3500];
        HeardWord[] words = [new("Ave", 0), new("Maria", 1000), new("piena", 5500), new("di", 3000), new("grazia", 3500)];
        Assert.Equal("A-ve Ma-ri-a pie-na di gra-zia", SungLyrics.Align(onsets, words));
    }

    [Fact]
    public void The_voice_says_which_syllable_is_held()
    {
        // no new attack on the second note: «San» is held there, «to» comes on the third
        NoteCue[] notes = [new(0, 1), new(500, 0), new(1000, 1), new(1500, 1)];
        HeardWord[] words = [new("Santo", 0), new("sei", 1500)];
        Assert.Equal("San-_-to sei", SungLyrics.Align(notes, words));
        NoteCue[] later = [new(0, 1), new(500, 1), new(1000, 0), new(1500, 1)];
        Assert.Equal("San-to _ sei", SungLyrics.Align(later, words));
    }

    [Fact]
    public void Another_stanza_sung_goes_where_it_was_sung_stanza_one_only_a_hint()
    {
        // stanza 1 holds the second note; stanza 2 sings a syllable there, and the times say so
        NoteCue[] notes = [new(0, null, true), new(500, null, false), new(1000, null, true), new(1500, null, true)];
        HeardWord[] words = [new("Tu", 0), new("sei", 500), new("pace", 1000)];
        Assert.Equal("Tu sei pa-ce", SungLyrics.Align(notes, words));
        // sung as stanza 1, the held note stays held
        HeardWord[] held = [new("Tu", 0), new("pace", 1000)];
        Assert.Equal("Tu _ pa-ce", SungLyrics.Align(notes, held));
    }

    [Fact]
    public void Words_whisper_invents_are_taken_away()
    {
        HeardWord[] words = [new("Santo", 0), new("[Musica]", 900), new("santo", 1000), new("Sottotitoli", 5000), new("a", 5300), new("cura", 5500), new("di", 5700), new("QTSS", 6000), new("Dio", 9000)];
        Assert.Equal(["Santo", "santo"], HeardWords.Clean(words, 8000).Select(w => w.Word));
    }

    [Fact]
    public void A_real_voice_an_octave_lower_with_vibrato_noise_and_rubato_still_lands_on_its_notes()
    {
        // «Ave Maria»: A-ve on two notes, «Ma» held over a third, ri-a on two repeated notes; quarters of 600 ms
        int[] melody = [67, 69, 71, 72, 74, 74];
        var score = melody.Select((m, j) => new SungNote(600 * j, 600 * (j + 1), m)).ToList();
        // sung an octave lower, 400 ms late, the fourth note pushed 80 ms on, «Ma» held from the third into the fourth
        double[] sungAt = [400, 1000, 1600, 2280, 2800, 3400];
        bool[] attack = [true, true, true, false, true, true];
        const int rate = 16000;
        var x = new float[rate * 5];
        var noise = new Random(7);
        double phase = 0;
        for (int i = 0; i < x.Length; i++) x[i] = (float)(0.003 * (noise.NextDouble() * 2 - 1));
        for (int j = 0; j < melody.Length; j++)
        {
            double to = j + 1 < melody.Length ? sungAt[j + 1] : sungAt[j] + 600;
            int a = (int)(rate * (sungAt[j] + (attack[j] ? 70 : 0)) / 1000), b = (int)(rate * to / 1000);
            for (int i = a; i < b; i++)
            {
                double vibrato = 0.3 * Math.Sin(2 * Math.PI * 5.5 * i / rate);
                double hz = 440 * Math.Pow(2, (melody[j] - 12 + vibrato - 69) / 12.0);
                phase += 2 * Math.PI * hz / rate;
                x[i] += (float)(0.25 * Math.Sin(phase) + 0.2 * Math.Sin(2 * phase) + 0.1 * Math.Sin(3 * phase) + 0.05 * Math.Sin(4 * phase));
            }
        }
        var take = new SungTake(0, score);
        // Whisper's word starts off by a few tenths, as it does on singing
        var placed = take.Place(x, rate, [new("Ave", 650), new("Maria", 1350)]);
        Assert.True(placed.FromVoice);
        for (int j = 0; j < melody.Length; j++) Assert.InRange(placed.Cues[j].Ms, sungAt[j] - 60, sungAt[j] + 110);
        Assert.Equal("A-ve Ma-_-ri-a", placed.Text);
    }

    /// <summary>A sung take made up: each note a tone (with its overtones) at its pitch; a new syllable starts after a short
    /// gap, a held syllable glides on with no gap.</summary>
    private static float[] Sing((int Midi, double FromMs, double ToMs, bool Attack)[] notes, int rate = 16000)
    {
        var x = new float[(int)(rate * (notes[^1].ToMs + 500) / 1000)];
        double phase = 0;
        foreach (var (midi, from, to, attack) in notes)
        {
            double hz = 440 * Math.Pow(2, (midi - 69) / 12.0);
            int a = (int)(rate * (from + (attack ? 60 : 0)) / 1000), b = (int)(rate * to / 1000);
            for (int i = a; i < b && i < x.Length; i++)
            {
                phase += 2 * Math.PI * hz / rate;
                x[i] = (float)(0.3 * Math.Sin(phase) + 0.15 * Math.Sin(2 * phase) + 0.08 * Math.Sin(3 * phase));
            }
        }
        return x;
    }

    [Fact]
    public void The_voice_followed_tells_when_each_note_was_sung_and_where_a_syllable_is_held()
    {
        // the score: four quarters of 500 ms; the singer 250 ms late, «San» held from the first note onto the second
        SungNote[] score = [new(0, 500, 60), new(500, 1000, 62), new(1000, 1500, 64), new(1500, 2000, 64)];
        var sound = Sing([(60, 250, 750, true), (62, 750, 1250, false), (64, 1250, 1750, true), (64, 1750, 2250, true)]);
        var cues = SungTiming.Find(VoiceTrack.Of(sound, 16000), score, 0);
        Assert.NotNull(cues);
        for (int j = 0; j < 4; j++) Assert.InRange(cues![j].Ms, 250 + 500 * j - 90, 250 + 500 * j + 90);
        Assert.True(cues![1].Attack < 0.5, $"held note attack {cues[1].Attack}");
        Assert.True(cues[2].Attack > 0.5 && cues[3].Attack > 0.5, $"attacks {cues[2].Attack} {cues[3].Attack}");
        // Whisper's times 300 ms off: the voice puts the syllables right
        var take = new SungTake(0, [.. score]);
        var placed = take.Place(sound, 16000, [new("Santo", 600), new("sei", 2100)]);
        Assert.True(placed.FromVoice);
        Assert.Equal("San-_-to sei", placed.Text);
    }

    [Fact]
    public void Voices_three_and_four_are_written_and_read_back()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        ed.SetVoice(2);
        ed.EnterTimed(new TimedValue(0, [72], DurationType.Half, 0));
        ed.SetVoice(3);
        ed.EnterTimed(new TimedValue(0, [55], DurationType.Whole, 0));
        var back = MusicXmlReader.Parse(MusicXmlWriter.Build(ed.Score));
        var sm = back.Measures[0].Staves[0];
        Assert.True(sm.HasOtherVoices);
        Assert.Equal([72], sm.Voice(2).First(e => !e.IsRest).Notes.Select(n => n.Pitch.Midi));
        Assert.Equal([55], sm.Voice(3).First(e => !e.IsRest).Notes.Select(n => n.Pitch.Midi));
    }

    [Fact]
    public void A_written_score_reads_back_the_same()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", -1, new TimeSig { Beats = 3, BeatType = 4 }, 2));
        ed.EnterTimed(new TimedValue(0, [65, 69], DurationType.Half, 0));
        ed.EnterTimed(new TimedValue(0, [], DurationType.Quarter, 0));
        var back = MusicXmlReader.Parse(MusicXmlWriter.Build(ed.Score));
        var first = back.Measures[0].Staves[0].V1;
        Assert.Equal([65, 69], first[0].Notes.Select(n => n.Pitch.Midi));
        Assert.Equal(DurationType.Half, first[0].Type);
        Assert.True(first[1].IsRest);
        Assert.Equal(-1, back.KeyAt(0));
    }

    // 4 Dec 2026, user: «questo è l'organo, si può aggiungere la voce del canto?»
    [Fact]
    public void The_sung_line_goes_on_top_of_an_organ_score_and_is_saved_as_its_own_part()
    {
        var ed = new Editor(Score.Create(1, "Prova", "", -1, new TimeSig(), 3));
        Assert.False(ed.HasVoiceStaff);
        Assert.True(ed.AddVoiceStaff());
        Assert.False(ed.AddVoiceStaff());
        Assert.Equal([Score.Voice, Score.RightHand, Score.LeftHand], ed.Score.Staves.Select(s => s.Name));
        Assert.All(ed.Score.Measures, m => Assert.Equal(3, m.Staves.Count));
        Assert.Equal(0, ed.Selected?.Staff);
        var doc = MusicXmlWriter.Build(ed.Score);
        Assert.Equal(2, doc.Descendants("score-part").Count());
        var back = MusicXmlReader.Parse(doc);
        Assert.Equal(3, back.Staves.Count);
        Assert.True(back.StaffNamed(Score.Voice) == 0 || back.Staves[0].PartName == Score.Voice);
        ed.Undo();
        Assert.Equal(2, ed.Score.Staves.Count);
    }

    // 4 Dec 2026, user: «volendo vorrei aggiungere le voci del canto, soprano contralto tenore basso»
    [Fact]
    public void The_choir_goes_on_top_of_the_organ_in_order_each_voice_its_own_part()
    {
        var ed = new Editor(Score.Create(0, "Prova", "", 0, new TimeSig(), 2));
        Assert.Equal(2, ed.AddSungStaves([Score.Bass, Score.Soprano]));
        Assert.Equal(2, ed.AddSungStaves([Score.Soprano, Score.Alto, Score.Tenor, Score.Bass]));   // only the missing ones
        Assert.Equal(0, ed.AddSungStaves([Score.Alto]));
        Assert.Equal([Score.Soprano, Score.Alto, Score.Tenor, Score.Bass, Score.RightHand, Score.LeftHand, Score.Pedal],
            ed.Score.Staves.Select(s => s.Name));
        Assert.Equal([ClefType.Treble, ClefType.Treble, ClefType.Treble8vb, ClefType.Bass], ed.Score.Staves.Take(4).Select(s => s.Clef));
        Assert.All(ed.Score.Measures, m => Assert.Equal(7, m.Staves.Count));
        Assert.Equal(1, ed.Selected?.Staff);   // the contralto, the first one added the second time

        var doc = MusicXmlWriter.Build(ed.Score);
        Assert.Equal(["Soprano", "Contralto", "Tenore", "Basso", "Organo"], doc.Descendants("part-name").Select(p => p.Value));
        Assert.Contains(doc.Descendants("clef-octave-change"), c => c.Value == "-1");
        var back = MusicXmlReader.Parse(doc);
        Assert.Equal(ed.Score.Staves.Select(s => s.Name), back.Staves.Select(s => s.Name));
        Assert.Equal(ClefType.Treble8vb, back.Staves[2].Clef);
        Assert.Equal(0, back.FirstSung);
    }

    [Fact]
    public void A_staff_taken_away_comes_back_with_undo()
    {
        var ed = new Editor(Score.Create(2, "Prova", "", 0, new TimeSig(), 2));
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        ed.EnterStep(0, false);
        Assert.True(ed.RemoveStaff(0));
        Assert.Equal([Score.RightHand, Score.LeftHand, Score.Pedal], ed.Score.Staves.Select(s => s.Name));
        Assert.All(ed.Score.Measures, m => Assert.Equal(3, m.Staves.Count));
        ed.Undo();
        Assert.Equal(Score.Voice, ed.Score.Staves[0].Name);
        Assert.False(ed.Score.Measures[0].Staves[0].V1[0].IsRest);
        var one = new Editor(Score.Create(4, "Prova", "", 0, new TimeSig(), 1));
        Assert.False(one.RemoveStaff(0));
    }

    [Fact]
    public void A_two_staff_choir_reads_back_as_two_sung_staves()
    {
        var ed = new Editor(Score.Create(1, "Prova", "", 0, new TimeSig(), 1));
        ed.AddSungStaves([Score.SopranoAlto, Score.TenorBass]);
        var back = MusicXmlReader.Parse(MusicXmlWriter.Build(ed.Score));
        Assert.Equal([Score.SopranoAlto, Score.TenorBass, Score.RightHand, Score.LeftHand], back.Staves.Select(s => s.Name));
        Assert.Equal(ClefType.Bass, back.Staves[1].Clef);
    }
}
