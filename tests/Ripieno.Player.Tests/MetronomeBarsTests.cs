using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

public class MetronomeBarsTests
{
    [Fact]
    public void Bar_one_starts_on_the_first_downbeat_and_the_silence_before_goes()
    {
        // 4/4 at 120: a bar is 2 s; the first click 1.3 s into the recording, the first note right on it
        var bars = new MetronomeBars(120, 4, 4, 1.3);
        Assert.Equal(-1.3, bars.Shift(1.3), 9);
    }

    [Fact]
    public void A_pickup_before_the_first_click_falls_in_the_bar_before()
    {
        var bars = new MetronomeBars(120, 4, 4, 3.0);
        // First note half a second before the first downbeat: bar one starts a whole bar earlier, at 1.0 s
        Assert.Equal(-1.0, bars.Shift(2.5), 9);
    }

    [Fact]
    public void A_metronome_started_before_recording_counts_back_whole_bars()
    {
        // Its first downbeat heard at 0.4 s, the first note at 0.1 s: bar one started at -1.6 s
        var bars = new MetronomeBars(120, 4, 4, 0.4);
        Assert.Equal(1.6, bars.Shift(0.1), 9);
    }

    [Fact]
    public void Compound_time_counts_its_beats_in_eighths()
    {
        var bars = new MetronomeBars(120, 6, 8, 0);
        Assert.Equal(60, bars.QuarterBpm);
        Assert.Equal(3.0, bars.BarSeconds, 9);
    }

    [Fact]
    public void Notes_played_to_the_click_come_out_on_the_beat_in_the_score()
    {
        // 3/4 at 90, first click at 2.0 s; the organist plays a little late on beats 2 and 3, then a whole bar
        var bars = new MetronomeBars(90, 3, 4, 2.0);
        double beat = 60.0 / 90;
        var played = new[]
        {
            new NoteEvent(0, "GO", 67, 2.0 + 1 * beat + 0.03, 2.0 + 2 * beat),
            new NoteEvent(0, "GO", 69, 2.0 + 2 * beat + 0.02, 2.0 + 3 * beat),
            new NoteEvent(0, "GO", 71, 2.0 + 3 * beat + 0.01, 2.0 + 6 * beat - 0.05),
        };
        var moved = MetronomeBars.Moved(played, bars.Shift(played[0].OnSeconds));
        var score = ScoreBuilder.Build(moved, ["GO"], new ScoreOptions(Bpm: bars.QuarterBpm, BeatsPerBar: 3, BeatUnit: 4, KeepOrigin: true));
        var notes = score.Parts[0].Staves[0].Voices.SelectMany(v => v.Bars).SelectMany(b => b).Where(e => !e.IsRest).ToList();
        Assert.Equal(new[] { score.Units, 2 * score.Units, 3 * score.Units }, notes.Select(n => n.Start));
        // The last note fills bar two: a dotted half, released a hair early
        Assert.Equal(("half", 1), (notes[^1].Type, notes[^1].Dots));
        Assert.Equal(2, score.Bars);
    }

    [Fact]
    public void Open_notes_stay_open_and_early_stops_count_from_bar_one()
    {
        var notes = MetronomeBars.Moved([new NoteEvent(0, "GO", 60, 1.5, -1)], -1.0);
        Assert.True(notes[0].IsOpen);
        Assert.Equal(0.5, notes[0].OnSeconds, 9);
        var stops = MetronomeBars.Moved([new StopEvent("Principale 8'", true, 0.2)], -1.0);
        Assert.Equal(0, stops[0].Seconds);
    }
}
