using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Core.Tests;

/// <summary>Words typed on the score note by note (5 Dec 2026): space, «-», «_», back, stanzas, undo.</summary>
public class ScoreWriterLyricEntryTests
{
    /// <summary>Canto and organ, the sung staff with four quarters C D E F in bar 1 and G A B C in bar 2.</summary>
    private static Editor Hymn()
    {
        var sc = Score.Create(2, "t", "", 0, new TimeSig(), 2);
        int staff = sc.FirstSung;
        for (int m = 0; m < 2; m++)
        {
            var v = sc.Measures[m].Staves[staff].V1;
            v.Clear();
            for (int i = 0; i < 4; i++)
                v.Add(new MusicEvent { Type = DurationType.Quarter, Notes = { new Note { Pitch = Ripieno.ScoreWriter.Model.Pitch.FromDiatonic(4 * 7 + m * 4 + i, 0) } } });
        }
        return new Editor(sc);
    }

    private static string[] Verse(Editor ed, int verse = 0) =>
        ed.Score.Measures.SelectMany(m => m.Staves[ed.Score.FirstSung].V1).Select(e => e.LyricAt(verse)).ToArray();

    [Fact]
    public void Starts_on_the_first_sung_note_when_nothing_is_chosen()
    {
        var ed = Hymn();
        Assert.True(ed.StartLyricEntry());
        Assert.Equal(new EventRef(0, ed.Score.FirstSung, 0, 0), ed.LyricNote);
    }

    [Fact]
    public void Space_hyphen_and_underscore_write_words_syllables_and_held_notes()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.CommitLyric("Glo", '-');
        ed.CommitLyric("", '_');       // the second note is held on «Glo»
        ed.CommitLyric("ri", '-');
        ed.CommitLyric("a", '_');      // «a» held on the next note: the box jumps over it
        ed.CommitLyric("in", ' ');
        ed.CommitLyric("ex", '-');
        Assert.Equal(["Glo-", "", "ri-", "a", "", "in", "ex-", ""], Verse(ed));
        Assert.Equal(new EventRef(1, ed.Score.FirstSung, 0, 3 * 480), ed.LyricNote);
    }

    [Fact]
    public void Backspace_goes_back_and_shows_the_syllable_without_its_hyphen()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.CommitLyric("San", '-');
        ed.CommitLyric("to", ' ');
        Assert.True(ed.LyricBack());
        Assert.Equal("to", ed.LyricBoxText);
        Assert.True(ed.LyricBack());
        Assert.Equal("San", ed.LyricBoxText);
        Assert.True(ed.LyricContinues);
        Assert.False(ed.LyricBack());
    }

    [Fact]
    public void An_emptied_box_left_deletes_nothing_only_invio_does()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.CommitLyric("Pa", '-');
        ed.LyricBack();
        ed.CommitLyric("", ' ');
        Assert.Equal("Pa-", Verse(ed)[0]);
        ed.LyricBack();
        ed.ClearLyric();
        Assert.Equal("", Verse(ed)[0]);
    }

    [Fact]
    public void Stanzas_up_and_down_on_the_same_note()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.LyricVerseMove(1);
        ed.CommitLyric("Lu", '-');
        Assert.Equal("Lu-", Verse(ed, 1)[0]);
        Assert.Equal("", Verse(ed, 0)[0]);
        ed.LyricVerseMove(-5);
        Assert.Equal(0, ed.LyricVerse);
    }

    [Fact]
    public void Each_syllable_is_one_undo_step()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.CommitLyric("A", '-');
        ed.CommitLyric("men", ' ');
        ed.Undo();
        Assert.Equal(["A-", "", "", "", "", "", "", ""], Verse(ed));
    }

    [Fact]
    public void Tied_continuations_and_rests_get_no_syllable()
    {
        var ed = Hymn();
        var v = ed.Score.Measures[0].Staves[ed.Score.FirstSung].V1;
        v[0].Notes[0].Tie = true;
        v[1].Notes[0].Pitch = v[0].Notes[0].Pitch;   // note 2 = note 1 held on
        v[2].Notes.Clear();                           // note 3 = a rest
        ed.StartLyricEntry();
        ed.CommitLyric("Ky", '-');
        Assert.Equal(new EventRef(0, ed.Score.FirstSung, 0, 3 * 480), ed.LyricNote);
    }

    [Fact]
    public void Two_words_on_one_note_are_an_elision()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.CommitLyric("mi ap", '-');
        Assert.Equal("mi‿ap-", Verse(ed)[0]);
    }

    [Fact]
    public void A_held_syllable_is_saved_with_its_extender_line()
    {
        var ed = Hymn();
        ed.StartLyricEntry();
        ed.CommitLyric("A", '_');
        ed.CommitLyric("men", ' ');
        string file = Path.Combine(Path.GetTempPath(), "RipienoMelisma-" + Guid.NewGuid().ToString("N") + ".musicxml");
        try
        {
            Ripieno.ScoreWriter.IO.MusicXmlWriter.Save(ed.Score, file);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "<extend"));
            var back = Ripieno.ScoreWriter.IO.MusicXmlReader.Load(file);
            var v = back.Measures[0].Staves[back.FirstSung].V1;
            Assert.Equal(["A", "", "men"], v.Take(3).Select(e => e.LyricAt(0)).ToArray());
        }
        finally { File.Delete(file); }
    }
}
