using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>Playing a MIDI file on the organ: Ripieno's own recordings (with their stops) and any other file.</summary>
public class MidiSongTests
{
    private sealed class Target : IMidiSongTarget
    {
        public List<string> Log { get; } = new();
        public void Note(int track, int channel, int note, int velocity) => Log.Add($"{(velocity > 0 ? "on" : "off")} t{track} c{channel} {note}");
        public void Controller(int track, int channel, int controller, int value) => Log.Add($"cc c{channel} {controller}={value}");
        public void Stop(string name, bool on) => Log.Add($"stop {name} {(on ? "ON" : "OFF")}");
        public void ReleaseAll() => Log.Add("release");
    }

    /// <summary>A Ripieno recording at 60 BPM: a stop drawn at 0, C4 from 0 to 1 s on the Great, G2 from 0.5 to 2 s on the Pedal.</summary>
    private static MidiSong Recording() => MidiSong.Read(new MidiFileBuilder()
        .AddTempoTrack(60, 4, 4, "Prova", [new StopEvent("Principale 8'", true, 0)])
        .AddNoteTrack("Grand'Organo", 1, [new NoteEvent(1, "Grand'Organo", 60, 0, 1)], 2)
        .AddNoteTrack("Pedale", 2, [new NoteEvent(0, "Pedale", 43, 0.5, 2)], 2)
        .Build());

    [Fact]
    public void Ripieno_recordings_read_back_with_times_tracks_and_stops()
    {
        var song = Recording();

        Assert.Equal(["Prova", "Grand'Organo", "Pedale"], song.TrackNames);
        Assert.Equal(2.0, song.DurationSeconds, 3);
        var stop = Assert.Single(song.Events, e => e.Kind == MidiSongEventKind.StopChange);
        Assert.Equal("Principale 8'", stop.Text);
        var pedalOn = Assert.Single(song.Events, e => e.Kind == MidiSongEventKind.NoteOn && e.Data1 == 43);
        Assert.Equal(0.5, pedalOn.Seconds, 3);
        Assert.Equal(2, pedalOn.Channel);
        Assert.Equal(2, pedalOn.Track);
    }

    [Fact]
    public void Tempo_changes_and_running_status_are_followed()
    {
        // Format 0, 96 ticks a quarter: tempo 120, note on at tick 96 (0.5 s), tempo 60 at tick 192 (1 s),
        // note off by running status (velocity 0) at tick 288: one quarter at 60 BPM later = 2 s
        byte[] track =
        [
            0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20,
            0x60, 0x90, 60, 100,
            0x60, 0xFF, 0x51, 0x03, 0x0F, 0x42, 0x40,
            0x60, 60, 0,
            0x00, 0xFF, 0x2F, 0x00,
        ];
        byte[] file = [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8, 0, 0, 0, (byte)track.Length, .. track];

        var song = MidiSong.Read(file);

        Assert.Equal(0.5, song.Events.Single(e => e.Kind == MidiSongEventKind.NoteOn).Seconds, 3);
        Assert.Equal(2.0, song.Events.Single(e => e.Kind == MidiSongEventKind.NoteOff).Seconds, 3);
    }

    [Fact]
    public void Playing_sends_what_is_due_and_follows_the_speed()
    {
        var player = new MidiSongPlayer(Recording());
        var target = new Target();
        player.Play();

        player.Pump(10.0, target);              // the clock starts: what is at 0 s
        Assert.Equal(["stop Principale 8' ON", "on t1 c1 60"], target.Log);

        player.Speed = 0.5;
        player.Pump(10.9, target);              // 0.45 s of song: nothing new
        Assert.Equal(2, target.Log.Count);
        player.Pump(11.0, target);              // 0.5 s: the pedal
        Assert.Equal("on t2 c2 43", target.Log[^1]);

        player.Speed = 1;
        Assert.False(player.Pump(12.6, target)); // 2.1 s: everything played, the song is over
        Assert.Equal(["off t1 c1 60", "off t2 c2 43"], target.Log[^2..]);
        Assert.False(player.Playing);
    }

    [Fact]
    public void A_jump_releases_the_keys_and_restores_the_registration_of_that_point()
    {
        var player = new MidiSongPlayer(Recording());
        var target = new Target();

        player.Seek(1.5, target);
        Assert.Equal(["release", "stop Principale 8' ON"], target.Log);

        target.Log.Clear();
        player.Play();
        player.Pump(0, target);
        Assert.Empty(target.Log);               // the pedal note-on at 0.5 s is behind: nothing sounds until its off
        player.Pump(0.6, target);
        Assert.Equal(["off t2 c2 43"], target.Log);
    }
}

public class SongNotesTests
{
    [Fact]
    public void Notes_pair_into_bars_and_a_window_finds_what_still_sounds()
    {
        var song = MidiSong.Read(new MidiFileBuilder()
            .AddTempoTrack(60, 4, 4)
            .AddNoteTrack("Grand'Organo", 1, [new NoteEvent(1, "G", 60, 0, 4), new NoteEvent(1, "G", 64, 1, 1.5), new NoteEvent(1, "G", 67, 2, 2.5)], 4)
            .Build());
        var notes = new SongNotes(song);

        Assert.Equal(3, notes.Notes.Count);
        Assert.Equal((60, 67), (notes.LowestPitch, notes.HighestPitch));
        Assert.Equal(4.0, notes.Notes[0].End, 3);
        // At 3 s only the long C is sounding: the search starts early enough to find it
        int i = notes.FirstVisible(3);
        Assert.True(i <= 0);
        Assert.Contains(notes.Notes.Skip(i).TakeWhile(n => n.Start < 3.5), n => n.Pitch == 60 && n.End > 3);
    }
}
