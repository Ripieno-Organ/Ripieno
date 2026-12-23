using System.Globalization;
using System.Text;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// How one microphone hears the organ, against the reference (the closest one) for the others.
/// </summary>
/// <param name="Pipes">Pipes measured in this microphone.</param>
/// <param name="LevelDb">Loudness of the sustained sound against the reference, as recorded (the gains of the ODF left out).</param>
/// <param name="DelayMs">How much later the sound arrives than in the reference.</param>
/// <param name="StereoCorrelation">Median L/R correlation of the sustained sound (1 = mono).</param>
/// <param name="EqDb">Timbre against the reference, per third-octave band (<see cref="PerspectiveAnalyzer.BandCentres"/>), the overall level taken out.</param>
/// <param name="DecaySeconds">Median time of the releases to fall 60 dB.</param>
/// <param name="OctaveDecaySeconds">The same per octave band (<see cref="PerspectiveAnalyzer.OctaveCentres"/>); 0 where not measured.</param>
/// <param name="RoomDb">Energy of the release after its first 100 ms against the first 100 ms: how much room the microphone hears.</param>
/// <param name="DelayReliable">False when the onsets disagreed too much between the pipes (files trimmed by hand): <see cref="DelayMs"/> is then 0.</param>
/// <param name="ReverberantShare">Share of the sustained sound that is room (0..1): the room still ringing when the release starts,
/// against the sustained level. NaN when not measured.</param>
/// <param name="RoomOctaves">Mean power per octave band 50-150 ms after the release, as recorded; null when not measured.</param>
/// <param name="SustainOctaves">Mean power of the sustained sound per octave band, same units; null when not measured.</param>
public sealed record PerspectiveMeasure(string Label, int Pipes, double LevelDb, double DelayMs, double StereoCorrelation,
    double[] EqDb, double DecaySeconds, double[] OctaveDecaySeconds, double RoomDb, bool DelayReliable = true, double ReverberantShare = double.NaN,
    double[]? RoomOctaves = null, double[]? SustainOctaves = null);

/// <summary>The measures of a family of stops (all, pedal, reeds, flues), one per microphone.</summary>
public sealed record PerspectiveFamily(string Name, int Groups, IReadOnlyList<PerspectiveMeasure> Measures);

/// <summary>
/// Level of a rank around one measured pipe (0-based, in the rank) against the reference microphone's rank, dB: the energies
/// of that pipe and of the measured ones beside it, summed (one pipe alone through a room is a lottery).
/// </summary>
/// <param name="ThroughDb">
/// What the organ's one timbre and level for this microphone (<see cref="PerspectiveMeasure.EqDb"/> and LevelDb) make of the
/// reference's recording of the same pipes, dB against it: the level the simulation gives there before any trim. Null when
/// not measured.
/// </param>
public sealed record PipeLevel(int Pipe, double Db, double? ThroughDb = null);

/// <summary>What the microphones of a multi-microphone set differ in, measured from its own samples.</summary>
public sealed record PerspectiveProfile(string Reference, IReadOnlyList<string> Labels, int Groups, PerspectiveFamily All,
    IReadOnlyList<PerspectiveFamily> Families)
{
    /// <summary>
    /// Level of each rank as recorded against the reference microphone's rank of the same stop, along its compass (key: rank
    /// index; absent when the stop has no reference microphone or was not measured). The families say how the microphones
    /// differ on the whole organ; the stops do not all keep that difference, nor does a stop from its bass to its treble
    /// (20 Nov 2026: NEOCLASSIC ranks from -9.7 to +9.4 dB against their reference, Buckeburg -2.7 to +6.3; one division
    /// 4 dB low with the simulated microphones, another right), see <see cref="MicrophoneSimulator.FeedTrims"/>.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<PipeLevel>> RankLevels { get; init; } = new Dictionary<int, IReadOnlyList<PipeLevel>>();

    /// <summary>The lines written in the audio log.</summary>
    public string ToLogText()
    {
        var ci = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.Append(ci, $"microfoni: {Groups} registri registrati con {string.Join(", ", Labels)}; riferimento {Reference} (quello che sente meno sala)");
        foreach (var family in Families.Prepend(All))
        {
            text.AppendLine();
            text.Append(ci, $"  {family.Name} ({family.Groups} registri):");
            foreach (var m in family.Measures)
            {
                text.AppendLine();
                text.Append(ci, $"    {m.Label}: {m.Pipes} canne, livello {m.LevelDb:+0.0;-0.0} dB, ritardo {m.DelayMs:0.0} ms{(m.DelayReliable ? "" : " (incerto tra le canne, usato 0)")}, stereo {m.StereoCorrelation:0.00}, " +
                                $"sala {m.RoomDb:+0.0;-0.0} dB ({(double.IsNaN(m.ReverberantShare) ? "-" : (m.ReverberantShare * 100).ToString("0", ci))}% del suono), decadimento {m.DecaySeconds:0.00} s");
                if (m.Label == Reference) continue;
                text.AppendLine();
                text.Append("      timbro:");
                foreach (double hz in PerspectiveAnalyzer.ReportBands)
                    text.Append(ci, $" {Hz(hz)} {m.EqDb[PerspectiveAnalyzer.BandOf(hz)]:+0.0;-0.0}");
                text.AppendLine();
                text.Append("      decadimento per ottava:");
                for (int b = 0; b < PerspectiveAnalyzer.OctaveCentres.Length; b++)
                    text.Append(ci, $" {Hz(PerspectiveAnalyzer.OctaveCentres[b])} {m.OctaveDecaySeconds[b]:0.00}");
            }
        }
        return text.ToString();
    }

    private static string Hz(double hz) => hz >= 1000 ? (hz / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : hz.ToString("0", CultureInfo.InvariantCulture);
}

/// <summary>
/// Measures the microphones of a set against each other on a spread of its pipes: the same pipe, the same note, in
/// every microphone. What it finds is the recipe for simulating the far microphones from the close one: their level,
/// delay, timbre (third-octave bands of the sustained sound), stereo width and room (decay of the releases per octave,
/// share of reverberant energy). Reads the samples already in memory, and for a microphone left out of the loading the
/// few files of the pipes it measures; done once at load, on all cores.
/// </summary>
public static partial class PerspectiveAnalyzer
{
    private const int FftSize = 4096, SustainFrames = 8;
    private const int ReleaseFft = 2048, ReleaseHop = 1024;
    private const int PipesPerGroup = 8;
    private const double ReleaseSeconds = 6, EarlySeconds = 0.1;
    /// <summary>Spread (interquartile, ms) of the onset differences above which the delay is not trusted.</summary>
    private const double MaxDelaySpreadMs = 10;

    /// <summary>Third-octave band centres, 31.5 Hz to 16 kHz.</summary>
    public static readonly double[] BandCentres =
        [31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000];

    public static readonly double[] OctaveCentres = [125, 250, 500, 1000, 2000, 4000, 8000];

    /// <summary>The bands written in the log.</summary>
    internal static readonly double[] ReportBands = [63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    public static int BandOf(double hz)
    {
        int best = 0;
        for (int b = 1; b < BandCentres.Length; b++)
            if (Math.Abs(Math.Log(BandCentres[b] / hz)) < Math.Abs(Math.Log(BandCentres[best] / hz))) best = b;
        return best;
    }

    private static readonly string[] ReedWords =
    [
        "trompet", "trumpet", "tromba", "trompette", "fagot", "bassoon", "basson", "posaun", "trombon", "bombard", "regal", "schalm",
        "chalumeau", "dulzian", "dulcian", "oboe", "hautbois", "krumm", "cromorn", "clairon", "clarion", "tuba", "humana", "humaine",
        "ranket", "rankett", "sordun", "zink", "anglais", "clarinet", "cornamusa", "vox ", "voix ", "musette", "ophicleide", "cornopean",
    ];

    /// <summary>One pipe as one microphone heard it.</summary>
    private sealed record PipeMeasure(double[] Bands, double Onset, double Correlation, double Decay, double[] OctaveDecay, double Room, double Share, double[]? RoomBands);

    /// <param name="readMissing">Reads pipe (rank index, 0-based pipe) of a microphone that was not loaded; null when all were.</param>
    public static PerspectiveProfile? Analyze(OrganSound sound, OrganRanks ranks, IReadOnlyList<PerspectiveGroup> groups, GoOrgan odf,
        CancellationToken cancel = default, Func<int, int, PipeSound?>? readMissing = null, int? cores = null)
    {
        if (groups.Count == 0) return null;

        // Every group measured on its own, in parallel: for each picked pipe, every microphone that has it
        var measured = new (PerspectiveGroup Group, List<Dictionary<string, PipeMeasure>> Pipes)[groups.Count];
        var picked = new List<int>[groups.Count];   // the pipe each entry of Pipes is
        Parallel.For(0, groups.Count, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = cores ?? -1 }, g =>
        {
            var group = groups[g];
            var list = new List<Dictionary<string, PipeMeasure>>();
            var indexes = new List<int>();
            int count = group.Members.Min(m => ranks.Ranks[m.RankIndex].Rank.Pipes.Count);
            int picks = Math.Min(PipesPerGroup, count);
            var fft = new Fft(FftSize);
            var releaseFft = new Fft(ReleaseFft);
            for (int k = 0; k < picks; k++)
            {
                int i = picks == 1 ? 0 : k * (count - 1) / (picks - 1);
                var byMic = new Dictionary<string, PipeMeasure>(StringComparer.Ordinal);
                foreach (var member in group.Members)
                {
                    var rank = ranks.Ranks[member.RankIndex];
                    int index = rank.FirstGlobalPipe + i;
                    var pipe = (uint)index < (uint)sound.Pipes.Length ? sound.Pipes[index] : null;
                    pipe ??= readMissing?.Invoke(member.RankIndex, i);
                    if (pipe == null || pipe.Attacks.Length == 0) continue;
                    if (Measure(pipe, fft, releaseFft) is { } m) byMic[member.Label] = m;
                }
                if (byMic.Count >= 2) { list.Add(byMic); indexes.Add(i); }
            }
            measured[g] = (group, list);
            picked[g] = indexes;
        });

        var labels = groups.SelectMany(g => g.Members.Select(m => m.Label)).Distinct(StringComparer.Ordinal).ToList();
        var all = measured.Where(m => m.Pipes.Count > 0).ToList();
        if (all.Count == 0) return null;

        // The reference is the microphone that hears the least room: the one closest to the pipes
        string reference = labels
            .Select(l => (Label: l, Room: Median(all.SelectMany(g => g.Pipes).Where(p => p.ContainsKey(l)).Select(p => p[l].Room).ToList())))
            .OrderBy(x => x.Room).First().Label;

        var families = new List<PerspectiveFamily>();
        var pedal = all.Where(g => g.Group.Pedal).ToList();
        var reeds = all.Where(g => !g.Group.Pedal && IsReed(g.Group.StopName)).ToList();
        var flues = all.Where(g => !g.Group.Pedal && !IsReed(g.Group.StopName)).ToList();
        foreach (var (name, part) in new[] { ("pedale", pedal), ("ance", reeds), ("fondi e flauti", flues) })
            if (part.Count >= 2 && part.Count < all.Count) families.Add(Family(name, part, labels, reference));
        var whole = Family("tutti", all, labels, reference);
        // Each microphone's timbre and level on the whole organ, as power per band against the reference
        var through = whole.Measures.ToDictionary(m => m.Label, m => m.EqDb.Select(db => Math.Pow(10, (db + m.LevelDb) / 10)).ToArray(), StringComparer.Ordinal);
        var rankLevels = new Dictionary<int, IReadOnlyList<PipeLevel>>();
        for (int g = 0; g < measured.Length; g++)
        {
            var (group, pipes) = measured[g];
            foreach (var member in group.Members)
            {
                var pairs = pipes.Select((p, at) => (Pipe: picked[g][at], Measures: p)).Where(p => p.Measures.ContainsKey(member.Label) && p.Measures.ContainsKey(reference)).ToList();
                var levels = new List<PipeLevel>();
                for (int k = 0; k < pairs.Count; k++)
                {
                    var around = pairs.Skip(Math.Max(0, k - 1)).Take(k == 0 ? 2 : 3).ToList();
                    double mic = around.Sum(p => p.Measures[member.Label].Bands.Sum()), refTotal = around.Sum(p => p.Measures[reference].Bands.Sum());
                    if (mic <= 0 || refTotal <= 0) continue;
                    double given = through.TryGetValue(member.Label, out var gains) ? around.Sum(p => p.Measures[reference].Bands.Select((e, b) => e * gains[b]).Sum()) : 0;
                    levels.Add(new PipeLevel(pairs[k].Pipe, Db(mic / refTotal), given > 0 ? Db(given / refTotal) : null));
                }
                if (levels.Count > 0) rankLevels[member.RankIndex] = levels;
            }
        }
        return new PerspectiveProfile(reference, labels, all.Count, whole, families) { RankLevels = rankLevels };
    }

    /// <summary>How the only microphone of a set hears the organ, on a spread of pipes of every rank: the source of <see cref="MicrophoneSimulator.BuildFar"/>.</summary>
    public static PerspectiveMeasure? MeasureSingle(OrganSound sound, OrganRanks ranks, CancellationToken cancel = default)
    {
        const string label = "Reale";
        var pipes = new List<Dictionary<string, PipeMeasure>>();
        var fft = new Fft(FftSize);
        var releaseFft = new Fft(ReleaseFft);
        foreach (var rank in ranks.Ranks)
        {
            cancel.ThrowIfCancellationRequested();
            int count = rank.Rank.Pipes.Count, picks = Math.Min(PipesPerGroup, count);
            for (int k = 0; k < picks; k++)
            {
                int index = rank.FirstGlobalPipe + (picks == 1 ? 0 : k * (count - 1) / (picks - 1));
                var pipe = (uint)index < (uint)sound.Pipes.Length ? sound.Pipes[index] : null;
                if (pipe is { Attacks.Length: > 0 } && Measure(pipe, fft, releaseFft) is { } m) pipes.Add(new Dictionary<string, PipeMeasure> { [label] = m });
            }
        }
        return pipes.Count == 0 ? null : Family("tutti", [(null!, pipes)], [label], label).Measures[0];
    }

    private static bool IsReed(string stopName)
    {
        string name = stopName.ToLowerInvariant() + " ";
        return ReedWords.Any(w => name.Contains(w, StringComparison.Ordinal));
    }

    private static PerspectiveFamily Family(string name, List<(PerspectiveGroup Group, List<Dictionary<string, PipeMeasure>> Pipes)> groups,
        List<string> labels, string reference)
    {
        var pipes = groups.SelectMany(g => g.Pipes).ToList();
        var measures = new List<PerspectiveMeasure>();
        foreach (var label in labels)
        {
            var own = pipes.Where(p => p.ContainsKey(label)).Select(p => p[label]).ToList();
            if (own.Count == 0) continue;
            // Against the reference only on the pipes both microphones have
            var pairs = pipes.Where(p => p.ContainsKey(label) && p.ContainsKey(reference)).Select(p => (Mic: p[label], Ref: p[reference])).ToList();
            double level = 0, delay = 0;
            bool delayReliable = true;
            var eq = new double[BandCentres.Length];
            if (pairs.Count > 0)
            {
                // Energies summed over the pipes, then compared: a band where one pipe has nothing does not swing the result
                double micTotal = pairs.Sum(p => p.Mic.Bands.Sum()), refTotal = pairs.Sum(p => p.Ref.Bands.Sum());
                level = Db(micTotal / refTotal);
                var timbre = Timbre(pairs.Select(p => (p.Mic.Bands, p.Ref.Bands)).ToList());
                for (int b = 0; b < eq.Length; b++) eq[b] = timbre[b] > 0 ? Db(timbre[b]) - level : 0;
                // The onsets come from files trimmed by hand: a delay that is negative, or that the pipes disagree on, is noise
                var delays = pairs.Select(p => (p.Mic.Onset - p.Ref.Onset) * 1000).ToList();
                delay = Median(delays);
                double spread = Percentile(delays, 0.75) - Percentile(delays, 0.25);
                if (label != reference && (delay < 0 || spread > Math.Max(MaxDelaySpreadMs, Math.Abs(delay))))
                {
                    delay = 0;
                    delayReliable = false;
                }
            }
            var decays = own.Where(m => m.Decay > 0).Select(m => m.Decay).ToList();
            var octaves = new double[OctaveCentres.Length];
            for (int o = 0; o < octaves.Length; o++)
            {
                // A pipe with next to nothing in this octave only shows the noise of the recording decaying
                var values = own.Where(m => Audible(m, o)).Select(m => m.OctaveDecay[o]).Where(v => v > 0).ToList();
                octaves[o] = values.Count == 0 ? 0 : Median(values);
            }
            measures.Add(new PerspectiveMeasure(label, own.Count, level, delay, Median(own.Select(m => m.Correlation).ToList()), eq,
                decays.Count == 0 ? 0 : Median(decays), octaves, Median(own.Select(m => m.Room).ToList()), delayReliable,
                own.Any(m => !double.IsNaN(m.Share)) ? Median(own.Where(m => !double.IsNaN(m.Share)).Select(m => m.Share).ToList()) : double.NaN,
                MeanOctaves(own.Where(m => m.RoomBands != null).Select(m => m.RoomBands!).ToList()), MeanOctaves(own.Select(m => m.Bands).ToList())));
        }
        return new PerspectiveFamily(name, groups.Count, measures);
    }

    /// <summary>
    /// What a microphone makes of each band against the reference (power, the level inside), over pipes recorded by both.
    /// The plain way, the energy of every pipe summed per band, lets the loudest pipes of a band speak for all: at 2 kHz the
    /// fundamentals of the treble pipes, while what a piece in the middle of the keyboard has there are harmonics of
    /// middle pipes, which a far microphone does not hear alike (20 Nov 2026: the mix right on pipes over the whole
    /// compass, +2..3 dB at 2 kHz on a piece, on three organs). Here every pipe has its own level against the reference
    /// (what <see cref="PerspectiveProfile.RankLevels"/> and the trims carry along the compass) and the bands are what is
    /// left once it is taken out, every pipe weighing the same; the two are settled in turn. The result is scaled so
    /// that, on all the pipes together, it still gives the microphone's whole energy.
    /// </summary>
    internal static double[] Timbre(IReadOnlyList<(double[] Mic, double[] Ref)> pairs)
    {
        int bands = BandCentres.Length;
        var timbre = new double[bands];
        var used = pairs.Where(p => p.Mic.Sum() > 0 && p.Ref.Sum() > 0).ToList();
        if (used.Count == 0) return timbre;
        var weight = used.Select(p => 1 / p.Ref.Sum()).ToArray();
        var own = used.Select(p => p.Mic.Sum() / p.Ref.Sum()).ToArray();
        // Each round moves the two a step closer (a band held by a few loud pipes settles slowly): until nothing moves
        for (int round = 0; round < 200; round++)
        {
            double moved = 0;
            for (int b = 0; b < bands; b++)
            {
                double mic = 0, reference = 0;
                for (int p = 0; p < used.Count; p++) { mic += weight[p] * used[p].Mic[b] / own[p]; reference += weight[p] * used[p].Ref[b]; }
                timbre[b] = mic > 0 && reference > 0 ? mic / reference : 0;
            }
            for (int p = 0; p < used.Count; p++)
            {
                double given = 0;
                for (int b = 0; b < bands; b++) given += timbre[b] * used[p].Ref[b];
                if (given <= 0) continue;
                double level = used[p].Mic.Sum() / given;
                moved = Math.Max(moved, Math.Abs(Math.Log(level / own[p])));
                own[p] = level;
            }
            if (moved < 1e-5) break;
        }
        double whole = 0, total = used.Sum(p => p.Mic.Sum());
        for (int b = 0; b < bands; b++) whole += timbre[b] * used.Sum(p => p.Ref[b]);
        if (whole > 0)
            for (int b = 0; b < bands; b++) timbre[b] *= total / whole;
        return timbre;
    }

    private static bool Audible(PipeMeasure m, int octave)
    {
        var octaves = Octaves(m.Bands);
        return octaves[octave] >= octaves.Max() * MinOctaveShare;
    }

    /// <summary>Third-octave powers gathered into octaves.</summary>
    internal static double[] Octaves(double[] bands) =>
        OctaveCentres.Select(h => Enumerable.Range(0, BandCentres.Length).Where(b => Math.Abs(Math.Log2(BandCentres[b] / h)) <= 0.5).Sum(b => bands[b])).ToArray();

    /// <summary>Mean over the pipes, per octave; null without pipes.</summary>
    private static double[]? MeanOctaves(List<double[]> bands)
    {
        if (bands.Count == 0) return null;
        var octaves = bands.Select(Octaves).ToList();
        return Enumerable.Range(0, OctaveCentres.Length).Select(o => octaves.Sum(v => v[o]) / octaves.Count).ToArray();
    }

    // ------------------------------------------------------------------ one pipe

    /// <summary>The samples as recorded: the gains of the ODF are left out (the loading changes them for the microphones kept).</summary>
    private static PipeMeasure? Measure(PipeSound pipe, Fft fft, Fft releaseFft)
    {
        var attack = pipe.Attacks[0].Sample;
        // Samples read on demand are decoded for the measure and let go after (SampleData.Hold)
        using var holdAttack = attack.Hold();
        using var holdRelease = pipe.Releases.Length > 0 ? pipe.Releases[0].Sample.Hold() : null;
        if (attack.RawFrames < FftSize) return null;
        var bands = SustainBands(attack, fft);
        double decay = 0, room = 0, share = double.NaN;
        double[]? roomBands = null;
        var octaveDecay = new double[OctaveCentres.Length];
        if (pipe.Releases.Length > 0)
        {
            var release = pipe.Releases[0];
            (decay, octaveDecay, room) = ReleaseRoom(release.Sample, Math.Max(0, release.Start), releaseFft);
            share = ReverberantShare(attack, release.Sample, Math.Max(0, release.Start), decay);
            roomBands = RoomBands(release.Sample, Math.Max(0, release.Start), fft);
        }
        return new PipeMeasure(bands, Onset(attack), SampleSetAnalyzer.Correlation(attack), decay, octaveDecay, room, share, roomBands);
    }

    /// <summary>
    /// How much of the sustained sound is room: when the wind stops the pipe falls silent within some tens of ms, while
    /// the room goes on from the level it had, decaying with the measured time. The release from 50 to 150 ms, brought
    /// back to its start along that decay, is the room's level; against the sustained level it is the room's share.
    /// </summary>
    private static double ReverberantShare(SampleData attack, SampleData release, int start, double decaySeconds)
    {
        if (decaySeconds <= 0) return double.NaN;
        int rate = release.SampleRate;
        int from = start + rate / 20, to = start + rate * 3 / 20;
        int sustainStart = attack.Loops.Count > 0 ? attack.Loops[0].Start : (int)(attack.RawFrames * 0.3);
        int sustainFrames = Math.Min(rate / 2, attack.RawFrames - sustainStart);
        if (to > release.RawFrames || sustainFrames < rate / 20) return double.NaN;
        double sustained = MeanSquare(attack, sustainStart, sustainFrames);
        if (sustained <= 0) return double.NaN;
        double tau = decaySeconds / 13.8155;   // energy time constant
        double average = tau * (Math.Exp(-0.05 / tau) - Math.Exp(-0.15 / tau)) / 0.1;
        return Math.Clamp(MeanSquare(release, from, to - from) / average / sustained, 0, 0.98);
    }

    private static double MeanSquare(SampleData sample, int start, int frames)
    {
        double sum = 0;
        int channels = sample.Channels;
        for (int f = start; f < start + frames; f++)
            for (int c = 0; c < channels; c++)
            {
                double v = sample[f * channels + c];
                sum += v * v;
            }
        return sum / Math.Max(1, frames * channels);
    }

    /// <summary>Power of the sustained sound per third-octave band: Hann windows over the loop (or the middle), averaged.</summary>
    private static double[] SustainBands(SampleData sample, Fft fft)
    {
        int frames = Math.Min(SustainFrames * FftSize, sample.RawFrames);
        int start = sample.Loops.Count > 0 ? sample.Loops[0].Start : (int)(sample.RawFrames * 0.3);
        start = Math.Clamp(start, 0, sample.RawFrames - frames);
        var power = new double[FftSize / 2];
        var re = new float[FftSize];
        var im = new float[FftSize];
        int windows = 0;
        for (int w = start; w + FftSize <= start + frames; w += FftSize)
        {
            for (int c = 0; c < sample.Channels; c++)
            {
                for (int i = 0; i < FftSize; i++)
                {
                    re[i] = sample[(w + i) * sample.Channels + c] * Hann(i, FftSize);
                    im[i] = 0;
                }
                fft.Forward(re, im);
                for (int k = 0; k < power.Length; k++) power[k] += re[k] * (double)re[k] + im[k] * (double)im[k];
            }
            windows++;
        }
        var bands = new double[BandCentres.Length];
        double binHz = sample.SampleRate / (double)FftSize, edge = Math.Pow(2, 1.0 / 6);
        for (int b = 0; b < bands.Length; b++)
        {
            int from = Math.Max(1, (int)Math.Ceiling(BandCentres[b] / edge / binHz)), to = Math.Min(power.Length - 1, (int)Math.Floor(BandCentres[b] * edge / binHz));
            for (int k = from; k <= to; k++) bands[b] += power[k];
            bands[b] /= Math.Max(1, windows);
        }
        return bands;
    }

    /// <summary>Seconds from the start of the file until the sound first reaches a tenth of its peak (1 ms steps, first second).</summary>
    private static double Onset(SampleData sample)
    {
        int step = Math.Max(1, sample.SampleRate / 1000), length = Math.Min(sample.RawFrames, sample.SampleRate);
        var levels = new List<double>();
        for (int w = 0; w + step <= length; w += step)
        {
            double peak = 0;
            for (int f = w; f < w + step; f++) peak = Math.Max(peak, Math.Abs((double)sample.FrameSum(f)));
            levels.Add(peak);
        }
        double max = levels.DefaultIfEmpty(0).Max();
        int first = levels.FindIndex(l => l >= max * 0.1);
        return max <= 0 || first < 0 ? 0 : first * step / (double)sample.SampleRate;
    }

    /// <summary>The room in a release: its decay (broadband and per octave) and the share of energy after the first 100 ms.</summary>
    private static (double Decay, double[] Octaves, double RoomDb) ReleaseRoom(SampleData sample, int start, Fft fft)
    {
        int end = Math.Min(sample.RawFrames, start + (int)(ReleaseSeconds * sample.SampleRate));
        var octaves = new double[OctaveCentres.Length];
        if (end - start < ReleaseFft * 4) return (0, octaves, 0);

        // Energy per octave band in each hop of the short-time spectrum
        var re = new float[ReleaseFft];
        var im = new float[ReleaseFft];
        var perBand = OctaveCentres.Select(_ => new List<double>()).ToArray();
        var broadband = new List<double>();
        double binHz = sample.SampleRate / (double)ReleaseFft, edge = Math.Sqrt(2);
        for (int w = start; w + ReleaseFft <= end; w += ReleaseHop)
        {
            for (int i = 0; i < ReleaseFft; i++)
            {
                re[i] = (float)sample.FrameSum(w + i) * Hann(i, ReleaseFft);
                im[i] = 0;
            }
            fft.Forward(re, im);
            double total = 0;
            for (int k = 1; k < ReleaseFft / 2; k++) total += re[k] * (double)re[k] + im[k] * (double)im[k];
            broadband.Add(total);
            for (int o = 0; o < OctaveCentres.Length; o++)
            {
                int from = Math.Max(1, (int)Math.Ceiling(OctaveCentres[o] / edge / binHz)), to = Math.Min(ReleaseFft / 2 - 1, (int)Math.Floor(OctaveCentres[o] * edge / binHz));
                double e = 0;
                for (int k = from; k <= to; k++) e += re[k] * (double)re[k] + im[k] * (double)im[k];
                perBand[o].Add(e);
            }
        }
        double hopSeconds = ReleaseHop / (double)sample.SampleRate;
        for (int o = 0; o < octaves.Length; o++) octaves[o] = DecaySeconds(perBand[o], hopSeconds);
        int early = Math.Max(1, (int)Math.Round(EarlySeconds / hopSeconds));
        double first = broadband.Take(early).Sum(), rest = broadband.Skip(early).Sum();
        return (DecaySeconds(broadband, hopSeconds), octaves, first > 0 && rest > 0 ? Db(rest / first) : 0);
    }

    /// <summary>Seconds to fall 60 dB, from a line fitted between -5 and -35 dB below the start; 0 when it does not fall that far.</summary>
    private static double DecaySeconds(List<double> energy, double step)
    {
        double reference = energy.Take(3).DefaultIfEmpty(0).Max();
        if (reference <= 0) return 0;
        var db = energy.Select(e => 10 * Math.Log10(Math.Max(e / reference, 1e-12))).ToList();
        int first = db.FindIndex(v => v <= -5);
        if (first < 0) return 0;
        int last = db.FindIndex(first, v => v <= -35);
        if (last < 0) return 0;
        int count = last - first + 1;
        if (count < 3) return 0;
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = first; i <= last; i++)
        {
            double x = i * step, y = db[i];
            sx += x; sy += y; sxx += x * x; sxy += x * y;
        }
        double slope = (count * sxy - sx * sy) / (count * sxx - sx * sx);
        return slope < 0 ? -60 / slope : 0;
    }

    private static float Hann(int i, int n) => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)));

    private static double Db(double ratio) => 10 * Math.Log10(Math.Max(ratio, 1e-12));

    private static double Percentile(List<double> values, double share)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[(int)Math.Round(share * (sorted.Count - 1))];
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }
}
