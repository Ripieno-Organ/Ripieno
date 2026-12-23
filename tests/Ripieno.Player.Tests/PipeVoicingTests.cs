using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>Hauptwerk's voicing (8 Nov 2026): the organist's loudness and tuning per rank and per pipe.</summary>
public sealed class PipeVoicingTests
{
    private const int Rate = 48000;

    private static GoOrgan TwoRanks()
    {
        var organ = new GoOrgan();
        for (int r = 0; r < 2; r++)
        {
            var rank = new GoRank { Name = "R" + r, FirstMidiNoteNumber = 36 };
            for (int p = 0; p < 5; p++) rank.Pipes.Add(new GoPipe { PipeNumber = p + 1, SamplePath = $"{r}{p}.wav" });
            organ.Ranks.Add(rank);
        }
        var manual = new GoManual { Name = "G", FirstAccessibleKeyMIDINoteNumber = 36 };
        // a mixture of both ranks; the second starts on the third key
        var stop = new GoStop { Name = "Mixtur", NumberOfAccessiblePipes = 5 };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 2, FirstPipeNumber = 1, PipeCount = 3, FirstAccessibleKeyNumber = 3 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        return organ;
    }

    [Fact]
    public void RankAndPipeAdjustmentsAddUp_AndNothingVoicedGivesNoArrays()
    {
        var ranks = new OrganRanks(TwoRanks());
        var voicing = new PipeVoicing();
        Assert.Empty(voicing.ToArrays(ranks).Gain);

        voicing.SetRank(1, -6f, 10f);
        voicing.SetPipe(1, 2, 6f, -4f);
        var (gain, cents) = voicing.ToArrays(ranks);

        Assert.Equal(10, gain.Length);
        Assert.Equal(1f, gain[0]);                                   // rank 0 untouched
        Assert.Equal(MathF.Pow(10, -6f / 20), gain[5], 4);            // rank 1 pipe 1: the rank's -6 dB
        Assert.Equal(1f, gain[6], 4);                                 // pipe 2: -6 + 6
        Assert.Equal(6f, cents[6], 4);
        Assert.Equal(10f, cents[9], 4);

        // back to zero: the pipe entry goes, then the rank's
        voicing.SetPipe(1, 2, 0, 0);
        voicing.ResetRank(1);
        Assert.True(voicing.IsEmpty);
    }

    [Fact]
    public void AKeyOfAStop_SoundsThePipesOfEachOfItsRanks()
    {
        var organ = TwoRanks();
        var ranks = new OrganRanks(organ);
        var stop = organ.Manuals[0].Stops[0];
        Assert.Equal([(0, 1)], PipeVoicing.PipesOfKey(ranks, stop, 1));
        Assert.Equal([(0, 4), (1, 2)], PipeVoicing.PipesOfKey(ranks, stop, 4));
        Assert.Equal([(0, 5), (1, 3)], PipeVoicing.PipesOfKey(ranks, stop, 5));
        Assert.Empty(PipeVoicing.PipesOfKey(ranks, stop, 6));                 // beyond the stop's pipes
    }

    [Fact]
    public void VoicingClampsToItsRange()
    {
        var v = new PipeVoicing();
        v.SetRank(0, -100, 500);
        Assert.Equal(PipeVoicing.MinDb, v.RankOf(0).GainDb);
        Assert.Equal(PipeVoicing.MaxCents, v.RankOf(0).Cents);
    }

    private static (SoundEngine Engine, float[] Buffer) Playing(double frequency)
    {
        var sample = WavLoader.Decode(TestWav.Sine(frequency, 0.5, Rate, loops: [(1000, 20999)]));
        var organ = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], Releases = [], MidiKey = 69 }],
            WindchestCount = 1,
            WindchestTremulants = [[]],
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0 };
        engine.SetOrgan(organ);
        var buffer = new float[1024];
        engine.Render(buffer);
        return (engine, buffer);
    }

    private static float PeakOver(SoundEngine engine, float[] buffer, int blocks)
    {
        float peak = 0;
        for (int b = 0; b < blocks; b++)
        {
            engine.Render(buffer);
            foreach (float s in buffer) peak = Math.Max(peak, Math.Abs(s));
        }
        return peak;
    }

    [Fact]
    public void Engine_LoudnessActsOnTheNoteAlreadySounding()
    {
        var (engine, buffer) = Playing(440);
        engine.PipeOn(0);
        float before = PeakOver(engine, buffer, 40);
        engine.SetVoicing([MathF.Pow(10, -12f / 20)], [0f]);
        PeakOver(engine, buffer, 40);                      // the level glides to the new one
        float after = PeakOver(engine, buffer, 20);
        Assert.InRange(20 * Math.Log10(after / before), -12.5, -11.5);
    }

    [Fact]
    public void Engine_TuningMovesTheNextNote()
    {
        static int Crossings(float[] all)
        {
            int n = 0;
            for (int i = 2; i < all.Length; i += 2) if (all[i - 2] < 0 && all[i] >= 0) n++;
            return n;
        }
        var (engine, buffer) = Playing(440);
        engine.SetVoicing([1f], [100f]);                   // a semitone up: 466.2 Hz
        engine.PipeOn(0);
        PeakOver(engine, buffer, 10);
        var second = new List<float>();
        for (int b = 0; b < Rate * 2 / 512; b++) { engine.Render(buffer); second.AddRange(buffer); }
        double hz = Crossings(second.ToArray()) / (second.Count / 2.0 / Rate);
        Assert.InRange(hz, 463, 469);
    }
}
