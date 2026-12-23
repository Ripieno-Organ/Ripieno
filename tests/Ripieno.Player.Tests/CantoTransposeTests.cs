using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Tests;

/// <summary>«Tonalità» in the canto editor (11 Nov 2026): the organ plays the canto higher or lower, saved in that canto only.</summary>
public class CantoTransposeTests
{
    private static MidiSong Song(params MidiSongEvent[] events) => new() { Events = events, TrackNames = ["Organo"] };

    [Fact]
    public void Every_note_on_and_off_moves_the_marked_note_offs_too()
    {
        var song = Song(
            new MidiSongEvent(0, MidiSongEventKind.NoteOn, 0, 63, 100, 0),
            new MidiSongEvent(0.5, MidiSongEventKind.NoteOff, 0, 63, 0, 0, MidiSong.WrittenEnd),
            new MidiSongEvent(0.9, MidiSongEventKind.NoteOff, 0, 63, 0, 0, MidiSong.PlayedEnd),
            new MidiSongEvent(0.9, MidiSongEventKind.Lyric, 0, 1, 0, 0, "Do"));

        var up = song.Transposed(2);

        Assert.Equal([65, 65, 65, 1], up.Events.Select(e => e.Data1));
        Assert.Equal(song.Events.Select(e => e.Text), up.Events.Select(e => e.Text));
        Assert.Same(song, song.Transposed(0));
    }

    [Fact]
    public void A_note_pushed_off_the_keyboard_goes_with_its_note_off()
    {
        var song = Song(
            new MidiSongEvent(0, MidiSongEventKind.NoteOn, 0, 2, 100, 0),
            new MidiSongEvent(1, MidiSongEventKind.NoteOff, 0, 2, 0, 0),
            new MidiSongEvent(1, MidiSongEventKind.NoteOn, 0, 60, 100, 0));

        Assert.Equal([57], song.Transposed(-3).Events.Where(e => e.Data1 > 10).Select(e => e.Data1));
        Assert.Equal(1, song.Transposed(-3).Events.Count(e => e.Kind == MidiSongEventKind.NoteOn));
    }

    [Theory]
    [InlineData(-3, false, 0, "Mib")]
    [InlineData(-3, false, 2, "Fa")]
    [InlineData(-3, false, -1, "Re")]
    [InlineData(0, false, -6, "Fa#")]
    [InlineData(-1, false, 0, "Fa")]
    [InlineData(0, true, 0, "La minore")]
    [InlineData(-3, true, 0, "Do minore")]
    [InlineData(2, false, 1, "Mib")]
    public void The_key_is_named_in_italian(int fifths, bool minor, int semitones, string expected)
    {
        Assert.Equal(expected, Canto.KeyName(fifths, minor, semitones));
    }

    [Fact]
    public void The_transposition_is_saved_with_the_canto()
    {
        var canto = new Canto { Transpose = -2 };
        Assert.Equal(-2, Canto.FromJson(canto.ToJson())!.Transpose);
        Assert.Equal(0, Canto.FromJson("{\"Version\":1}")!.Transpose);
    }
}
