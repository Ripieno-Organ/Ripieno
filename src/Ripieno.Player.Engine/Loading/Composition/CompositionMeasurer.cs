using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Ripieno.Core.Audio;
using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Engine.Loading.Composition;

/// <summary>
/// Measures what a composition needs to sound as one organ (28 Nov 2026): the natural pitch and the steady level of every
/// sample its stops play (one microphone per group: the twins are the same pipes), and for each source the pitch of A it
/// stands on and the level of its reference principal. Read from the caches, nothing written to them; what is measured
/// once stays in the composition (<see cref="OrganComposition.Measures"/>).
/// </summary>
public static class CompositionMeasurer
{
    private static readonly Regex PrincipalWords = new(@"princip|prestant|praestant|diapason|montre|prinzipal|principal|octava? 8",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Seconds of the steady part measured.</summary>
    private const double WindowSeconds = 1.2;

    /// <summary>Seconds measured for pipes under A3 (220 Hz).</summary>
    private const double LowWindowSeconds = 3.0;

    /// <summary>Keys of the reference principal measured (C3 - C5): its level is the level of the source.</summary>
    private const int ReferenceLow = 48, ReferenceHigh = 72;

    /// <summary>
    /// Measures what is not measured yet and works out the sources. <paramref name="composed"/> is the composition opened as a
    /// package (it reads the composed keys). Reports the fraction done.
    /// </summary>
    public static void Measure(OrganComposition c, BuiltOrgan built, IReadOnlyDictionary<string, SourceOrgan> sources, WholeOrganPack composed,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var wanted = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in built.Ranks.Where(r => r.Measured == null || r.Measured == r))
            foreach (var (i, key) in r.Keys)
                wanted.TryAdd(key, CompositionBuilder.ExpectedHz(r.Rank, i));
        var references = new Dictionary<string, List<(string Key, double Hz, double GainDb, double TuningCents)>>();
        var referenceNames = new Dictionary<string, string>();
        var referenceMics = new Dictionary<string, int>();
        foreach (var src in sources.Values)
        {
            var pipes = ReferencePipes(src, out string name, out int mics);
            referenceMics[src.Id] = mics;
            references[src.Id] = pipes;
            foreach (var p in pipes) wanted.TryAdd(p.Key, p.Hz);
            referenceNames[src.Id] = name;
        }
        var todo = wanted.Where(w => !c.Measures.ContainsKey(w.Key)).ToList();
        var found = new ConcurrentDictionary<string, SampleMeasure>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        var detector = new SamplePitchDetector();
        Parallel.ForEach(todo, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, w =>
        {
            if (MeasureSample(composed, w.Key, w.Value, detector) is { } m) found[w.Key] = m;
            int n = Interlocked.Increment(ref done);
            if (n % 16 == 0) progress?.Report(n / (double)Math.Max(1, todo.Count));
        });
        foreach (var (k, m) in found) c.Measures[k] = m;
        progress?.Report(1);

        foreach (var src in sources.Values)
        {
            var cents = new List<double>();
            var levels = new List<double>();
            foreach (var r in built.Ranks.Where(r => r.Source == src.Id && (r.Measured == null || r.Measured == r) && !r.Celeste && !r.NoPitch))
            {
                // Each rank counts once, by what is left of its median once its true footage is taken away
                if (CompositionBuilder.RankFootage(c, r) is { } f) cents.Add(f.Residual);
                for (int i = 0; i < r.Rank.Pipes.Count; i++)
                {
                    int midi = r.Rank.FirstMidiNoteNumber + i;
                    if (!r.Pedal && midi >= ReferenceLow && midi <= ReferenceHigh && c.Measures.TryGetValue(r.Rank.Pipes[i].SamplePath, out var lm) && !double.IsNaN(lm.Db))
                        levels.Add(lm.Db + r.Rank.Gain + r.Rank.Pipes[i].Gain);
                }
            }
            var refPipes = references[src.Id];
            var refLevels = refPipes.Where(p => c.Measures.TryGetValue(p.Key, out var m) && !double.IsNaN(m.Db)).Select(p => c.Measures[p.Key].Db + p.GainDb).ToList();
            if (cents.Count == 0)
                foreach (var p in refPipes)
                    if (c.Measures.TryGetValue(p.Key, out var m) && m.Hz > 0) cents.Add(1200 * Math.Log2(m.Hz / p.Hz) + p.TuningCents);
            double pitch = Median(cents) ?? 0;
            // the reference is measured on one microphone, but every microphone of it plays: NEOCLASSIC's three summed came out
            // ~5 dB over a one-microphone organ aligned on the same number (29 Nov 2026); summed as power
            double level = (Median(refLevels) is double one ? one + 10 * Math.Log10(Math.Max(1, referenceMics[src.Id])) : (double?)null)
                ?? Median(levels) ?? double.NaN;
            string what = refLevels.Count > 0 ? referenceNames[src.Id] : L.T("i registri scelti");
            c.SourceMeasures[src.Id] = new SourceMeasure(Math.Round(pitch, 1), Math.Round(level, 2), what);
        }
    }

    private static double? Median(List<double> values)
    {
        if (values.Count == 0) return null;
        values.Sort();
        return values[values.Count / 2];
    }

    /// <summary>
    /// The pipes C3-C5 of the organ's principal 8' (the manual with the most stops first), on its closest microphone, with
    /// the gain its organ gives them; none when the organ has no stop by that name. A principal 8' of any manual comes before
    /// the other principals, and noises are not stops (22 Dec 2026: Giubiasco keeps its noises on the Positivo, whose only
    /// principal is a 2' written as an 8': 20 dB under the real one, its stops came out that much too loud).
    /// </summary>
    private static List<(string Key, double Hz, double GainDb, double TuningCents)> ReferencePipes(SourceOrgan src, out string name, out int mics)
    {
        name = "";
        mics = 1;
        var o = src.Odf;
        var principals = Enumerable.Range(0, o.Manuals.Count).Where(m => !src.IsPedal(m))
            .Select(m => o.Manuals[m].Stops.Where(s => !GoNoise.IsNoise(s)).ToList()).OrderByDescending(stops => stops.Count)
            .SelectMany(stops => stops.Where(s => PrincipalWords.IsMatch(s.Name))).OrderBy(s => s.Name.Contains('8') ? 0 : 1);
        foreach (var stop in principals)
        {
            foreach (var link in src.Ranks.LinksOf(stop))
            {
                if (src.MeasuredTwin.TryGetValue(link.RankIndex, out int twin) && twin != link.RankIndex) continue;
                var eff = src.Ranks.Ranks[link.RankIndex];
                if (eff.Rank.HarmonicNumber != 8) break;
                var chest = eff.Rank.WindchestGroupIndex >= 1 && eff.Rank.WindchestGroupIndex <= o.WindchestGroups.Count ? o.WindchestGroups[eff.Rank.WindchestGroupIndex - 1] : null;
                static double Db(float a) => a > 0 ? 20 * Math.Log10(a / 100.0) : -60;
                double gain = eff.Rank.Gain + Db(eff.Rank.AmplitudeLevel) + o.Gain + Db(o.AmplitudeLevel) + (chest == null ? 0 : chest.Gain + Db(chest.AmplitudeLevel));
                double tuning = eff.Rank.PitchTuning + eff.Rank.PitchCorrection + o.PitchTuning + o.PitchCorrection + (chest == null ? 0 : chest.PitchTuning + chest.PitchCorrection);
                var list = new List<(string, double, double, double)>();
                for (int p = 0; p < eff.Rank.Pipes.Count; p++)
                {
                    var pipe = eff.Rank.Pipes[p];
                    int midi = eff.FirstMidiNote + p;
                    if (pipe.IsDummy || pipe.IsReference || midi < ReferenceLow || midi > ReferenceHigh) continue;
                    int h = pipe.HarmonicNumber > 0 ? pipe.HarmonicNumber : 8;
                    list.Add((src.KeyOf(pipe.SamplePath), 440 * Math.Pow(2, (midi - 69) / 12.0) * h / 8.0, gain + pipe.Gain,
                        tuning + pipe.PitchTuning + pipe.PitchCorrection));
                }
                if (list.Count >= 4)
                {
                    name = stop.Name;
                    // the microphones of this rank: the stop's ranks that are twins of it
                    var links = src.Ranks.LinksOf(stop).ToList();
                    mics = Math.Max(1, links.Count(l => l.RankIndex == link.RankIndex
                        || (src.MeasuredTwin.TryGetValue(l.RankIndex, out int t) && t == link.RankIndex)));
                    return list;
                }
                break;
            }
        }
        return [];
    }

    /// <summary>Whether <paramref name="pack"/> has a recording long enough to be a pipe: not missing, not unreadable, not the placeholder of a console made without its sounds.</summary>
    internal static bool IsPipe(WholeOrganPack pack, string key, out SampleShape shape) =>
        pack.Shape(key, out shape) && shape.Rate > 0 && shape.Frames >= shape.Rate / 4;

    /// <summary>
    /// The natural pitch (searched near <paramref name="hintHz"/>, ±450 cents: A = 415 and 465 both fall in) and the level of
    /// the steady part of a sample: from its first loop, or past the attack.
    /// </summary>
    internal static SampleMeasure? MeasureSample(WholeOrganPack pack, string key, double hintHz, SamplePitchDetector detector)
    {
        if (!IsPipe(pack, key, out var shape)) return null;
        int frames = shape.Frames, rate = shape.Rate;
        // Low pipes need a longer window for the same precision (fewer periods a second)
        int want = (int)(rate * (hintHz < 220 ? LowWindowSeconds : WindowSeconds));
        // The loops are known only once read: read enough for a window past the attack, then place it
        int read = Math.Min(frames, (int)(rate * 0.6) + want + rate);
        var data = pack.ReadStart(key, fullResolution: false, mono: true, read, out _);
        if (data == null || data.Channels != 1) return null;
        int have = data.Data.Length;
        int start = data.Loops.Count > 0 && data.Loops[0].Start < have - rate / 4 ? data.Loops[0].Start : Math.Min((int)(rate * 0.6), have / 3);
        int length = Math.Min(want, have - start);
        if (length < rate / 5) { start = have / 3; length = have - start; }
        if (length < 2048) return null;
        var window = new float[length];
        double sum = 0;
        for (int i = 0; i < length; i++)
        {
            float v = data.Data[start + i] / 32768f;
            window[i] = v;
            sum += v * (double)v;
        }
        double db = sum > 0 ? 10 * Math.Log10(sum / length) : -120;
        double hz = detector.Detect(window, rate, hintHz) ?? 0;
        return new SampleMeasure(Math.Round(hz, 3), Math.Round(db, 2));
    }
}
