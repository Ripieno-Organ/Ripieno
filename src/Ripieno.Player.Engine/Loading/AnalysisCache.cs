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
        public int Count => Releases.Count + LoopsRestored;
        internal int LoopsRestored;

        /// <summary>True when the release's decay came from the cache.</summary>
        public bool Has(ReleaseSection release) => Releases.Contains(release);
    }

    public static string? PathFor(string? cacheRoot, string organPath) => OrganMeasureFile.PathFor(cacheRoot, organPath, FileName);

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
                    if (restored.Has(release)) continue;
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
    public static SampleSetAnalysis SetAnalysis(string? path, string organPath, OrganSound sound)
    {
        string shape = SampleSetAnalyzer.Shape(sound);
        var kept = OrganMeasureFile.Read<Dictionary<string, SampleSetAnalysis>>(path, organPath, SetVersion);
        if (kept != null && kept.TryGetValue(shape, out var known)) return SampleSetAnalyzer.Refreshed(known, sound);
        var measured = SampleSetAnalyzer.Analyze(sound);
        if (path != null)
        {
            kept ??= [];
            kept[shape] = measured;
            OrganMeasureFile.Write(path, organPath, SetVersion, kept);
        }
        return measured;
    }
}
