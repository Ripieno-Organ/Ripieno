using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

/// <summary>
/// The memory the loading settings page promises is the memory the load takes (6 Dec 2026: «Ottima» said 0.7 GB and
/// Buckeburg on demand took 1.9). Counted from the cache index, it must equal <see cref="LoadedOrgan.SampleBytes"/> to the
/// byte, at every choice of microphones, bits, mono and «Su richiesta».
/// </summary>
public sealed class RamEstimateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-ram-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static double[] Noise(int frames, int channels, double amplitude, int seed)
    {
        var random = new Random(seed);
        var s = new double[frames * channels];
        for (int i = 0; i < s.Length; i++) s[i] = amplitude * (random.NextDouble() * 2 - 1);
        return s;
    }

    /// <summary>The kinds of file that cost differently on demand: a release after the attack (cue), a short one kept whole, a plain one at full scale, 16 and 24 bit.</summary>
    private static readonly Func<int, byte[]>[] Kinds =
    [
        seed => TestWav.Build(Noise(100000, 2, 0.45, seed), 48000, 24, 2, loops: [(30000, 50000)], cues: [60000]),
        seed => TestWav.Build(Noise(30000, 1, 0.5, seed), 48000, 16, 1),
        seed => TestWav.Sine(180 + seed, 1.3, 48000, 24, 2, amplitude: 1.0),
        seed => TestWav.Build(Noise(70001, 1, 0.6, seed), 48000, 16, 1, cues: [69000]),
        // Long after its loop: the one whose tail the compression would shrink
        seed => TestWav.Build(Noise(400000, 1, 0.4, seed), 48000, 16, 1, loops: [(30000, 50000)], cues: [60000]),
    ];

    private GoRank Rank(string name, string folder, ref int seed)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "organ", folder));
        var rank = new GoRank { Name = name, NumberOfLogicalPipes = Kinds.Length };
        for (int i = 0; i < Kinds.Length; i++)
        {
            File.WriteAllBytes(Path.Combine(_dir, "organ", folder, $"{i}.wav"), Kinds[i](++seed));
            rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = $@"{folder}\{i}.wav" });
        }
        return rank;
    }

    /// <summary>
    /// Three microphones as Buckeburg: the Praestant has all three, the Subbass no DIR (its «simulated» ones load real),
    /// a noise every choice loads. Loaded once to make the cache, then opened from it as an imported organ.
    /// </summary>
    private string ImportedOrgan()
    {
        int seed = 0;
        var odf = new GoOrgan { ChurchName = "Stima", HasPedals = false };
        odf.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "Great" };
        odf.Manuals.Add(manual);
        void Stop(string name, params GoRank[] ranks)
        {
            var stop = new GoStop { Name = name, NumberOfAccessiblePipes = Kinds.Length };
            foreach (var r in ranks)
            {
                odf.Ranks.Add(r);
                stop.RankRefs.Add(new GoStopRankRef { RankNumber = odf.Ranks.Count });
            }
            manual.Stops.Add(stop);
        }
        Stop("Praestant 8", Rank("DIR - Praestant 8", "p-dir", ref seed), Rank("DIFF - Praestant 8", "p-diff", ref seed), Rank("DIST - Praestant 8", "p-dist", ref seed));
        Stop("Subbass 16", Rank("DIFF - Subbass 16", "s-diff", ref seed), Rank("DIST - Subbass 16", "s-dist", ref seed));
        Stop("Tremulant noise", Rank("Noise", "noise", ref seed));
        string path = Path.Combine(_dir, "organ", "Stima.organ");
        new OdfWriter().Write(odf, path);
        string cache = Path.Combine(_dir, "cache");
        var loaded = OrganLoader.Load(path, compression: new SampleCompression(CompressionMode.Off) { CacheFolder = cache, WholeOrganCache = true });
        Assert.True(loaded.PackWritten!.Result);
        WholeOrganPack.Find(cache, path, "Stima", out string package)!.Dispose();
        return WholeOrganPack.Unpack(package, Path.Combine(_dir, "aperti"));
    }

    public static TheoryData<string, bool, bool> Choices()
    {
        var data = new TheoryData<string, bool, bool>();
        foreach (string mics in new[] { "DIR", "DIR+DIFF", "DIR+DIFF+DIST" })
            foreach (bool full in new[] { true, false })
                foreach (bool mono in new[] { false, true })
                    data.Add(mics, full, mono);
        return data;
    }

    [Theory]
    [MemberData(nameof(Choices))]
    public void The_memory_promised_is_the_memory_the_load_takes(string mics, bool full, bool mono)
    {
        string organ = ImportedOrgan();
        var plan = MicrophoneSelection.Measure(organ, OrganLoader.ReadOdf(organ));
        Assert.NotNull(plan.Files);
        var real = mics.Split('+');
        var choice = plan.Labels.ToDictionary(l => l, l => real.Contains(l) ? MicMode.Real : MicMode.Simulated, StringComparer.Ordinal);
        var cost = new LoadCost(full, mono, 1);

        foreach (bool onDemand in new[] { false, true })
        {
            long promised = onDemand ? plan.EstimateStart(choice, cost, DemandSamples.HeadSeconds) : plan.Estimate(choice, cost);
            var odf = OrganLoader.ReadOdf(organ);
            var leftOut = MicrophoneSelection.Apply(odf, choice);
            var loaded = OrganLoader.Load(organ, odf, fullResolution: full, mono: mono, leftOut: leftOut,
                compression: new SampleCompression(CompressionMode.Off) { OnDemand = onDemand });
            try
            {
                Assert.Equal(onDemand, loaded.Demand != null);
                Assert.True(loaded.SampleBytes > 0);
                Assert.Equal(loaded.SampleBytes, promised);
            }
            finally { loaded.Demand?.Dispose(); }
        }
    }

    /// <summary>
    /// 7 Dec 2026: the loading settings page made the user wait 2.7 s on a cache, decoding whole samples to learn what
    /// the cache index already says. What the index gives must be what reading the WAVs gave.
    /// </summary>
    [Fact]
    public void The_files_described_from_the_cache_index_are_the_files_as_read_from_their_wavs()
    {
        string imported = ImportedOrgan();
        string original = Path.Combine(_dir, "organ", "Stima.organ");
        var fromWavs = MicrophoneSelection.Measure(original, OrganLoader.ReadOdf(original));
        var fromIndex = MicrophoneSelection.Measure(imported, OrganLoader.ReadOdf(imported));
        Assert.Null(fromWavs.Files);
        Assert.NotNull(fromIndex.Files);

        static List<SampledFile> Named(MicrophonePlan plan, string organ) => plan.Samples.OrderBy(s => s.Key, StringComparer.Ordinal)
            .SelectMany(s => s.Value.Files.Select(f => f with { Path = s.Key + "|" + Path.GetRelativePath(Path.GetDirectoryName(organ)!, f.Path) })).ToList();
        var expected = Named(fromWavs, original);
        Assert.Equal(6 * Kinds.Length, expected.Count);
        Assert.Contains(expected, f => f.KeepFrames > 0);
        Assert.Equal(expected, Named(fromIndex, imported));
    }

    [Fact]
    public void The_plan_kept_in_the_package_counts_as_the_plan_measured()
    {
        string imported = ImportedOrgan();
        var measured = MicrophoneSelection.Measure(imported, OrganLoader.ReadOdf(imported));
        Assert.NotNull(measured.Files);
        // Written in the background: waited for here
        string package = WholeOrganPack.PackageNextTo(imported)!;
        string stamp = KeptPlan.StampOf(imported)!;
        KeptPlan? kept = null;
        for (int i = 0; i < 200 && kept == null; i++)
        {
            using (var pack = WholeOrganPack.TryOpen(package)!) kept = KeptPlan.Read(pack, stamp);
            if (kept == null) Thread.Sleep(50);
        }
        Assert.NotNull(kept);
        using (var pack = WholeOrganPack.TryOpen(package)!) Assert.Null(KeptPlan.Read(pack, "another organ"));

        var again = MicrophoneSelection.Measure(imported, OrganLoader.ReadOdf(imported));
        Assert.Equal(measured.Labels, again.Labels);
        Assert.Equal(measured.BytesByLabel, again.BytesByLabel);
        Assert.Equal(measured.CommonBytes, again.CommonBytes);
        Assert.Equal(measured.BytesPerSampleOnDisk, again.BytesPerSampleOnDisk);
        Assert.Equal(measured.Files!.Count, again.Files!.Count);
        Assert.Equal(measured.Samples.Keys.Order(), again.Samples.Keys.Order());
        foreach (bool onDemand in new[] { false, true })
            foreach (var cost in new[] { LoadCost.Raw, new LoadCost(false, true, 1) })
            {
                var choice = measured.Complete(null);
                Assert.Equal(measured.Bytes(choice, cost, onDemand), again.Bytes(choice, cost, onDemand));
                var all = measured.Labels.ToDictionary(l => l, _ => MicMode.Real);
                Assert.Equal(measured.Bytes(all, cost, onDemand), again.Bytes(all, cost, onDemand));
            }
    }

    [Fact]
    public void On_demand_counts_the_cue_window_and_keeps_short_samples_whole()
    {
        // 24-bit stereo, 100 000 frames, cue at 60 000: half a second from the start + half a second from the cue
        var withCue = new SampleShape(100000, 48000, 2, 60000, Deep: true);
        Assert.Equal((24000 + 24000) * 2 * 3, SampleFootprint.Start(withCue, true, false));
        Assert.Equal((24000 + 24000) * 1 * 2, SampleFootprint.Start(withCue, false, true));
        // Shorter than twice the start: kept whole
        var shortOne = new SampleShape(30000, 48000, 1, -1, Deep: false);
        Assert.Equal(30000 * 2, SampleFootprint.Start(shortOne, true, false));
        // Cue near the end: only what is left after it
        var lateCue = new SampleShape(70001, 48000, 1, 69000, Deep: false);
        Assert.Equal((24000 + 1001) * 2, SampleFootprint.Start(lateCue, true, false));
    }
}
