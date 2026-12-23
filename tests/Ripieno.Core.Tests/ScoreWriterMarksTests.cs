using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;
using Ripieno.ScoreWriter.Playback;
using MPitch = Ripieno.ScoreWriter.Model.Pitch;

namespace Ripieno.Core.Tests;

/// <summary>
/// «Editor partiture», the marks taken from MuseScore on 4 Dec 2026: rit./a tempo in playback, hairpins, octave lines,
/// rehearsal marks, fingering and pedal marks (kept through MusicXML), tuplets, the enharmonic spelling, the metronome.
/// </summary>
public class ScoreWriterMarksTests
{
    private static MusicEvent Note(DurationType t, int midi, int dots = 0) =>
        new() { Type = t, Dots = dots, Notes = [new Note { Pitch = MPitch.FromMidi(midi, 0, true) }] };

    private static Score Bars(int bars)
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), bars);
        for (int m = 0; m < bars; m++) sc.Measures[m].Staves[0].V1 = [Note(DurationType.Whole, 60 + 2 * m)];
        return sc;
    }

    private static List<long> Starts(Score sc)
    {
        ScorePlayer.Timeline(sc, 0, out var starts);
        return starts.Select(s => s.Tick).ToList();
    }

    [Fact]
    public void Without_rit_the_bars_keep_their_length()
    {
        Assert.Equal([0L, 1920, 3840, 5760], Starts(Bars(4)));
    }

    [Fact]
    public void A_rit_slows_down_little_by_little_and_a_tempo_goes_back()
    {
        var sc = Bars(5);
        sc.Measures[1].Staves[0].V1[0].Text = "rit.";
        sc.Measures[3].Staves[0].V1[0].Text = "a tempo";
        var s = Starts(sc);
        long bar1 = s[2] - s[1], bar2 = s[3] - s[2], bar3 = s[4] - s[3];
        Assert.Equal(1920, s[1]);                 // before the rit. in time
        Assert.True(bar1 > 1920 && bar2 > bar1);  // slower and slower
        Assert.True(bar2 <= 1920 * ScorePlayer.TempoState.RitMost + 1);
        var keys = ScorePlayer.Timeline(sc, 0, out _);
        var last = keys.Where(k => k.Measure == 4).ToList();
        Assert.Equal(1920 - 5, last.Single(k => !k.On).Tick - last.Single(k => k.On).Tick);   // a tempo: the last bar in time
        Assert.Equal(1920, bar3);
    }

    [Fact]
    public void A_repeat_starts_again_in_time_after_a_rit()
    {
        var sc = Bars(2);
        sc.Measures[1].Staves[0].V1[0].Text = "rall.";
        sc.Measures[1].Barline = BarlineType.RepeatEnd;
        var s = Starts(sc);   // 0, 1, 0, 1
        Assert.Equal(1920, s[3] - s[2]);
    }

    [Fact]
    public void A_hairpin_goes_from_the_first_note_chosen_to_the_last_and_goes_away_when_chosen_again()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 1);
        sc.Measures[0].Staves[0].V1 = [Note(DurationType.Quarter, 60), Note(DurationType.Quarter, 62), Note(DurationType.Half, 64)];
        var ed = new Editor(sc);
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        ed.Select(new EventRef(0, 0, 0, 960), -1, true);
        ed.SetHairpin(WedgeType.Crescendo);
        var v = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal(WedgeType.Crescendo, v[0].Wedge);
        Assert.True(v[2].WedgeStop);
        Assert.False(v[1].WedgeStop);
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        ed.SetHairpin(WedgeType.Crescendo);
        v = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal(WedgeType.None, v[0].Wedge);
        Assert.False(v[2].WedgeStop);
    }

    [Fact]
    public void The_new_marks_are_kept_through_MusicXML()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 2);
        var a = Note(DurationType.Half, 60);
        var b = new MusicEvent { Type = DurationType.Half, Notes = [new Note { Pitch = MPitch.FromMidi(64, 0, true) }, new Note { Pitch = MPitch.FromMidi(67, 0, true) }] };
        a.Wedge = WedgeType.Diminuendo; b.WedgeStop = true;
        a.Ottava = 1; b.OttavaStop = true;
        a.Pedal = PedalMark.RightHeel;
        b.Fingering = "1 3";
        sc.Measures[0].Staves[0].V1 = [a, b];
        sc.Measures[1].Rehearsal = "Rit.";
        sc.Tempo = 66;
        var back = MusicXmlReader.Parse(MusicXmlWriter.Build(sc));
        var v = back.Measures[0].Staves[0].V1;
        Assert.Equal(WedgeType.Diminuendo, v[0].Wedge);
        Assert.True(v[1].WedgeStop);
        Assert.Equal(1, v[0].Ottava);
        Assert.True(v[1].OttavaStop);
        Assert.Equal(PedalMark.RightHeel, v[0].Pedal);
        Assert.Equal("1 3", v[1].Fingering);
        Assert.Equal("Rit.", back.Measures[1].Rehearsal);
        Assert.Equal(66, back.Tempo);
    }

    [Fact]
    public void Tuplets_of_two_three_four_and_five()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig { Beats = 6, BeatType = 8 }, 1);
        sc.Measures[0].Staves[0].V1 = [Note(DurationType.Quarter, 60, dots: 1), Note(DurationType.Quarter, 62, dots: 1)];
        var ed = new Editor(sc);
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        Assert.False(ed.MakeTuplet(3));     // a triplet is not made of a dotted value
        Assert.True(ed.MakeTuplet(2));      // a duplet is
        var v = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal([360, 360, 720], v.Select(e => e.Ticks));
        ed.Select(new EventRef(0, 0, 0, 720), -1, false);
        Assert.True(ed.MakeTuplet(4));
        Assert.Equal(1440, VoiceOps.Total(ed.Score.Measures[0].Staves[0].V1));
        Assert.Equal(4, ed.Score.Measures[0].Staves[0].V1.Count(e => e.Tuplet?.Actual == 4));

        var q = Score.Create(4, "Prova", "", 0, new TimeSig(), 1);
        q.Measures[0].Staves[0].V1 = [Note(DurationType.Quarter, 60), Note(DurationType.Quarter, 62), Note(DurationType.Half, 64)];
        var e2 = new Editor(q);
        e2.Select(new EventRef(0, 0, 0, 0), -1, false);
        Assert.True(e2.MakeTuplet(5));
        Assert.Equal(5, e2.Score.Measures[0].Staves[0].V1.Count(e => e.Tuplet?.Actual == 5));
        Assert.Equal(1920, VoiceOps.Total(e2.Score.Measures[0].Staves[0].V1));
        Assert.Single(VoiceOps.TupletGroups(e2.Score.Measures[0].Staves[0].V1));
    }

    [Fact]
    public void J_gives_the_other_spelling_of_the_same_key()
    {
        var cSharp = new MPitch(0, 1, 4);   // C#4
        var next = Editor.NextSpelling(cSharp);
        Assert.Equal(cSharp.Midi, next.Midi);
        Assert.Equal(new MPitch(1, -1, 4), next);   // Db4
        var e = new MPitch(2, 0, 4);   // E4 -> Fb4
        Assert.Equal(new MPitch(3, -1, 4), Editor.NextSpelling(e));
        var b = new MPitch(6, 0, 3);   // B3 -> Cb4
        Assert.Equal(new MPitch(0, -1, 4), Editor.NextSpelling(b));
    }

    [Fact]
    public void Rehearsal_letters_follow_each_other_and_the_metronome_is_set()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 4);
        var ed = new Editor(sc);
        ed.SelectMeasure(0, 0);
        Assert.Equal("A", ed.NextRehearsalLetter());
        ed.SetRehearsal(ed.NextRehearsalLetter());
        ed.SelectMeasure(2, 0);
        Assert.Equal("B", ed.NextRehearsalLetter());
        ed.SetTempo(100);
        Assert.Equal(100, ed.Score.Tempo);
        Assert.Equal("A", ed.Score.Measures[0].Rehearsal);
    }

    [Fact]
    public void An_8va_moves_neither_the_sound_nor_a_transposition()
    {
        var sc = Bars(2);
        sc.Measures[0].Staves[0].V1[0].Ottava = 1;
        sc.Measures[1].Staves[0].V1[0].OttavaStop = true;
        var keys = ScorePlayer.Timeline(sc, 0, out _).Where(k => k.On).Select(k => k.Midi).ToList();
        Assert.Equal([60, 62], keys);
    }
}

/// <summary>«Editor partiture» exports: a part alone, the MIDI file, the words for the choir (4 Dec 2026).</summary>
public class ScoreWriterExportTests
{
    private static MusicEvent Sung(int midi, string syllable) => new()
    {
        Type = DurationType.Half, Notes = [new Note { Pitch = MPitch.FromMidi(midi, 0, true) }], Lyrics = [syllable],
    };

    [Fact]
    public void A_part_keeps_only_its_staves()
    {
        var sc = Score.Create(2, "Prova", "", 0, new TimeSig(), 2);   // canto, M.D., M.S., Ped.
        var voices = ScoreExport.StavesOf(sc, ScoreExport.PartKind.Voices);
        var organ = ScoreExport.StavesOf(sc, ScoreExport.PartKind.Organ);
        Assert.Single(voices);
        Assert.Equal(sc.Staves.Count - 1, organ.Count);
        var part = ScoreExport.Part(sc, organ)!;
        Assert.Equal(organ.Count, part.Staves.Count);
        Assert.All(part.Measures, m => Assert.Equal(organ.Count, m.Staves.Count));
        Assert.Equal(sc.Staves.Count, sc.Measures[0].Staves.Count);   // the score itself untouched
    }

    [Fact]
    public void The_midi_file_has_a_track_per_staff_and_every_key()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 1);
        sc.Measures[0].Staves[0].V1 = [Sung(60, "A-"), Sung(62, "ve")];
        byte[] mid = ScoreExport.Midi(sc);
        Assert.Equal("MThd"u8.ToArray(), mid[..4]);
        int tracks = mid[10] << 8 | mid[11];
        Assert.Equal(2, tracks);
        Assert.Equal(480, mid[12] << 8 | mid[13]);
        int noteOns = 0;
        for (int i = 0; i + 2 < mid.Length; i++) if ((mid[i] & 0xF0) == 0x90 && mid[i + 2] == 80) noteOns++;
        Assert.Equal(2, noteOns);
    }

    [Fact]
    public void The_stanzas_are_joined_into_words()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 2);
        var a = Sung(60, "A-"); a.Lyrics.Add("Glo-");
        var b = Sung(62, "ve"); b.Lyrics.Add("ria");
        var c = Sung(64, "Ma-"); c.Lyrics.Add("a‿te");
        var d = Sung(65, "ria"); d.Lyrics.Add("_");
        sc.Measures[0].Staves[0].V1 = [a, b];
        sc.Measures[1].Staves[0].V1 = [c, d];
        Assert.Equal(["Ave Maria", "Gloria a te"], ScoreExport.Stanzas(sc));
    }
}

/// <summary>«Editor partiture»: a block of bars over several staves, copied, pasted and emptied together (4 Dec 2026).</summary>
public class ScoreWriterBlockTests
{
    private static Score Organ()
    {
        var sc = Score.Create(1, "Prova", "", 0, new TimeSig(), 4);   // M.D., M.S.
        for (int s = 0; s < 2; s++)
            sc.Measures[0].Staves[s].V1 = [new MusicEvent { Type = DurationType.Whole, Notes = [new Note { Pitch = MPitch.FromMidi(s == 0 ? 72 : 48, 0, true) }] }];
        return sc;
    }

    [Fact]
    public void Maiusc_on_another_staff_chooses_the_bars_of_both_hands_and_they_are_pasted_together()
    {
        var ed = new Editor(Organ());
        ed.Select(new EventRef(0, 0, 0, 0), 0, false);
        ed.Select(new EventRef(0, 1, 0, 0), 0, true);
        Assert.Equal(new Editor.StaffBlock(0, 0, 0, 1), ed.Block);
        Assert.Equal(2, ed.SelectionRefs().Count());
        Assert.True(ed.Copy());
        ed.Select(new EventRef(2, 0, 0, 0), -1, false);
        Assert.Null(ed.Block);
        Assert.True(ed.Paste());
        Assert.Equal(72, ed.Score.Measures[2].Staves[0].V1.Single().Notes[0].Pitch.Midi);
        Assert.Equal(48, ed.Score.Measures[2].Staves[1].V1.Single().Notes[0].Pitch.Midi);
        Assert.Equal(new Editor.StaffBlock(2, 2, 0, 1), ed.Block);
        ed.Delete();
        Assert.True(ed.Score.Measures[2].Staves[0].V1.Single().IsMeasureRest);
        Assert.True(ed.Score.Measures[2].Staves[1].V1.Single().IsMeasureRest);
        Assert.False(ed.Score.Measures[0].Staves[1].V1.Single().IsRest);
        ed.Undo();
        Assert.Equal(48, ed.Score.Measures[2].Staves[1].V1.Single().Notes[0].Pitch.Midi);
    }
}

public class ScoreWriterMidiChannelTests
{
    [Fact]
    public void The_pedal_goes_on_channel_1_and_the_hands_on_channel_2_as_Ripieno_plays_a_midi_file()
    {
        var sc = Score.Create(0, "Prova", "", 0, new TimeSig(), 1);   // M.D., M.S., Ped.
        for (int s = 0; s < 3; s++)
            sc.Measures[0].Staves[s].V1 = [new MusicEvent { Type = DurationType.Whole, Notes = [new Note { Pitch = MPitch.FromMidi(72 - 12 * s, 0, true) }] }];
        byte[] mid = ScoreExport.Midi(sc);
        var ons = new List<(int Channel, int Key)>();
        for (int i = 0; i + 2 < mid.Length; i++) if ((mid[i] & 0xF0) == 0x90 && mid[i + 2] == 80) ons.Add((mid[i] & 0x0F, mid[i + 1]));
        Assert.Equal([(1, 72), (1, 60), (0, 48)], ons);
    }
}

public class ScoreWriterDictationStartTests
{
    /// <summary>Canto (a quarter rest, then notes in every bar) over the organ's right and left hand.</summary>
    private static Editor Song()
    {
        var sc = Score.Create(3, "Prova", "", 0, new TimeSig(), 4);   // Canto, M.D., M.S.
        for (int m = 0; m < 4; m++)
            sc.Measures[m].Staves[0].V1 = [MusicEvent.Rest(DurationType.Quarter, 0),
                new MusicEvent { Type = DurationType.Quarter, Notes = [new Note { Pitch = MPitch.FromMidi(60 + m, 0, true) }] },
                new MusicEvent { Type = DurationType.Half, Notes = [new Note { Pitch = MPitch.FromMidi(64 + m, 0, true) }] }];
        return new Editor(sc);
    }

    [Fact]
    public void The_words_start_in_the_bar_where_one_is_not_from_the_first_bar()
    {
        var ed = Song();
        ed.Select(new EventRef(2, 0, 0, 0), -1, false);   // the rest at the start of bar 3
        Assert.True(ed.EnsureLyricStart());
        Assert.Equal(new EventRef(2, 0, 0, 480), ed.Selected);
        ed.Select(new EventRef(1, 1, 0, 0), -1, false);   // the organ's right hand in bar 2
        Assert.True(ed.EnsureLyricStart());
        Assert.Equal(new EventRef(1, 0, 0, 480), ed.Selected);
        ed.ExitInput();
        var fresh = Song();
        Assert.True(fresh.EnsureLyricStart());              // nothing chosen: the first note of the song
        Assert.Equal(new EventRef(0, 0, 0, 480), fresh.Selected);
    }

    [Fact]
    public void The_words_go_on_the_voice_chosen_not_on_the_voice_of_the_note_selected()
    {
        // 20 Dec 2026: voice 1 (blue) chosen, a voice-2 note (green) still selected: the sung words went on the green notes
        var ed = Song();
        ed.Score.Measures[0].Staves[0].V2 = [new MusicEvent { Type = DurationType.Whole, Notes = [new Note { Pitch = MPitch.FromMidi(55, 0, true) }] }];
        ed.Select(new EventRef(0, 0, 1, 0), -1, false);
        ed.SetVoice(0);
        Assert.True(ed.EnsureLyricStart());
        Assert.Equal(new EventRef(0, 0, 0, 480), ed.Selected);   // voice 1's first note in that bar
        ed.Select(new EventRef(0, 0, 1, 0), -1, false);
        ed.SetVoice(1);                                            // voice 2 chosen on purpose: it stays
        Assert.True(ed.EnsureLyricStart());
        Assert.Equal(new EventRef(0, 0, 1, 0), ed.Selected);
    }
}

public class ScoreWriterClearWordsTests
{
    [Fact]
    public void All_the_words_or_one_stanza_go_and_undo_gives_them_back()
    {
        var ed = new Editor(Score.Create(4, "Prova", "", 0, new TimeSig(), 1));
        var notes = ed.Score.Measures[0].Staves[0].V1;
        notes.Clear();
        for (int i = 0; i < 4; i++)
        {
            var e = new MusicEvent { Type = DurationType.Quarter };
            e.Notes.Add(new Note { Pitch = new MPitch(4, 0, 4) });
            e.SetLyric(0, "la"); e.SetLyric(1, "lo");
            notes.Add(e);
        }
        Assert.Equal(2, ed.StanzaCount());
        Assert.Equal(4, ed.ClearAllLyrics(1));
        Assert.Equal(1, ed.StanzaCount());
        Assert.Equal(4, ed.ClearAllLyrics(null));
        Assert.Equal(0, ed.StanzaCount());
        ed.Undo();
        Assert.Equal(1, ed.StanzaCount());
    }
}

public class ScoreWriterLyricShiftTests
{
    [Fact]
    public void Ctrl_Tab_slides_the_words_one_note_later_and_Ctrl_Shift_Tab_back()
    {
        var ed = new Editor(Score.Create(4, "Prova", "", 0, new TimeSig(), 1));
        var notes = ed.Score.Measures[0].Staves[0].V1;
        notes.Clear();
        string[] words = ["do", "at-", "ten", ""];
        foreach (var w in words)
        {
            var e = new MusicEvent { Type = DurationType.Quarter };
            e.Notes.Add(new Note { Pitch = new MPitch(4, 0, 4) });
            e.SetLyric(0, w);
            notes.Add(e);
        }
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        Assert.True(ed.StartLyricEntry());
        Assert.True(ed.ShiftLyrics(1));
        Assert.Equal(new[] { "", "do", "at-", "ten" }, notes.Select(n => n.LyricAt(0)));
        Assert.False(ed.ShiftLyrics(1));   // «ten» would have no note left
        Assert.True(ed.ShiftLyrics(-1));
        Assert.Equal(new[] { "do", "at-", "ten", "" }, notes.Select(n => n.LyricAt(0)));
    }
}
