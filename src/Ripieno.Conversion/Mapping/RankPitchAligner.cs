using System.Collections.Concurrent;
using Ripieno.Core.Audio;
using Ripieno.Core.Models.Common;
using Ripieno.Core.Models.Hw;
using Ripieno.Core.Pitch;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// Where samples whose XML gives only their key (pitch method 3) really sound. Composite sets from
/// the Hauptwerk Custom Organ Design Module mix ranks recorded on several organs, each at its own
/// pitch and in its own temperament; Hauptwerk measures every sample and plays it on its tempered
/// note, so GrandOrgue gets an offset for every pipe:
/// 1. each rank: the median of a few samples, searched wide (±450 cents, a=392 to a=490);
/// 2. each recording (the first folder of the sample files, "Zwolle/"...): the median of its ranks.
///    A mutation can read wrong in step 1 (a Tierce as the key a major third up, a Larigot a minor
///    third up) but the principals and flutes of the same recording outnumber it;
/// 3. a rank far from its recording is measured again near the recording's pitch;
/// 4. each pipe: searched within ±50 cents of its rank, so every note lands on equal temperament.
/// A mutation is measured on the key it is drawn on, so a pure Tierce stays 14 cents below the
/// tempered third, a pure Quint 2 cents above the tempered fifth.
/// </summary>
public class RankPitchAligner
{
    private const int ProbesPerRank = 15;
    private const double MinAgreement = 0.6;
    private const double AgreementCents = 40;
    private const double RankRangeCents = 100;
    private const double PipeRangeCents = 50;
    /// <summary>Ranks off by at least this are listed at the end of the conversion (another organ pitch).</summary>
    public const double ReportedOffsetCents = 20;

    private readonly SamplePitchDetector _detector = new();
    private readonly IPitchCalculator _pitchCalc = new PitchCalculator();
    private readonly Dictionary<int, double> _rankOffsets = new();   // HW RankID -> cents
    private readonly ConcurrentDictionary<(string, double), double?> _measured = new(); // filled from several threads
    private readonly HashSet<string> _alignedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _sharedOffsets = new(StringComparer.Ordinal); // perspective group + pipe -> cents

    /// <summary>Samples tuned one by one.</summary>
    public int AlignedPipes => _alignedFiles.Count;

    private record Probe(string Path, double HintHz, string Source);

    private record RankMeasure(int RankId, string Name, string Source, List<Probe> Probes, double? Median, int Agreeing, int Measured);

    /// <summary>Measures every rank a stop plays; the pipes are measured later, one by one.</summary>
    public void MeasureRanks(ConversionContext context, CancellationToken ct = default)
    {
        var graph = context.HwGraph;
        var firstLayer = graph.GetObjectsByType("Pipe_SoundEngine01_Layer")
            .GroupBy(l => Attr(l, "PipeID", "b")).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Id).First());
        var firstAttack = graph.GetObjectsByType("Pipe_SoundEngine01_AttackSample")
            .GroupBy(a => Attr(a, "LayerID", "b")).ToDictionary(g => g.Key, g => g.OrderBy(a => a.Id).First());
        var pipesByRank = graph.GetObjectsByType("Pipe_SoundEngine01")
            .GroupBy(p => Attr(p, "RankID", "b")).ToDictionary(g => g.Key, g => g.ToList());
        var playedRanks = graph.GetObjectsByType("StopRank").Select(sr => Attr(sr, "RankID", "d")).ToHashSet();

        var probed = new List<(HwObject Rank, List<Probe> Probes)>();
        foreach (var rank in graph.GetObjectsByType("Rank").Where(r => playedRanks.Contains(r.Id)).OrderBy(r => r.Id))
        {
            ct.ThrowIfCancellationRequested();
            if (!pipesByRank.TryGetValue(rank.Id, out var pipes)) continue;
            var probes = new List<Probe>();
            foreach (var pipe in pipes.OrderBy(p => Attr(p, "NormalMIDINoteNumber", "d", 60)))
            {
                if (Attr(pipe, "Pitch_Tempered_BaseTuningSchemeCode", "e") != 0) continue; // detuned on purpose
                if (!firstLayer.TryGetValue(pipe.Id, out var layer) || !firstAttack.TryGetValue(layer.Id, out var attack)) continue;
                var sample = graph.GetObject("Sample", Attr(attack, "SampleID", "c"));
                var probe = sample == null ? null : ProbeOf(sample, context);
                if (probe != null) probes.Add(probe);
            }
            if (probes.Count > 0) probed.Add((rank, probes));
        }

        // The ranks are measured on every core, then kept in their order
        var ranks = new RankMeasure[probed.Count];
        Parallel.For(0, probed.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var (rank, probes) = probed[i];
            var spread = Spread(probes);
            var (median, agreeing, measured) = MeasureMedian(spread, 0, SamplePitchDetector.SearchRangeCents);
            string name = rank.GetString("Name") ?? rank.GetString("b") ?? $"Rank {rank.Id}";
            ranks[i] = new RankMeasure(rank.Id, name, probes[0].Source, spread, median, agreeing, measured);
        });

        var sourcePitch = ranks.Where(r => r.Median != null).GroupBy(r => r.Source)
            .ToDictionary(g => g.Key, g => Median(g.Select(r => r.Median!.Value).ToList()));

        foreach (var rank in ranks)
        {
            double? offset = rank.Median;
            int agreeing = rank.Agreeing, measured = rank.Measured;
            bool hasSource = sourcePitch.TryGetValue(rank.Source, out double source);
            if (hasSource && (offset == null || Math.Abs(offset.Value - source) > RankRangeCents))
            {
                string first = offset == null ? "not measurable" : $"{offset.Value:+0;-0} cents";
                (offset, agreeing, measured) = MeasureMedian(rank.Probes, source, RankRangeCents);
                context.LogInfo($"Rank '{rank.Name}': read {first} but its recording ('{rank.Source}') is at {source:+0;-0}, " +
                                $"measured again near it: {(offset == null ? "not measurable" : $"{offset.Value:+0.0;-0.0} cents")}");
            }
            if (offset == null)
            {
                context.LogInfo($"Rank '{rank.Name}': sample pitch not measurable reliably, left as stated");
                continue;
            }

            double cents = Math.Round(offset.Value, 1);
            _rankOffsets[rank.RankId] = cents;
            context.LogInfo($"Rank '{rank.Name}': samples sound {cents:+0.0;-0.0} cents from their stated pitch " +
                            $"({agreeing}/{measured} measured samples agree), each pipe tuned");
            if (Math.Abs(cents) >= ReportedOffsetCents)
                context.PitchCorrections.Add(new RankPitchCorrection(rank.Name, cents, measured));
        }
    }

    /// <summary>
    /// Cents a pipe's sample sounds from its stated note (MIDI note × harmonic/8), for
    /// <see cref="PipePitchContext.MeasuredSampleOffsetCents"/>: measured near its rank's pitch, the
    /// rank's pitch when it cannot be, 0 when its rank was not measured.
    /// </summary>
    /// <param name="shareKey">
    /// Identifies the physical pipe across its microphone perspectives: the first perspective measured sets the
    /// offset, the others take it (each recording measured on its own, they came out a cent or two apart and beat).
    /// </param>
    public double PipeOffset(HwObject hwPipe, int sampleMidiNote, int sampleHarmonic, string fullSamplePath, string? shareKey = null)
    {
        if (shareKey != null && _sharedOffsets.TryGetValue(shareKey, out double shared)) return shared;
        double cents = OwnOffset(hwPipe, sampleMidiNote, sampleHarmonic, fullSamplePath);
        if (shareKey != null) _sharedOffsets[shareKey] = cents;
        return cents;
    }

    private double OwnOffset(HwObject hwPipe, int sampleMidiNote, int sampleHarmonic, string fullSamplePath)
    {
        if (!_rankOffsets.TryGetValue(Attr(hwPipe, "RankID", "b"), out double rankCents)) return 0;
        if (sampleMidiNote <= 0 || string.IsNullOrEmpty(fullSamplePath)) return rankCents;

        double centre = PipeCentre(sampleMidiNote, sampleHarmonic, rankCents);
        double? hz = MeasurePipe(fullSamplePath, centre);
        if (hz is not > 0) return rankCents;

        _alignedFiles.Add(fullSamplePath);
        return Math.Round(rankCents + 1200 * Math.Log2(hz.Value / centre), 1);
    }

    /// <summary>
    /// Measures a pipe's sample ahead of <see cref="PipeOffset"/>, with the same arguments; safe to
    /// call from several threads, so all the samples can be measured on every core first.
    /// </summary>
    public void Prefetch(HwObject hwPipe, int sampleMidiNote, int sampleHarmonic, string fullSamplePath)
    {
        if (!_rankOffsets.TryGetValue(Attr(hwPipe, "RankID", "b"), out double rankCents)) return;
        if (sampleMidiNote <= 0 || string.IsNullOrEmpty(fullSamplePath)) return;
        MeasurePipe(fullSamplePath, PipeCentre(sampleMidiNote, sampleHarmonic, rankCents));
    }

    private double PipeCentre(int sampleMidiNote, int sampleHarmonic, double rankCents) =>
        HintHz(sampleMidiNote, sampleHarmonic) * Math.Pow(2, rankCents / 1200);

    private double? MeasurePipe(string fullSamplePath, double centre) =>
        _measured.GetOrAdd((fullSamplePath, Math.Round(centre, 3)), _ => _detector.Detect(fullSamplePath, centre, PipeRangeCents));

    private Probe? ProbeOf(HwObject sample, ConversionContext context)
    {
        if (Attr(sample, "Pitch_SpecificationMethodCode", "d") != (int)PitchSpecificationMethod.FromAttributes) return null;
        int note = Attr(sample, "Pitch_NormalMIDINoteNumber", "f");
        if (note <= 0) return null;
        string path = Steps.BuildStopsStep.ResolveFullSamplePath(Steps.BuildStopsStep.ResolveSamplePath(sample, context), context);
        if (string.IsNullOrEmpty(path)) return null;
        return new Probe(path, HintHz(note, Attr(sample, "Pitch_RankBasePitch64ftHarmonicNum", "e", 8)), SourceOf(sample));
    }

    /// <summary>The recording a sample comes from: its package and the first folder of its file name.</summary>
    private static string SourceOf(HwObject sample)
    {
        string file = sample.GetString("SampleFilename") ?? sample.GetString("c") ?? "";
        int slash = file.IndexOfAny(new[] { '/', '\\' });
        return $"{Attr(sample, "InstallationPackageID", "b")}/{(slash > 0 ? file[..slash] : "")}";
    }

    private double HintHz(int midiNote, int harmonic) =>
        _pitchCalc.MidiToFrequency(midiNote) * (harmonic > 0 ? harmonic : 8) / 8.0;

    private static List<Probe> Spread(List<Probe> probes)
    {
        int n = Math.Min(ProbesPerRank, probes.Count);
        return Enumerable.Range(0, n).Select(i => probes[n == 1 ? 0 : i * (probes.Count - 1) / (n - 1)]).ToList();
    }

    /// <summary>Median offset of the probes from their hints, searched ±range around hint+centre; null when they disagree.</summary>
    private (double? Median, int Agreeing, int Measured) MeasureMedian(List<Probe> probes, double centreCents, double rangeCents)
    {
        var offsets = new List<double>();
        foreach (var probe in probes)
        {
            double centre = probe.HintHz * Math.Pow(2, centreCents / 1200);
            double? hz = _detector.Detect(probe.Path, centre, rangeCents);
            if (hz is > 0) offsets.Add(1200 * Math.Log2(hz.Value / probe.HintHz));
        }
        if (offsets.Count == 0 || offsets.Count < Math.Min(3, probes.Count)) return (null, 0, offsets.Count);
        double median = Median(offsets);
        int agreeing = offsets.Count(o => Math.Abs(o - median) <= AgreementCents);
        return agreeing < offsets.Count * MinAgreement ? (null, agreeing, offsets.Count) : (median, agreeing, offsets.Count);
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }

    private static int Attr(HwObject obj, string fullName, string code, int defaultVal = 0)
        => obj.GetInt(fullName, obj.GetInt(code, defaultVal));
}
