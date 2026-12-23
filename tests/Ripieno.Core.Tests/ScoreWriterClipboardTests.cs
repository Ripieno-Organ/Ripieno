using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;
using P = Ripieno.ScoreWriter.Model.Pitch;

namespace Ripieno.Core.Tests;

/// <summary>Copy, cut, paste and repeat the selection (5 Dec 2026, from MuseScore).</summary>
public class ScoreWriterClipboardTests
{
    /// <summary>One treble staff, 4 bars of 4/4: bar 1 = C D E F quarters with words.</summary>
    private static Editor Tune()
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 4));
        var v = ed.Score.Measures[0].Staves[0].V1;
        v.Clear();
        string[] words = ["Al-", "le-", "lu-", "ia"];
        for (int i = 0; i < 4; i++)
        {
            var e = new MusicEvent { Type = DurationType.Quarter, Notes = { new Note { Pitch = P.FromDiatonic(28 + i, 0) } } };
            e.SetLyric(0, words[i]);
            v.Add(e);
        }
        return ed;
    }

    private static string Bar(Editor ed, int m) =>
        string.Join(" ", ed.Score.Measures[m].Staves[0].V1.Select(e => e.IsRest ? "r" + e.Ticks : e.Notes[0].Pitch.ItalianName() + "/" + e.Ticks));

    [Fact]
    public void A_bar_copied_and_pasted_on_another_bar_comes_with_its_words()
    {
        var ed = Tune();
        ed.SelectMeasure(0, 0);
        Assert.True(ed.Copy());
        ed.SelectMeasure(2, 0);
        Assert.True(ed.Paste());
        Assert.Equal(Bar(ed, 0), Bar(ed, 2));
        Assert.Equal("Al-", ed.Score.Measures[2].Staves[0].V1[0].LyricAt(0));
        ed.Undo();
        Assert.Equal("r1920", Bar(ed, 2));
    }

    [Fact]
    public void Pasting_in_the_middle_of_a_bar_goes_on_into_the_next_with_a_tie()
    {
        var ed = Tune();
        ed.Select(new EventRef(0, 0, 0, 480), -1, false);
        ed.Select(new EventRef(0, 0, 0, 1440), -1, true);   // D E F
        ed.Copy();
        ed.Select(new EventRef(0, 0, 0, 1440), -1, false);  // over the F: D E F from beat 4
        ed.Paste();
        Assert.Equal("Do4/480 Re4/480 Mi4/480 Re4/480", Bar(ed, 0));
        Assert.StartsWith("Mi4/480 Fa4/480", Bar(ed, 1));
        Assert.Equal(new EventRef(0, 0, 0, 1440), ed.Selected);
    }

    [Fact]
    public void Repeat_writes_the_selection_again_right_after_it()
    {
        var ed = Tune();
        ed.SelectMeasure(0, 0);
        Assert.True(ed.RepeatSelection());
        Assert.Equal(Bar(ed, 0), Bar(ed, 1));
        Assert.Equal(new EventRef(1, 0, 0, 0), ed.Selected);
    }

    [Fact]
    public void Cut_leaves_rests_and_paste_puts_the_music_back()
    {
        var ed = Tune();
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        ed.Select(new EventRef(0, 0, 0, 480), -1, true);
        Assert.True(ed.Cut());
        Assert.True(ed.Score.Measures[0].Staves[0].V1.Take(2).All(e => e.IsRest));
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        ed.Paste();
        Assert.Equal("Do4/480 Re4/480 Mi4/480 Fa4/480", Bar(ed, 0));
    }

    [Fact]
    public void The_status_bar_names_the_bar_chosen_not_the_cursor_left_by_the_writing()
    {
        var ed = Tune();
        ed.SelectMeasure(3, 0);
        ed.ToggleInputMode();          // writing from bar 4
        ed.ToggleInputMode();          // stopped: the cursor stays in bar 4
        ed.ExitInput();                // nothing chosen
        Assert.Contains("Nessuna nota scelta", ed.Describe());
        ed.SelectMeasure(1, 0);
        Assert.Contains("Battuta 2 ", ed.Describe());
        ed.SelectMeasure(0, 0);
        Assert.Contains("Battuta 1 ", ed.Describe());   // C D E F of bar 1: one bar, not a range
        ed.Move(1, true, true);
        Assert.Contains("Battute 1-2", ed.Describe());
    }
}
