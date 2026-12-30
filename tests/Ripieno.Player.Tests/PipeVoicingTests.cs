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

    /// <summary>Pedal and two manuals with a rank each (0, 1, 2); the pedal also borrows the first manual's, and a noise has its own (3).</summary>
    private static GoOrgan ThreeDivisions()
    {
        var organ = new GoOrgan { HasPedals = true };
        foreach (string name in new[] { "Pedal", "Great", "Swell" })
        {
            var rank = new GoRank { Name = name, FirstMidiNoteNumber = 36 };
            for (int p = 0; p < 4; p++) rank.Pipes.Add(new GoPipe { PipeNumber = p + 1, SamplePath = $"{name}{p}.wav" });
            organ.Ranks.Add(rank);
            var manual = new GoManual { Name = name, NumberOfLogicalKeys = 4, NumberOfAccessibleKeys = 4, FirstAccessibleKeyMIDINoteNumber = 36 };
            var stop = new GoStop { Name = name + " 8", NumberOfAccessiblePipes = 4 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count });
            manual.Stops.Add(stop);
            organ.Manuals.Add(manual);
        }
        var borrowed = new GoStop { Name = "Great 8 (Ped.)", NumberOfAccessiblePipes = 4 };
        borrowed.RankRefs.Add(new GoStopRankRef { RankNumber = 2 });
        organ.Manuals[0].Stops.Add(borrowed);
        var noise = new GoRank { Name = "Blower", FirstMidiNoteNumber = 36 };
        noise.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "blower.wav" });
        organ.Ranks.Add(noise);
        var blower = new GoStop { Name = "Blower", NumberOfAccessiblePipes = 1, NoiseKind = GoNoiseKind.Blower };
        blower.RankRefs.Add(new GoStopRankRef { RankNumber = 4 });
        organ.Manuals[1].Stops.Add(blower);
        return organ;
    }

    [Fact]
    public void A_rank_belongs_to_the_division_it_stands_on_and_a_noise_to_none()
    {
        // 29 Dec 2026, the «Volumi» of the couplers' bar: the pedal borrowing the Great's rank does not make it the pedal's
        var ranks = new OrganRanks(ThreeDivisions());
        Assert.Equal([0, 1, 2, -1], ranks.DivisionOfRank);
    }

    [Fact]
    public void A_divisions_volume_moves_all_its_pipes_and_only_them_under_their_own_voicing()
    {
        var ranks = new OrganRanks(ThreeDivisions());
        var voicing = new PipeVoicing();
        voicing.SetDivision(1, -6f);
        Assert.False(voicing.IsEmpty);
        var (gain, cents) = voicing.ToArrays(ranks);
        Assert.Equal(13, gain.Length);
        Assert.All(gain[..4], g => Assert.Equal(1f, g));
        Assert.All(gain[4..8], g => Assert.Equal(MathF.Pow(10f, -6f / 20f), g, 5));
        Assert.All(gain[8..], g => Assert.Equal(1f, g));
        Assert.All(cents, c => Assert.Equal(0f, c));

        // A rank and a pipe voiced by themselves add to it
        voicing.SetRank(1, 2f, 0f);
        voicing.SetPipe(1, 3, 1f, 5f);
        (gain, cents) = voicing.ToArrays(ranks);
        Assert.Equal(MathF.Pow(10f, -4f / 20f), gain[4], 5);
        Assert.Equal(MathF.Pow(10f, -3f / 20f), gain[6], 5);
        Assert.Equal(5f, cents[6]);

        // Half-dB steps inside the slider's range; back at 0 it is gone, and what is saved comes back
        voicing.SetDivision(2, 3.2f);
        voicing.SetDivision(0, -40f);
        Assert.Equal(3f, voicing.DivisionDb(2));
        Assert.Equal(PipeVoicing.DivisionMinDb, voicing.DivisionDb(0));
        var again = System.Text.Json.JsonSerializer.Deserialize<PipeVoicing>(System.Text.Json.JsonSerializer.Serialize(voicing))!;
        Assert.Equal(-6f, again.DivisionDb(1));
        voicing.SetDivision(0, 0f); voicing.SetDivision(1, 0f); voicing.SetDivision(2, 0f);
        voicing.ResetRank(1);
        Assert.True(voicing.IsEmpty);
        Assert.Empty(voicing.ToArrays(ranks).Gain);
        // A voicing file written before the divisions has none
        Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<PipeVoicing>("{\"Ranks\":{}}")!.Divisions);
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
