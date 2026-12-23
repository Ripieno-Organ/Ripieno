using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class StandInOrganTests
{
    [Fact]
    public void The_stand_in_organ_sounds_a_note_and_keeps_its_blower_for_the_preview_only()
    {
        var organ = StandInOrgan.Sound;
        Assert.Same(organ, StandInOrgan.Sound);   // made once
        Assert.True(organ.OwnBlower);
        Assert.Equal(-1, StandInOrgan.PipeOf(StandInOrgan.FirstNote - 1));
        int pipe = StandInOrgan.PipeOf(81);   // the Toccata's first note

        var engine = new SoundEngine(48000) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        var block = new float[512 * 2];
        for (int i = 0; i < 20; i++) engine.Render(block);
        Assert.Equal(0f, engine.Peak);   // no organ, no blower chosen (OrganBlower): the stand-in plays it only in the preview

        engine.PipeOn(pipe);
        float peak = 0;
        for (int i = 0; i < 40; i++) { engine.Render(block); peak = Math.Max(peak, engine.Peak); }
        Assert.True(peak > 0.01f, $"picco {peak}");
    }

    [Fact]
    public void Every_pipe_loops_without_a_seam()
    {
        foreach (var pipe in StandInOrgan.Sound.Pipes.Take(StandInOrgan.LastNote - StandInOrgan.FirstNote + 1))
        {
            var sample = pipe!.Attacks[0].Sample;
            var loop = Assert.Single(sample.Loops);
            int typical = 0;
            for (int i = loop.Start + 1; i <= loop.End; i++) typical = Math.Max(typical, Math.Abs(sample.Data[i] - sample.Data[i - 1]));
            int joint = Math.Abs(sample.Data[loop.Start] - sample.Data[loop.End]);
            Assert.True(joint <= typical, $"nota {pipe.MidiKey}: giunzione {joint}, dentro {typical}");
        }
    }
}
