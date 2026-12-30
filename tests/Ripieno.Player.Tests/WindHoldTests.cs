using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>When the wind's pitch is held still because the PC does not keep up (27 Dec 2026).</summary>
public class WindHoldTests
{
    private const double Block = 512 / 44100.0;

    private static void Quiet(WindHold hold, double seconds)
    {
        for (double t = 0; t < seconds; t += Block) hold.Block(Block, false, 0);
    }

    [Fact]
    public void One_late_block_is_a_hiccup_and_holds_nothing()
    {
        var hold = new WindHold();
        Quiet(hold, 5);
        hold.Block(Block, true, 0);
        Quiet(hold, 60);
        hold.Block(Block, true, 1);
        Quiet(hold, 60);
        Assert.False(hold.Held);
    }

    [Fact]
    public void Three_blocks_late_for_their_load_in_half_a_minute_hold_it_for_good()
    {
        var hold = new WindHold();
        hold.Block(Block, true, 0);
        Quiet(hold, 10);
        hold.Block(Block, true, 0);
        Assert.False(hold.Held);
        Quiet(hold, 10);
        hold.Block(Block, true, 1);
        Assert.True(hold.Held);
        Quiet(hold, 600);   // calm again: it stays, a pitch that comes and goes would be heard
        Assert.True(hold.Held);
    }

    [Fact]
    public void Three_late_blocks_far_apart_do_not()
    {
        var hold = new WindHold();
        for (int k = 0; k < 6; k++)
        {
            hold.Block(Block, true, 0);
            Quiet(hold, WindHold.WithinSeconds);
        }
        Assert.False(hold.Held);
    }

    [Fact]
    public void A_quality_lowered_so_that_it_is_heard_holds_it_at_once()
    {
        var hold = new WindHold();
        hold.Block(Block, false, 1);
        Assert.False(hold.Held);
        hold.Block(Block, false, WindHold.HeardLevel);
        Assert.True(hold.Held);
    }

    [Fact]
    public void Another_organ_starts_with_its_wind_whole()
    {
        var hold = new WindHold();
        hold.Block(Block, false, 3);
        hold.Reset();
        Assert.False(hold.Held);
        hold.Block(Block, true, 0);
        hold.Block(Block, true, 0);
        Assert.False(hold.Held);   // the late blocks of the organ before are forgotten too
    }

    [Fact]
    public void Exact_quality_never_holds_it_however_slow_the_blocks()
    {
        // A file rendered as fast as the PC can, or a measure: blocks slower than they last are not a PC falling behind
        using var exact = new SoundEngine(44100) { TestLoad = 3 };
        using var automatic = new SoundEngine(44100) { Quality = QualityMode.Automatic, TestLoad = 3 };
        var block = new float[2 * 512];
        for (int b = 0; b < 40; b++)
        {
            exact.Render(block);
            automatic.Render(block);
        }
        Assert.False(exact.WindPitchHeld);
        Assert.True(automatic.WindPitchHeldByLoad);
    }

    [Fact]
    public void A_phone_holds_the_pitch_from_the_start_and_keeps_the_quality_of_automatic()
    {
        // 29 Dec 2026: held before any block is late, with no random detune (so a pipe at its pitch copies); it is not
        // «Massime prestazioni», and it is not the PC failing to keep up
        using var engine = new SoundEngine(44100) { Quality = QualityMode.Automatic, HoldWindPitch = true, TestLoad = 0.1 };
        Assert.True(engine.WindPitchHeld);
        Assert.False(engine.WindPitchHeldByLoad);
        Assert.Equal(0f, engine.RandomDetuneNow);
        var block = new float[2 * 512];
        for (int b = 0; b < 20; b++) engine.Render(block);
        Assert.Equal(0, engine.QualityLevel);
        Assert.Equal(QualityMode.Automatic, engine.Quality);
        engine.HoldWindPitch = false;
        Assert.False(engine.WindPitchHeld);
    }

    [Fact]
    public void Performance_mode_holds_the_pitch_whatever_the_load()
    {
        using var engine = new SoundEngine(44100) { Quality = QualityMode.Automatic };
        Assert.False(engine.WindPitchHeld);
        engine.Quality = QualityMode.Performance;
        Assert.True(engine.WindPitchHeld);
        Assert.False(engine.WindPitchHeldByLoad);
    }

    [Fact]
    public void Held_the_new_notes_get_no_random_detune_so_a_pipe_at_its_pitch_copies()
    {
        using var engine = new SoundEngine(44100) { Quality = QualityMode.Automatic };
        Assert.Equal(1f, engine.RandomDetuneNow);
        engine.Quality = QualityMode.Performance;
        Assert.Equal(0f, engine.RandomDetuneNow);
        Assert.Equal(1f, engine.RandomDetuneCents);   // the setting itself is untouched: back at once when let go
    }

    [Fact]
    public void Blocks_in_which_voices_were_taken_for_lack_of_time_count_as_late_ones()
    {
        var hold = new WindHold();
        hold.Block(Block, false, 1, tookVoices: true);
        Quiet(hold, 60);
        Assert.False(hold.Held);   // once is a chord too many, not a PC that does not keep up
        hold.Block(Block, false, 1, tookVoices: true);
        hold.Block(Block, true, 1);
        Assert.False(hold.Held);
        hold.Block(Block, false, 1, tookVoices: true);
        Assert.True(hold.Held);
    }
}
