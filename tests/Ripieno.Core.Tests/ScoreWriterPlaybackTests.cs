using Ripieno.ScoreWriter.Model;
using Ripieno.ScoreWriter.Playback;

namespace Ripieno.Core.Tests;

/// <summary>«Editor partiture» playback: repeats, voltas, unisons, ties, fermatas and grace notes played as written.</summary>
public class ScoreWriterPlaybackTests
{
    /// <summary>A single treble staff in 4/4 with <paramref name="bars"/> bars of one whole note each (C4, D4, E4...).</summary>
    private static Score Bars(int bars)
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), bars);
        for (int m = 0; m < bars; m++)
            sc.Measures[m].Staves[0].V1 = [Note(DurationType.Whole, 60 + 2 * m)];
        return sc;
    }

    private static MusicEvent Note(DurationType t, params int[] midi) =>
        new() { Type = t, Notes = midi.Select(n => new Note { Pitch = Ripieno.ScoreWriter.Model.Pitch.FromMidi(n, 0, true) }).ToList() };

    private static List<int> BarsPlayed(Score sc, int from = 0)
    {
        ScorePlayer.Timeline(sc, from, out var starts);
        return starts.Select(s => s.Measure).ToList();
    }

    [Fact]
    public void A_repeated_section_is_played_twice()
    {
        var sc = Bars(4);
        sc.Measures[1].RepeatStart = true;
        sc.Measures[2].Barline = BarlineType.RepeatEnd;
        Assert.Equal([0, 1, 2, 1, 2, 3], BarsPlayed(sc));
        Assert.Equal([0, 1, 2, 1, 2, 3], ScorePlayer.PlayOrder(sc, 0));
    }

    [Fact]
    public void A_repeat_end_without_a_start_goes_back_to_the_beginning()
    {
        var sc = Bars(3);
        sc.Measures[1].Barline = BarlineType.RepeatEnd;
        Assert.Equal([0, 1, 0, 1, 2], BarsPlayed(sc));
    }

    [Fact]
    public void The_first_ending_is_skipped_the_second_time_and_the_second_played()
    {
        var sc = Bars(5);
        sc.Measures[2].Ending = 1;
        sc.Measures[2].Barline = BarlineType.RepeatEnd;
        sc.Measures[3].Ending = 2;
        Assert.Equal([0, 1, 2, 0, 1, 3, 4], BarsPlayed(sc));
    }

    [Fact]
    public void Two_repeated_sections_one_after_the_other()
    {
        var sc = Bars(4);
        sc.Measures[1].Barline = BarlineType.RepeatEnd;
        sc.Measures[3].Barline = BarlineType.RepeatEnd;               // goes back to bar 2, not to the start
        Assert.Equal([0, 1, 0, 1, 2, 3, 2, 3], BarsPlayed(sc));
    }

    [Fact]
    public void The_keys_of_a_repeat_come_twice_and_report_the_real_bar()
    {
        var sc = Bars(2);
        sc.Measures[0].Barline = BarlineType.RepeatEnd;
        var keys = ScorePlayer.Timeline(sc, 0, out var starts);
        Assert.Equal([(0L, 0), (1920L, 0), (3840L, 1)], starts);
        var downs = keys.Where(k => k.On).ToList();
        Assert.Equal([60, 60, 62], downs.Select(k => k.Midi));
        Assert.Equal([0L, 1920L, 3840L], downs.Select(k => k.Tick));
        Assert.Equal([0, 0, 1], downs.Select(k => k.Measure));
    }

    [Fact]
    public void A_unison_of_two_voices_is_let_go_only_when_the_longer_note_ends()
    {
        var sc = Bars(1);
        var sm = sc.Measures[0].Staves[0];
        sm.V1 = [Note(DurationType.Whole, 67)];
        sm.V2 = [Note(DurationType.Quarter, 67), Note(DurationType.Half, 64), Note(DurationType.Quarter, 62)];
        var keys = ScorePlayer.Timeline(sc, 0, out _).Where(k => k.Midi == 67).ToList();
        Assert.Equal(2, keys.Count);                                   // one down, one up
        Assert.True(keys[0].On);
        Assert.False(keys[1].On);
        Assert.InRange(keys[1].Tick, 1900, 1920);                      // the whole note's end, not the quarter's
    }

    [Fact]
    public void A_tie_to_a_rest_ends_with_the_note_itself()
    {
        var sc = Bars(2);
        var n = Note(DurationType.Half, 60);
        n.Notes[0].Tie = true;                                         // tied to nothing
        sc.Measures[0].Staves[0].V1 = [n, MusicEvent.Rest(DurationType.Half)];
        sc.Measures[1].Staves[0].V1 = [Note(DurationType.Whole, 64)];
        var up = ScorePlayer.Timeline(sc, 0, out _).Single(k => k.Midi == 60 && !k.On);
        Assert.InRange(up.Tick, 940, 960);
    }

    [Fact]
    public void A_tie_to_a_different_pitch_or_the_end_of_the_piece_does_not_hang()
    {
        var sc = Bars(2);
        var a = Note(DurationType.Whole, 60);
        a.Notes[0].Tie = true;
        var b = Note(DurationType.Whole, 62);
        b.Notes[0].Tie = true;                                         // the last note of the piece, tied
        sc.Measures[0].Staves[0].V1 = [a];
        sc.Measures[1].Staves[0].V1 = [b];
        var keys = ScorePlayer.Timeline(sc, 0, out _);
        Assert.InRange(keys.Single(k => k.Midi == 60 && !k.On).Tick, 1900, 1920);
        Assert.InRange(keys.Single(k => k.Midi == 62 && !k.On).Tick, 3820, 3840);
    }

    [Fact]
    public void A_tie_holds_the_key_through_the_next_bar_also_into_another_voice()
    {
        var sc = Bars(2);
        var a = Note(DurationType.Whole, 60);
        a.Notes[0].Tie = true;
        sc.Measures[0].Staves[0].V1 = [a];
        sc.Measures[1].Staves[0].V1 = [Note(DurationType.Whole, 67)];
        sc.Measures[1].Staves[0].V2 = [Note(DurationType.Half, 60), Note(DurationType.Half, 59)];
        var keys = ScorePlayer.Timeline(sc, 0, out _).Where(k => k.Midi == 60).ToList();
        Assert.Equal(2, keys.Count);
        Assert.Equal(0, keys[0].Tick);
        Assert.InRange(keys[1].Tick, 2860, 2880);                      // the end of the half note in voice 2
    }

    [Fact]
    public void A_fermata_holds_the_moment_longer_and_moves_what_follows()
    {
        var sc = Bars(2);
        var held = Note(DurationType.Half, 60);
        held.Fermata = true;
        sc.Measures[0].Staves[0].V1 = [Note(DurationType.Half, 64), held];
        sc.Measures[1].Staves[0].V1 = [Note(DurationType.Whole, 65)];
        var keys = ScorePlayer.Timeline(sc, 0, out var starts);
        long stretched = (long)Math.Round(960 * ScorePlayer.FermataStretch);
        Assert.InRange(keys.Single(k => k.Midi == 60 && !k.On).Tick, 960 + stretched - 20, 960 + stretched);
        Assert.Equal(960 + stretched, starts[1].Tick);
        Assert.Equal(960 + stretched, keys.Single(k => k.Midi == 65 && k.On).Tick);
    }

    [Fact]
    public void A_fermata_in_one_voice_holds_the_other_voices_too()
    {
        var sc = Bars(1);
        var top = Note(DurationType.Whole, 67);
        top.Fermata = true;
        sc.Measures[0].Staves[0].V1 = [top];
        sc.Measures[0].Staves[0].V2 = [Note(DurationType.Half, 60), Note(DurationType.Half, 59)];
        var keys = ScorePlayer.Timeline(sc, 0, out _);
        Assert.Equal((long)Math.Round(960 * ScorePlayer.FermataStretch), keys.Single(k => k.Midi == 59 && k.On).Tick);
    }

    [Fact]
    public void An_appoggiatura_takes_half_the_main_note_an_acciaccatura_stays_short()
    {
        var sc = Bars(2);
        var appo = Note(DurationType.Half, 60);
        appo.Graces.Add(Note(DurationType.Eighth, 62));
        var acc = Note(DurationType.Half, 64);
        var quick = Note(DurationType.Eighth, 65);
        quick.Slash = true;
        acc.Graces.Add(quick);
        sc.Measures[0].Staves[0].V1 = [appo, acc];
        sc.Measures[1].Staves[0].V1 = [Note(DurationType.Whole, 67)];
        var keys = ScorePlayer.Timeline(sc, 0, out _);
        Assert.Equal(0, keys.Single(k => k.Midi == 62 && k.On).Tick);
        Assert.Equal(480, keys.Single(k => k.Midi == 60 && k.On).Tick);   // half of the half note
        Assert.Equal(960, keys.Single(k => k.Midi == 65 && k.On).Tick);
        Assert.InRange(keys.Single(k => k.Midi == 64 && k.On).Tick, 961, 960 + 60);
    }
}
