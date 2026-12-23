using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>A band arrangement (tune, pad, bass, drums) becomes an organ score: tune kept, chords read, drums gone.</summary>
public class OrganReductionTests
{
    /// <summary>At 60 BPM: tune on track 1 with words, pad chords C F G C (one per 2 s) on track 2, bass on track 3, drums on channel 10.</summary>
    private static MidiSong Arrangement()
    {
        int[] tune = [60, 62, 64, 65, 67, 65, 64, 60];
        int[][] pads = [[60, 64, 67], [60, 65, 69], [59, 62, 67], [60, 64, 67]];
        int[] bass = [36, 41, 43, 36];
        var b = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Canto");
        b.AddNoteTrack("Melodia", 1, tune.Select((p, i) => new NoteEvent(0, "M", p, i, i + 0.9)), 8);
        var pad = new List<NoteEvent>();
        for (int c = 0; c < 4; c++) foreach (int p in pads[c]) pad.Add(new NoteEvent(0, "P", p, c * 2, c * 2 + 1.9));
        b.AddNoteTrack("Pad", 2, pad, 8);
        b.AddNoteTrack("Bass", 3, bass.Select((p, i) => new NoteEvent(0, "B", p, i * 2, i * 2 + 1.5)), 8);
        b.AddNoteTrack("Drums", 10, Enumerable.Range(0, 16).Select(i => new NoteEvent(0, "D", i % 2 == 0 ? 36 : 38, i * 0.5, i * 0.5 + 0.1)), 8);
        var song = MidiSong.Read(b.Build());
        string[] words = ["San-", "to,", "san-", "to,", "san-", "to", "il", "Si-gno-re"];
        var events = song.Events.ToList();
        for (int i = 0; i < 8; i++) events.Add(new MidiSongEvent(i, MidiSongEventKind.Lyric, 1, 1, 0, 1, words[i]));
        return new MidiSong { Events = events.OrderBy(e => e.Seconds).ToList(), TrackNames = song.TrackNames, Division = song.Division, Tempos = song.Tempos };
    }

    [Fact]
    public void A_band_file_is_recognised_and_a_choir_file_is_not()
    {
        Assert.True(OrganReduction.LooksLikeArrangement(Arrangement()));
        var choir = MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4)
            .AddNoteTrack("S", 1, [new NoteEvent(0, "S", 67, 0, 1)], 2).AddNoteTrack("B", 2, [new NoteEvent(0, "B", 48, 0, 1)], 2).Build());
        Assert.False(OrganReduction.LooksLikeArrangement(choir));
    }

    [Fact]
    public void The_tune_is_the_track_with_the_words()
    {
        var song = Arrangement();
        Assert.Equal(1 * 16 + 0, OrganReduction.TuneVoice(song, new SongNotes(song).Notes.ToList()));
    }

    [Fact]
    public void The_chords_of_the_beats_are_read_from_everything_that_sounds()
    {
        var song = Arrangement();
        var notes = new SongNotes(song).Notes.Where(n => n.Channel != 10).ToList();
        var chords = OrganReduction.Chords(notes, 1.0, song.DurationSeconds);
        Assert.Equal(4, chords.Count);
        Assert.Equal([0, 4, 7], chords[0].Classes);    // C
        Assert.Equal([5, 9, 0], chords[1].Classes);    // F
        Assert.Equal([7, 11, 2], chords[2].Classes);   // G
        Assert.Equal(2.0, chords[1].Start, 2);
    }

    [Fact]
    public void The_reduction_keeps_the_tune_and_the_words_drops_the_drums_and_puts_the_roots_on_the_pedal()
    {
        var reduced = OrganReduction.Reduce(Arrangement());
        var notes = new SongNotes(reduced).Notes;
        Assert.DoesNotContain(notes, n => n.Channel == 10);
        // The tune, note for note, on the hands
        foreach (var (p, i) in new[] { 60, 62, 64, 65, 67, 65, 64, 60 }.Select((p, i) => (p, i)))
            Assert.Contains(notes, n => n.Track == 1 && n.Pitch == p && Math.Abs(n.Start - i) < 0.02);
        // The roots C F G C on the feet, each two seconds
        var feet = notes.Where(n => n.Track == 2).OrderBy(n => n.Start).ToList();
        Assert.Equal([0, 5, 7, 0], feet.Select(n => n.Pitch % 12).ToArray());
        Assert.All(feet, n => Assert.InRange(n.Pitch, 36, 55));
        // The inner voices stay under the tune
        foreach (var v in notes.Where(n => n.Track == 1 && n.End - n.Start > 1.5))
        {
            var tuneAt = notes.Where(n => n.Track == 1 && n.End - n.Start < 1.5 && n.Start <= v.Start + 0.02 && n.End > v.Start + 0.02).Select(n => n.Pitch).Max();
            Assert.True(v.Pitch < tuneAt, $"voice {v.Pitch} above the tune {tuneAt} at {v.Start}");
        }
        var words = reduced.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).ToList();
        Assert.Equal(8, words.Count);
        Assert.All(words, w => Assert.Equal(1, w.Track));
        Assert.Equal(480 * 3, reduced.Events.First(e => e.Kind == MidiSongEventKind.NoteOn && Math.Abs(e.Seconds - 3) < 0.01).Tick);
    }
}
