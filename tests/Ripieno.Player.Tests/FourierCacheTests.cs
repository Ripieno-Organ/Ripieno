using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Tests;

/// <summary>
/// The Fourier cache of any organ (23 Nov 2026): a cache of samples measured pipe by pipe and made again as stops played
/// live from their harmonics; noises keep their samples; each pipe sounds where its recording did.
/// </summary>
public sealed class FourierCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-fourier-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A pipe: harmonics 1..6 at <paramref name="hz"/>, 2.5 s, 20 ms rise, looped.</summary>
    private static byte[] Tone(double hz, int seed)
    {
        const int rate = 48000, frames = rate * 5 / 2;
        var random = new Random(seed);
        var s = new double[frames];
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)rate, v = 0;
            for (int k = 1; k <= 6; k++) v += 0.25 / k * Math.Sin(2 * Math.PI * k * hz * t + k);
            s[i] = v * Math.Min(1, t / 0.02) + 0.0005 * (random.NextDouble() * 2 - 1);
        }
        return TestWav.Build(s, rate, 16, 1, loops: [(rate, frames - 100)], unityNote: 60);
    }

    private static byte[] Noise(int seed)
    {
        var random = new Random(seed);
        var s = new double[48000 * 2];
        for (int i = 0; i < s.Length; i++) s[i] = 0.2 * (random.NextDouble() * 2 - 1);
        return TestWav.Build(s, 48000, 16, 1, loops: [(1000, s.Length - 100)], unityNote: 60);
    }

    private static double Hz(int note, double cents = 0) => 440 * Math.Pow(2, (note - 69 + cents / 100) / 12.0);

    private string MakeOrgan()
    {
        string folder = Path.Combine(_dir, "src", "Prova");
        Directory.CreateDirectory(Path.Combine(folder, "P"));
        var organ = new GoOrgan { ChurchName = "Organo di prova", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "G" };
        // A principal of three pipes at 8', the middle one recorded 12 cents sharp
        var rank = new GoRank { Name = "Principale", FirstMidiNoteNumber = 60, NumberOfLogicalPipes = 3 };
        double[] cents = [0, 12, 0];
        for (int n = 0; n < 3; n++)
        {
            string file = $"P\\{60 + n:000}.wav";
            File.WriteAllBytes(Path.Combine(folder, Ripieno.Core.Io.OrganPath.Local(file)), Tone(Hz(60 + n, cents[n]), n));
            rank.Pipes.Add(new GoPipe { PipeNumber = n + 1, SamplePath = file });
        }
        organ.Ranks.Add(rank);
        // A noise: keeps its sample
        var noise = new GoRank { Name = "Rumore motore", FirstMidiNoteNumber = 60, NumberOfLogicalPipes = 1 };
        File.WriteAllBytes(Path.Combine(folder, "P", "motore.wav"), Noise(9));
        noise.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "P\\motore.wav" });
        organ.Ranks.Add(noise);
        for (int r = 0; r < 2; r++)
        {
            var stop = new GoStop { Name = organ.Ranks[r].Name, NumberOfAccessiblePipes = organ.Ranks[r].NumberOfLogicalPipes };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = r + 1 });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        string path = Path.Combine(folder, "Prova.organ");
        new OdfWriter().Write(organ, path);
        return path;
    }

    [Fact]
    public async Task A_cache_of_samples_becomes_live_stops_and_the_noise_keeps_its_sample()
    {
        string cache = Path.Combine(_dir, "cache");
        var samples = await new OrganImporter(cache, null).ImportAsync([MakeOrgan()], null, null, CancellationToken.None);
        Assert.True(samples.Outcome == ImportOutcome.Done, samples.Message);

        var made = FourierCache.Make(samples.Package!, CacheKind.FourierFaithful, Path.Combine(_dir, "work"), null, CancellationToken.None);
        Assert.Equal(3, made.Live);
        Assert.Equal(1, made.Kept);

        var sections = OdfReader.ParseSections(made.Organ);
        Assert.Equal("Organo di prova (Fourier fedele)", sections["Organ"].GetString("ChurchName"));
        var principal = sections["Rank001"];
        for (int n = 1; n <= 3; n++)
        {
            string path = principal.GetString($"Pipe{n:000}")!;
            Assert.True(LiveStops.IsLive(path), path);
            Assert.EndsWith($"{59 + n:000}{LiveStops.Extension}", path);
            Assert.Null(principal.GetString($"Pipe{n:000}AttackCount"));
            Assert.Equal("N", principal.GetString($"Pipe{n:000}LoadRelease"));
        }
        // The sharp pipe stays sharp: its recording stood 12 cents above its note
        Assert.InRange(principal.GetFloat("Pipe002PitchTuning"), 10f, 14f);
        Assert.InRange(principal.GetFloat("Pipe001PitchTuning"), -2f, 2f);
        string organDir = Path.GetDirectoryName(made.Organ)!;
        Assert.True(File.Exists(Path.Combine(organDir, FourierCache.LiveFolder, "Rank001", CompactCopy.FileName)));
        Assert.Equal("P\\motore.wav", sections["Rank002"].GetString("Pipe001"));
        Assert.True(File.Exists(Path.Combine(organDir, "P", "motore.wav")));

        // And the folder imports as any organ: the compact copy and the noise's sample go into the new cache
        var fourier = await new OrganImporter(cache, null) { Destination = cache }.ImportAsync([made.Organ], null, null, CancellationToken.None);
        Assert.True(fourier.Outcome == ImportOutcome.Done, fourier.Message);
        Assert.NotEqual(samples.Package, fourier.Package);
        using var pack = WholeOrganPack.TryOpen(fourier.Package!);
        Assert.Equal(1, pack!.Count);
        Assert.Contains(pack.Attachments, a => a.EndsWith(CompactCopy.FileName, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_pipe_that_cannot_be_copied_borrows_the_nearest_live_one_when_asked()
    {
        string organ = MakeOrgan();
        var before = OdfReader.ParseSections(organ)["Rank001"];
        // The third pipe of the principal becomes noise: no pitch to copy
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(organ)!, Ripieno.Core.Io.OrganPath.Local(before.GetString("Pipe003")!)), Noise(5));
        string cache = Path.Combine(_dir, "cache");
        var samples = await new OrganImporter(cache, null).ImportAsync([organ], null, null, CancellationToken.None);
        Assert.True(samples.Outcome == ImportOutcome.Done, samples.Message);

        var kept = FourierCache.Make(samples.Package!, CacheKind.FourierFaithful, Path.Combine(_dir, "kept"), null, CancellationToken.None);
        Assert.Equal((2, 2), (kept.Live, kept.Kept));

        var made = FourierCache.Make(samples.Package!, CacheKind.FourierFaithful, Path.Combine(_dir, "borrowed"), null, CancellationToken.None, borrow: true);
        Assert.Equal((3, 1), (made.Live, made.Kept));
        var rank = OdfReader.ParseSections(made.Organ)["Rank001"];
        Assert.Equal(rank.GetString("Pipe002"), rank.GetString("Pipe003"));
        // One key above its lender, a semitone higher
        Assert.Equal(rank.GetFloat("Pipe002PitchTuning") + 100, rank.GetFloat("Pipe003PitchTuning"), 1);
    }

    /// <summary>Every report kept as it comes (from the measuring threads too).</summary>
    private sealed class Reports : IProgress<ImportProgress>
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<ImportProgress> All = new();
        public void Report(ImportProgress value) => All.Enqueue(value);
    }

    [Fact]
    public async Task One_measure_of_the_pipes_writes_both_Fourier_variants()
    {
        string cache = Path.Combine(_dir, "cache");
        var samples = await new OrganImporter(cache, null).ImportAsync([MakeOrgan()], null, null, CancellationToken.None);
        Assert.True(samples.Outcome == ImportOutcome.Done, samples.Message);

        var reports = new Reports();
        var made = FourierCache.Make(samples.Package!, [CacheKind.Samples, CacheKind.FourierFaithful, CacheKind.FourierReduced], Path.Combine(_dir, "work"), reports, CancellationToken.None);

        // Samples is not a Fourier variant: two made, in the order asked, each in a folder of its own
        Assert.Equal([CacheKind.FourierFaithful, CacheKind.FourierReduced], made.Select(m => m.Kind));
        Assert.NotEqual(Path.GetDirectoryName(made[0].Organ), Path.GetDirectoryName(made[1].Organ));
        Assert.Equal("Organo di prova (Fourier fedele)", OdfReader.ParseSections(made[0].Organ)["Organ"].GetString("ChurchName"));
        Assert.Equal("Organo di prova (Fourier ridotto)", OdfReader.ParseSections(made[1].Organ)["Organ"].GetString("ChurchName"));
        Assert.All(made, m => Assert.Equal(3, m.Live));
        // The pipes were measured once: one start of the measure, three pipes, and a «write» per variant
        string measuring = L.T("Rifaccio ogni canna dalle sue armoniche…");
        Assert.Single(reports.All, r => r.Step == measuring && r.Fraction == 0);
        Assert.Equal(2, reports.All.Count(r => r.Step.StartsWith(L.F("Scrivo il registro dal vivo: {0}", ""), StringComparison.Ordinal)));
        foreach (var m in made)
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(m.Organ)!, FourierCache.LiveFolder, "Rank001", CompactCopy.FileName)));
        Assert.Empty(FourierCache.Make(samples.Package!, [CacheKind.Samples], Path.Combine(_dir, "work2"), null, CancellationToken.None));
    }

    [Fact]
    public void A_pipe_an_octave_under_where_the_organ_says_is_measured_at_its_own_pitch()
    {
        // 17 Dec 2026, Pibrac's Soubasse 16: no footage in the organ file, so the hint is the key at 8'. A stopped pipe at
        // 55 Hz (odd harmonics) searched near 110 Hz was «found» at 137 Hz, between two of its harmonics
        const int rate = 48000;
        float[] Tone(double f0, double[] levels) => Enumerable.Range(0, 2 * rate)
            .Select(i => (float)(0.2 * levels.Select((a, k) => a * Math.Sin(2 * Math.PI * f0 * (k + 1) * i / rate + k)).Sum())).ToArray();
        var stopped = Tone(55, [1, 0.01, 0.8, 0.01, 0.15]);
        Assert.InRange(FourierCache.PitchOf(stopped, rate, 110)!.Value, 54.9, 55.1);
        // A pipe at its hint stays there, although the octave below holds the same sound
        Assert.InRange(FourierCache.PitchOf(Tone(110, [1, 0.6, 0.3, 0.2]), rate, 110)!.Value, 109.9, 110.1);
        // No pitch near the hint or under it: the pipe keeps its samples
        var rnd = new Random(3);
        Assert.Null(FourierCache.PitchOf(Enumerable.Range(0, 2 * rate).Select(_ => (float)(rnd.NextDouble() - 0.5)).ToArray(), rate, 110));
    }

    [Fact]
    public void Editing_the_organ_keeps_every_other_line_and_adds_missing_keys_in_their_section()
    {
        Directory.CreateDirectory(_dir);
        string from = Path.Combine(_dir, "a.organ"), to = Path.Combine(_dir, "b.organ");
        File.WriteAllLines(from, ["[Organ]", "ChurchName=Città", "; commento", "", "[Rank001]", "Pipe001=x.wav", "Pipe001AttackCount=1",
            "Pipe001Attack001=y.wav", "Pipe001Gain=2", "", "[Rank002]", "Pipe001=z.wav"], System.Text.Encoding.Latin1);
        FourierCache.WriteEdited(from, to, new(StringComparer.OrdinalIgnoreCase)
        {
            ["Rank001"] = new(StringComparer.OrdinalIgnoreCase) { ["Pipe001"] = "F\\060.vivo", ["Pipe001AttackCount"] = null, ["Pipe001Attack001"] = null, ["Pipe001PitchTuning"] = "3.5" },
        });
        Assert.Equal(["[Organ]", "ChurchName=Città", "; commento", "", "[Rank001]", "Pipe001=F\\060.vivo", "Pipe001Gain=2", "Pipe001PitchTuning=3.5", "",
            "[Rank002]", "Pipe001=z.wav"], File.ReadAllLines(to, System.Text.Encoding.Latin1));
    }
}
