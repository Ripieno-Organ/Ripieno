using System.Globalization;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// The wind a Hauptwerk organ brings with it (29 Dec 2026): its compartments and the air of its pipes give the shape of
/// the engine's reservoirs; the depth and its ceiling stay ours.
/// </summary>
public class WindNetworkTests
{
    private const int Rate = 48000;

    /// <summary>Giubiasco's wind as read in its definition: blower, bellows of 14 m3, three chests of 1 m3; every pipe on chest 7.</summary>
    private static WindNetwork Giubiasco(bool valve = true) => new()
    {
        Compartments =
        [
            new(1, null), new(2, null, 4), new(3, 0.003), new(4, 14), new(5, 1), new(6, 1), new(7, 1),
        ],
        Linkages =
        [
            new(2, 3, 0.5), new(3, 4, 0.3, Open: valve), new(3, 4, 0.035), new(4, 5, 0.25), new(4, 6, 0.30), new(4, 7, 0.15), new(4, 1, 0.005),
        ],
    };

    [Fact]
    public void An_organs_compartments_give_the_reservoir_its_capacity_and_its_times()
    {
        // 300 pipes on the chest, 4 on the blower's inlet (without end: they follow nothing), one on nothing
        var pipes = Enumerable.Range(0, 300).Select(i => new WindNetwork.Pipe(7, 0.00005 + 0.000004 * i, 4)).ToList();
        pipes.AddRange(Enumerable.Repeat(new WindNetwork.Pipe(2, 0.0005, 4), 4));
        pipes.Add(new WindNetwork.Pipe(0, 0.0005, 4));
        var wind = Giubiasco().Shapes(pipes)!;
        var shape = Assert.Single(wind.Shapes);
        // Tried apart (docs/prove/vento-rete-giubiasco.rs): the chest at 94.3 % of its pressure with about 0.064 kg/s drawn
        Assert.InRange(shape.Capacity, 0.045f, 0.07f);
        Assert.InRange(shape.SagSeconds, 0.005f, 0.06f);
        Assert.InRange(shape.RecoverSeconds, 0.005f, 0.2f);
        Assert.Equal(0, shape.Spring);
        Assert.All(wind.CompartmentOfPipe.Take(300), c => Assert.Equal(0, c));
        Assert.All(wind.CompartmentOfPipe.Skip(300), c => Assert.Equal(-1, c));
        // The air of a pipe as the organ says it (it rests a hair under the 4 inches of the figure)
        Assert.Equal(0.00005, wind.NeedOfPipe[0], 6);
        Assert.Equal(0.00005 + 0.000004 * 299, wind.NeedOfPipe[299], 5);
    }

    [Fact]
    public void A_bellows_with_a_weight_holds_its_pressure_until_the_air_coming_in_is_not_enough()
    {
        // The usual shape of the Hauptwerk organs: blower at 8 inches, chamber, bellows of 5.25 inches, chest; a second
        // chest straight on the chamber; a static supply without end
        var network = new WindNetwork
        {
            Compartments = [new(1, null), new(2, null, 8), new(3, 2), new(4, null, 5), new(5, 0.5, 5.25, Weighted: true), new(6, 0.8), new(7, 1)],
            Linkages = [new(2, 3, 1.5), new(3, 1, 0.0002), new(3, 5, 0.8, 0.5), new(5, 6, 0.8), new(6, 1, 0.004), new(3, 7, 0.2)],
            FlatCents = 4, FlatAtFlowShare = 0.95,
        };
        var wind = network.Shapes([new(6, 0.0008, 5), new(7, 0.0004, 5), new(4, 0.0003, 5), new(6, 0.0004, 0, PitchShare: 0, LevelShare: 0.25)])!;
        Assert.Equal([0, 1, -1, 0], wind.CompartmentOfPipe);
        Assert.Equal(2, wind.Shapes.Length);
        // The chest behind the bellows rests at the bellows' pressure (a hair under: its leak), not at the blower's 8
        Assert.InRange(wind.NeedOfPipe[0], 0.0008f, 0.0008f * MathF.Sqrt(5.25f / 5f));
        // A pipe whose figure has no reference pressure takes it as it is
        Assert.Equal(0.0004f, wind.NeedOfPipe[3]);
        Assert.Equal((0f, 0.25f), (wind.PitchShareOfPipe[3], wind.LevelShareOfPipe[3]));
        // What a bellows feeds bounces, the plain chest does not; both have a capacity far above one pipe
        Assert.Equal((1, 0), (wind.Shapes[0].Spring, wind.Shapes[1].Spring));
        Assert.All(wind.Shapes, s => Assert.InRange(s.Capacity, 0.01f, 2f));
        Assert.Contains("serbatoio 1: capacità 0.", wind.Describe());
        Assert.Contains("a molla", wind.Describe());
        Assert.EndsWith("canne che non seguono il vento: 1", wind.Describe());
        // No pipe with wind of its own: nothing to bring
        Assert.Null(network.Shapes([default, default]));
    }

    /// <summary>Forty chests in a row, as in the sets with a net of fifty compartments: at rest the draw passes through every
    /// linkage and each takes its own part of the pressure, so the capacity is known without the network.</summary>
    [Fact]
    public void A_long_chain_of_chests_comes_to_its_true_rest()
    {
        const int Chests = 40;
        const double Flow = 0.8, At = 0.03, Pressure = 4;
        var chain = new WindNetwork
        {
            Compartments = [new(1, null), new(2, null, Pressure), .. Enumerable.Range(3, Chests).Select(i => new WindNetwork.Compartment(i, 0.08))],
            Linkages = Enumerable.Range(2, Chests).Select(i => new WindNetwork.Linkage(i, i + 1, Flow, At)).ToList(),
        };
        var shape = Assert.Single(chain.Shapes([new WindNetwork.Pipe(2 + Chests, 0.0003, 4)])!.Shapes);
        double share = Math.Pow(1 - 3 * (1 - 0.968) / 3.3, 2);
        double draw = Flow * Math.Sqrt((1 - share) * Pressure / Chests / At) / Math.Sqrt(share);   // a pipe takes less as its pressure falls
        Assert.InRange(shape.Capacity, draw / 1.1 * 0.98, draw / 1.1 * 1.02);
    }

    [Fact]
    public void Data_that_make_no_sense_leave_the_classic_wind()
    {
        var chest = new[] { new WindNetwork.Pipe(7, 0.0003, 4) };
        // No compartment that sags feeds a pipe
        Assert.Null(Giubiasco().Shapes([new WindNetwork.Pipe(2, 0.0003, 4), new WindNetwork.Pipe(99, 0.0003, 4)]));
        // Nothing gives the wind: the organ at rest has no pressure
        Assert.Null(new WindNetwork { Compartments = [new(1, null), new(7, 1)], Linkages = [new(7, 1, 0.01)] }.Shapes(chest));
        // Figures that are not numbers, a volume of nothing, no compartments at all
        Assert.Null(new WindNetwork { Compartments = [new(2, null, 4), new(7, 0)], Linkages = [new(2, 7, 0.1)] }.Shapes(chest));
        Assert.Null(new WindNetwork { Compartments = [new(2, null, 4), new(7, 1)], Linkages = [new(2, 7, double.NaN)] }.Shapes(chest));
        Assert.Null(new WindNetwork().Shapes(chest));
        Assert.Null(new WindNetwork { Compartments = Giubiasco().Compartments, Linkages = Giubiasco().Linkages, FlatCents = 0 }.Shapes(chest));
        // A weighted bellows on the way makes the reservoir one that bounces
        var weighted = new WindNetwork { Compartments = [new(2, null, 4), new(4, 5, 3, Weighted: true), new(7, 1)], Linkages = [new(2, 4, 0.3), new(4, 7, 0.15)] };
        Assert.Equal(1, weighted.Shapes(chest)!.Shapes[0].Spring);
    }

    [Fact]
    public void The_wind_travels_in_the_organ_file_and_reaches_the_engine_also_from_the_cache()
    {
        string folder = Directory.CreateTempSubdirectory("ripieno-vento-file").FullName;
        try
        {
            var organ = new GoOrgan { ChurchName = "V", HasPedals = false };
            organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
            organ.Wind = new GoWind { FlatCents = 4, FlatAtFlowShare = 0.95 };
            organ.Wind.Compartments.AddRange([new(1, null, 0, false), new(2, null, 8, false), new(5, 0.5, 5.25, true), new(6, 0.8, 0, false)]);
            organ.Wind.Linkages.AddRange([new(2, 5, 0.8, 0.5, true), new(5, 6, 0.8, 1, true), new(6, 1, 0.004, 1, true), new(2, 6, 9, 1, false)]);
            File.WriteAllBytes(Path.Combine(folder, "a.wav"), TestWav.Sine(220, 0.3, Rate));
            var manual = new GoManual { Name = "G" };
            var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 3 };
            rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "a.wav", WindCompartment = 6, WindFlow = 0.0008, WindAtInches = 5, WindPitchShare = 0, WindLevelShare = 0.5 });
            rank.Pipes.Add(new GoPipe { PipeNumber = 2, SamplePath = "a.wav" });
            rank.Pipes.Add(new GoPipe { PipeNumber = 3, SamplePath = "a.wav", WindCompartment = 6, WindFlow = 0.0004, WindAtInches = 5 });
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "S", NumberOfAccessiblePipes = 3 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
            manual.Stops.Add(stop);
            organ.Manuals.Add(manual);
            string path = Path.Combine(folder, "V.organ");
            new OdfWriter().Write(organ, path);
            // Only comments carry it: GrandOrgue reads none of these lines
            Assert.All(File.ReadLines(path).Where(l => l.Contains("RipienoWind")), l => Assert.StartsWith(";", l));
            Assert.Equal(5, File.ReadLines(path).Count(l => l.Contains("RipienoWindCompartment") || l.Contains("RipienoWindPipes")));

            var settings = new SampleCompression(CompressionMode.Off) { CacheFolder = Path.Combine(folder, "cache"), WholeOrganCache = true };
            foreach (string pass in new[] { "from the files", "from the cache" })
            {
                var loaded = OrganLoader.Load(path, compression: settings);
                loaded.PackWritten?.Wait();
                var wind = loaded.Sound.Wind;
                Assert.True(wind != null, pass);
                Assert.Equal([0, -1, 0], wind!.CompartmentOfPipe.Take(3));
                Assert.All(wind.CompartmentOfPipe.Skip(3), c => Assert.Equal(-1, c));   // Ripieno's own blower and noises
                Assert.Equal((0f, 0.5f), (wind.PitchShareOfPipe[0], wind.LevelShareOfPipe[0]));
                // The shut linkage of 9 kg/s is not there: the chest rests at the bellows' 5.25 inches
                Assert.InRange(wind.NeedOfPipe[0], 0.0008f, 0.00083f);
                Assert.Equal(1, Assert.Single(wind.Shapes).Spring);
                using var engine = new SoundEngine(Rate);
                engine.SetOrgan(loaded.Sound);
                engine.Render(new float[2 * 480]);
                Assert.True(engine.RealWind, pass);
            }
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static SampleData Looped(double hz)
    {
        int period = (int)Math.Round(Rate / hz), frames = Rate / 2, periods = (frames - period * 4) / period;
        return WavLoader.Decode(TestWav.Sine(hz, 0.5, Rate, loops: [(period * 2, period * 2 + periods * period - 1)]));
    }

    /// <summary>The level in dB of one second played with <paramref name="held"/> of 200 pipes down.</summary>
    private static double Level(OrganWind? wind, int held, bool windOn = true)
    {
        var attack = Looped(220);
        var pipes = new PipeSound?[200];
        for (int p = 0; p < pipes.Length; p++) pipes[p] = new PipeSound { Attacks = [new AttackSection { Sample = attack }], Releases = [], Gain = 0.002f, MidiKey = 60 };
        var organ = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]], Wind = wind };
        using var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, MixThreads = 1 };
        engine.Wind.Enabled = windOn;
        engine.SetOrgan(organ);
        var block = new float[2 * 480];
        engine.Render(block);
        for (int p = 0; p < held; p++) engine.PipeOn(p);
        double sum = 0;
        for (int b = 0; b < 100; b++)
        {
            engine.Render(block);
            if (b >= 50) foreach (float x in block) sum += x * (double)x;
        }
        return 10 * Math.Log10(sum / (50 * block.Length));
    }

    [Fact]
    public void Through_the_engine_a_chord_sags_by_the_organs_own_air_and_never_past_our_depth()
    {
        // Every pipe takes 0.0005 kg/s from one chest whose capacity is 0.05 kg/s
        OrganWind Of(float capacity) => new(Enumerable.Repeat(0, 200).ToArray(), Enumerable.Repeat(0.0005f, 200).ToArray(),
            Enumerable.Repeat(1f, 200).ToArray(), Enumerable.Repeat(1f, 200).ToArray(),
            [new NativeWindShape { Capacity = capacity, SagSeconds = 0.02f, RecoverSeconds = 0.03f, Spring = 0 }]);
        string Said(double db) => db.ToString("0.000", CultureInfo.InvariantCulture);
        // Per pipe: against the same pipes with the wind off
        double few = Level(Of(0.05f), 8) - Level(Of(0.05f), 8, windOn: false);
        double many = Level(Of(0.05f), 200) - Level(Of(0.05f), 200, windOn: false);
        double huge = Level(Of(0.0005f), 200) - Level(Of(0.0005f), 200, windOn: false);
        // Eight pipes (0.004 kg/s) are under the free tenth of the capacity: nothing
        Assert.True(Math.Abs(few) < 0.01, Said(few));
        // 200 pipes = 0.1 kg/s, twice the capacity: softer, by less than the ceiling
        Assert.True(many < -0.25 && many > -0.62, Said(many));
        // A chest a hundred times too small: the ceiling of the natural depth, 0.6 dB, and no more
        Assert.True(huge < -0.5 && huge > -0.62, Said(huge));
        // The classic wind is what it was, and it differs from the organ's own
        double classic = Level(null, 200) - Level(null, 200, windOn: false);
        Assert.True(classic < -0.3 && Math.Abs(classic - many) > 0.01, Said(classic) + " " + Said(many));
    }
}
