using Ripieno.Core.Models.Go;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// «Intonazione fine» (23 Nov 2026): the seven movements on the numbers of a pipe, how they are kept with the organ's
/// voicing, and the engine taking another table for a pipe while the organ plays.
/// </summary>
public sealed class FineVoicingTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ripieno-fine-" + Guid.NewGuid().ToString("N"));

    public FineVoicingTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static PipeCopy Pipe(int note = 60)
    {
        ChannelCopy Side(double level, double phase) => new()
        {
            Amp = [0.2 * level, 0.1 * level, 0.05 * level, 0.02 * level],
            Phase = [phase, 0.3 + phase, 0.6, 0.9],
            AmpSway = Enumerable.Range(0, 4).Select(_ => new[] { 0.02, 0.01 }).ToArray(),
            PhaseSway = Enumerable.Range(0, 4).Select(_ => new[] { 0.04, 0.02 }).ToArray(),
            AttackAmp = Enumerable.Range(0, 4).Select(k => Enumerable.Range(0, 100).Select(h => h < 10 ? h / 10.0 * 1.5 : h < 20 ? 1.5 - (h - 10) / 20.0 : 1.0).ToArray()).ToArray(),
            AttackPhase = Enumerable.Range(0, 4).Select(k => Enumerable.Range(0, 100).Select(h => Math.Exp(-h / 10.0)).ToArray()).ToArray(),
            ReleaseAmp = Enumerable.Range(0, 4).Select(k => Enumerable.Range(0, 50).Select(h => Math.Exp(-h / 10.0)).ToArray()).ToArray(),
        };
        return new PipeCopy
        {
            Note = note, F0 = 261.6, ReleaseWindow = 960, PitchSway = [0.01, 0.02],
            ReleasePitch = Enumerable.Range(0, 50).Select(h => -0.001 * h).ToArray(),
            Channels = [Side(1, 0), Side(0.5, 1)],
        };
    }

    private static double Power(PipeCopy m) => m.Channels.Sum(c => c.Amp.Sum(a => a * a));

    [Fact]
    public void All_at_zero_is_the_pipe_as_measured()
    {
        var pipe = Pipe();
        Assert.True(new FineVoicing().IsNone);
        Assert.Same(pipe, new FineVoicing().Apply(pipe));
    }

    [Fact]
    public void Timbre_and_body_move_the_colour_and_leave_the_loudness()
    {
        var pipe = Pipe();
        var bright = new FineVoicing { Timbre = 1 }.Apply(pipe);
        var full = new FineVoicing { Body = 1 }.Apply(pipe);
        double Ratio(PipeCopy m) => m.Channels[0].Amp[3] / m.Channels[0].Amp[0];
        Assert.True(Ratio(bright) > 1.9 * Ratio(pipe));    // the fourth harmonic two octaves up: 6 dB against the first
        Assert.True(Ratio(full) < 0.6 * Ratio(pipe));
        Assert.Equal(Power(pipe), Power(bright), 9);
        Assert.Equal(Power(pipe), Power(full), 9);
        // The given pipe is not touched
        Assert.Equal(0.2, pipe.Channels[0].Amp[0]);
    }

    [Fact]
    public void Wind_stills_or_doubles_what_moves()
    {
        var pipe = Pipe();
        var still = new FineVoicing { Wind = -1 }.Apply(pipe);
        var lively = new FineVoicing { Wind = 1 }.Apply(pipe);
        Assert.All(still.PitchSway, v => Assert.Equal(0, v));
        Assert.All(still.Channels[0].AmpSway, row => Assert.All(row, v => Assert.Equal(0, v)));
        Assert.Equal(0.08, lively.Channels[1].PhaseSway[0][0], 9);
        Assert.Equal(0.02, lively.PitchSway[0], 9);
    }

    [Fact]
    public void Speech_and_promptness_shape_the_attack()
    {
        var pipe = Pipe();
        var plain = new FineVoicing { Speech = -1 }.Apply(pipe).Channels[0];
        var strong = new FineVoicing { Speech = 1 }.Apply(pipe).Channels[0];
        Assert.Equal(1.0, plain.AttackAmp[0].Max(), 9);        // no overshoot left
        Assert.Equal(2.0, strong.AttackAmp[0].Max(), 9);       // 1.5 over the steady level becomes 2
        Assert.Equal(0.5, plain.AttackAmp[0][5] / 1.5, 1);     // the rise under the steady level is the pipe's own
        Assert.All(plain.AttackPhase[0], v => Assert.Equal(0, v));
        var quick = new FineVoicing { Promptness = 1 }.Apply(pipe).Channels[0];
        Assert.Equal(pipe.Channels[0].AttackAmp[0][10], quick.AttackAmp[0][5], 9);   // twice as fast
        Assert.Equal(100, quick.AttackAmp[0].Length);
    }

    [Fact]
    public void Tail_stretches_the_release_and_its_pitch_together()
    {
        var pipe = Pipe();
        var longer = new FineVoicing { Tail = 1 }.Apply(pipe);
        var shorter = new FineVoicing { Tail = -1 }.Apply(pipe);
        Assert.Equal(100, longer.Channels[0].ReleaseAmp[0].Length);
        Assert.Equal(100, longer.ReleasePitch.Length);
        Assert.Equal(25, shorter.Channels[1].ReleaseAmp[2].Length);
        Assert.Equal(pipe.Channels[0].ReleaseAmp[0][10], longer.Channels[0].ReleaseAmp[0][20], 9);
        Assert.Equal(pipe.Channels[0].ReleaseAmp[0][10], shorter.Channels[0].ReleaseAmp[0][5], 9);
    }

    [Fact]
    public void Width_at_its_least_is_one_sound_on_both_sides()
    {
        var pipe = Pipe();
        var narrow = new FineVoicing { Width = -1 }.Apply(pipe);
        for (int k = 0; k < 4; k++)
        {
            Assert.Equal(narrow.Channels[0].Amp[k], narrow.Channels[1].Amp[k], 9);
            Assert.Equal(narrow.Channels[0].Phase[k], narrow.Channels[1].Phase[k], 9);
        }
        var wide = new FineVoicing { Width = 1 }.Apply(pipe);
        Assert.True(Math.Abs(wide.Channels[0].Amp[0] - wide.Channels[1].Amp[0]) > Math.Abs(pipe.Channels[0].Amp[0] - pipe.Channels[1].Amp[0]));
        Assert.Equal(Power(pipe), Power(wide), 9);
    }

    [Fact]
    public void A_stop_is_voiced_on_top_of_the_whole_organ_and_kept_with_the_voicing()
    {
        var voicing = new PipeVoicing();
        Assert.True(voicing.IsEmpty);
        voicing.SetOrganFine(new FineVoicing { Timbre = 0.6 });
        voicing.SetRankFine(2, new FineVoicing { Timbre = 0.7, Tail = -0.5 });
        Assert.False(voicing.IsEmpty);
        Assert.Equal(1.0, voicing.FineOf(2).Timbre);      // summed, kept within the ends
        Assert.Equal(-0.5, voicing.FineOf(2).Tail);
        Assert.Equal(0.6, voicing.FineOf(0).Timbre);
        Assert.Equal(0.7, voicing.RankFine(2).Timbre);
        // Nothing for the pipes' loudness and tuning: the engine gets no arrays
        var ranks = new OrganRanks(new GoOrgan());
        Assert.Empty(voicing.ToArrays(ranks).Gain);

        var read = System.Text.Json.JsonSerializer.Deserialize<PipeVoicing>(System.Text.Json.JsonSerializer.Serialize(voicing))!;
        Assert.Equal(0.7, read.RankFine(2).Timbre);
        Assert.Equal(0.6, read.OrganFine!.Timbre);

        voicing.SetRankFine(2, new FineVoicing());
        Assert.Empty(voicing.Ranks);                       // back at zero: nothing kept for the rank
        voicing.SetOrganFine(new FineVoicing());
        Assert.True(voicing.IsEmpty);
    }

    [Fact]
    public void A_loaded_rank_gets_voiced_tables_and_the_engine_plays_them_from_the_next_note()
    {
        string stop = Path.Combine(_folder, "Principale 8");
        Directory.CreateDirectory(stop);
        CompactCopy.Write(Path.Combine(_folder, CompactCopy.FileName), new RankCopy { Rate = Rate, Pipes = [Pipe(60)] }, CompactOptions.Faithful);
        string organ = Path.Combine(_folder, "prova.organ");
        File.WriteAllText(organ, "[Organ]\nChurchName=Prova\n");
        var rank = new GoRank { Name = "Principale", FirstMidiNoteNumber = 60 };
        rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "Principale 8\\060.vivo" });
        rank.Pipes.Add(new GoPipe { PipeNumber = 2, SamplePath = "DUMMY" });
        var effective = new EffectiveRank(rank, 60, 0);
        Assert.True(LiveStops.IsLive(effective));

        var problems = new List<string>();
        var voicer = new LiveStops.Voicer();
        var own = Assert.Single(voicer.Tables(organ, effective, new FineVoicing(), problems));
        var longer = Assert.Single(voicer.Tables(organ, effective, new FineVoicing { Tail = 1 }, problems));
        Assert.Empty(problems);
        Assert.Equal(0, own.Pipe);
        Assert.True(longer.Table.ReleaseFrames > 1.8 * own.Table.ReleaseFrames - Rate / 10);

        using var engine = new SoundEngine(Rate) { RandomDetuneCents = 0, MixThreads = 1 };
        var sound = new OrganSound { Pipes = [new PipeSound { Attacks = [], MidiKey = 60, Live = own.Table }], WindchestCount = 1, WindchestTremulants = [[]] };
        engine.SetOrgan(sound);
        var block = new float[2 * 512];
        engine.Render(block);

        int Frames(SynthTable replacement)
        {
            engine.SetSynthTable(0, own.Table, replacement);
            engine.PipeOn(0);
            for (int i = 0; i < 40; i++) engine.Render(block);
            engine.PipeOff(0);
            int blocks = 0;
            do { engine.Render(block); blocks++; } while (engine.ActiveVoices > 0 && blocks < 2000);
            return blocks * 512;
        }
        int plain = Frames(own.Table), stretched = Frames(longer.Table);
        Assert.True(stretched > 1.5 * plain, $"{stretched} contro {plain}");

        // A table for another organ's pipe is dropped: the pipe goes on with its own
        engine.SetSynthTable(0, longer.Table, longer.Table);
        engine.Render(block);
        Assert.Equal(plain, Frames(own.Table), tolerance: 1024);
    }
}
