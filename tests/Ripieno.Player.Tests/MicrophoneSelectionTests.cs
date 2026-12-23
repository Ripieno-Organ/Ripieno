using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

/// <summary>Choosing which microphones to load: what each costs before loading, and what is left out of the ODF.</summary>
public sealed class MicrophoneSelectionTests : IDisposable
{
    private const int Pipes = 4;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-mic-" + Guid.NewGuid().ToString("N"));

    public MicrophoneSelectionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Organ => Path.Combine(_dir, "test.organ");

    /// <summary>A rank whose files are in their own folder, each <paramref name="bytes"/> long.</summary>
    private GoRank Rank(string name, string folder, int bytes, float gain = 0)
    {
        Directory.CreateDirectory(Path.Combine(_dir, folder));
        var rank = new GoRank { Name = name, NumberOfLogicalPipes = Pipes, Gain = gain };
        for (int i = 0; i < Pipes; i++)
        {
            string file = $"{36 + i:000}.wav";
            File.WriteAllBytes(Path.Combine(_dir, folder, file), new byte[bytes]);
            rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = $@"{folder}\{file}" });
        }
        return rank;
    }

    private static GoOrgan Odf(params (string Stop, GoRank[] Ranks)[] stops)
    {
        var odf = new GoOrgan { HasPedals = false, ChurchName = "Test" };
        var manual = new GoManual { Name = "Great" };
        odf.Manuals.Add(manual);
        foreach (var (name, ranks) in stops)
        {
            var stop = new GoStop { Name = name, NumberOfAccessiblePipes = Pipes };
            foreach (var r in ranks)
            {
                odf.Ranks.Add(r);
                stop.RankRefs.Add(new GoStopRankRef { RankNumber = odf.Ranks.Count });
            }
            manual.Stops.Add(stop);
        }
        return odf;
    }

    private GoOrgan ThreeMicrophones() => Odf(
        ("Praestant 8", [Rank("DIR - Praestant 8", "p-dir", 1000, -4.8f), Rank("DIFF - Praestant 8", "p-diff", 2000, -4.8f), Rank("DIST - Praestant 8", "p-dist", 3000, -4.8f)]),
        ("Tremulant noise", [Rank("Noise", "noise", 500)]));

    [Fact]
    public void ThePlanTellsWhatEachMicrophoneCosts()
    {
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones());
        Assert.NotNull(plan);
        Assert.Equal(["DIR", "DIFF", "DIST"], plan.Labels);
        Assert.Equal(4000, plan.BytesByLabel["DIR"]);
        Assert.Equal(12000, plan.BytesByLabel["DIST"]);
        Assert.Equal(2000, plan.CommonBytes);
        Assert.Equal(1, plan.Groups);
    }

    [Fact]
    public void TheFirstTimeTheClosestIsRealAndTheOthersSimulated()
    {
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones())!;
        var choice = plan.Complete(null);
        Assert.Equal(MicMode.Real, choice["DIR"]);
        Assert.Equal(MicMode.Simulated, choice["DIFF"]);
        Assert.Equal(MicMode.Simulated, choice["DIST"]);
        Assert.Equal(2000 + 4000, plan.Estimate(choice));
    }

    [Fact]
    public void AnyCombinationCanBeChosen()
    {
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones())!;
        var choice = new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Real, ["DIST"] = MicMode.Off };
        Assert.Equal(2000 + 4000 + 8000, plan.Estimate(choice));
        // Simulated microphones are not loaded
        choice["DIST"] = MicMode.Simulated;
        Assert.Equal(2000 + 4000 + 8000, plan.Estimate(choice));
    }

    [Fact]
    public void AMicrophoneLeftOutIsNotLoadedAndTheOthersGetItsLevelBack()
    {
        var odf = ThreeMicrophones();
        MicrophoneSelection.Apply(odf, new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Off, ["DIST"] = MicMode.Off });
        Assert.All(odf.Ranks[1].Pipes, p => Assert.True(p.IsDummy));
        Assert.All(odf.Ranks[2].Pipes, p => Assert.True(p.IsDummy));
        Assert.All(odf.Ranks[0].Pipes, p => Assert.False(p.IsDummy));
        // Three microphones lowered by 4.8 dB each: one alone is back at 0
        Assert.Equal(0, odf.Ranks[0].Gain, 1);
        Assert.False(odf.Ranks[3].Pipes[0].IsDummy);
    }

    [Fact]
    public void AStopNeverGoesSilent()
    {
        var odf = ThreeMicrophones();
        MicrophoneSelection.Apply(odf, new Dictionary<string, MicMode> { ["DIR"] = MicMode.Off, ["DIFF"] = MicMode.Off, ["DIST"] = MicMode.Off });
        Assert.False(odf.Ranks[0].Pipes[0].IsDummy);
    }

    [Fact]
    public void AStopWithoutTheRealMicrophoneLoadsItsSimulatedOnesReal()
    {
        // Buckeburg: the pedal has no DIR, its two microphones are both «simulated» but nothing can feed them: both are
        // loaded real at their own level (19 Nov 2026: the first stayed alone at half, the pedal 3 dB low)
        var odf = Odf(
            ("Subbass 16", [Rank("DIFF - Subbass 16", "sb-diff", 100, -3.0103f), Rank("DIST - Subbass 16", "sb-dist", 100, -3.0103f)]),
            ("Praestant 8", [Rank("DIR - Praestant 8", "pr-dir", 100, -4.7712f), Rank("DIFF - Praestant 8", "pr-diff", 100, -4.7712f), Rank("DIST - Praestant 8", "pr-dist", 100, -4.7712f)]));
        MicrophoneSelection.Apply(odf, new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Simulated, ["DIST"] = MicMode.Simulated });

        Assert.False(odf.Ranks[0].Pipes[0].IsDummy);
        Assert.False(odf.Ranks[1].Pipes[0].IsDummy);
        Assert.Equal(-3.01, odf.Ranks[0].Gain, 1);
        Assert.Equal(-3.01, odf.Ranks[1].Gain, 1);
        // Where DIR feeds the simulated ones their share stays theirs
        Assert.Equal(-4.77, odf.Ranks[2].Gain, 1);
    }

    [Fact]
    public void AnOrganWithOneMicrophoneHasNoPlan()
    {
        Assert.Null(MicrophoneSelection.Plan(Organ, Odf(("Gedackt 8", [Rank("Gedackt 8", "ged", 100)]))));
    }

    [Fact]
    public void AMicrophoneSwitchedOffBeforeIsSimulatedNow()
    {
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones())!;
        var choice = plan.Complete(new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Off, ["DIST"] = MicMode.Off });
        Assert.Equal(MicMode.Simulated, choice["DIFF"]);
        Assert.Equal(MicMode.Simulated, choice["DIST"]);
    }

    [Fact]
    public void AMixtureWithTwoRanksPerMicrophoneIsNotTakenForMoreMicrophones()
    {
        // NEOCLASSIC's Sesquialtera: 2 2/3 and 1 3/5 in DIR, DIFF and DIST folders, every file named by its note
        var odf = Odf(
            ("Praestant 8", [Rank("DIR - Praestant 8", "pr-dir", 100), Rank("DIFF - Praestant 8", "pr-diff", 100), Rank("DIST - Praestant 8", "pr-dist", 100)]),
            ("Sesquialtera", [
                Rank("DIR - Sesquialter (2'2/3)", "sq1-dir", 100), Rank("DIFF - Sesquialter (2'2/3)", "sq1-diff", 100), Rank("DIST - Sesquialter (2'2/3)", "sq1-dist", 100),
                Rank("DIR - Sesquialter (1'3/5)", "sq2-dir", 100), Rank("DIFF - Sesquialter (1'3/5)", "sq2-diff", 100), Rank("DIST - Sesquialter (1'3/5)", "sq2-dist", 100)]));

        var plan = MicrophoneSelection.Plan(Organ, odf)!;

        Assert.Equal(["DIR", "DIFF", "DIST"], plan.Labels);
        Assert.Equal(3, plan.Groups);
    }

    [Fact]
    public void TheClosestMicrophoneComesFirstEvenWhenThePedalHasNone()
    {
        // The pedal recorded with DIFF and DIST only, listed first: DIR is still the closest
        var odf = Odf(
            ("Subbass 16", [Rank("DIFF - Subbass 16", "sb-diff", 100), Rank("DIST - Subbass 16", "sb-dist", 100)]),
            ("Praestant 8", [Rank("DIR - Praestant 8", "pr-dir", 100), Rank("DIFF - Praestant 8", "pr-diff", 100), Rank("DIST - Praestant 8", "pr-dist", 100)]));

        Assert.Equal(["DIR", "DIFF", "DIST"], MicrophoneSelection.Plan(Organ, odf)!.Labels);
    }

    [Fact]
    public void TheEstimateReadsTheFilesSoSixteenBitSavesAThirdOfA24BitSet()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "deep"));
        var rank = new GoRank { Name = "Gedackt 8", NumberOfLogicalPipes = Pipes };
        for (int i = 0; i < Pipes; i++)
        {
            File.WriteAllBytes(Path.Combine(_dir, "deep", $"{i}.wav"), TestWav.Sine(220, 0.5, bits: 24, channels: 2));
            rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = $@"deep\{i}.wav" });
        }
        var plan = MicrophoneSelection.Measure(Organ, Odf(("Gedackt 8", [rank])));
        var none = new Dictionary<string, MicMode>();
        long frames = 24000, full = frames * 2 * 3 * Pipes;

        Assert.Equal(full, plan.Estimate(none, new LoadCost(true, false, 1)), full / 100.0);
        Assert.Equal(full * 2 / 3, plan.Estimate(none, new LoadCost(false, false, 1)), full / 100.0);
        Assert.Equal(full / 3, plan.Estimate(none, new LoadCost(false, true, 1)), full / 100.0);
    }

    [Fact]
    public void TheLadderRaisesStereoThenTheTailsThenMicrophonesThen24Bit()
    {
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones())!;
        var steps = QualityLadder.Steps(plan, long.MaxValue / 4);

        Assert.Equal(["Minima", "Discreta", "Buona", "Ottima", "Eccellente", "Superiore", "Massima"], steps.Select(s => s.Name));
        Assert.True(steps[0].Mono);
        Assert.False(steps[1].Mono);
        Assert.Equal([128, 128, 256], steps.Take(3).Select(s => s.CompressKbps!.Value));
        Assert.All(steps.Skip(3), s => Assert.Null(s.CompressKbps));
        Assert.Equal([MicMode.Real, MicMode.Simulated, MicMode.Simulated], plan.Labels.Select(l => steps[3].Microphones[l]));
        Assert.Equal([MicMode.Real, MicMode.Real, MicMode.Simulated], plan.Labels.Select(l => steps[4].Microphones[l]));
        Assert.All(steps.SkipLast(1), s => Assert.False(s.FullResolution));
        Assert.True(steps[^1].FullResolution);
        Assert.DoesNotContain(steps, s => s.Microphones.Values.Contains(MicMode.Off));
        // Plenty of RAM: the top is recommended; the settings of a rung are recognised as that rung
        Assert.Equal(steps.Count - 1, QualityLadder.Recommended(steps, plan, long.MaxValue / 4));
        Assert.Equal(4, QualityLadder.Matching(steps, steps[4].Microphones, false, false, null));
        Assert.Equal(1, QualityLadder.Matching(steps, steps[1].Microphones, false, false, 128));
    }

    [Fact]
    public void EverythingLitByHandStillLightsARung()
    {
        // 14 Nov 2026 (Skinner): every microphone, 24 bit and «Compressione» lit by hand switched every square off
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones())!;
        var steps = QualityLadder.Steps(plan, long.MaxValue / 4);
        var all = plan.Labels.ToDictionary(l => l, _ => MicMode.Real);
        Assert.Equal(steps.Count - 1, QualityLadder.Matching(steps, all, true, false, 0));
        // Mono with untouched tails is no rung: the closest one by memory stays lit, never none
        int nearest = QualityLadder.Nearest(steps, plan, plan.Estimate(all, new LoadCost(false, true, 1)));
        Assert.Equal(-1, QualityLadder.Matching(steps, all, false, true, null));
        Assert.InRange(nearest, 0, steps.Count - 1);
        Assert.Contains("mono", QualityLadder.Describe(plan, all, false, true, null));
        // The main microphone is always real, even in a choice saved without it
        var none = plan.Labels.ToDictionary(l => l, _ => MicMode.Simulated);
        Assert.Equal(MicMode.Real, plan.Complete(none)[plan.Labels[0]]);
        // «Su richiesta» needs only the starts: far less than the whole
        Assert.True(plan.EstimateStart(all, steps[^1].Cost, 0.5) < steps[^1].Bytes(plan));
    }

    [Fact]
    public void ASetWithOneMicrophoneStillHasRungsToRaise()
    {
        var plan = MicrophoneSelection.Measure(Organ, Odf(("Gedackt 8", [Rank("Gedackt 8", "ged", 100)])));
        var steps = QualityLadder.Steps(plan, long.MaxValue / 4);

        Assert.True(steps.Count >= 4);
        Assert.Equal("Minima", steps[0].Name);
        Assert.Equal("Massima", steps[^1].Name);
    }

    [Fact]
    public void ARungThatDoesNotFitRawKeepsItsTailsCompressed()
    {
        var plan = MicrophoneSelection.Plan(Organ, ThreeMicrophones())!;
        var roomy = QualityLadder.Steps(plan, long.MaxValue / 4);
        var tight = QualityLadder.Steps(plan, roomy[5].Bytes(plan));

        Assert.Null(roomy[5].CompressKbps);
        Assert.Equal(0, tight[5].CompressKbps);
        Assert.Contains("senza perdita", tight[5].Detail);
    }
}
