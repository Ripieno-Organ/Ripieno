using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>Where a verse ends and the next begins: with an intro and a coda around the written verses, and without a slip of the next verse.</summary>
public class VerseBoundaryTests
{
    private sealed class Target : IMidiSongTarget
    {
        public double Now;
        public List<(double At, int Note, bool On)> Log { get; } = new();
        public void Note(int track, int channel, int note, int velocity) => Log.Add((Now, note, velocity > 0));
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    /// <summary>Intro of 4 notes, then 3 verses of 20 notes (one per second), then a 3-note coda.</summary>
    private static MidiSong WithIntroAndCoda()
    {
        int[] verse = [60, 62, 64, 65, 67, 65, 64, 62, 60, 64, 67, 72, 71, 69, 67, 65, 64, 62, 60, 55];
        var notes = new List<NoteEvent>();
        double t = 0;
        foreach (int p in new[] { 72, 71, 69, 67 }) { notes.Add(new NoteEvent(0, "V", p, t, t + 0.9)); t += 1; }
        for (int v = 0; v < 3; v++)
            foreach (int p in verse) { notes.Add(new NoteEvent(0, "V", p, t, t + 0.9)); t += 1; }
        foreach (int p in new[] { 55, 59, 60 }) { notes.Add(new NoteEvent(0, "V", p, t, t + 0.9)); t += 1; }
        return MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno").AddNoteTrack("", 1, notes, 10).Build());
    }

    [Fact]
    public void Verses_are_found_even_with_an_intro_and_a_coda()
    {
        var starts = VerseFinder.Find(WithIntroAndCoda());
        Assert.Equal(3, starts.Count);
        Assert.Equal(0, starts[0]);
        Assert.Equal(4 + 20, starts[1], 0.1);
        Assert.Equal(4 + 40, starts[2], 0.1);
    }

    [Fact]
    public void The_next_verse_never_slips_out_before_its_turn()
    {
        var hymn = new HymnPlayer(WithIntroAndCoda(), verses: 2) { BreathSeconds = 2 };
        var target = new Target();
        hymn.Play();
        bool more = true;
        for (double t = 0; more && t < 80; t += 0.003)
        {
            target.Now = t;
            more = hymn.Pump(t, target);
        }
        Assert.False(more);
        // Verse one ends at 24 s (the file leaves a 0.1 s silence), the breath lasts 2 s: no key goes down between 24.0 and 25.9
        Assert.DoesNotContain(target.Log, x => x.On && x.At > 24.0 && x.At < 25.9);
        Assert.Contains(target.Log, x => x.On && x.At >= 25.9 && x.At < 27);       // the second verse then begins
    }
}
