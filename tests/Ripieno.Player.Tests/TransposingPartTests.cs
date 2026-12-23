using Ripieno.Player.Engine.Midi;
using Ripieno.Reader;

namespace Ripieno.Player.Tests;

/// <summary>A trumpet in B flat printed over the choir sounds a tone under what is written (1 Dec 2026, the hymn book's pages 111-115).</summary>
public class TransposingPartTests
{
    [Fact]
    public void APartThatSaysItIsTransposedSoundsThere()
    {
        string Part(string id, string attributes) =>
            $"<part id=\"{id}\"><measure number=\"1\"><attributes><divisions>1</divisions>{attributes}</attributes>"
            + "<note><pitch><step>D</step><octave>5</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type></note></measure></part>";
        string xml = "<?xml version=\"1.0\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>Tromba</part-name></score-part>"
            + "<score-part id=\"P2\"><part-name>Canto</part-name></score-part></part-list>"
            + Part("P1", "<key><fifths>1</fifths></key><transpose><diatonic>-1</diatonic><chromatic>-2</chromatic></transpose>")
            + Part("P2", "<key><fifths>-1</fifths></key>") + "</score-partwise>";
        string file = Path.Combine(Path.GetTempPath(), $"transpose-{Guid.NewGuid():N}.musicxml");
        File.WriteAllText(file, xml);
        try
        {
            var song = MusicXmlSong.LoadAny(file);
            var pitches = song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).Select(e => e.Data1).Order().ToList();
            Assert.Equal([72, 74], pitches);   // the trumpet's written D5 sounds C5, the voice's D5 stays
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void AStaffTwoFifthsSharperThanAllTheOthersIsInBFlat()
    {
        var piece = new Piece { Fifths = [1, -1, -1], Clefs = ['G', 'G', 'F'] };
        Assert.Equal(-2, piece.Transposed(0));
        Assert.Equal(0, piece.Transposed(1));
        // One staff read with a sharp too many among staves that do not agree is a misreading, not an instrument
        Assert.Equal(0, new Piece { Fifths = [3, 1, 2], Clefs = ['G', 'G', 'F'] }.Transposed(0));
        Assert.Equal(0, new Piece { Fifths = [1, -1], Clefs = ['G', 'F'] }.Transposed(0));
    }
}
