using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The far microphones recreated from the close one: the recipe from the measures, and the engine playing it.</summary>
// The engine test waits for the background response build and renders paced blocks: keep it off the parallel pool
[Collection(nameof(RealTimeCollection))]
public sealed class MicrophoneSimulatorTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Rate = 48000;

    [Fact]
    public void TheInventedMicrophonesAreSofterLaterDullerAndHearMoreRoomTheFartherTheyStand()
    {
        var source = Mic("Solo", 0, 0, 0.2, 2);
        var invented = InventedMicrophones.All.Select(r => InventedMicrophones.Measure(source, InventedMicrophones.Direct, r)).ToList();
        Assert.Equal(["Diffuso", "Distante", "Posteriore"], invented.Select(m => m.Label));
        PerspectiveMeasure before = source;
        foreach (var (far, recipe) in invented.Zip(InventedMicrophones.All))
        {
            Assert.True(far.LevelDb < before.LevelDb && far.DelayMs > before.DelayMs);
            Assert.True(far.ReverberantShare > source.ReverberantShare && far.ReverberantShare <= 0.85);
            Assert.True(far.StereoCorrelation < before.StereoCorrelation);
            // The room dies away longer at a far microphone (17 Nov 2026); the simulator is asked less by what it adds itself
            Assert.Equal(source.DecaySeconds * recipe.Decay, far.DecaySeconds, 6);
            Assert.All(far.OctaveDecaySeconds, (d, o) => Assert.InRange(d * InventedMicrophones.SimulatorLengthens / source.OctaveDecaySeconds[o], recipe.OctaveDecay[o] - 1e-9, recipe.OctaveDecay[o] + 0.1));
            Assert.True(far.EqDb[PerspectiveAnalyzer.BandOf(8000)] < far.EqDb[PerspectiveAnalyzer.BandOf(1000)]);
            before = far;
        }
        var simulation = MicrophoneSimulator.BuildInvented(source, new OrganRanks(new GoOrgan()))!;
        Assert.Equal(simulation.Targets, simulation.Invented);
        // The log line says the broadband decay, to be read beside the source's (18 Nov 2026: it said the mean of the octaves)
        Assert.Contains("decadimento 2.34 s", simulation.Description);
        // Three microphones, one copy of the direct sound (they would comb each other)
        Assert.Contains("una sola copia a 25 ms", simulation.Description);
    }

    [Fact]
    public void ASetGetsOnlyTheMicrophonesItWasNotRecordedWithEachFromTheNearestCloserOne()
    {
        // Buckeburg: no Distant; made from the Diffuse one, the nearest closer
        var buckeburg = InventedMicrophones.For(["Front (Direct", "Front (Diffuse", "Rear"]);
        Assert.Equal([("Distante", "Front (Diffuse")], buckeburg.Select(i => (i.Recipe.Name, i.From)));
        // Noordbroek has the four
        Assert.Empty(InventedMicrophones.For(["Front (Direct", "Front (Diffuse", "Front: (Distant", "Rear"]));
        // NEOCLASSIC lacks the rear one
        Assert.Equal([("Posteriore", "DIST")], InventedMicrophones.For(["DIR", "DIFF", "DIST"]).Select(i => (i.Recipe.Name, i.From)));
        // Oloron: dry is the closest, front stands after it
        Assert.Equal([PerspectiveFinder.Direct, PerspectiveFinder.Diffuse, PerspectiveFinder.Rear], PerspectiveFinder.KindsOf(["dry", "front", "rear"]));
        // Only far microphones: nothing closer to make a Diffuse from, and the direct one is never invented
        Assert.Equal(["Posteriore"], InventedMicrophones.For(["Distant"]).Select(i => i.Recipe.Name));
    }

    [Fact]
    public void AMicrophonePerStopNumberedApartIsStillOneMicrophoneForTheWholeOrgan() =>
        // Oloron (7 Dec 2026): 30 «microphones» on the loading page
        Assert.Equal(["front", "rear", "dry"], PerspectiveFinder.Labels(["06. GO Montre 8 (front)", "39. GO Montre 8 (rear)", "72. GO Montre 8 (dry)"]));

    [Fact]
    public void AMissingMicrophoneIsInventedOnTopOfTheRecordedOnes()
    {
        var rank = (string name) => new GoRank { Name = name, Pipes = { new GoPipe() } };
        var ranks = new OrganRanks(new GoOrgan { Ranks = { rank("DIR"), rank("DIFF"), rank("DIST") } });
        var group = new PerspectiveGroup("Praestant", false, [new(0, "DIR"), new(1, "DIFF"), new(2, "DIST")]);
        var measures = new[] { Mic("DIR", 0, 0, 0.1, 2), Mic("DIFF", -2, 0, 0.3, 2.3), Mic("DIST", -3, 0, 0.35, 2.5) };
        var profile = new PerspectiveProfile("DIR", ["DIR", "DIFF", "DIST"], 1, new PerspectiveFamily("tutti", 1, measures), []);
        // Every microphone real: only the invented one is simulated, fed by the closest
        var allReal = new LeftOutMicrophones([group], new Dictionary<GoPipe, string>(), new Dictionary<string, MicMode>());
        Assert.Null(MicrophoneSimulator.Build(profile, allReal, ranks));
        var simulation = MicrophoneSimulator.Build(profile, allReal, ranks, invent: true)!;
        Assert.Equal("DIR", simulation.Source);
        Assert.Equal(["Posteriore"], simulation.Targets);
        Assert.Equal([true, false, false], simulation.FeedPipes);
        Assert.Contains("Posteriore da DIST", simulation.Description);
        // The far ones simulated: the invented one joins them, and the trims do not count it as a recorded microphone
        var choice = new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Simulated, ["DIST"] = MicMode.Simulated };
        var mixed = MicrophoneSimulator.Build(profile, allReal with { Choice = choice }, ranks, invent: true)!;
        Assert.Equal(["DIFF", "DIST", "Posteriore"], mixed.Targets);
        Assert.Equal(["Posteriore"], mixed.Invented);
        Assert.Equal(MicrophoneSimulator.Build(profile, allReal with { Choice = choice }, ranks)!.FeedTrimDb, mixed.FeedTrimDb);
    }

    [Fact]
    public void TwoSimulatedMicrophonesAddInPowerNotInAmplitude()
    {
        // Trimmed samples: both far microphones measured with no delay. Same room share as the source: direct parts only
        var rank = (string name) => new GoRank { Name = name, Pipes = { new GoPipe() } };
        var ranks = new OrganRanks(new GoOrgan { Ranks = { rank("DIR"), rank("DIFF"), rank("DIST") } });
        var group = new PerspectiveGroup("Praestant", false, [new(0, "DIR"), new(1, "DIFF"), new(2, "DIST")]);
        var choice = new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Simulated, ["DIST"] = MicMode.Simulated };
        var leftOut = new LeftOutMicrophones([group], new Dictionary<GoPipe, string>(), choice);
        var measures = new[] { Mic("DIR", 0, 0, 0.05, 0), Mic("DIFF", 0, 0, 0.05, 0), Mic("DIST", 0, 0, 0.05, 0) };
        var profile = new PerspectiveProfile("DIR", ["DIR", "DIFF", "DIST"], 1, new PerspectiveFamily("tutti", 1, measures), []);

        var simulation = MicrophoneSimulator.Build(profile, leftOut, ranks)!;

        Assert.Equal([25.0, 37.0], MicrophoneSimulator.SpreadDelays([0, 0]));
        Assert.Equal([60.0, 25.0, 37.0], MicrophoneSimulator.SpreadDelays([60, 3, 30]));
        // Tones of the 2 kHz octave through both: the power of the two (2), not of their sum in phase (4)
        var h = simulation.Response.Left;
        double octave = 0;
        int steps = 0;
        for (double hz = 1414; hz <= 2828; hz += 7, steps++)
        {
            double re = 0, im = 0;
            for (int i = 0; i < h.Length; i++)
            {
                re += h[i] * Math.Cos(2 * Math.PI * hz * i / Rate);
                im += h[i] * Math.Sin(2 * Math.PI * hz * i / Rate);
            }
            octave += re * re + im * im;
        }
        Assert.Equal(2, octave / steps, 0.2);
        // One direct part for both, and that one a burst (MicrophoneSimulator.Scatter): each tone has its own luck, their mean is the power
        Assert.Contains("una sola copia a 25 ms", simulation.Description);
        // Each microphone alone still carries its own direct part, for the check against the real one
        Assert.All(simulation.PerTarget.Values, r => Assert.InRange(r.Left.Max(), 0.2f, 1.5f));
    }

    [Fact]
    public void AnOnlyMicrophoneThatIsAlreadyFarGetsASofterCopyNeverALouderOne()
    {
        var source = Mic("Solo", 0, 0, 0.9, 3);
        var recipe = InventedMicrophones.Of(PerspectiveFinder.Distant);
        var far = InventedMicrophones.Measure(source, InventedMicrophones.Direct, recipe);
        Assert.True(far.ReverberantShare >= source.ReverberantShare);
        Assert.Equal(recipe.LevelDb, 20 * Math.Log10(MicrophoneSimulator.DirectGain(source, far, 0)), 0.01);
    }

    private static PerspectiveMeasure Mic(string label, double level, double delayMs, double roomShare, double decay, double eqHighDb = 0)
    {
        var eq = PerspectiveAnalyzer.BandCentres.Select(hz => hz >= 2000 ? eqHighDb : 0).ToArray();
        var octaves = PerspectiveAnalyzer.OctaveCentres.Select(_ => decay).ToArray();
        return new PerspectiveMeasure(label, 8, level, delayMs, 0.9, eq, decay, octaves, 0, ReverberantShare: roomShare);
    }

    [Fact]
    public void ABassThatDiesSoonAtTheCloseMicrophoneRingsLikeTheMiddleAtAFarOne()
    {
        // 7 Dec 2026, home: one ratio per octave gave tails x1.56 at 125 Hz on Buckeburg and x0.80 at 250 Hz on Noordbroek.
        // Noordbroek's close microphone: 1.70 s at 125 Hz, 2.40 at 250, 3.06 at 500, 3.39 at 1 kHz; its real rear one 3.56 / 4.24 / 4.31
        var rear = InventedMicrophones.Of(PerspectiveFinder.Rear);
        var noordbroek = Mic("Direct", 0, 0, 0.07, 3.12) with { OctaveDecaySeconds = [1.70, 2.40, 3.06, 3.39, 2.95, 2.28, 1.25] };
        var ratios = InventedMicrophones.DecayRatios(noordbroek, InventedMicrophones.Direct, rear);
        Assert.InRange(1.70 * ratios[0] / 3.56, 0.9, 1.1);
        Assert.InRange(2.40 * ratios[1] / 4.24, 0.9, 1.1);
        Assert.InRange(3.06 * ratios[2] / 4.31, 0.9, 1.1);
        // Buckeburg's: 2.00 / 2.29 / 2.26 s and 2.31 at 1 kHz; its real rear one 2.37 / 2.63 / 2.75
        var buckeburg = Mic("Direct", 0, 0, 0.34, 2.36) with { OctaveDecaySeconds = [2.00, 2.29, 2.26, 2.31, 2.12, 1.47, 0.89] };
        ratios = InventedMicrophones.DecayRatios(buckeburg, InventedMicrophones.Direct, rear);
        Assert.InRange(2.00 * ratios[0] / 2.37, 0.9, 1.1);
        Assert.InRange(2.29 * ratios[1] / 2.63, 0.9, 1.1);
        Assert.InRange(2.26 * ratios[2] / 2.75, 0.9, 1.1);
        // From the 1 kHz octave up, and with nothing to make up for, it is the recipe's own ratio
        Assert.Equal(rear.OctaveDecay[3], ratios[3], 6);
        // The measure asks the simulator for less: the source's own release rings on through the room
        var far = InventedMicrophones.Measure(buckeburg, InventedMicrophones.Direct, rear);
        Assert.Equal(2.00 * ratios[0] / InventedMicrophones.SimulatorLengthens, far.OctaveDecaySeconds[0], 6);
    }

    [Fact]
    public void TheBurstOfTheDirectPartIsFlatOctaveByOctave()
    {
        // 7 Dec 2026: a copy with no room read +9 dB at 4 kHz on Pibrac; the burst itself is not where that comes from
        var flat = new double[PerspectiveAnalyzer.BandCentres.Length];
        foreach (int seed in new[] { 7001, 7003, 7005 })
        {
            var burst = MicrophoneSimulator.Scatter(flat, 1, seed);
            var octaves = PerspectiveAnalyzer.OctaveCentres.Select(centre =>
            {
                double power = 0;
                int steps = 0;
                for (double hz = centre / Math.Sqrt(2); hz <= centre * Math.Sqrt(2); hz *= Math.Pow(2, 1 / 96.0), steps++)
                {
                    double re = 0, im = 0, w = 2 * Math.PI * hz / Rate;
                    for (int i = 0; i < burst.Length; i++) { re += burst[i] * Math.Cos(w * i); im += burst[i] * Math.Sin(w * i); }
                    power += re * re + im * im;
                }
                return 10 * Math.Log10(power / steps);
            }).ToArray();
            output.WriteLine($"seme {seed}: " + string.Join(" ", octaves.Select(v => v.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture))));
            Assert.All(octaves.Skip(1), v => Assert.InRange(v, -2, 2));
            Assert.InRange(octaves[0], -3, 3);   // 125 Hz: 24 copies over 30 ms, the luck of their places still shows
        }
    }

    private static int Peak(float[] h) => Array.IndexOf(h, h.Max());

    [Fact]
    public void TheDivisionInAMicrophoneNameIsNotPartOfTheMicrophone() =>
        Assert.Equal(["Raum", "Nah"], PerspectiveFinder.Labels(["Raum-PED- 1 Principal16", "Nah-PED- 1 Principal16"]));

    [Fact]
    public void ARankNamedByItsNumberAndStopStillGivesOnlyTheDistanceWord()
    {
        // COSTA_SERINA: one "microphone" per stop listed on the loading page before 22 Nov 2026
        Assert.Equal(["VICINO", "LONTANO"], PerspectiveFinder.Labels(["31 TIMBALLI VICINO", "10 TIMBALLI LONTANO"]));
        Assert.Equal(["VICINO", "LONTANO"], PerspectiveFinder.Labels(["13 PRINCIPALE 8 VICINO", "13 PRINCIPALE 8 LONTANO"]));
    }

    [Fact]
    public void TheDirectSoundArrivesLaterAndAtTheFarMicrophonesLevel()
    {
        var close = Mic("DIR", 0, 0, 0.05, 0);
        var far = Mic("DIST", -6, 40, 0.05, 0);   // same room share, no decay measured: direct sound only
        var (left, right, _) = MicrophoneSimulator.Transfer(close, far, 1);

        Assert.InRange(Peak(left), 40 * Rate / 1000 - 2, 40 * Rate / 1000 + 2);
        Assert.Equal(left, right);
        Assert.Equal(-6, 10 * Math.Log10(left.Sum(t => (double)t * t)), 1);   // a flat filter spread in a burst: its energy is its gain
    }

    [Fact]
    public void AFarMicrophoneThatHearsMoreRoomGetsARoomTail()
    {
        var close = Mic("DIR", 0, 0, 0.05, 2.0);
        var far = Mic("DIST", 0, 30, 0.7, 3.0);
        var (left, right, line) = MicrophoneSimulator.Transfer(close, far, 1);

        Assert.True(left.Length > 2 * Rate);
        double late = ImpulseResponses.Energy(left.AsSpan(Rate / 2));
        Assert.True(late > 1e-4, $"no room after 0.5 s ({late})");
        Assert.NotEqual(left[Rate], right[Rate]);   // the room is different on the two sides
        Assert.Contains("DIST simulato da DIR", line);
        Assert.True(MicrophoneSimulator.ReverberantRatio(far) > MicrophoneSimulator.ReverberantRatio(close));
    }

    [Fact]
    public void TheTimbreDifferenceShapesTheDirectSound()
    {
        var eq = PerspectiveAnalyzer.BandCentres.Select(hz => hz >= 2000 ? -12.0 : 0).ToArray();
        var fir = MicrophoneSimulator.Equaliser(eq);
        Assert.Equal(1, fir.Sum(), 0.05);   // the lows pass unchanged
        // A 6 kHz sine through it comes out about 12 dB lower
        double inRms = 0, outRms = 0;
        for (int n = 2000; n < 6000; n++)
        {
            double y = 0;
            for (int k = 0; k < fir.Length; k++) y += fir[k] * Math.Sin(2 * Math.PI * 6000 * (n - k) / Rate);
            outRms += y * y;
            inRms += Math.Pow(Math.Sin(2 * Math.PI * 6000 * n / Rate), 2);
        }
        Assert.Equal(-12, 10 * Math.Log10(outRms / inRms), 1);
    }

    [Fact]
    public void TheDirectPartIsABurstWithTheEnergyOfOneCopyAndNoComb()
    {
        var fir = MicrophoneSimulator.Equaliser(new double[PerspectiveAnalyzer.BandCentres.Length]);
        var copy = fir.Select(t => (float)(t * 0.9)).ToArray();
        var flat = new double[PerspectiveAnalyzer.BandCentres.Length];
        var burst = MicrophoneSimulator.Scatter(flat, 0.9, 1);
        Assert.Equal(burst, MicrophoneSimulator.Scatter(flat, 0.9, 1));
        Assert.InRange(burst.Sum(t => (double)t * t) / copy.Sum(t => (double)t * t), 0.6, 1.6);
        Assert.Equal(fir.Length + (int)(MicrophoneSimulator.ScatterMs * Rate / 1000), burst.Length);

        // The source with what a far microphone adds, its centre 25 ms late: power at one frequency
        int late = 25 * Rate / 1000 - fir.Length / 2;
        double Power(float[] direct, double hz, double source = 1)
        {
            double re = source, im = 0;
            for (int i = 0; i < direct.Length; i++)
            {
                double angle = -2 * Math.PI * hz * (late + i) / Rate;
                re += direct[i] * Math.Cos(angle);
                im += direct[i] * Math.Sin(angle);
            }
            return re * re + im * im;
        }
        double Note(float[] direct, double hz) => 10 * Math.Log10(Enumerable.Range(1, 12).Average(n => Power(direct, hz * n)));
        // One copy: a note on the teeth of the comb (440 Hz = 11 x 40) has all its harmonics raised, one between two
        // teeth (460 Hz) loses every odd one. The sum of the powers is +2.6 dB
        Assert.InRange(Note(copy, 440), 5.3, 5.8);
        Assert.True(10 * Math.Log10(Power(copy, 460)) < -10);
        // The burst: every harmonic its own luck, the notes near the sum of the powers and near each other
        double[] notes = [440, 460, 261.6, 329.6, 392, 523.3];
        var levels = notes.Select(hz => Note(burst, hz)).ToArray();
        output.WriteLine(string.Join(" ", levels.Select(v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))));
        Assert.All(levels, v => Assert.InRange(v, 0.6, 4.6));
        Assert.InRange(levels.Average(), 1.6, 3.6);

        // The burst has no timbre of its own left: tones across each octave come out at the power asked for, within 1.5 dB
        foreach (double centre in new[] { 250.0, 500, 1000, 2000, 4000 })
        {
            double power = Enumerable.Range(0, 60).Average(i => Power(burst, centre * Math.Pow(2, (i - 29.5) / 60), 0));
            Assert.InRange(10 * Math.Log10(power / 0.81), -1.5, 1.5);
        }
    }

    [Fact]
    public void AStopWhoseMicrophonesStandOtherwiseIsTurnedToTheLevelOfItsRealOnes()
    {
        // Three stops, DIR real and DIST simulated, measured equal on the whole organ (level 0): the response adds as much
        // again to every stop (power 2). The second stop's DIST rank is 6 dB down in the ODF, the third's samples 6 dB down
        var rank = (string name, float gain) => new GoRank { Name = name, Gain = gain, Pipes = { new GoPipe() } };
        var odf = new GoOrgan { Ranks = { rank("DIR A", 0), rank("DIST A", 0), rank("DIR B", 0), rank("DIST B", -6), rank("DIR C", 0), rank("DIST C", 0), rank("DIR D", 0), rank("DIST D", 0) } };
        var ranks = new OrganRanks(odf);
        var groups = Enumerable.Range(0, 4).Select(g => new PerspectiveGroup("Stop " + g, false, [new(2 * g, "DIR"), new(2 * g + 1, "DIST")])).ToList();
        var choice = new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIST"] = MicMode.Simulated };
        var leftOut = new LeftOutMicrophones(groups, new Dictionary<GoPipe, string>(), choice);
        var family = new PerspectiveFamily("tutti", 4, [Mic("DIR", 0, 0, 0.05, 0), Mic("DIST", 0, 0, 0.05, 0)]);
        var profile = new PerspectiveProfile("DIR", ["DIR", "DIST"], 4, family, [])
            { RankLevels = new Dictionary<int, IReadOnlyList<PipeLevel>> { [0] = [new(0, 0)], [1] = [new(0, 0)], [2] = [new(0, 0)], [3] = [new(0, 0)], [4] = [new(0, 0)], [5] = [new(0, -6)] } };

        var simulation = MicrophoneSimulator.Build(profile, leftOut, ranks)!;

        // Real ones of B and C: 1 + 10^-0.6 = 1.25 against the 2 the response gives = -2.0 dB; A as the organ and D not measured: untouched
        Assert.Equal([2, 4], simulation.FeedTrimDb.Keys.Order());
        Assert.Equal(-2.03, Assert.Single(simulation.FeedTrimDb[2]), 0.02);
        Assert.Equal(-2.03, simulation.TrimOf(4, 0), 0.02);
        Assert.Equal(0, simulation.TrimOf(0, 0));
        Assert.Contains("livello dei registri ritoccato lungo la tastiera da -2.0 a -2.0 dB (2 registri)", simulation.Description);

        var sound = new OrganSound { Pipes = Enumerable.Range(0, 8).Select(_ => new PipeSound { Attacks = [] }).ToArray(), WindchestCount = 1, WindchestTremulants = [[]] };
        simulation.TrimFeed(sound, ranks);
        Assert.Equal([1f, 1f, 0.79f, 1f, 0.79f, 1f, 1f, 1f], sound.Pipes.Select(p => MathF.Round(p!.Gain, 2)));
    }

    [Fact]
    public void TheTrimOfAStopHasALimit()
    {
        // A stop without the simulated microphone's samples to speak of (-40 dB) against an organ where it is 10 dB louder than the source
        var trims = MicrophoneSimulator.FeedTrims([(0, 1, true, [("DIST", 1, 0.0)]), (2, 1, false, [("DIST", 3, 0.0)])],
            new Dictionary<int, IReadOnlyList<PipeLevel>> { [0] = [new(0, 0)], [1] = [new(0, -40)] }, new Dictionary<string, double> { ["DIST"] = 10 }, new Dictionary<string, double>());
        Assert.Equal([-MicrophoneSimulator.MaxTrimDb], trims[0]);
        Assert.False(trims.ContainsKey(2));   // fed by another microphone than the source: left alone
    }

    [Fact]
    public void TheLevelsAlongTheCompassComeBackFromTheFileOfTheMeasures()
    {
        var profile = new PerspectiveProfile("DIR", ["DIR", "DIST"], 1, new PerspectiveFamily("tutti", 1, [Mic("DIR", 0, 0, 0.05, 0)]), [])
            { RankLevels = new Dictionary<int, IReadOnlyList<PipeLevel>> { [3] = [new(0, -1.5), new(30, 2)] } };
        var back = System.Text.Json.JsonSerializer.Deserialize<PerspectiveProfile>(System.Text.Json.JsonSerializer.Serialize(profile))!;
        Assert.Equal([new PipeLevel(0, -1.5), new PipeLevel(30, 2)], back.RankLevels[3]);
    }

    [Fact]
    public void TheTrimFollowsTheStopAlongItsCompass()
    {
        // The far microphone as loud as the source in the bass of this stop (as on the whole organ), 12 dB softer in its treble
        IReadOnlyList<PipeLevel> source = [new(0, 0), new(60, 0)], far = [new(10, 0), new(30, -6), new(50, -12)];
        Assert.Equal([0, 0, -3, -6, -12, -12], new[] { 0, 10, 20, 30, 50, 60 }.Select(p => MicrophoneSimulator.LevelAt(far, p)));
        var trims = MicrophoneSimulator.FeedTrims([(0, 61, true, [("DIST", 1, 0.0)])],
            new Dictionary<int, IReadOnlyList<PipeLevel>> { [0] = source, [1] = far }, new Dictionary<string, double> { ["DIST"] = 0 }, new Dictionary<string, double>())[0];
        Assert.Equal(61, trims.Length);
        Assert.Equal(0, trims[5], 0.01);                                              // bass: as the response gives
        Assert.Equal(10 * Math.Log10((1 + Math.Pow(10, -0.6)) / 2), trims[30], 0.01);   // middle: -2.0 dB
        Assert.Equal(10 * Math.Log10((1 + Math.Pow(10, -1.2)) / 2), trims[60], 0.01);   // treble: -2.7 dB
    }

    [Fact]
    public void OnlyTheSimulatedMicrophonesAreBuiltFromTheClosestLoadedOne()
    {
        var rank = (string name) => new GoRank { Name = name, Pipes = { new GoPipe(), new GoPipe() } };
        var odf = new GoOrgan { Ranks = { rank("DIR"), rank("DIFF"), rank("DIST"), rank("Noise") } };
        var ranks = new OrganRanks(odf);
        var group = new PerspectiveGroup("Praestant", false, [new(0, "DIR"), new(1, "DIFF"), new(2, "DIST")]);
        var choice = new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Off, ["DIST"] = MicMode.Simulated };
        var leftOut = new LeftOutMicrophones([group], new Dictionary<GoPipe, string>(), choice);
        var measures = new[] { Mic("DIR", 0, 0, 0.05, 2), Mic("DIFF", -2, 10, 0.3, 2.5), Mic("DIST", -4, 30, 0.6, 3) };
        var family = new PerspectiveFamily("tutti", 1, measures);
        var profile = new PerspectiveProfile("DIR", ["DIR", "DIFF", "DIST"], 1, family, []);

        var simulation = MicrophoneSimulator.Build(profile, leftOut, ranks);

        Assert.NotNull(simulation);
        Assert.Equal("DIR", simulation.Source);
        Assert.Equal(["DIST"], simulation.Targets);
        Assert.Equal([true, true, false, false, false, false, false, false], simulation.FeedPipes);
        Assert.Null(MicrophoneSimulator.Build(profile, leftOut with { Choice = new Dictionary<string, MicMode> { ["DIST"] = MicMode.Off } }, ranks));
    }

    [Fact]
    public void ASimulatedMicrophoneKeepsItsShareOfTheLevel()
    {
        var rank = (string name, string folder) => new GoRank
        {
            Name = name, Gain = -4.8f,
            Pipes = { new GoPipe { PipeNumber = 1, SamplePath = folder + @"\036.wav" }, new GoPipe { PipeNumber = 2, SamplePath = folder + @"\037.wav" } },
        };
        var odf = new GoOrgan { HasPedals = false, Ranks = { rank("DIR - P", "dir"), rank("DIFF - P", "diff"), rank("DIST - P", "dist") } };
        var stop = new GoStop { Name = "P", NumberOfAccessiblePipes = 2 };
        for (int r = 1; r <= 3; r++) stop.RankRefs.Add(new GoStopRankRef { RankNumber = r });
        odf.Manuals.Add(new GoManual { Name = "Great", Stops = { stop } });

        var leftOut = MicrophoneSelection.Apply(odf, new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Off, ["DIST"] = MicMode.Simulated });

        Assert.NotNull(leftOut);
        Assert.Equal(MicMode.Simulated, leftOut.ModeOf("DIST"));
        Assert.True(odf.Ranks[2].Pipes[0].IsDummy);
        // Three microphones at -4.8 dB, two heard (one real, one simulated): the real one at -3 dB
        Assert.Equal(-3, odf.Ranks[0].Gain, 0.1);
    }

    [Fact]
    public void TheEngineSendsOnlyTheFeedingPipesThroughTheSimulation()
    {
        // 480 Hz = 100 frames a period; the response is 44 frames + the convolver's 256 = 3 whole periods: in phase
        var sine = WavLoader.Decode(TestWav.Sine(480, 0.5, Rate, loops: [(200, 200 + 40 * 100 - 1)]));
        PipeSound Pipe() => new() { Attacks = [new AttackSection { Sample = sine }], Releases = [], Gain = 1, MidiKey = 60 };
        var organ = new OrganSound { Pipes = [Pipe(), Pipe()], WindchestCount = 1, WindchestTremulants = [[]] };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, ReverbTailOnAudioThread = true };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        var impulse = new float[100];
        impulse[44] = 1;
        var simulation = new MicrophoneSimulation("DIR", ["DIST"], [true, false], new ImpulseResponse(impulse, impulse.ToArray(), Rate), "");
        engine.SetMicrophoneSimulation(organ, simulation);
        Render(engine, 0.01);
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (engine.MicrophoneSimulationBuilding && wait.Elapsed.TotalSeconds < 20) Thread.Sleep(5);
        Assert.False(engine.MicrophoneSimulationBuilding);
        Render(engine, 0.1);   // the response fades in over 50 ms

        double Level(int pipe)
        {
            engine.AllNotesOff();
            Render(engine, 0.05);
            engine.PipeOn(pipe);
            var output = Render(engine, 0.3);
            return Math.Sqrt(output.Skip(output.Length / 2).Average(v => (double)v * v));
        }
        double fed = Level(0), plain = Level(1);
        Assert.True(engine.SimulatingMicrophones);
        Assert.Equal(2, fed / plain, 0.1);
    }

    [Fact]
    public void SimulatedMicrophonesAreGivenUpOnlyUnderALastingLoadAndTheVolumeStays()
    {
        // As above, but the copy lands a quarter of a period late (69 + 256 = 3.25 periods): it adds in power, as a room does
        var sine = WavLoader.Decode(TestWav.Sine(480, 0.5, Rate, loops: [(200, 200 + 40 * 100 - 1)]));
        var organ = new OrganSound
        {
            Pipes = [new() { Attacks = [new AttackSection { Sample = sine }], Releases = [], Gain = 1, MidiKey = 60 }],
            WindchestCount = 1, WindchestTremulants = [[]],
        };
        var engine = new SoundEngine(Rate) { MasterGain = 1f, RandomDetuneCents = 0, ReverbTailOnAudioThread = true };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        var impulse = new float[100];
        impulse[69] = 1;
        var simulation = new MicrophoneSimulation("DIR", ["DIST"], [true], new ImpulseResponse(impulse, impulse.ToArray(), Rate), "");
        Assert.Equal(Math.Sqrt(2), simulation.SteadyGain, 3);
        engine.SetMicrophoneSimulation(organ, simulation);

        double Level()
        {
            Render(engine, 0.01);
            var wait = System.Diagnostics.Stopwatch.StartNew();
            while (engine.MicrophoneSimulationBuilding && wait.Elapsed.TotalSeconds < 20) Thread.Sleep(5);
            Assert.False(engine.MicrophoneSimulationBuilding);
            var output = Render(engine, 0.3);   // the change fades over 50 ms
            return Math.Sqrt(output.Skip(output.Length / 2).Average(v => (double)v * v));
        }
        engine.PipeOn(0);
        double whole = Level();
        long second = System.Diagnostics.Stopwatch.Frequency, now = System.Diagnostics.Stopwatch.GetTimestamp();

        // One late block (a garbage collection): overloaded at one poll, calm at the next
        Assert.False(engine.GovernMicrophoneSimulation(true, now));
        Assert.False(engine.GovernMicrophoneSimulation(false, now += second / 4));
        Assert.False(engine.GovernMicrophoneSimulation(false, now += second * 2));
        Assert.False(engine.GovernMicrophoneSimulation(true, now += second / 4));
        Assert.False(engine.MicrophonesShed);

        // The load stays: given up after a second, and the sound is as loud as before
        Assert.True(engine.GovernMicrophoneSimulation(true, now += second * 11 / 10));
        Assert.True(engine.MicrophonesShed);
        Assert.Equal(1, Level() / whole, 0.03);

        // Calm: back after ten seconds, not before
        Assert.False(engine.GovernMicrophoneSimulation(false, now += second * 9));
        Assert.True(engine.GovernMicrophoneSimulation(false, now += second * 2));
        Assert.False(engine.MicrophonesShed);
        Assert.Equal(1, Level() / whole, 0.03);
    }

    // ------------------------------------------------------------------ the room residual (31 Oct 2026)

    private static PerspectiveMeasure WithRooms(PerspectiveMeasure m, double[] room, double[]? sustain) =>
        m with { RoomOctaves = room, SustainOctaves = sustain };

    private static double[] Octaves(double value) => Enumerable.Repeat(value, PerspectiveAnalyzer.OctaveCentres.Length).ToArray();

    [Fact]
    public void TheRoomResidualIsNullWithoutRoomMeasures()
    {
        var s = Mic("DIR", 0, 0, 0.05, 2);
        var t = Mic("DIST", -4, 30, 0.6, 3);
        var flat = new double[PerspectiveAnalyzer.BandCentres.Length];
        Assert.Null(MicrophoneSimulator.RoomResidual(s, t, 1, flat, 0));
        Assert.Null(MicrophoneSimulator.RoomResidual(WithRooms(s, Octaves(1), null), WithRooms(t, Octaves(2), null), 1, flat, 0));
        Assert.Null(MicrophoneSimulator.RoomResidual(WithRooms(s, Octaves(1), Octaves(10)), t, 1, flat, 0));
    }

    [Fact]
    public void TheRoomResidualIsTheFarRoomLessWhatTheDirectPathAlreadyBrings()
    {
        // Source room 1 per octave, direct gain 0.5 (energy 0.25), flat EQ: 0.25 of the source room comes through the direct path.
        // Far room 2: residual (2 - 0.25) over a sustained power of 10 = 0.175. ODF +3 dB on the far rank scales its room by 2.
        var flat = new double[PerspectiveAnalyzer.BandCentres.Length];
        var s = WithRooms(Mic("DIR", 0, 0, 0.05, 2), Octaves(1), Octaves(10));
        var t = WithRooms(Mic("DIST", -4, 30, 0.6, 3), Octaves(2), null);

        var residual = MicrophoneSimulator.RoomResidual(s, t, 0.5, flat, 0);

        Assert.NotNull(residual);
        Assert.All(residual, r => Assert.Equal(0.175, r, 1e-9));
        var withOdf = MicrophoneSimulator.RoomResidual(s, t, 0.5, flat, 10 * Math.Log10(2))!;
        Assert.All(withOdf, r => Assert.Equal((4 - 0.25) / 10, r, 1e-9));
        // The EQ raises the direct path by 10 dB at 8 kHz: ten times the source room gets through, the residual there is zero
        var eq = PerspectiveAnalyzer.BandCentres.Select(hz => hz >= 6000 ? 10.0 : 0).ToArray();
        var equalised = MicrophoneSimulator.RoomResidual(s, t, 0.5, eq, 0)!;
        Assert.Equal(0.175, equalised[0], 1e-9);
        Assert.Equal(0, equalised[^1]);
    }

    [Fact]
    public void TheRoomResidualIsZeroWhereTheDirectPathIsEnoughOrNothingSounds()
    {
        var flat = new double[PerspectiveAnalyzer.BandCentres.Length];
        var sustain = Octaves(10);
        sustain[^1] = 10 * 1e-5;   // the top octave is below the audible share of the loudest one
        var s = WithRooms(Mic("DIR", 0, 0, 0.05, 2), Octaves(3), sustain);
        var t = WithRooms(Mic("DIST", -4, 30, 0.6, 3), Octaves(2), null);

        var residual = MicrophoneSimulator.RoomResidual(s, t, 1, flat, 0)!;   // 3 through the direct path > 2 in the far room

        Assert.All(residual, r => Assert.Equal(0, r));
        var quiet = MicrophoneSimulator.RoomResidual(WithRooms(s, Octaves(0), sustain), t, 1, flat, 0)!;
        Assert.Equal(0.2, quiet[0], 1e-9);
        Assert.Equal(0, quiet[^1]);   // inaudible octave: left at zero, never divided by a tiny sustain
    }

    // ------------------------------------------------------------------ the width of the added room (11 Nov 2026)

    [Fact]
    public void TheRoomIsAsAlikeInTheTwoChannelsAsTheFarMicrophoneNeeds()
    {
        // Direct part as strong as the room, fed at 0.9: to end at 0.6 the room must be at 0.3, and two noises fed by
        // channels alike by 0.9 come out alike by 0.9 of what they share
        Assert.Equal(0.3 / 0.9, MicrophoneSimulator.RoomCorrelation(0.9, 0.6, 1, 1), 1e-9);
        Assert.Equal(0, MicrophoneSimulator.RoomCorrelation(-0.1, 0.6, 1, 1));   // channels not alike at all: nothing to share
        // A far microphone wider than what the direct part alone gives: unrelated noises, as before, never negative
        Assert.Equal(0, MicrophoneSimulator.RoomCorrelation(0.9, 0.2, 1, 1));
        // A little room cannot do it all: capped, a room is never the same in both ears
        Assert.Equal(MicrophoneSimulator.MaxRoomCorrelation, MicrophoneSimulator.RoomCorrelation(0.3, 0.9, 1, 0.1));
        // Not measured, or no room added: unrelated
        Assert.Equal(0, MicrophoneSimulator.RoomCorrelation(double.NaN, 0.5, 1, 1));
        Assert.Equal(0, MicrophoneSimulator.RoomCorrelation(0.5, double.NaN, 1, 1));
        Assert.Equal(0, MicrophoneSimulator.RoomCorrelation(0.5, 0.9, 1, 0));
    }

    [Theory]
    [InlineData(0.2, 0.0)]    // the far microphone is wider than the close one: the two rooms stay unrelated
    [InlineData(0.75, 0.5)]   // narrower: the rooms share what brings the whole to the target
    public void TheAddedRoomOfTheTwoChannelsSharesWhatTheTargetAsks(double targetCorrelation, double expected)
    {
        var s = Mic("DIR", 0, 0, 0.05, 2) with { StereoCorrelation = 0.9 };
        var t = Mic("DIST", -4, 30, 0.6, 3) with { StereoCorrelation = targetCorrelation };

        var (left, right, _) = MicrophoneSimulator.Transfer(s, t, seed: 1);

        // Past the direct part (delay + equaliser) only the room is left
        int from = MicrophoneSimulator.SampleRate / 5;
        double ll = 0, rr = 0, lr = 0;
        for (int i = from; i < left.Length; i++) { ll += left[i] * left[i]; rr += right[i] * right[i]; lr += left[i] * right[i]; }
        double correlation = lr / Math.Sqrt(ll * rr);
        if (expected == 0) Assert.InRange(correlation, -0.05, 0.05);
        else Assert.InRange(correlation, 0.3, MicrophoneSimulator.MaxRoomCorrelation + 0.05);
        // Either way each channel carries the same room energy: the width changes, not the level
        Assert.Equal(1, ll / rr, 0.15);
    }

    // ------------------------------------------------------------------ the width of the direct part (11 Nov 2026, Buckeburg)

    [Fact]
    public void ASourceWiderThanTheFarMicrophoneIsNarrowedAndNeverWidened()
    {
        // Buckeburg: Front Diffuse 0.14, the real Direct and Rear about 0.40
        double side = MicrophoneSimulator.SideFor(0.14, 0.40);
        Assert.InRange(side, 0.74, 0.77);
        Assert.Equal(0.40, MicrophoneSimulator.NarrowedCorrelation(0.14, side), 1e-9);
        // As wide, wider, mono already, or not measured: left as it is
        Assert.Equal(1, MicrophoneSimulator.SideFor(0.5, 0.5));
        Assert.Equal(1, MicrophoneSimulator.SideFor(0.5, 0.2));
        Assert.Equal(1, MicrophoneSimulator.SideFor(1, 1));
        Assert.Equal(1, MicrophoneSimulator.SideFor(double.NaN, 0.5));
        Assert.Equal(1, MicrophoneSimulator.SideFor(0.5, double.NaN));
        // A mono target: the difference all but goes, never a division by zero
        Assert.InRange(MicrophoneSimulator.SideFor(0.2, 1), 0, 0.05);
    }

    [Fact]
    public void WhatFeedsTheResponseIsNarrowedToTheTargetAtTheSameLevelAndTheDrySoundIsNot()
    {
        // Two channels alike by 0.14, as Buckeburg's Front Diffuse
        var random = new Random(3);
        var stereo = new float[2 * 48000];
        double shared = Math.Sqrt(0.14), own = Math.Sqrt(1 - 0.14);
        for (int i = 0; i < stereo.Length; i += 2)
        {
            double common = random.NextDouble() - 0.5;
            stereo[i] = (float)(shared * common + own * (random.NextDouble() - 0.5));
            stereo[i + 1] = (float)(shared * common + own * (random.NextDouble() - 0.5));
        }
        static (double Correlation, double Power) Measure(ReadOnlySpan<float> x)
        {
            double ll = 0, rr = 0, lr = 0;
            for (int i = 0; i < x.Length; i += 2) { ll += x[i] * x[i]; rr += x[i + 1] * x[i + 1]; lr += x[i] * x[i + 1]; }
            return (lr / Math.Sqrt(ll * rr), ll + rr);
        }
        var (correlation, power) = Measure(stereo);
        Assert.InRange(correlation, 0.11, 0.17);

        var simulation = new MicrophoneSimulation("Front", ["Rear"], [true], new ImpulseResponse([1f], [1f], Rate), "")
            { InputSide = MicrophoneSimulator.SideFor(0.14, 0.40), SourceCorrelation = 0.14 };
        var (mid, side) = simulation.InputGains(simulation.SourceCorrelation);
        // What the native stage feeds to the response (Stage::convolve in engine.rs): half sum and half difference rescaled
        float same = (mid + side) * 0.5f, other = (mid - side) * 0.5f;
        var fed = new float[stereo.Length];
        for (int i = 0; i < stereo.Length; i += 2)
        {
            fed[i] = same * stereo[i] + other * stereo[i + 1];
            fed[i + 1] = same * stereo[i + 1] + other * stereo[i];
        }

        var (narrowed, narrowedPower) = Measure(fed);
        Assert.InRange(narrowed, 0.37, 0.43);
        Assert.Equal(1, narrowedPower / power, 0.03);
    }

    [Theory]
    [InlineData(0.14, 0.40, true)]    // Buckeburg: narrowed
    [InlineData(0.50, 0.30, false)]   // a far microphone wider than the close one: as before
    public void TheSimulationCarriesTheWidthItsTargetsAsk(double sourceCorrelation, double targetCorrelation, bool narrowed)
    {
        var rank = (string name) => new GoRank { Name = name, Pipes = { new GoPipe(), new GoPipe() } };
        var odf = new GoOrgan { Ranks = { rank("Front"), rank("Rear") } };
        var ranks = new OrganRanks(odf);
        var group = new PerspectiveGroup("Praestant", false, [new(0, "Front"), new(1, "Rear")]);
        var choice = new Dictionary<string, MicMode> { ["Front"] = MicMode.Real, ["Rear"] = MicMode.Simulated };
        var leftOut = new LeftOutMicrophones([group], new Dictionary<GoPipe, string>(), choice);
        var measures = new[]
        {
            Mic("Front", 0, 0, 0.3, 2) with { StereoCorrelation = sourceCorrelation },
            Mic("Rear", -3, 30, 0.6, 3) with { StereoCorrelation = targetCorrelation },
        };
        var profile = new PerspectiveProfile("Front", ["Front", "Rear"], 1, new PerspectiveFamily("tutti", 1, measures), []);

        var simulation = MicrophoneSimulator.Build(profile, leftOut, ranks)!;

        if (narrowed)
        {
            Assert.Equal(MicrophoneSimulator.SideFor(sourceCorrelation, targetCorrelation), simulation.InputSide, 1e-9);
            Assert.Contains("larghezza del suono diretto", simulation.Description);
            var (mid, side) = simulation.InputGains(simulation.SourceCorrelation);
            Assert.True(side < mid);
            // The level stays: the powers of half sum and half difference, each by its gain, still add to one
            Assert.Equal(1, mid * mid * (1 + sourceCorrelation) / 2 + side * side * (1 - sourceCorrelation) / 2, 1e-5);
        }
        else
        {
            Assert.Equal(1, simulation.InputSide);
            Assert.Equal((1f, 1f), simulation.InputGains(simulation.SourceCorrelation));
            Assert.DoesNotContain("larghezza", simulation.Description);
        }
    }

    // ------------------------------------------------------------------ the check over several room noises

    [Fact]
    public void TheCheckOverSeveralNoisesIsTheirMeanAndSaysHowFarApartTheyAre()
    {
        double nan = double.NaN;
        var one = new SimulationCheck("DIFF", 300, [-1.0, 4.0, nan], [1.0, 1.2, nan], [0.0, 2.0, 1.0]);
        var two = new SimulationCheck("DIFF", 300, [-5.0, 2.0, nan], [1.2, 1.0, 0.9], [2.0, 0.0, 1.0]);
        var three = new SimulationCheck("DIFF", 300, [nan, 3.0, nan], [1.1, 1.1, nan], [1.0, 1.0, 1.0]);

        var mean = Assert.Single(SimulationCheck.MeanOf([[one], [two], [three]]));

        Assert.Equal(3, mean.Seeds);
        Assert.Equal([-3.0, 3.0, nan], mean.OctaveDb);          // an octave one noise could not measure is left out of it
        Assert.Equal(1.1, mean.DecayRatio[0], 9);
        Assert.Equal(0.9, mean.DecayRatio[2], 9);
        Assert.Equal([1.0, 1.0, 1.0], mean.RoomDb);
        Assert.Equal([4.0, 2.0, nan], mean.OctaveSpreadDb);
        // One noise alone: the very check, nothing added
        Assert.Same(one, Assert.Single(SimulationCheck.MeanOf([[one]])));
        Assert.Null(one.OctaveSpreadDb);
    }

    [Fact]
    public void AnotherSeedGivesAnotherRoomAndTheSameSeedTheSameOne()
    {
        var rank = (string name) => new GoRank { Name = name, Pipes = { new GoPipe(), new GoPipe() } };
        var odf = new GoOrgan { Ranks = { rank("DIR"), rank("DIST") } };
        var ranks = new OrganRanks(odf);
        var group = new PerspectiveGroup("Praestant", false, [new(0, "DIR"), new(1, "DIST")]);
        var leftOut = new LeftOutMicrophones([group], new Dictionary<GoPipe, string>(),
            new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIST"] = MicMode.Simulated });
        var profile = new PerspectiveProfile("DIR", ["DIR", "DIST"], 1,
            new PerspectiveFamily("tutti", 1, [Mic("DIR", 0, 0, 0.05, 2), Mic("DIST", -4, 30, 0.6, 3)]), []);

        var played = MicrophoneSimulator.Build(profile, leftOut, ranks)!;
        var again = MicrophoneSimulator.Build(profile, leftOut, ranks, firstSeed: 1)!;
        var other = MicrophoneSimulator.Build(profile, leftOut, ranks, firstSeed: 1001)!;

        Assert.Equal(played.Response.Left, again.Response.Left);
        Assert.NotEqual(played.Response.Left, other.Response.Left);
        // The same room in everything but the dice: as much energy, within a few percent
        Assert.Equal(1, ImpulseResponses.Energy(other.Response.Left) / ImpulseResponses.Energy(played.Response.Left), 0.1);
    }

    // ------------------------------------------------------------------ fidelity: a far microphone made with a known room

    private const int CheckRate = 48000;   // the engine's rate: the response is used as built, not resampled

    /// <summary>Exponentially decaying noise, 60 dB in <paramref name="decaySeconds"/>, of total energy <paramref name="energy"/>.</summary>
    private static float[] Room(int seed, double decaySeconds, double energy, int delay)
    {
        var random = new Random(seed);
        int frames = delay + (int)(decaySeconds * 1.2 * CheckRate);
        var h = new float[frames];
        // Flat to about 12 kHz then falling steeply (four one-poles), like a real room and a real sample set: white noise
        // up to 24 kHz would carry a third of its energy above the octaves the simulator recreates
        double a = Math.Exp(-2 * Math.PI * 12000 / CheckRate);
        var y = new double[4];
        for (int i = delay; i < frames; i++)
        {
            double v = random.NextDouble() * 2 - 1;
            for (int k = 0; k < y.Length; k++) v = y[k] = (1 - a) * v + a * y[k];
            h[i] = (float)(v * Math.Exp(-6.9078 * (i - delay) / (decaySeconds * CheckRate)));
        }
        float scale = (float)Math.Sqrt(energy / ImpulseResponses.Energy(h));
        for (int i = 0; i < frames; i++) h[i] *= scale;
        return h;
    }

    /// <summary>A pipe as a microphone in the room <paramref name="left"/>/<paramref name="right"/> hears it: 3 s of sound, then 3 s of release.</summary>
    private static PipeSound Recorded(float[] source, float[] left, float[] right)
    {
        using var room = new ConvolutionReverb(new ImpulseResponse(left, right, CheckRate), 0, backgroundTail: false);
        var output = new float[source.Length];
        for (int at = 0; at < source.Length; at += 2048)
            room.Process(source.AsSpan(at, Math.Min(2048, source.Length - at)), output.AsSpan(at, Math.Min(2048, source.Length - at)));
        int late = ConvolutionReverb.HeadPartition, split = 3 * CheckRate;
        short Sample(int frame, int c) => (short)Math.Clamp(Math.Round(frame + late < output.Length / 2 ? output[2 * (frame + late) + c] : 0), short.MinValue, short.MaxValue);
        short[] Take(int from, int frames)
        {
            var data = new short[frames * 2];
            for (int f = 0; f < frames; f++) { data[2 * f] = Sample(from + f, 0); data[2 * f + 1] = Sample(from + f, 1); }
            return data;
        }
        var attack = new SampleData { Data = Take(0, split), Channels = 2, SampleRate = CheckRate, Loops = [new SampleLoop(split / 2, split - 1)] };
        var release = new SampleData { Data = Take(split, output.Length / 2 - split - late), Channels = 2, SampleRate = CheckRate };
        return new PipeSound { Attacks = [new AttackSection { Sample = attack }], Releases = [new ReleaseSection { Sample = release }] };
    }

    // 30 Oct 2026: until the room normalisation of MicrophoneSimulator.AddRoom is verified at home (see
    // docs/claude-memory/next-fable-sustain-mystery.md) the simulated room comes out about +3.3 dB too loud at 48 kHz
    // and this test reads +3.4..+5.9 dB. It passed before only because the check's measuring window ran into the release.
    [Fact]
    public void TheSimulatedFarMicrophoneMeasuresLikeTheRealOne()
    {
        // The same pipes heard close (direct + a short, faint room) and far (15 ms later, 6 dB down, a long room)
        const int pipes = 6;
        var odf = new GoOrgan { HasPedals = false };
        var stop = new GoStop { Name = "Praestant 8", NumberOfAccessiblePipes = pipes };
        foreach (var name in new[] { "DIR - Praestant 8", "DIFF - Praestant 8" })
        {
            var rank = new GoRank { Name = name };
            for (int i = 0; i < pipes; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = name[..4] + $@"\{36 + i:000}.wav" });
            odf.Ranks.Add(rank);
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = odf.Ranks.Count });
        }
        odf.Manuals.Add(new GoManual { Name = "Great", Stops = { stop } });
        var ranks = new OrganRanks(odf);

        var sounds = new PipeSound?[ranks.TotalPipes];
        int delay = 15 * CheckRate / 1000;
        for (int i = 0; i < pipes; i++)
        {
            // 3 s of broadband sound, a little darker for the lower pipes, then silence
            var random = new Random(100 + i);
            var source = new float[6 * CheckRate * 2];
            double a = Math.Exp(-2 * Math.PI * (1500 + 400 * i) / CheckRate), y = 0;
            for (int f = 0; f < 3 * CheckRate; f++)
            {
                y = (1 - a) * (random.NextDouble() - 0.5) * 20000 + a * y;
                source[2 * f] = source[2 * f + 1] = (float)y;
            }
            float[] Close(int seed) { var h = Room(seed, 0.8, 0.05, 0); h[0] = 1; return h; }
            float[] Far(int seed) { var h = Room(seed, 2.5, 0.5, delay); h[delay] += 0.4f; return h; }
            sounds[i] = Recorded(source, Close(1), Close(2));
            sounds[pipes + i] = Recorded(source, Far(3), Far(4));
        }
        var sound = new OrganSound { Pipes = sounds, WindchestCount = 1, WindchestTremulants = [[]] };

        var groups = PerspectiveFinder.Find(odf, ranks);
        var profile = PerspectiveAnalyzer.Analyze(sound, ranks, groups, odf);
        var choice = new Dictionary<string, MicMode> { ["DIR"] = MicMode.Real, ["DIFF"] = MicMode.Simulated };
        var simulation = MicrophoneSimulator.Build(profile, new LeftOutMicrophones(groups, new Dictionary<GoPipe, string>(), choice), ranks);
        Assert.NotNull(simulation);
        var check = Assert.Single(PerspectiveAnalyzer.Check(simulation, groups, ranks, (rank, pipe) => sound.Pipes[ranks.Ranks[rank].FirstGlobalPipe + pipe]));

        output.WriteLine(profile!.ToLogText());
        output.WriteLine(simulation.Description);
        output.WriteLine(check.ToString());
        output.WriteLine("SALA " + (check.RoomDb == null ? "-" : string.Join(" ", check.RoomDb.Select(v => v.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture)))));
        Assert.True(check.Faithful, check.ToString());

        // Source and simulated together against source and real: what is played
        var mix = PerspectiveAnalyzer.CheckMix(simulation, groups, ranks, (rank, pipe) => sound.Pipes[ranks.Ranks[rank].FirstGlobalPipe + pipe]);
        Assert.NotNull(mix);
        string Line(double[] db) => string.Join(" ", db.Select(v => v.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture)));
        output.WriteLine($"miscela simulata meno vera: {Line(mix.MixDb)}; veri insieme: {Line(mix.RealTogetherDb)}; simulati insieme: {Line(mix.SimTogetherDb)}");
        Assert.True(mix.Pipes > 0);
        Assert.All(mix.MixDb.Take(6).Where(v => !double.IsNaN(v)), v => Assert.InRange(v, -3, 3));
        Assert.Contains(mix.MixDb.Take(6), v => !double.IsNaN(v));
    }

    private static float[] Render(SoundEngine engine, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate) * 2];
        for (int i = 0; i < buffer.Length; i += 512)
            engine.Render(buffer.AsSpan(i, Math.Min(512, buffer.Length - i)));
        return buffer;
    }
}
