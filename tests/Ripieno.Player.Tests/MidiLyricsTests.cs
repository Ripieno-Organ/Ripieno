using System.Text;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

/// <summary>The words of a hymn: lyric events (or karaoke text events) read from the file and placed under the notes.</summary>
public class MidiLyricsTests
{
    private const int Division = 480;

    /// <summary>A format-1 file with one track: each item is (tick, raw event bytes after the delta time).</summary>
    internal static byte[] File(params (long Tick, byte[] Event)[] events)
    {
        var body = new List<byte>();
        long at = 0;
        foreach (var (tick, e) in events.OrderBy(e => e.Tick))
        {
            body.AddRange(MidiFileBuilder.VarLen(tick - at));
            body.AddRange(e);
            at = tick;
        }
        body.AddRange([0x00, 0xFF, 0x2F, 0x00]);
        var file = new List<byte>();
        file.AddRange("MThd"u8.ToArray());
        file.AddRange([0, 0, 0, 6, 0, 1, 0, 1, Division >> 8, Division & 0xFF]);
        file.AddRange("MTrk"u8.ToArray());
        file.AddRange([(byte)(body.Count >> 24), (byte)(body.Count >> 16), (byte)(body.Count >> 8), (byte)body.Count]);
        file.AddRange(body);
        return file.ToArray();
    }

    internal static byte[] Meta(int type, string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        return [0xFF, (byte)type, .. MidiFileBuilder.VarLen(data.Length), .. data];
    }

    internal static (long, byte[])[] Note(long tick, int pitch, long length) =>
        [(tick, [0x90, (byte)pitch, 80]), (tick + length, [0x80, (byte)pitch, 0])];

    private static ScoreModel Score(byte[] file) => MidiScore.Build(MidiSong.Read(file), (_, _) => 0, ["Grand'Organo"], null);

    [Fact]
    public void Lyric_events_become_syllables_and_text_events_are_then_ignored()
    {
        var song = MidiSong.Read(File([.. Note(0, 60, 480), .. Note(480, 62, 480), (0, Meta(0x05, "Al-")), (480, Meta(0x05, "le")), (480, Meta(0x01, "© 2026"))]));
        Assert.Equal(new[] { "Al-", "le" }, song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Text));
    }

    [Fact]
    public void Karaoke_text_events_are_the_lyrics_when_there_are_no_lyric_events()
    {
        var song = MidiSong.Read(File([.. Note(0, 60, 480), .. Note(480, 62, 480), .. Note(960, 64, 480),
            (1, Meta(0x01, "@TTitolo")), (0, Meta(0x01, "Stop: Principale 8' ON")), (2, Meta(0x01, "/Glo")), (480, Meta(0x01, "ria")), (960, Meta(0x01, " a"))]));
        Assert.Equal(new[] { "Glo", "ria", " a" }, song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).Select(e => e.Text));
        Assert.Contains(song.Events, e => e.Kind == MidiSongEventKind.StopChange);
    }

    [Fact]
    public void Syllables_sit_under_their_notes_with_a_dash_inside_a_word()
    {
        var score = Score(File([.. Note(0, 60, 480), .. Note(480, 62, 480), .. Note(960, 64, 960),
            (0, Meta(0x05, "San-")), (480, Meta(0x05, "to")), (960, Meta(0x05, "Dio"))]));
        Assert.Equal(new[] { (0, "San", true), (score.Units, "to", false), (2 * score.Units, "Dio", false) },
            score.Lyrics.Select(l => (l.Units, l.Text, l.Hyphen)));
    }

    [Fact]
    public void In_karaoke_files_a_syllable_without_a_leading_space_goes_on_with_the_word()
    {
        var score = Score(File([.. Note(0, 60, 480), .. Note(480, 62, 480), .. Note(960, 64, 480),
            (2, Meta(0x01, "Glo")), (480, Meta(0x01, "ria")), (960, Meta(0x01, " a"))]));
        Assert.Equal(new[] { ("Glo", true), ("ria", false), ("a", false) }, score.Lyrics.Select(l => (l.Text, l.Hyphen)));
    }

    [Fact]
    public void Verses_at_the_same_note_stack_one_line_each()
    {
        // Numbered verses (as a MusicXML hymn gives them) and unnumbered ones in the order they come
        var score = Score(File([.. Note(0, 60, 480), (0, Meta(0x05, "Lo-")), (0, Meta(0x05, "Can-")), (0, Meta(0x05, "Te"))]));
        Assert.Equal(new[] { 0, 1, 2 }, score.Lyrics.Select(l => l.Verse));
    }
}
