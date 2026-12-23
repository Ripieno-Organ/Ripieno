using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>
/// Microphone perspectives: the twins of a rank are found from the ODF alone, and the difference of a far microphone
/// from the close one (level, delay, timbre, stereo, room) is measured back from samples made with known values.
/// </summary>
public class PerspectiveAnalyzerTests(ITestOutputHelper output)
{
    private const int Rate = 48000, Pipes = 12;

    // ------------------------------------------------------------------ finding the twins

    private static GoRank Rank(string name, string folder, Func<int, string>? file = null)
    {
        var rank = new GoRank { Name = name, NumberOfLogicalPipes = Pipes };
        for (int i = 0; i < Pipes; i++)
            rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = $@"..\pipes\{folder}\{(file ?? (n => $"{36 + n:000}.wav"))(i)}" });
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

    [Fact]
    public void TheMicrophonesOfARankAreOneGroup()
    {
        var odf = Odf(("Praestant 8", [Rank("DIR - Praestant 8", "dir"), Rank("DIFF - Praestant 8", "diff"), Rank("DIST - Praestant 8", "dist")]));
        var group = Assert.Single(PerspectiveFinder.Find(odf, new OrganRanks(odf)));
        Assert.Equal(["DIR", "DIFF", "DIST"], group.Members.Select(m => m.Label));
        Assert.Equal([0, 1, 2], group.Members.Select(m => m.RankIndex));
    }

    [Fact]
    public void NamesWithoutAPrefixAreTwinsWhenTheFilesMatch()
    {
        var odf = Odf(("Bourdon 8", [Rank("Bourdon 8 Front", "front"), Rank("Bourdon 8 Rear", "rear")]));
        var group = Assert.Single(PerspectiveFinder.Find(odf, new OrganRanks(odf)));
        Assert.Equal(["Front", "Rear"], group.Members.Select(m => m.Label));
    }

    [Fact]
    public void TheRanksOfAMixtureAreNotMicrophones()
    {
        // Each rank of a mixture sounds another pitch on the same key: its files are other notes
        var odf = Odf(("Mixtur IV", [Rank("Mixtur IV 1", "mix1"), Rank("Mixtur IV 2", "mix2", n => $"{43 + n:000}.wav"),
            Rank("Mixtur IV 3", "mix3", n => $"{48 + n:000}.wav")]));
        Assert.Empty(PerspectiveFinder.Find(odf, new OrganRanks(odf)));
    }

    [Fact]
    public void AStopWithOneRankHasNoPerspectives()
    {
        var odf = Odf(("Gedackt 8", [Rank("Gedackt 8", "ged")]));
        Assert.Empty(PerspectiveFinder.Find(odf, new OrganRanks(odf)));
    }

    // ------------------------------------------------------------------ measuring the difference

    private static SampleData Make(double seconds, Func<int, int, double> value)
    {
        int frames = (int)(seconds * Rate);
        var data = new short[frames * 2];
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < 2; c++)
                data[f * 2 + c] = (short)Math.Clamp(Math.Round(value(f, c) * 12000), short.MinValue, short.MaxValue);
        return new SampleData { Data = data, Channels = 2, SampleRate = Rate };
    }

    /// <summary>
    /// A pipe heard by one microphone: broadband sound starting after <paramref name="delayMs"/>, passed through a
    /// one-pole low-pass at <paramref name="cutoffHz"/> (0 = none), <paramref name="gainDb"/> loud, the channels sharing
    /// <paramref name="common"/> of the sound; its release decays 60 dB in <paramref name="decaySeconds"/>.
    /// </summary>
    private static PipeSound Mic(int seed, double delayMs, double cutoffHz, double gainDb, double common, double decaySeconds)
    {
        double gain = Math.Pow(10, gainDb / 20);
        double a = cutoffHz > 0 ? Math.Exp(-2 * Math.PI * cutoffHz / Rate) : 0;
        int delay = (int)(delayMs * Rate / 1000);
        SampleData Sound(double seconds, Func<int, double> envelope, int salt)
        {
            var shared = new Random(seed * 31 + salt);
            var left = new Random(seed * 31 + salt + 1000);
            var right = new Random(seed * 31 + salt + 2000);
            int frames = (int)(seconds * Rate);
            var raw = new double[2][];
            for (int c = 0; c < 2; c++) raw[c] = new double[frames];
            for (int f = 0; f < frames; f++)
            {
                double s = shared.NextDouble() - 0.5;
                raw[0][f] = common * s + (1 - common) * (left.NextDouble() - 0.5);
                raw[1][f] = common * s + (1 - common) * (right.NextDouble() - 0.5);
            }
            for (int c = 0; c < 2; c++)
            {
                double y = 0;
                for (int f = 0; f < frames; f++) raw[c][f] = y = (1 - a) * raw[c][f] + a * y;
            }
            return Make(seconds, (f, c) => f < delay ? 0 : gain * envelope(f) * raw[c][f - delay] * (cutoffHz > 0 ? 3 : 1));
        }
        var attack = Sound(1.2, _ => 1, 1);
        var release = Sound(decaySeconds, f => Math.Pow(10, -3.0 * f / Rate / decaySeconds), 2);
        return new PipeSound { Attacks = [new AttackSection { Sample = attack }], Releases = [new ReleaseSection { Sample = release }] };
    }

    [Fact]
    public void TheFarMicrophoneIsMeasuredAgainstTheCloseOne()
    {
        // Close: dry, bright, nearly mono. Far: 12 ms later, 3 dB softer, dull above 1 kHz, wide stereo, longer room
        var odf = Odf(("Praestant 8", [Rank("DIR - Praestant 8", "dir"), Rank("DIFF - Praestant 8", "diff")]));
        var ranks = new OrganRanks(odf);
        var pipes = new PipeSound?[ranks.TotalPipes];
        for (int i = 0; i < Pipes; i++)
        {
            pipes[i] = Mic(i, 0, 0, 0, 0.9, 0.8);
            pipes[Pipes + i] = Mic(i, 12, 1000, -3, 0.2, 2.4);
        }
        var sound = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };

        var profile = PerspectiveAnalyzer.Analyze(sound, ranks, PerspectiveFinder.Find(odf, ranks), odf);

        Assert.NotNull(profile);
        Assert.Equal("DIR", profile.Reference);
        var far = Assert.Single(profile.All.Measures, m => m.Label == "DIFF");
        var close = Assert.Single(profile.All.Measures, m => m.Label == "DIR");
        Assert.InRange(far.DelayMs, 10, 14);
        Assert.InRange(close.StereoCorrelation, 0.8, 1.0);
        Assert.InRange(far.StereoCorrelation, 0.0, 0.4);
        Assert.True(far.RoomDb > close.RoomDb + 3, $"room {far.RoomDb:0.0} vs {close.RoomDb:0.0} dB");
        Assert.InRange(far.DecaySeconds, 2.0, 2.8);
        Assert.InRange(close.DecaySeconds, 0.6, 1.0);

        // The timbre against the close microphone, at the same overall level: the far one loses the treble
        double low = far.EqDb[PerspectiveAnalyzer.BandOf(250)], high = far.EqDb[PerspectiveAnalyzer.BandOf(8000)];
        Assert.InRange(high - low, -22, -14);

        string log = profile.ToLogText();
        output.WriteLine(log);
        Assert.Contains("riferimento DIR", log);
    }

    /// <summary>A pipe that is one sine at <paramref name="hz"/> over a recording noise 50 dB down: the other octaves hold only that noise.</summary>
    private static PipeSound Tone(double hz, double decaySeconds)
    {
        var random = new Random(7);
        SampleData Sound(double seconds, Func<int, double> envelope) =>
            Make(seconds, (f, _) => envelope(f) * (0.5 * Math.Sin(2 * Math.PI * hz * f / Rate) + 0.01 * (random.NextDouble() - 0.5)));
        var attack = Sound(1.2, _ => 1);
        var release = Sound(decaySeconds, f => Math.Pow(10, -3.0 * f / Rate / decaySeconds));
        return new PipeSound { Attacks = [new AttackSection { Sample = attack }], Releases = [new ReleaseSection { Sample = release }] };
    }

    [Fact]
    public void APipeSilentInAnOctaveDoesNotSetThatOctavesDecay()
    {
        // The far microphone: 3 of the 8 measured pipes are broadband with a long room, 5 are a bare 250 Hz tone with a short
        // release. At 8 kHz the tones hold only recording noise: their short decay must not pull the octave down (31 Oct 2026)
        var odf = Odf(("Praestant 8", [Rank("DIR - Praestant 8", "dir"), Rank("DIFF - Praestant 8", "diff")]));
        var ranks = new OrganRanks(odf);
        var pipes = new PipeSound?[ranks.TotalPipes];
        for (int i = 0; i < Pipes; i++)
        {
            pipes[i] = Mic(i, 0, 0, 0, 0.9, 0.8);
            pipes[Pipes + i] = i < 4 ? Mic(i, 12, 1000, -3, 0.2, 2.4) : Tone(250, 0.6);   // picks: 0 1 3 | 4 6 7 9 11
        }
        var sound = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };

        var profile = PerspectiveAnalyzer.Analyze(sound, ranks, PerspectiveFinder.Find(odf, ranks), odf);

        Assert.NotNull(profile);
        var far = Assert.Single(profile.All.Measures, m => m.Label == "DIFF");
        int low = Array.IndexOf(PerspectiveAnalyzer.OctaveCentres, 250.0), high = Array.IndexOf(PerspectiveAnalyzer.OctaveCentres, 8000.0);
        output.WriteLine(string.Join(" ", far.OctaveDecaySeconds.Select(d => d.ToString("0.00"))));
        Assert.InRange(far.OctaveDecaySeconds[high], 2.0, 2.8);   // the broadband pipes alone
        Assert.InRange(far.OctaveDecaySeconds[low], 0.3, 1.2);    // the tones are the majority where they do sound
    }

    [Fact]
    public void AMicrophoneNotLoadedIsMeasuredFromItsFiles()
    {
        // Only the close microphone is in memory: the far one is read pipe by pipe, for the measure only
        var odf = Odf(("Praestant 8", [Rank("DIR - Praestant 8", "dir"), Rank("DIFF - Praestant 8", "diff")]));
        var ranks = new OrganRanks(odf);
        var groups = PerspectiveFinder.Find(odf, ranks);
        var pipes = new PipeSound?[ranks.TotalPipes];
        for (int i = 0; i < Pipes; i++) pipes[i] = Mic(i, 0, 0, 0, 0.9, 0.8);
        var sound = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };
        var read = new List<(int Rank, int Pipe)>();

        var profile = PerspectiveAnalyzer.Analyze(sound, ranks, groups, odf, readMissing: (rank, pipe) =>
        {
            lock (read) read.Add((rank, pipe));
            return Mic(pipe, 12, 1000, -3, 0.2, 2.4);
        });

        Assert.NotNull(profile);
        Assert.All(read, r => Assert.Equal(1, r.Rank));
        Assert.InRange(read.Count, 1, 8);
        var far = Assert.Single(profile.All.Measures, m => m.Label == "DIFF");
        Assert.InRange(far.DelayMs, 10, 14);
        Assert.InRange(far.DecaySeconds, 2.0, 2.8);
    }

    [Fact]
    public void TheTimbreIsWhatIsLeftOnceEachPipesOwnLevelIsTakenOut()
    {
        // The far microphone hears every pipe at half its power and the 2 kHz band 3 dB less still. Ten middle pipes have
        // their sound at 250 Hz and a little at 2 kHz (harmonics); two loud treble pipes have it all at 2 kHz and reach
        // the far microphone four times as loud as the others do (their own level, not the timbre of the microphone)
        int bands = PerspectiveAnalyzer.BandCentres.Length, low = PerspectiveAnalyzer.BandOf(250), high = PerspectiveAnalyzer.BandOf(2000);
        var pairs = new List<(double[] Mic, double[] Ref)>();
        for (int p = 0; p < 12; p++)
        {
            var reference = new double[bands];
            if (p < 10) { reference[low] = 1; reference[high] = 0.05; }
            else reference[high] = 20;
            double own = p < 10 ? 1 : 4;
            var mic = reference.Select((e, b) => e * own * (b == high ? 0.25 : 0.5)).ToArray();
            pairs.Add((mic, reference));
        }
        var timbre = PerspectiveAnalyzer.Timbre(pairs);
        Assert.Equal(-3, 10 * Math.Log10(timbre[high] / timbre[low]), 0.2);
        // The energies summed band by band would say +3 dB: the treble pipes' own level read as the microphone's timbre
        double summed = pairs.Sum(p => p.Mic[high]) / pairs.Sum(p => p.Ref[high]) / (pairs.Sum(p => p.Mic[low]) / pairs.Sum(p => p.Ref[low]));
        Assert.True(10 * Math.Log10(summed) > 2.5);
        // On all the pipes together it still gives the microphone's whole energy
        Assert.Equal(pairs.Sum(p => p.Mic.Sum()), pairs.Sum(p => p.Ref.Select((e, b) => e * timbre[b]).Sum()), 6);
    }

    [Fact]
    public void AnOrganWithoutTwinsHasNoProfile()
    {
        var odf = Odf(("Gedackt 8", [Rank("Gedackt 8", "ged")]));
        var ranks = new OrganRanks(odf);
        var sound = new OrganSound { Pipes = new PipeSound?[ranks.TotalPipes], WindchestCount = 1, WindchestTremulants = [[]] };
        Assert.Null(PerspectiveAnalyzer.Analyze(sound, ranks, PerspectiveFinder.Find(odf, ranks), odf));
    }
}
