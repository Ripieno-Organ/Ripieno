using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;
using P = Ripieno.ScoreWriter.Model.Pitch;

namespace Ripieno.Core.Tests;

/// <summary>The whole score in another key (5 Dec 2026, from MuseScore).</summary>
public class ScoreWriterTransposeTests
{
    [Theory]
    [InlineData(-1, 2, 1)]     // F major up a tone: G major
    [InlineData(0, -2, -2)]    // C major down a tone: B♭ major
    [InlineData(0, 6, -6)]     // C up a tritone: G♭ (6 flats), not F♯
    [InlineData(2, -1, -5)]    // D down a semitone: D♭ (5 flats), not C♯ (7 sharps)
    [InlineData(-3, 3, -6)]    // E♭ up a minor third: G♭
    [InlineData(1, 12, 1)]     // an octave: the same key
    public void Key_after(int from, int semitones, int expected) => Assert.Equal(expected, Editor.KeyAfter(from, semitones));

    [Fact]
    public void A_hymn_in_F_up_a_tone_is_in_G_with_its_sharps()
    {
        var sc = Score.Create(4, "t", "", -1, new TimeSig(), 2);
        var v = sc.Measures[0].Staves[0].V1;
        v.Clear();
        // F, B♭, C♯ (leading note of D minor), A
        foreach (var p in new[] { new P(3, 0, 4), new P(6, -1, 4), new P(0, 1, 5), new P(5, 0, 4) })
            v.Add(new MusicEvent { Type = DurationType.Quarter, Notes = { new Note { Pitch = p } } });
        var ed = new Editor(sc);
        ed.TransposeScore(2);
        Assert.Equal(1, sc.Measures[0].KeyFifths);
        Assert.Equal(["Sol4", "Do5", "Re♯5", "Si4"], v.Select(e => e.Notes[0].Pitch.ItalianName()).ToArray());
        ed.Undo();
        Assert.Equal(-1, ed.Score.Measures[0].KeyFifths);
    }

    [Fact]
    public void Down_a_tone_from_C_writes_B_flat_major()
    {
        var sc = Score.Create(4, "t", "", 0, new TimeSig(), 1);
        var v = sc.Measures[0].Staves[0].V1;
        v.Clear();
        foreach (int d in new[] { 28, 29, 30, 31 })   // C D E F
            v.Add(new MusicEvent { Type = DurationType.Quarter, Notes = { new Note { Pitch = P.FromDiatonic(d, 0) } } });
        new Editor(sc).TransposeScore(-2);
        Assert.Equal(-2, sc.Measures[0].KeyFifths);
        Assert.Equal(["Si♭3", "Do4", "Re4", "Mi♭4"], v.Select(e => e.Notes[0].Pitch.ItalianName()).ToArray());
    }
}

/// <summary>The breath mark (5 Dec 2026): saved, read back, and heard as a short lift.</summary>
public class ScoreWriterBreathTests
{
    [Fact]
    public void A_breath_is_saved_and_the_note_lets_go_early()
    {
        var sc = Score.Create(4, "t", "", 0, new TimeSig(), 1);
        var v = sc.Measures[0].Staves[0].V1;
        v.Clear();
        for (int i = 0; i < 4; i++)
            v.Add(new MusicEvent { Type = DurationType.Quarter, Notes = { new Note { Pitch = P.FromDiatonic(28 + i, 0) } } });
        var ed = new Editor(sc);
        ed.Select(new EventRef(0, 0, 0, 480), -1, false);
        ed.ToggleBreath();
        Assert.True(v[1].Breath);
        string file = Path.Combine(Path.GetTempPath(), "RipienoRespiro-" + Guid.NewGuid().ToString("N") + ".musicxml");
        try
        {
            Ripieno.ScoreWriter.IO.MusicXmlWriter.Save(sc, file);
            Assert.True(Ripieno.ScoreWriter.IO.MusicXmlReader.Load(file).Measures[0].Staves[0].V1[1].Breath);
        }
        finally { File.Delete(file); }
        var keys = Ripieno.ScoreWriter.Playback.ScorePlayer.Timeline(sc, 0, out _);
        int d = P.FromDiatonic(29, 0).Midi;
        long up = keys.First(k => !k.On && k.Midi == d).Tick;
        Assert.True(up <= 480 + 360 + 5, $"key up at {up}");
    }
}

/// <summary>D.C., D.S., segno, coda, Fine (5 Dec 2026): the order heard and the file.</summary>
public class ScoreWriterJumpTests
{
    private static Score Bars(int n) => Score.Create(4, "t", "", 0, new TimeSig(), n);

    [Fact]
    public void Da_capo_al_fine()
    {
        var sc = Bars(4);
        sc.Measures[1].Fine = true;
        sc.Measures[3].Jump = JumpType.DaCapo;
        Assert.Equal([0, 1, 2, 3, 0, 1], Ripieno.ScoreWriter.Playback.ScorePlayer.PlayOrder(sc, 0));
        Assert.Equal("D.C. al Fine", sc.JumpWords(JumpType.DaCapo));
    }

    [Fact]
    public void Dal_segno_al_coda()
    {
        var sc = Bars(6);
        sc.Measures[1].Segno = true;
        sc.Measures[2].ToCoda = true;
        sc.Measures[3].Jump = JumpType.DalSegno;
        sc.Measures[4].Coda = true;
        Assert.Equal([0, 1, 2, 3, 1, 2, 4, 5], Ripieno.ScoreWriter.Playback.ScorePlayer.PlayOrder(sc, 0));
    }

    [Fact]
    public void After_the_jump_repeats_are_not_taken_and_the_last_volta_is_played()
    {
        var sc = Bars(5);
        sc.Measures[0].RepeatStart = true;
        sc.Measures[1].Ending = 1; sc.Measures[1].Barline = BarlineType.RepeatEnd;
        sc.Measures[2].Ending = 2;
        sc.Measures[4].Jump = JumpType.DaCapo;
        Assert.Equal([0, 1, 0, 2, 3, 4, 0, 2, 3, 4], Ripieno.ScoreWriter.Playback.ScorePlayer.PlayOrder(sc, 0));
    }

    [Fact]
    public void Jumps_are_saved_and_read_back()
    {
        var sc = Bars(5);
        sc.Measures[1].Segno = true; sc.Measures[2].ToCoda = true; sc.Measures[3].Jump = JumpType.DalSegno; sc.Measures[4].Coda = true;
        string file = Path.Combine(Path.GetTempPath(), "RipienoSalti-" + Guid.NewGuid().ToString("N") + ".musicxml");
        try
        {
            Ripieno.ScoreWriter.IO.MusicXmlWriter.Save(sc, file);
            var b = Ripieno.ScoreWriter.IO.MusicXmlReader.Load(file);
            Assert.True(b.Measures[1].Segno);
            Assert.True(b.Measures[2].ToCoda);
            Assert.False(b.Measures[2].Coda);
            Assert.Equal(JumpType.DalSegno, b.Measures[3].Jump);
            Assert.True(b.Measures[4].Coda);
            Assert.All(b.Measures.SelectMany(m => m.Staves[0].V1), e => Assert.Null(e.Text));
        }
        finally { File.Delete(file); }
    }
}

/// <summary>The tempo written on a bare &lt;sound&gt;, outside a direction (5 Dec 2026: it was read as the default 80).</summary>
public class ScoreWriterTempoReadTests
{
    [Fact]
    public void A_tempo_on_a_bare_sound_is_read()
    {
        var doc = System.Xml.Linq.XDocument.Parse("""
            <score-partwise version="4.0"><part-list><score-part id="P1"><part-name>Canto</part-name></score-part></part-list>
            <part id="P1"><measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>
            <sound tempo="66"/><note><pitch><step>C</step><octave>5</octave></pitch><duration>4</duration><type>whole</type></note></measure></part></score-partwise>
            """);
        Assert.Equal(66, (int)Ripieno.ScoreWriter.IO.MusicXmlReader.Parse(doc).Tempo);
    }
}
