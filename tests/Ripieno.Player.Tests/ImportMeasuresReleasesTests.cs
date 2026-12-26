using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// The decay of every release is measured when the organ is imported, while its samples are decoded, and kept in the
/// package (25 Dec 2026): the first load takes it from there instead of decoding every sample again.
/// </summary>
public sealed class ImportMeasuresReleasesTests : IDisposable
{
    private const int Rate = 48000, Cue = Rate / 2;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-rilasci-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>Half a second of tone, then from the cue point a release dying 60 dB in <paramref name="reverbSeconds"/>, cut after half a second.</summary>
    private static byte[] Pipe(double hz, double reverbSeconds)
    {
        var s = new double[Rate];
        for (int f = 0; f < s.Length; f++)
        {
            double level = f < Cue ? 1 : Math.Pow(10, -3.0 * (f - Cue) / Rate / reverbSeconds);
            s[f] = 0.4 * level * Math.Sin(2 * Math.PI * hz * f / Rate);
        }
        return TestWav.Build(s, Rate, 16, 1, loops: [(4800, Cue - 4801)], cues: [Cue], unityNote: 60);
    }

    private static readonly (string File, double Hz, double Reverb)[] Pipes = [(Path.Combine("P", "060.wav"), 100, 2.0), (Path.Combine("P", "061.wav"), 110, 3.0)];   // as the package spells its keys

    private string MakeOrgan()
    {
        string folder = Path.Combine(_dir, "src", "Prova");
        Directory.CreateDirectory(Path.Combine(folder, "P"));
        var organ = new GoOrgan { ChurchName = "Organo dei rilasci", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var rank = new GoRank { Name = "Principale", FirstMidiNoteNumber = 60, NumberOfLogicalPipes = Pipes.Length };
        for (int n = 0; n < Pipes.Length; n++)
        {
            File.WriteAllBytes(Path.Combine(folder, Pipes[n].File), Pipe(Pipes[n].Hz, Pipes[n].Reverb));
            rank.Pipes.Add(new GoPipe { PipeNumber = n + 1, SamplePath = Pipes[n].File });
        }
        organ.Ranks.Add(rank);
        var manual = new GoManual { Name = "G" };
        var stop = new GoStop { Name = "Principale", NumberOfAccessiblePipes = Pipes.Length };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        string path = Path.Combine(folder, "Prova.organ");
        new OdfWriter().Write(organ, path);
        return path;
    }

    /// <summary>What a load measures on the WAV itself.</summary>
    private static float Expected(int pipe)
    {
        var sample = WavLoader.Decode(Pipe(Pipes[pipe].Hz, Pipes[pipe].Reverb));
        Assert.Equal(Cue, sample.CuePoint);
        float decay = ReleaseExtension.Measure(new ReleaseSection { Sample = sample, Start = sample.CuePoint });
        Assert.True(decay > 0, "the release of the test is cut short: it has a decay to measure");
        return decay;
    }

    private static int[] ExpectedLoops(int pipe) => LoopSmoothing.Measure(WavLoader.Decode(Pipe(Pipes[pipe].Hz, Pipes[pipe].Reverb)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_first_load_takes_the_releases_measured_by_the_import(bool onDemand)
    {
        string cache = Path.Combine(_dir, "cache");
        var imported = await new OrganImporter(cache, null).ImportAsync([MakeOrgan()], null, null, CancellationToken.None);
        Assert.True(imported.Outcome == ImportOutcome.Done, imported.Message);

        using (var pack = WholeOrganPack.TryOpen(imported.Package!)!)
            for (int n = 0; n < Pipes.Length; n++)
            {
                var kept = pack.SampleMeasure(Pipes[n].File);
                Assert.Equal((Rate, Expected(n)), (kept!.Frames, kept.Decay));
                Assert.Equal(ExpectedLoops(n), kept.Crossfades);
                Assert.Null(pack.SampleMeasure(Path.Combine("P", "nessuno.wav")));
            }

        string organ = WholeOrganPack.Unpack(imported.Package!, cache);
        var settings = new SampleCompression(CompressionMode.Off) { CacheFolder = cache, WholeOrganCache = true, OnDemand = onDemand && DemandSamples.Possible };
        // The first load, then one more: from the package first, from the organ's own measures after
        for (int load = 0; load < 2; load++)
        {
            var loaded = OrganLoader.Load(organ, compression: settings);
            try
            {
                // (a release and a loop for each pipe, nothing measured by the load)
                Assert.Equal(Pipes.Length * 2, loaded.AnalysesFromCache);
                for (int n = 0; n < Pipes.Length; n++)
                {
                    var release = Assert.Single(loaded.Sound.Pipes[n]!.Releases);
                    Assert.Equal(Expected(n), release.ExtensionDecay);
                    Assert.Equal(ExpectedLoops(n), loaded.Sound.Pipes[n]!.Attacks[0].Sample.LoopCrossfades);
                }
            }
            finally { loaded.Demand?.Dispose(); }
        }
    }

    [Fact]
    public void An_import_gone_on_with_keeps_the_releases_measured_before()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "a.ripienoCache");
        for (int n = 0; n < Pipes.Length; n++)
        {
            using var builder = WholeOrganPack.Builder.Open(path);
            var wav = Pipe(Pipes[n].Hz, Pipes[n].Reverb);
            builder.AddSample(Pipes[n].File, new FileStamp(wav.Length, 1), wav);
            builder.Commit();
        }
        using var pack = WholeOrganPack.TryOpen(path)!;
        for (int n = 0; n < Pipes.Length; n++) Assert.Equal(Expected(n), pack.SampleMeasure(Pipes[n].File)!.Decay);
    }

    [Fact]
    public void A_release_that_starts_elsewhere_or_another_sample_is_measured_as_before()
    {
        var sample = WavLoader.Decode(Pipe(100, 2.0));
        var fromStart = new ReleaseSection { Sample = sample, Start = 0 };
        var other = new ReleaseSection { Sample = sample, Start = sample.CuePoint };
        var sound = new OrganSound
        {
            Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], Releases = [fromStart, other] }],
            WindchestCount = 1, WindchestTremulants = [[]],
        };
        var restored = new AnalysisCache.Restored();
        // (the package knows a sample of another length under that key)
        AnalysisCache.RestoreFromSamples(restored, sound, _ => new(sample.Frames - 1, 0.5f, [7]));
        Assert.False(restored.Has(fromStart));
        Assert.False(restored.Has(other));
        Assert.Null(sample.LoopCrossfades);
        AnalysisCache.RestoreFromSamples(restored, sound, _ => new(sample.Frames, 0.5f, [7]));
        Assert.Equal([7], sample.LoopCrossfades!);
        Assert.False(restored.Has(fromStart));
        Assert.True(restored.Has(other));
        Assert.Equal(0.5f, other.ExtensionDecay);
    }
}
