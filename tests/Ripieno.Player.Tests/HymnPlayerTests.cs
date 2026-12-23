using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>The virtual organist's hymn: verses found in the file, repeated or played through, under the organist's hand.</summary>
public class HymnPlayerTests
{
    private sealed class Target : IMidiSongTarget
    {
        public List<string> Log { get; } = new();
        public int Downs => Log.Count(l => l.StartsWith("on", StringComparison.Ordinal));
        public void Note(int track, int channel, int note, int velocity) => Log.Add($"{(velocity > 0 ? "on" : "off")} {note}");
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() => Log.Add("release");
    }

    /// <summary>A tune of 8 quarter notes at 60 BPM (8 s), written out <paramref name="verses"/> times, with an optional bass.</summary>
    private static MidiSong Hymn(int verses, bool bass = false, bool markers = false)
    {
        int[] tune = [60, 62, 64, 65, 67, 65, 64, 60];   // ends on the tonic
        var notes = new List<NoteEvent>();
        var pedal = new List<NoteEvent>();
        for (int v = 0; v < verses; v++)
            for (int i = 0; i < tune.Length; i++)
            {
                double at = v * 8 + i;
                notes.Add(new NoteEvent(1, "Grand'Organo", tune[i], at, at + 0.9));
                if (bass && i % 2 == 0) pedal.Add(new NoteEvent(0, "Pedale", 36 + (i % 4), at, at + 1.9));
            }
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, verses * 8);
        if (bass) builder.AddNoteTrack("Pedale", 2, pedal, verses * 8);
        var song = MidiSong.Read(builder.Build());
        if (!markers) return song;
        var events = song.Events.ToList();
        for (int v = 0; v < verses; v++) events.Add(new MidiSongEvent(v * 8, MidiSongEventKind.Marker, 0, 0, 0, 0, $"Strofa {v + 1}"));
        return new MidiSong { Events = events.OrderBy(e => e.Seconds).ToList(), TrackNames = song.TrackNames };
    }

    [Fact]
    public void A_file_with_three_written_verses_has_three_starts()
    {
        var starts = VerseFinder.Find(Hymn(3, bass: true));
        Assert.Equal(3, starts.Count);
        Assert.Equal(0, starts[0], 2);
        Assert.Equal(8, starts[1], 2);
        Assert.Equal(16, starts[2], 2);
    }

    [Fact]
    public void A_file_with_one_verse_has_one_start()
    {
        Assert.Single(VerseFinder.Find(Hymn(1)));
    }

    [Fact]
    public void Markers_named_strofa_win_over_the_analysis()
    {
        // The written verses differ (a different last note), so only the markers can tell
        var song = Hymn(2, markers: true);
        var events = song.Events.Select(e => e.Kind == MidiSongEventKind.NoteOn && e.Seconds > 14 ? e with { Data1 = 72 } : e).ToList();
        var starts = VerseFinder.Find(new MidiSong { Events = events, TrackNames = song.TrackNames });
        Assert.Equal([0.0, 8.0], starts);
    }

    [Fact]
    public void A_one_verse_file_is_repeated_with_a_breath_for_every_verse_asked()
    {
        var hymn = new HymnPlayer(Hymn(1), verses: 2) { BreathSeconds = 1 };
        var target = new Target();
        hymn.Play();
        bool more = true;
        double clock = 100;
        var verseAt = new List<(double, int)>();
        while (more && clock < 140)
        {
            more = hymn.Pump(clock, target);
            if (verseAt.Count == 0 || verseAt[^1].Item2 != hymn.Verse) verseAt.Add((clock, hymn.Verse));
            clock += 0.01;
        }
        Assert.False(more);
        Assert.Equal(16, target.Downs);                      // 8 notes, twice
        Assert.Equal(2, verseAt[^1].Item2);
        Assert.InRange(verseAt[^1].Item1 - 100, 8.9, 9.3);   // the file ends at 8 s (+ the last note), then one breath
        Assert.InRange(clock - 100, 17.5, 19.0);   // 7.9 s + 1 s breath + 7.9 s, the last verse broadening towards its end
    }

    [Fact]
    public void Just_started_is_the_first_seconds_of_the_first_verse_only()
    {
        var hymn = new HymnPlayer(Hymn(1), verses: 2) { BreathSeconds = 0.5 };
        var target = new Target();
        Assert.False(hymn.JustStarted(3));   // not started
        hymn.Play();
        double t = 0;
        for (; t < 2; t += 0.01) hymn.Pump(t, target);
        Assert.True(hymn.JustStarted(3));
        for (; t < 4; t += 0.01) hymn.Pump(t, target);
        Assert.False(hymn.JustStarted(3));
        for (; t < 10; t += 0.01) hymn.Pump(t, target);
        Assert.Equal(2, hymn.Verse);
        Assert.False(hymn.JustStarted(3));   // the second verse is never «just started»
    }

    [Fact]
    public void A_new_start_goes_back_to_the_verses_planned()
    {
        // 19 Dec 2026: «Ancora una strofa» pressed in one round stayed for «Di nuovo» and «Da capo»
        var hymn = new HymnPlayer(Hymn(1), verses: 2) { BreathSeconds = 0.5 };
        var target = new Target();
        hymn.Play();
        hymn.Pump(0, target);
        hymn.OneMoreVerse();
        Assert.Equal(3, hymn.VersesWanted);
        hymn.StopNow(target);
        hymn.Play();
        Assert.Equal(2, hymn.VersesWanted);
        hymn.Pump(1, target);
        hymn.LastVerse();
        Assert.Equal(1, hymn.VersesWanted);
        hymn.StopNow(target);
        hymn.Play();
        Assert.Equal(2, hymn.VersesWanted);
        // the count set on the stand while it plays is the plan from then on
        hymn.SetVersesWanted(4);
        hymn.StopNow(target);
        hymn.Play();
        Assert.Equal(4, hymn.VersesWanted);
    }

    [Fact]
    public void One_more_verse_and_last_verse_change_the_plan_while_it_plays()
    {
        var hymn = new HymnPlayer(Hymn(1), verses: 1) { BreathSeconds = 0.5 };
        var target = new Target();
        hymn.Play();
        for (double clock = 0; clock < 4; clock += 0.01) hymn.Pump(clock, target);
        hymn.OneMoreVerse();
        hymn.OneMoreVerse();
        Assert.Equal(3, hymn.VersesWanted);
        double t = 4;
        for (; t < 10; t += 0.01) hymn.Pump(t, target);
        Assert.Equal(2, hymn.Verse);
        hymn.LastVerse();
        Assert.Equal(2, hymn.VersesWanted);
        bool more = true;
        for (; more && t < 40; t += 0.01) more = hymn.Pump(t, target);
        Assert.Equal(16, target.Downs);
        Assert.InRange(t, 17.0, 18.8);   // the last verse eases off, so it takes longer than the written 16 s
    }

    [Fact]
    public void Written_verses_are_played_in_turn_and_stop_now_lifts_the_keys()
    {
        var hymn = new HymnPlayer(Hymn(3), verses: 3) { BreathSeconds = 0 };
        var target = new Target();
        hymn.Play();
        double t = 0;
        for (; t < 9; t += 0.01) hymn.Pump(t, target);
        Assert.Equal(2, hymn.Verse);
        hymn.StopNow(target);
        Assert.True(hymn.Finished);
        Assert.Equal("release", target.Log[^1]);
        Assert.False(hymn.Pump(t + 1, target));
    }

    [Fact]
    public void A_repertoire_starts_from_the_moments_of_the_mass()
    {
        var r = Repertoire.New("Domenica");
        Assert.Equal("Ingresso", r.Items[0].Moment);
        Assert.Equal("Finale", r.Items[^1].Moment);
        Assert.All(r.Items, i => Assert.Equal("", i.Title));
    }

    [Fact]
    public void The_last_verse_does_not_cut_a_chord_that_crosses_the_verse_boundary()
    {
        // Two verses of 8 s; a held note (36) runs from 6.2 to 10.5, across the second verse's start at 8.
        int[] tune = [60, 62, 64, 65, 67, 65, 64, 60];   // ends on the tonic
        var melody = new List<NoteEvent>();
        for (int v = 0; v < 2; v++)
            for (int i = 0; i < tune.Length; i++) melody.Add(new NoteEvent(1, "Grand'Organo", tune[i], v * 8 + i, v * 8 + i + 0.9));
        var held = new List<NoteEvent> { new(0, "Pedale", 36, 6.2, 10.5) };
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, melody, 16);
        builder.AddNoteTrack("Pedale", 2, held, 16);
        var song = MidiSong.Read(builder.Build());

        var hymn = new HymnPlayer(song, verses: 1, verseStarts: [0.0, 8.0]) { BreathSeconds = 0.5 };
        var target = new Target();
        hymn.Play();
        bool more = true;
        double t = 0;
        for (; more && t < 40; t += 0.01) more = hymn.Pump(t, target);

        // The pedal note was let go by its own note-off (at 10.5), before the final ReleaseAll of the stop
        int off = target.Log.IndexOf("off 36");
        int release = target.Log.LastIndexOf("release");
        Assert.True(off >= 0 && off < release, "the held note must end by itself");
        Assert.InRange(t, 10.4, 13);   // ends with the phrase crossed into, off the tonic too: no cadence is added
    }
}
