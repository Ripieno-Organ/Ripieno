using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Core.Tests;

/// <summary>Defects found by the review of 7 Dec 2026: what the editor must never lose.</summary>
public class ScoreWriterSafetyTests
{
    [Fact]
    public void A_metre_change_on_a_deleted_bar_still_holds_for_the_bars_after_it()
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 4));
        ed.Score.Measures[1].Time = new TimeSig { Beats = 3, BeatType = 4 };
        Assert.Equal(3, ed.Score.TimeAt(2).Beats);

        ed.SelectMeasure(1, 0);
        ed.DeleteMeasures();

        Assert.Equal(3, ed.Score.Measures.Count);
        Assert.Equal(4, ed.Score.TimeAt(0).Beats);
        Assert.Equal(3, ed.Score.TimeAt(1).Beats);
    }

    [Fact]
    public void A_key_change_on_a_deleted_bar_still_holds_for_the_bars_after_it()
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 4));
        ed.Score.Measures[1].KeyFifths = 2;

        ed.SelectMeasure(1, 0);
        ed.DeleteMeasures();

        Assert.Equal(0, ed.Score.KeyAt(0));
        Assert.Equal(2, ed.Score.KeyAt(1));
    }

    [Fact]
    public void A_bar_shortened_in_the_middle_of_the_piece_is_still_short_when_opened_again()
    {
        var score = Score.Create(4, "t", "", 0, new TimeSig(), 4);
        score.Measures[1].LengthOverride = 960;
        score.Measures[1].Staves[0].V1.Clear();
        score.Measures[1].Staves[0].V1.Add(MusicEvent.MeasureRest(960));

        var again = MusicXmlReader.Parse(MusicXmlWriter.Build(score));

        Assert.Equal(960, again.LengthOf(1));
        Assert.Equal(1920, again.LengthOf(2));
    }

    [Fact]
    public void A_clef_changed_where_the_first_voice_has_no_note_is_saved_all_the_same()
    {
        var score = Score.Create(4, "t", "", 0, new TimeSig(), 2);
        var staff = score.Measures[0].Staves[0];   // its first voice holds one rest for the whole bar
        staff.MidClef = ClefType.Bass;
        staff.MidClefTick = 960;

        var again = MusicXmlReader.Parse(MusicXmlWriter.Build(score)).Measures[0].Staves[0];

        Assert.Equal(ClefType.Bass, again.MidClef);
        Assert.Equal(960, again.MidClefTick);
    }

    /// <summary>A half note written on the last quarter of the first bar: a quarter tied to a quarter of the second bar.</summary>
    private static (Editor Editor, List<MusicEvent> Pieces) ChordAcrossTheBarLine(Action<Editor> write)
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 4));
        ed.SetDuration(DurationType.Half);
        ed.ToggleInputMode();
        ed.SetCursorAt(0, 0, 1440);
        write(ed);
        var first = ed.Get(new EventRef(0, 0, 0, 1440))!;
        var second = ed.Get(new EventRef(1, 0, 0, 0))!;
        return (ed, [first, second]);
    }

    [Fact]
    public void A_note_added_to_a_chord_cut_by_the_bar_line_joins_both_pieces()
    {
        var (ed, pieces) = ChordAcrossTheBarLine(ed => ed.PlaceAt(0, 0, 1440, 35));
        Assert.Single(pieces[0].Notes);
        Assert.True(pieces[0].Notes[0].Tie);

        ed.EnterStep(2, addToChord: true);

        Assert.Equal(2, pieces[0].Notes.Count);
        Assert.Equal(2, pieces[1].Notes.Count);
        Assert.All(pieces[0].Notes, n => Assert.True(n.Tie));
        Assert.All(pieces[1].Notes, n => Assert.False(n.Tie));
        Assert.Equal(pieces[0].Notes.Select(n => n.Pitch.Midi), pieces[1].Notes.Select(n => n.Pitch.Midi));

        // and taken away again from both
        Assert.True(ed.RemoveLastChordNote());
        Assert.Single(pieces[0].Notes);
        Assert.Single(pieces[1].Notes);
    }

    [Fact]
    public void A_key_of_the_organ_held_with_another_joins_both_pieces_of_a_chord_cut_by_the_bar_line()
    {
        var (_, pieces) = ChordAcrossTheBarLine(ed => { ed.MidiKeyDown(60, 0); ed.MidiKeyDown(64, 0); });

        Assert.Equal([60, 64], pieces[0].Notes.Select(n => n.Pitch.Midi));
        Assert.Equal([60, 64], pieces[1].Notes.Select(n => n.Pitch.Midi));
        Assert.All(pieces[0].Notes, n => Assert.True(n.Tie));
        Assert.All(pieces[1].Notes, n => Assert.False(n.Tie));
    }

    [Fact]
    public void A_bar_with_a_clef_at_its_start_and_another_in_the_middle_keeps_both_when_saved()
    {
        var score = Score.Create(4, "t", "", 0, new TimeSig(), 3);
        var staff = score.Measures[1].Staves[0];
        staff.Clef = ClefType.Bass;
        staff.MidClef = ClefType.Alto;
        staff.MidClefTick = 960;

        var again = MusicXmlReader.Parse(MusicXmlWriter.Build(score));

        Assert.Equal(ClefType.Bass, again.ClefAtStart(1, 0));
        Assert.Equal(ClefType.Alto, again.Measures[1].Staves[0].MidClef);
        Assert.Equal(960, again.Measures[1].Staves[0].MidClefTick);
        Assert.Equal(ClefType.Alto, again.ClefAtStart(2, 0));
    }

    [Fact]
    public void A_bar_inserted_before_a_metre_change_is_in_the_metre_before_it()
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 4));
        ed.Score.Measures[2].Time = new TimeSig { Beats = 3, BeatType = 4 };

        ed.SelectMeasure(2, 0);
        ed.InsertMeasure();

        Assert.Equal(5, ed.Score.Measures.Count);
        Assert.Equal(4, ed.Score.TimeAt(2).Beats);
        Assert.Equal(ed.Score.LengthOf(2), ed.Score.Measures[2].Staves[0].V1.Sum(e => e.Ticks));
        Assert.Equal(3, ed.Score.TimeAt(3).Beats);
    }

    [Fact]
    public void A_save_that_fails_leaves_the_score_saved_before_as_it_was()
    {
        string path = Path.Combine(Path.GetTempPath(), "ripieno-salva-" + Guid.NewGuid().ToString("N") + ".musicxml");
        try
        {
            var score = Score.Create(4, "Prima", "", 0, new TimeSig(), 2);
            MusicXmlWriter.Save(score, path);
            string before = File.ReadAllText(path);

            // A character XML refuses (a vertical tab pasted from a word processor) stops the writer half-way
            score.Title = "Dopo\u000B";
            Assert.ThrowsAny<Exception>(() => MusicXmlWriter.Save(score, path));

            Assert.Equal(before, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally { File.Delete(path); }
    }

    private static Score Read(string measures, string attributes = "<divisions>2</divisions>") => MusicXmlReader.Parse(System.Xml.Linq.XDocument.Parse(
        "<score-partwise><part-list><score-part id='P1'><part-name>Voce</part-name></score-part></part-list><part id='P1'>"
        + measures.Replace("@", "<attributes>" + attributes + "</attributes>") + "</part></score-partwise>"));

    private static string N(string step, int duration, string? type = null, string? word = null, string more = "") =>
        $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>{duration}</duration>{more}" + (type == null ? "" : $"<type>{type}</type>")
        + (word == null ? "" : $"<lyric number='1'><syllabic>single</syllabic><text>{word}</text></lyric>") + "</note>";

    private static Score Again(Score sc) => MusicXmlReader.Parse(MusicXmlWriter.Build(sc));

    /// <summary>The sounding notes of the first staff: tied pieces joined, in quarters.</summary>
    private static List<(string Step, double Quarters, string Word)> Sounds(Score sc)
    {
        var res = new List<(string, double, string)>();
        bool tied = false;
        foreach (var e in sc.Measures.SelectMany(m => m.Staves[0].V1))
        {
            if (e.IsRest) { tied = false; continue; }
            double q = e.Ticks / (double)Dur.Divisions;
            if (tied) res[^1] = (res[^1].Item1, res[^1].Item2 + q, res[^1].Item3); else res.Add(("CDEFGAB"[e.Notes[0].Pitch.Step].ToString(), q, e.LyricAt(0)));
            tied = e.Notes[0].Tie;
        }
        return res;
    }

    [Fact]
    public void A_bar_longer_than_its_metre_keeps_every_note_and_word()
    {
        // 30 Dec 2026: a chant has no metre and one bar a phrase; read as 4/4 it lost all after the fourth quarter
        string phrase = string.Concat(Enumerable.Range(0, 11).Select(i => N("CDEFG"[i % 5].ToString(), 1, "eighth", "s" + i)));
        var sc = Read("<measure number='1'>@" + phrase + "</measure><measure number='2'>" + N("C", 2, "quarter", "fine") + "</measure>");
        Assert.Equal(12, Sounds(sc).Count);
        Assert.Equal("s10", Sounds(sc)[10].Word);
        Assert.Equal(Sounds(sc), Sounds(Again(sc)));
        // a bar as long as its metre stays with no length of its own
        Assert.Null(Read("<measure number='1'>@" + N("C", 8, "whole") + "</measure>").Measures[0].LengthOverride);
    }

    [Fact]
    public void A_breve_and_a_length_no_value_has_keep_their_sound()
    {
        const string metre = "<divisions>2</divisions><time><beats>4</beats><beat-type>2</beat-type></time>";
        var sc = Read("<measure number='1'>@" + N("C", 16, "breve", "A") + "</measure><measure number='2'>" + N("D", 5, null, "men") + N("E", 11) + "</measure>", metre);
        Assert.Equal([("C", 8.0, "A"), ("D", 2.5, "men"), ("E", 5.5, "")], Sounds(sc));
        Assert.Equal(Sounds(sc), Sounds(Again(sc)));
        Assert.Equal(Sounds(sc), Sounds(Again(Again(sc))));
        // a note tied over the bar is still tied after its pieces
        string start = "<tie type='start'/>", stop = "<tie type='stop'/>";
        var over = Read("<measure number='1'>@" + N("C", 16, "breve", "A", start) + "</measure><measure number='2'>" + N("C", 16, "breve", null, stop) + "</measure>", metre);
        Assert.Equal([("C", 16.0, "A")], Sounds(over));
    }

    [Fact]
    public void Words_dictated_for_a_stanza_leave_the_ones_after_them()
    {
        var ed = new Editor(Read("<measure number='1'>@" + string.Concat(Enumerable.Range(0, 8).Select(i => N("C", 1, "eighth", "v" + i))) + "</measure>"));
        ed.SelectMeasure(0, 0);
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        ed.SetLyricsFromSelection(0, "a b c", keepRest: true);
        Assert.Equal(["a", "b", "c", "v3", "v4", "v5", "v6", "v7"], Sounds(ed.Score).Select(x => x.Word));
        ed.SetLyricsFromSelection(0, "a b");   // the whole text written again, as its box says
        Assert.Equal("", Sounds(ed.Score)[5].Word);
    }
}
