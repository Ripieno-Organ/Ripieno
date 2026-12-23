using System.Text;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>11 Nov 2026: repeats and ticks of the Liturgia rows, and the attack written into the canto as its introduction.</summary>
public sealed class AttackIntoCantoTests
{
    // Two bars of 4/4 with words; bar 1 ends on a note tied into bar 2; a tempo mark at the start
    private const string Xml = """
        <?xml version="1.0"?>
        <score-partwise version="3.1"><part-list><score-part id="P1"><part-name>Organo</part-name></score-part></part-list>
        <part id="P1">
        <measure number="1">
        <attributes><divisions>1</divisions><key><fifths>-1</fifths></key><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>
        <direction><direction-type><words>Moderato</words></direction-type><sound tempo="90"/></direction>
        <note><pitch><step>F</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><lyric number="1"><text>Al</text></lyric></note>
        <note><pitch><step>A</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><tie type="start"/><notations><tied type="start"/></notations><lyric number="1"><text>le</text></lyric></note>
        </measure>
        <measure number="2">
        <note><pitch><step>A</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><tie type="stop"/><notations><tied type="stop"/></notations></note>
        <note><pitch><step>C</step><octave>5</octave></pitch><duration>2</duration><voice>1</voice><lyric number="1"><text>lu</text></lyric></note>
        </measure>
        </part></score-partwise>
        """;

    private static byte[] Music => Encoding.UTF8.GetBytes(Xml);

    [Fact]
    public void PrependBars_CopiesTheFirstBarBeforeTheScore_WithoutWordsOrTies_AndKeepsTheTempo()
    {
        var changed = MusicXmlEdit.PrependBars(Music, 1, 1);
        var notes = MusicXmlEdit.Notes(changed);
        Assert.Equal(new[] { 65, 69, 65, 69, 69, 72 }, notes.Select(n => n.Midi));
        Assert.Equal(new[] { 1, 1, 2, 2, 3, 3 }, notes.Select(n => n.Measure));
        Assert.All(notes.Take(2), n => Assert.Equal("", n.Lyric));
        Assert.Equal("Al", notes[2].Lyric);
        string xml = Encoding.UTF8.GetString(changed);
        Assert.Equal(2, xml.Split("<tie ").Length - 1);           // only the original tie of bars 2-3 is left
        Assert.Equal(1, xml.Split("<key>").Length - 1);           // the key is written once, at the new start
        var song = MusicXmlSong.Read(changed);
        Assert.Equal(3, new BarMap(song).Count);
        Assert.InRange(song.Tempos[0].MicrosPerQuarter, 666_666, 666_667);   // 90 a minute
        Assert.Equal(0, song.Tempos[0].Tick);
    }

    [Fact]
    public void PrependBars_PastTheEnd_CopiesWhatThereIs()
    {
        var changed = MusicXmlEdit.PrependBars(Music, 2, 4);
        Assert.Equal(new[] { 69, 72, 65, 69, 69, 72 }, MusicXmlEdit.Notes(changed).Select(n => n.Midi));
        var same = Music;
        Assert.Same(same, MusicXmlEdit.PrependBars(same, 5, 1));
    }

    [Fact]
    public void InsertIntro_MovesTheSectionsOn_AndMakesTheIntroductionTheAttack()
    {
        var canto = new Canto
        {
            Sections = [new CantoSection { Name = "Strofa", FromBar = 1, ToBar = 4 }, new CantoSection { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 5, ToBar = 8 }],
            Attack = CantoAttack.Battute, AttackBars = 2,
        };
        Assert.Equal(1, CantoEdit.AttackFromBar(canto));
        var intro = CantoEdit.InsertIntro(canto, 2);
        Assert.Equal((1, 2), (intro.FromBar, intro.ToBar));
        Assert.Equal((3, 6), (canto.Section("Strofa")!.FromBar, canto.Section("Strofa")!.ToBar));
        Assert.Equal(7, canto.Section("Ritornello")!.FromBar);
        Assert.Equal(CantoAttack.Introduzione, canto.EffectiveAttack);
        Assert.Equal("Introduzione", canto.Intro);
    }

    [Fact]
    public void Alleluia_IsPlayedTwice_ThenTicked_UntilTheTickIsTakenOff()
    {
        var today = new DateTime(2026, 11, 15);
        var item = new RepertoireItem { Moment = "Alleluia" };
        Assert.Equal(2, item.EffectiveRepeats);
        item.MarkPlayed(today);
        Assert.False(item.Done(today));
        item.MarkPlayed(today);
        Assert.True(item.Done(today));
        Assert.False(item.Done(today.AddDays(7)));   // next Sunday starts from nothing
        item.SetDone(false, today);
        Assert.Equal(0, item.PlayedToday(today));
        item.Repeats = 3;
        item.MarkPlayed(today); item.MarkPlayed(today);
        Assert.False(item.Done(today));
        Assert.Equal(1, new RepertoireItem { Moment = "Ingresso" }.EffectiveRepeats);
    }
}
