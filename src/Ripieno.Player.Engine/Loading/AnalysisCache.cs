using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// The per-sample measures of an organ (<see cref="ReleaseExtension"/> decays, <see cref="LoopSmoothing"/> crossfades)
/// kept in the organ's cache folder (28 Oct 2026: they walk every sample at every load). Each one is stored under its
/// pipe and section and given back only when the sample still has the same frames, tail and loops; the rest is measured
/// as before and added. Read again from scratch when the .organ changes or the measures do (<see cref="Version"/>).
/// </summary>
public static class AnalysisCache
{
    /// <summary>Raised whenever ReleaseExtension or LoopSmoothing measure differently.</summary>
    private const int Version = 2;
    private const string FileName = "analisi.json";

    internal sealed record Release(int Frames, bool Tail, float Decay);
    internal sealed record Loop(int Frames, bool Tail, int[] Crossfades);
    internal sealed record Measures(Dictionary<string, Release> Releases, Dictionary<string, Loop> Loops);

    /// <summary>What <see cref="Restore"/> found: the sections it filled and what to write back afterwards.</summary>
    public sealed class Restored
    {
        internal readonly HashSet<ReleaseSection> Releases = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<string, Release> StoredReleases = [];
        internal Dictionary<string, Loop> StoredLoops = [];
        public int Count => Releases.Count + FromSamples.Count + LoopsRestored + LoopsFromSamples;
        internal int LoopsRestored;
        internal int LoopsFromSamples;

        /// <summary>Releases whose decay was measured when their sample was imported (<see cref="RestoreFromSamples"/>): written with the others, as the loops are.</summary>
        internal readonly HashSet<ReleaseSection> FromSamples = new(ReferenceEqualityComparer.Instance);

        /// <summary>True when the release's decay came from the cache.</summary>
        public bool Has(ReleaseSection release) => Releases.Contains(release) || FromSamples.Contains(release);
    }

    /// <param name="baked">The tuning the samples were baked for (Sound.Baking), null when they are as recorded: its measures are in a file of their own.</param>
    public static string? PathFor(string? cacheRoot, string organPath, string? baked = null) => OrganMeasureFile.PathFor(cacheRoot, organPath,
        baked == null ? FileName : $"analisi-cotta-{Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(baked)))[..10]}.json");

    private static string Key(int pipe, int section) => $"{pipe}/{section}";

    /// <summary>Puts the stored measures back on the samples that still match; never fails (a miss measures again).</summary>
    public static Restored Restore(string? path, string organPath, OrganSound sound)
    {
        var restored = new Restored();
        var entry = OrganMeasureFile.Read<Measures>(path, organPath, Version);
        if (entry is not { Releases: not null, Loops: not null }) return restored;
        restored.StoredReleases = entry.Releases;
        restored.StoredLoops = entry.Loops;
        for (int p = 0; p < sound.Pipes.Length; p++)
        {
            if (sound.Pipes[p] is not { } pipe) continue;
            for (int r = 0; r < pipe.Releases.Length; r++)
            {
                var release = pipe.Releases[r];
                if (entry.Releases.TryGetValue(Key(p, r), out var stored) && stored.Frames == release.Sample.Frames && stored.Tail == (release.Sample.Tail != null))
                {
                    release.ExtensionDecay = stored.Decay;
                    restored.Releases.Add(release);
                }
            }
            for (int a = 0; a < pipe.Attacks.Length; a++)
            {
                var sample = pipe.Attacks[a].Sample;
                if (sample.LoopCrossfades != null || sample.Loops.Count == 0) continue;
                if (entry.Loops.TryGetValue(Key(p, a), out var stored) && stored.Frames == sample.Frames
                    && stored.Tail == (sample.Tail != null) && stored.Crossfades.Length == sample.Loops.Count)
                {
                    sample.LoopCrossfades = stored.Crossfades;
                    restored.LoopsRestored++;
                }
            }
        }
        if (restored.Releases.Count > 0 || restored.LoopsRestored > 0) sound.Remeasured();
        return restored;
    }

    /// <summary>
    /// Writes the measures of every loaded sample, keeping those of pipes not loaded this time (other microphones);
    /// skipped when nothing new was measured.
    /// </summary>
    public static void Save(string? path, string organPath, OrganSound sound, Restored restored)
    {
        if (path == null) return;
        var releases = new Dictionary<string, Release>(restored.StoredReleases);
        var loops = new Dictionary<string, Loop>(restored.StoredLoops);
        bool changed = false;
        for (int p = 0; p < sound.Pipes.Length; p++)
        {
            if (sound.Pipes[p] is not { } pipe) continue;
            // ReleaseExtension leaves the noises alone
            if (pipe.NoiseKind == Ripieno.Core.Models.Go.GoNoiseKind.None)
                for (int r = 0; r < pipe.Releases.Length; r++)
                {
                    var release = pipe.Releases[r];
                    if (restored.Releases.Contains(release)) continue;
                    releases[Key(p, r)] = new Release(release.Sample.Frames, release.Sample.Tail != null, release.ExtensionDecay);
                    changed = true;
                }
            for (int a = 0; a < pipe.Attacks.Length; a++)
            {
                var sample = pipe.Attacks[a].Sample;
                if (sample.LoopCrossfades == null) continue;
                var loop = new Loop(sample.Frames, sample.Tail != null, sample.LoopCrossfades);
                if (loops.TryGetValue(Key(p, a), out var old) && old.Frames == loop.Frames && old.Tail == loop.Tail && old.Crossfades.SequenceEqual(loop.Crossfades)) continue;
                loops[Key(p, a)] = loop;
                changed = true;
            }
        }
        if (changed) OrganMeasureFile.Write(path, organPath, Version, new Measures(releases, loops));
    }

    // ---------------------------------------------------------------- measured at import, sample by sample

    /// <summary>The measure of the package that holds them (<see cref="WholeOrganPack.SampleMeasure"/>).</summary>
    public const string SampleMeasuresName = "misure-campioni.json";

    /// <summary>What is measured of a sample alone: the decay of its release, the crossfades of its loops (null without loops).</summary>
    internal sealed record SampleMeasure(int Frames, float Decay, int[]? Crossfades);

    private sealed record SampleMeasures(int Version, Dictionary<string, SampleMeasure> Samples);

    /// <summary>
    /// What an import keeps of a sample it has just decoded (25 Dec 2026): the decay of its release, were a pipe to play it
    /// as one, and the crossfades of its loops. Before, the first load decoded every sample of the organ again only to
    /// measure these.
    /// </summary>
    internal static SampleMeasure MeasuredAtImport(SampleData sample) =>
        new(sample.Frames, ReleaseExtension.Measure(sample, ReleaseExtension.StartOf(sample)), sample.Loops.Count > 0 ? LoopSmoothing.Measure(sample) : null);

    internal static byte[] PackSampleMeasures(IReadOnlyDictionary<string, SampleMeasure> samples) =>
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new SampleMeasures(Version, new Dictionary<string, SampleMeasure>(samples)));

    /// <summary>The measures by sample key; none when there are none or ReleaseExtension or LoopSmoothing measure differently since.</summary>
    internal static Dictionary<string, SampleMeasure> UnpackSampleMeasures(byte[]? bytes)
    {
        var samples = new Dictionary<string, SampleMeasure>(StringComparer.OrdinalIgnoreCase);
        if (bytes == null) return samples;
        try
        {
            if (System.Text.Json.JsonSerializer.Deserialize<SampleMeasures>(bytes) is { Samples: not null } kept && kept.Version == Version)
                foreach (var (key, measure) in kept.Samples)
                    if (measure != null) samples[key] = measure;
        }
        catch (System.Text.Json.JsonException) { }
        return samples;
    }

    /// <summary>
    /// Gives the releases and the loops <see cref="Restore"/> did not find what the import measured (<paramref name="stored"/>:
    /// by sample, null when the package has nothing of it), when the sample is the same, whole (no tail kept as Opus), and
    /// the release starts where the import took it to.
    /// </summary>
    internal static void RestoreFromSamples(Restored restored, OrganSound sound, Func<SampleData, SampleMeasure?> stored)
    {
        int loops = restored.LoopsFromSamples;
        SampleMeasure? Kept(SampleData sample) => sample.Tail == null && stored(sample) is { } kept && kept.Frames == sample.Frames ? kept : null;
        foreach (var pipe in sound.Pipes)
        {
            if (pipe == null) continue;
            // (ReleaseExtension leaves the noises alone)
            if (pipe.NoiseKind == Ripieno.Core.Models.Go.GoNoiseKind.None)
                foreach (var release in pipe.Releases)
                {
                    if (restored.Has(release) || release.Start != ReleaseExtension.StartOf(release.Sample) || Kept(release.Sample) is not { } kept) continue;
                    release.ExtensionDecay = kept.Decay;
                    restored.FromSamples.Add(release);
                }
            foreach (var attack in pipe.Attacks)
            {
                var sample = attack.Sample;
                if (sample.LoopCrossfades != null || sample.Loops.Count == 0) continue;
                if (Kept(sample) is not { Crossfades: { } crossfades } || crossfades.Length != sample.Loops.Count) continue;
                sample.LoopCrossfades = crossfades;
                restored.LoopsFromSamples++;
            }
        }
        if (restored.FromSamples.Count > 0 || restored.LoopsFromSamples > loops) sound.Remeasured();
    }

    // ---------------------------------------------------------------- the analysis of the whole set

    /// <summary>Raised whenever SampleSetAnalyzer measures differently.</summary>
    private const int SetVersion = 1;
    private const string SetFileName = "insieme.json";

    public static string? SetPathFor(string? cacheRoot, string organPath) => OrganMeasureFile.PathFor(cacheRoot, organPath, SetFileName);

    /// <summary>
    /// The analysis of the set for this way of loading (<see cref="SampleSetAnalyzer.Shape"/>), measured when it is not
    /// kept yet (7 Dec 2026: taken again at every load it decoded 128 samples of an organ read on demand, most of the
    /// time of the analysis). One measure is kept for every way of loading used, the others stay.
    /// </summary>
    public static SampleSetAnalysis SetAnalysis(string? path, string organPath, OrganSound sound, int? cores = null)
    {
        string shape = SampleSetAnalyzer.Shape(sound);
        var kept = OrganMeasureFile.Read<Dictionary<string, SampleSetAnalysis>>(path, organPath, SetVersion);
        if (kept != null && kept.TryGetValue(shape, out var known)) return SampleSetAnalyzer.Refreshed(known, sound);
        var measured = SampleSetAnalyzer.Analyze(sound, cores);
        if (path != null)
        {
            kept ??= [];
            kept[shape] = measured;
            OrganMeasureFile.Write(path, organPath, SetVersion, kept);
        }
        return measured;
    }
}
