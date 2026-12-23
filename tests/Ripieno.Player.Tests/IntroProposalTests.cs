using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

/// <summary>
/// The introduction Ripieno proposes and writes before the hymn (17 Nov 2026): how the hymn begins and how it ends,
/// as real bars that can be taken out again.
/// </summary>
public sealed class IntroProposalTests
{
    // Four phrases of two bars, each ending on a half note: bars 1-2, 3-4, 5-6, 7-8
    private static byte[] Plain() => MelodyAccompanimentTests.Melody(0, 4, 4, 0,
        (60, 2), (62, 2), (64, 2), (65, 2), (67, 2), (64, 2), (62, 4),
        (64, 2), (65, 2), (67, 2), (69, 2), (67, 2), (65, 2), (64, 4),
        (67, 2), (69, 2), (71, 2), (72, 2), (71, 2), (69, 2), (67, 4),
        (65, 2), (64, 2), (62, 2), (64, 2), (62, 2), (59, 2), (60, 4));

    // The same with an upbeat: bar 1 the upbeat, every phrase ends on a dotted half followed by the next upbeat, bar 9 the last note
    private static byte[] WithUpbeat() => MelodyAccompanimentTests.Melody(0, 4, 4, 2,
        (67, 2), (60, 2), (62, 2), (64, 2), (65, 2), (62, 6),
        (67, 2), (64, 2), (65, 2), (67, 2), (69, 2), (64, 6),
        (67, 2), (67, 2), (69, 2), (71, 2), (72, 2), (67, 6),
        (67, 2), (65, 2), (64, 2), (62, 2), (59, 2), (60, 6));

    [Fact]
    public void The_proposal_is_the_first_phrase_and_the_close()
    {
        Assert.Equal([(1, 2), (7, 2)], MelodyAccompaniment.IntroBars(Plain(), 1, 8));
        // With an upbeat: the upbeat, the first phrase to its long note, then the last phrase from its first whole bar
        Assert.Equal([(1, 3), (8, 2)], MelodyAccompaniment.IntroBars(WithUpbeat(), 1, 9));
    }

    [Fact]
    public void A_short_stanza_gets_its_last_phrase_alone()
    {
        // Only the first two phrases are the stanza: both together would be all of it
        Assert.Equal([(3, 2)], MelodyAccompaniment.IntroBars(Plain(), 1, 4));
        Assert.Empty(MelodyAccompaniment.IntroBars(Plain(), 20, 30));
    }

    [Fact]
    public void Written_and_taken_out_again_the_hymn_is_as_before()
    {
        var music = MelodyAccompaniment.Add(Plain());
        var before = MusicXmlSong.Read(music);
        var runs = MelodyAccompaniment.IntroBars(music, 1, 8);

        var with = MusicXmlEdit.PrependBars(music, runs);
        var song = MusicXmlSong.Read(with);

        Assert.Equal(before.BarStarts.Count + 4, song.BarStarts.Count);
        // The introduction ends as the hymn ends: the same last melody note, four bars in
        long bar = song.BarStarts[1] - song.BarStarts[0];
        var intro = Pitches(song, 0, 0, 4 * bar);
        Assert.Equal(Pitches(before, 0, 0, 2 * bar).Concat(Pitches(before, 0, 6 * bar, 8 * bar)).Select(n => n.Pitch), intro.Select(n => n.Pitch));
        // Every staff came along, and the hymn follows untouched
        Assert.NotEmpty(Pitches(song, 2, 0, 4 * bar));
        Assert.Equal(Pitches(before, 0, 0, 8 * bar), Pitches(song, 0, 4 * bar, 12 * bar));

        var canto = new Canto();
        canto.Sections.Add(new CantoSection { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 8 });
        var section = CantoEdit.InsertIntro(canto, 4);
        Assert.Same(section, CantoEdit.WrittenIntro(canto));
        Assert.Equal((5, 12), (canto.Sections[1].FromBar, canto.Sections[1].ToBar));

        var without = MusicXmlSong.Read(MusicXmlEdit.RemoveFirstBars(with, 4));
        CantoEdit.RemoveIntro(canto, section);
        Assert.Equal(before.BarStarts, without.BarStarts);
        for (int track = 0; track < 3; track++) Assert.Equal(Pitches(before, track, 0, long.MaxValue), Pitches(without, track, 0, long.MaxValue));
        Assert.Equal(before.KeySignatures, without.KeySignatures);
        Assert.Equal(before.TimeSignatures, without.TimeSignatures);
        Assert.Null(CantoEdit.WrittenIntro(canto));
        Assert.Equal((1, 8, CantoAttack.Nessuno), (canto.Sections[0].FromBar, canto.Sections[0].ToBar, canto.Attack));
    }

    private static List<(long Tick, int Pitch)> Pitches(MidiSong song, int track, long from, long to) =>
        song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Track == track && e.Tick >= from && e.Tick < to)
            .Select(e => (e.Tick - from, e.Data1)).OrderBy(n => n).ToList();
}
