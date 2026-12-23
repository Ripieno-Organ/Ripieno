using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

/// <summary>The intonation never depends on how well the stanzas were marked (5 Nov 2026).</summary>
public class IntonationMaterialTests
{
    /// <summary>Four phrases of four notes, the last of each held two beats: 20 beats of tune at 0.5 s a beat.</summary>
    private static Ripieno.Player.Engine.Midi.MidiSong Tune()
    {
        var notes = new List<WrittenNote>();
        double at = 0;
        int[] pitches = [67, 69, 71, 72, 72, 71, 69, 67, 67, 69, 71, 74, 72, 71, 69, 67];
        for (int i = 0; i < pitches.Length; i++)
        {
            double beats = i % 4 == 3 ? 2 : 1;
            notes.Add(new WrittenNote(pitches[i], at, beats * 0.5 - 0.03));
            notes.Add(new WrittenNote(pitches[i] - 19, at, beats * 0.5 - 0.03, Bass: true));
            at += beats * 0.5;
        }
        return Harmony.Song(notes);
    }

    [Fact]
    public void A_first_stanza_of_one_bar_takes_the_next_stanzas_in()
    {
        var song = Tune();
        var material = HymnPlayer.MaterialFor(song, [0.0, 1.0]);
        Assert.True(material.Phrases.Count >= 2);
        Assert.True(material.End - material.Start >= material.Beat * 8);
    }

    [Fact]
    public void A_long_enough_first_stanza_stays_as_it_is()
    {
        var song = Tune();
        var material = HymnPlayer.MaterialFor(song, [0.0, 5.0]);
        Assert.Equal(5.0, material.End, 3);
    }

    [Fact]
    public void A_draft_never_makes_a_one_bar_stanza()
    {
        var song = Tune();
        var bars = new BarMap(song);
        var starts = new List<long> { 0, bars.TickAt(2), bars.TickAt(4) };
        CantoEdit.MergeShortSections(starts, bars.TickAt(bars.Count + 1), bars);
        Assert.DoesNotContain(bars.TickAt(2), starts);
    }
}
