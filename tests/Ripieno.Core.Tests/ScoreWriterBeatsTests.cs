using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Core.Tests;

/// <summary>Rests and split notes follow the beats of the bar (5 Dec 2026 audit).</summary>
public class ScoreWriterBeatsTests
{
    private static string Names(IEnumerable<(DurationType Type, int Dots)> d) =>
        string.Join(" ", d.Select(x => x.Type + (x.Dots > 0 ? "." : "")));

    private static Meter M(int beats, int type) => new(new TimeSig { Beats = beats, BeatType = type });

    [Theory]
    [InlineData(4, 4, 480, 1440, true, "Quarter Half")]            // after a quarter in 4/4: not a dotted half rest
    [InlineData(4, 4, 240, 1680, true, "Eighth Quarter Half")]     // after an eighth
    [InlineData(4, 4, 0, 1440, true, "Half Quarter")]
    [InlineData(6, 8, 480, 960, true, "Eighth Quarter.")]          // 6/8 after a quarter: never a half rest
    [InlineData(3, 4, 480, 960, true, "Quarter Quarter")]
    [InlineData(4, 4, 0, 1920, true, "Whole")]                     // a whole bar stays one rest
    [InlineData(4, 4, 0, 1440, false, "Half.")]                    // a note on beat 1: dotted half
    [InlineData(4, 4, 240, 1680, false, "Eighth Quarter Half")]    // a note never hides the middle of the bar
    [InlineData(6, 8, 0, 1440, false, "Half.")]
    [InlineData(6, 8, 0, 1200, false, "Quarter. Quarter")]
    public void Lengths_are_split_on_the_beats(int beats, int type, int start, int ticks, bool rest, string expected) =>
        Assert.Equal(expected, Names(Dur.SplitAt(start, ticks, M(beats, type), rest)));

    [Fact]
    public void A_pickup_bar_is_split_as_the_end_of_a_full_bar()
    {
        // 3/4 pickup of a quarter (beat 3): the rest after nothing… a pickup of 960 starting on beat 2
        var meter = new Meter(new TimeSig { Beats = 3, BeatType = 4 }, 480);
        Assert.Equal("Quarter Quarter", Names(Dur.SplitAt(0, 960, meter, rest: true)));
    }

    [Fact]
    public void Writing_a_quarter_in_an_empty_4_4_bar_leaves_quarter_and_half_rests()
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 2));
        ed.SetDuration(DurationType.Quarter);
        ed.EnterStep(0, false);
        var v = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal("Quarter Quarter Half", string.Join(" ", v.Select(e => e.Type.ToString() + (e.Dots > 0 ? "." : ""))));
    }
}

/// <summary>Names of notes (5 Dec 2026 audit and user: «il Fa♯ fallo come MuseScore»).</summary>
public class ScoreWriterSpellingTests
{
    [Theory]
    [InlineData(61, -1, "Do♯4")]   // F major: C♯, leading note of D minor
    [InlineData(70, 0, "Si♭4")]    // C major: B♭, not A♯
    [InlineData(63, 0, "Mi♭4")]
    [InlineData(66, 0, "Fa♯4")]
    [InlineData(68, 0, "Sol♯4")]
    [InlineData(66, -2, "Fa♯4")]   // B♭ major: F♯ of G minor
    [InlineData(61, -4, "Re♭4")]   // A♭ major: D♭ is in the key
    [InlineData(70, 2, "La♯4")]    // D major: A♯ (leading note of B minor)
    public void Notes_played_are_named_from_the_key(int midi, int fifths, string name) =>
        Assert.Equal(name, Ripieno.ScoreWriter.Model.Pitch.InKey(midi, fifths).ItalianName());

    [Fact]
    public void A_letter_after_F_sharp_in_the_bar_writes_F_sharp_again()
    {
        var ed = new Editor(Score.Create(4, "t", "", 0, new TimeSig(), 2));
        ed.SetDuration(DurationType.Quarter);
        ed.EnterStep(3, false);          // F
        ed.SetAccidental(1);             // made F♯
        ed.EnterStep(3, false);          // F again
        var v = ed.Score.Measures[0].Staves[0].V1;
        Assert.Equal([1, 1], v.Take(2).Select(e => e.Notes[0].Pitch.Alter).ToArray());
        ed.Load(ed.Score, null);         // in the next bar the key's F again
    }
}

/// <summary>«Durata della battuta…»: a hymn's last bar of 2 quarters in 4/4, with no 2/4 written (5 Dec 2026, user).</summary>
public class ScoreWriterShortLastBarTests
{
    [Fact]
    public void The_last_bar_is_shortened_its_own_2_4_goes_and_it_comes_back_short_from_MusicXML()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 3);
        sc.Measures[2].Time = new TimeSig { Beats = 2, BeatType = 4 };   // what the organist wrote to shorten it
        var ed = new Editor(sc);
        ed.Select(new EventRef(2, 0, 0, 0), -1, false);
        ed.SetMeasureLength(960);
        Assert.Null(ed.Score.Measures[2].Time);
        Assert.Equal(960, ed.Score.LengthOf(2));
        Assert.Equal(3, ed.Score.MeasureNumber(2));                     // still counted

        var back = MusicXmlReader.Parse(MusicXmlWriter.Build(ed.Score));
        Assert.Equal(960, back.LengthOf(2));
        Assert.Null(back.Measures[2].Time);
        Assert.Equal(1920, back.LengthOf(1));
    }
}
