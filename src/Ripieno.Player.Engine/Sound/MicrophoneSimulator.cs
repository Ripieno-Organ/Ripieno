using System.Globalization;
using System.Text;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The microphones not loaded but simulated: the pipes of the microphone that feeds them (<see cref="FeedPipes"/>,
/// global pipe numbers) go through <see cref="Response"/>, one stereo impulse response that is the sum of what every
/// simulated microphone adds, and the result is mixed on top of their dry sound.
/// </summary>
/// <param name="Source">The loaded microphone they are made from (the one hearing the least room).</param>
/// <param name="Targets">The simulated microphones.</param>
/// <param name="Description">One line per simulated microphone, for the audio log.</param>
public sealed record MicrophoneSimulation(string Source, IReadOnlyList<string> Targets, bool[] FeedPipes, ImpulseResponse Response, string Description)
{
    /// <summary>The response of each simulated microphone alone (<see cref="Response"/> is their sum), to check it against the real one.</summary>
    public IReadOnlyDictionary<string, ImpulseResponse> PerTarget { get; init; } = new Dictionary<string, ImpulseResponse>();

    /// <summary>Those of <see cref="Targets"/> the set was not recorded with (<see cref="InventedMicrophones"/>): no real one to check them against.</summary>
    public IReadOnlyList<string> Invented { get; init; } = [];

    /// <summary>The ODF gain difference (target - source, dB) each response carries on top of the recorded samples.</summary>
    public IReadOnlyDictionary<string, double> OdfDb { get; init; } = new Dictionary<string, double>();

    /// <summary>How the simulated microphones compare with the real ones on a few pipes (<see cref="PerspectiveAnalyzer.Check"/>), for the log.</summary>
    public string? Check { get; internal set; }

    /// <summary>The same comparison as numbers, one per simulated microphone (for RipienoCheck); empty when not measured.</summary>
    public IReadOnlyList<SimulationCheck> Checks { get; internal set; } = [];

    /// <summary>Source and simulated microphones together against source and real ones (<see cref="PerspectiveAnalyzer.CheckMix"/>); null when not measured.</summary>
    public MixCheck? Mix { get; internal set; }

    /// <summary>
    /// How wide the sound that feeds the response is, against the source as loaded: 1 = as it is, less = narrower (the
    /// difference between the channels is turned down by this, see <see cref="MicrophoneSimulator.SideFor"/>). The dry
    /// sound of the source is never touched.
    /// </summary>
    public double InputSide { get; init; } = 1;

    /// <summary>Gains of the half sum and half difference of the channels fed to the response: the narrowing keeps the level.</summary>
    public (float Mid, float Side) InputGains(double sourceCorrelation)
    {
        if (InputSide >= 1 || !double.IsFinite(sourceCorrelation)) return (1f, 1f);
        double mid = (1 + sourceCorrelation) / 2, side = (1 - sourceCorrelation) / 2;
        double gain = 1 / Math.Sqrt(mid + InputSide * InputSide * side);
        return ((float)gain, (float)(gain * InputSide));
    }

    /// <summary>
    /// How much louder a held sound is with the simulated microphones on top of the source than the source alone: the
    /// response's energy added to the dry one (a room and a copy 25 ms late or more add in power, not in phase). What
    /// the source is raised by when the simulation is given up, so the volume does not step.
    /// </summary>
    public float SteadyGain
    {
        get
        {
            double energy = 0;
            foreach (float tap in Response.Left) energy += (double)tap * tap;
            foreach (float tap in Response.Right) energy += (double)tap * tap;
            return (float)Math.Sqrt(1 + energy / 2);
        }
    }

    /// <summary>
    /// What each pipe of the rank that feeds the simulation is turned by in each stop, dB (key: rank index), so that the stop
    /// is as loud as with its real microphones along its compass (<see cref="MicrophoneSimulator.FeedTrims"/>); stops that
    /// need nothing are absent.
    /// </summary>
    public IReadOnlyDictionary<int, double[]> FeedTrimDb { get; init; } = new Dictionary<int, double[]>();

    /// <summary>The trim of one pipe (0-based, in its rank), dB; 0 when its stop has none.</summary>
    public double TrimOf(int rank, int pipe) => FeedTrimDb.TryGetValue(rank, out var trims) && (uint)pipe < (uint)trims.Length ? trims[pipe] : 0;

    /// <summary>Applies <see cref="FeedTrimDb"/> to the pipes loaded (once per load: the gains are multiplied).</summary>
    public void TrimFeed(OrganSound sound, OrganRanks ranks)
    {
        foreach (var (rankIndex, db) in FeedTrimDb)
        {
            var rank = ranks.Ranks[rankIndex];
            for (int p = 0; p < Math.Min(db.Length, rank.Rank.Pipes.Count); p++)
                if ((uint)(rank.FirstGlobalPipe + p) < (uint)sound.Pipes.Length && sound.Pipes[rank.FirstGlobalPipe + p] is { } pipe)
                    pipe.Gain *= MathF.Pow(10, (float)db[p] / 20);
        }
        if (FeedTrimDb.Count > 0) sound.Remeasured();
    }

    /// <summary>L/R correlation of the source microphone as measured (what <see cref="InputGains"/> starts from); NaN when not measured.</summary>
    public double SourceCorrelation { get; init; } = double.NaN;

    /// <summary>The response at the card's rate (it is built at <see cref="MicrophoneSimulator.SampleRate"/>).</summary>
    public ImpulseResponse ResponseAt(int sampleRate) => Resampled(Response, sampleRate);

    /// <summary>
    /// The response at another rate with the same gain: a filter's taps scale with the period (fewer taps per second,
    /// each one carries more), so the resampled values are multiplied by old rate / new rate.
    /// </summary>
    internal static ImpulseResponse Resampled(ImpulseResponse ir, int sampleRate)
    {
        if (sampleRate == ir.SampleRate) return ir;
        float scale = (float)ir.SampleRate / sampleRate;
        float[] Channel(float[] taps)
        {
            var resampled = ConvolutionReverb.Resample(taps, ir.SampleRate, sampleRate);
            for (int i = 0; i < resampled.Length; i++) resampled[i] *= scale;
            return resampled;
        }
        return new ImpulseResponse(Channel(ir.Left), Channel(ir.Right), sampleRate);
    }
}

/// <summary>
/// Recreates a far microphone from a close one with what <see cref="PerspectiveAnalyzer"/> measured on the set itself
/// (28 Oct 2026: loading every microphone of a composite set does not fit in RAM). A microphone is modelled as direct
/// sound plus room: the close one is copied later (delay), with the far one's timbre and level (a linear-phase equaliser
/// from the third-octave differences), and the room the far microphone hears more is added as decaying noise with its
/// measured decay per octave. How much room each one hears comes from its releases (<see cref="PerspectiveMeasure.ReverberantShare"/>).
/// Generic: nothing is tuned for one organ.
/// </summary>
public static class MicrophoneSimulator
{
    public const int SampleRate = 48000;
    private const int EqTaps = 1024;
    private const double MaxDelayMs = 250, MaxEqDb = 18, MaxSeconds = 8;
    /// <summary>A copy closer than this to the source comb-filters it: single notes lost 8 dB of fundamental (31 Oct 2026, Dortmund, measured delay 0).</summary>
    private const double MinDelayMs = 25;
    /// <summary>
    /// Two simulated microphones are never copies at the same moment: each direct part comes at least this long after the
    /// one before (18 Nov 2026: sample sets are trimmed, the measured delays are near 0 and every simulated microphone got
    /// the same 25 ms; copies of one source at the same moment add in amplitude, real microphones at different places add
    /// in power: every simulated one faithful alone, but the piece with two of them +4 dB at 2 kHz on Buckeburg and
    /// NEOCLASSIC, 2.6 dB louder on Noordbroek). 12 ms apart they comb every 83 Hz: power sum from the 250 Hz octave up.
    /// </summary>
    internal const double ApartMs = 12;

    /// <summary>The delays of the simulated microphones, in the order given: the wanted ones, kept <see cref="ApartMs"/> apart from the earliest on.</summary>
    internal static double[] SpreadDelays(IReadOnlyList<double> wanted)
    {
        var spread = new double[wanted.Count];
        double last = double.NegativeInfinity;
        foreach (int i in Enumerable.Range(0, wanted.Count).OrderBy(i => wanted[i]))
            last = spread[i] = Math.Max(Math.Max(wanted[i], MinDelayMs), last + ApartMs);
        return spread;
    }

    /// <summary>How long the direct part of a simulated microphone is spread over (<see cref="Scatter"/>), ms.</summary>
    internal const double ScatterMs = 30;
    private const int ScatterTaps = 24;

    /// <summary>
    /// The direct part of a simulated microphone: the equaliser's taps not once but as a burst of <see cref="ScatterTaps"/>
    /// copies over <see cref="ScatterMs"/>, the first the strongest, the others dying away by 20 dB with signs and places
    /// drawn at random, the whole carrying the energy <paramref name="gain"/>². 20 Nov 2026: ONE copy as loud as the source,
    /// 25 ms late, is a comb with a tooth every 40 Hz - a note whose pitch is a multiple of 40 Hz came out 5 dB louder with
    /// all its harmonics, one in between lost its fundamental and every odd harmonic, and a piece read +2..3 dB at 2 kHz
    /// and -1..2 at 1 kHz on three organs whatever was done to the levels (the teeth and the notes of the piece do not
    /// move). A microphone far from the pipes does not hear one copy either: the direct sound and the first reflections,
    /// each partial as luck has it. The burst gives every partial its own luck, with no order along the harmonics of a
    /// note; the energy, the timbre and (same taps on both sides) the stereo image stay those of the one copy. A burst
    /// has a timbre of its own, by the luck of its places (some dB up or down per band, most in the bass, the same on every
    /// pipe): it is measured per band and taken out of the equaliser, so <paramref name="bandDb"/> is what comes out.
    /// </summary>
    /// <param name="bandDb">The timbre wanted, per third-octave band (<see cref="PerspectiveAnalyzer.BandCentres"/>).</param>
    internal static float[] Scatter(double[] bandDb, double gain, int seed)
    {
        int span = (int)(ScatterMs * SampleRate / 1000);
        var random = new Random(seed);
        var places = new int[ScatterTaps];
        var levels = new double[ScatterTaps];
        double energy = 0;
        for (int k = 0; k < ScatterTaps; k++)
        {
            // One copy in each slice of the span, the first at its very start: the sound arrives when it did
            places[k] = k == 0 ? 0 : (int)((k + random.NextDouble()) * span / ScatterTaps);
            levels[k] = Math.Exp(-2.3 * places[k] / span) * (k > 0 && random.Next(2) == 0 ? -1 : 1);
            energy += levels[k] * levels[k];
        }
        // The burst's own power in each band, against its whole energy: nine tones across the band
        var centres = PerspectiveAnalyzer.BandCentres;
        var shaped = new double[centres.Length];
        for (int b = 0; b < centres.Length; b++)
        {
            double power = 0;
            for (int t = -4; t <= 4; t++)
            {
                double w = 2 * Math.PI * centres[b] * Math.Pow(2, t / 27.0) / SampleRate, re = 0, im = 0;
                for (int k = 0; k < ScatterTaps; k++) { re += levels[k] * Math.Cos(w * places[k]); im += levels[k] * Math.Sin(w * places[k]); }
                power += re * re + im * im;
            }
            shaped[b] = bandDb[b] - Math.Clamp(10 * Math.Log10(Math.Max(power / 9 / energy, 1e-6)), -12, 12);
        }
        var fir = Equaliser(shaped);
        var burst = new float[fir.Length + span];
        double scale = gain / Math.Sqrt(energy);
        for (int k = 0; k < ScatterTaps; k++)
            for (int i = 0; i < fir.Length; i++) burst[places[k] + i] += (float)(fir[i] * levels[k] * scale);
        return burst;
    }

    /// <summary>The simulation of the microphones chosen <see cref="MicMode.Simulated"/>; null when none is, or nothing was measured.</summary>
    /// <param name="firstSeed">Seed of the first room noise (1 = the simulation that is played; others only to check it, see <see cref="PerspectiveAnalyzer.CheckSeeds"/>).</param>
    /// <param name="invent">
    /// The microphones the set was not recorded with are added (<see cref="InventedMicrophones.For"/>): each one a measure
    /// made from its nearest real microphone, then simulated from the source like the recorded ones left out.
    /// </param>
    public static MicrophoneSimulation? Build(PerspectiveProfile? profile, LeftOutMicrophones? leftOut, OrganRanks ranks, int firstSeed = 1, bool invent = false)
    {
        if (profile == null || leftOut == null) return null;
        var measures = profile.All.Measures.ToDictionary(m => m.Label, StringComparer.Ordinal);
        var targets = profile.Labels.Where(l => leftOut.ModeOf(l) == MicMode.Simulated && measures.ContainsKey(l)).ToList();
        var source = profile.Labels.Where(l => leftOut.ModeOf(l) == MicMode.Real && measures.ContainsKey(l))
            .OrderBy(l => measures[l].RoomDb).FirstOrDefault();
        if (source == null) return null;
        // The invented ones: the real microphone each is made from (its ODF gains stand for the invented one's)
        var madeFrom = new Dictionary<string, string>(StringComparer.Ordinal);
        if (invent)
            foreach (var (recipe, from, fromKind) in InventedMicrophones.For(PerspectiveFinder.ClosestFirst(leftOut.Groups).Where(measures.ContainsKey).ToList()))
                if (measures.TryAdd(recipe.Name, InventedMicrophones.Measure(measures[from], InventedMicrophones.Of(fromKind), recipe)))
                    madeFrom[recipe.Name] = from;
        if (targets.Count + madeFrom.Count == 0) return null;

        // The pipes that feed it: in every stop that has a simulated microphone, the source one (or its first loaded one);
        // with invented microphones alone (nothing recorded is simulated) every stop recorded with several feeds them
        bool everyStop = targets.Count == 0;
        var feed = new bool[ranks.TotalPipes];
        var gainDiffs = measures.Keys.ToDictionary(t => t, _ => new List<double>(), StringComparer.Ordinal);
        var fed = new List<(int From, int Pipes, bool IsSource, List<(string Label, int Rank, double GainDb)> Targets)>();
        foreach (var group in leftOut.Groups)
        {
            if (!everyStop && !group.Members.Any(m => targets.Contains(m.Label))) continue;
            var from = group.Members.FirstOrDefault(m => m.Label == source) ?? group.Members.FirstOrDefault(m => leftOut.ModeOf(m.Label) == MicMode.Real);
            if (from == null) continue;
            var rank = ranks.Ranks[from.RankIndex];
            for (int p = 0; p < rank.Rank.Pipes.Count; p++) feed[rank.FirstGlobalPipe + p] = true;
            // The measures are of the samples as recorded: the ODF gains the conversion gave each microphone come on top
            float fromGain = leftOut.GainOf(rank.Rank, from.RankIndex);
            var all = group.Members.Where(m => gainDiffs.ContainsKey(m.Label))
                .Select(m => (m.Label, m.RankIndex, (double)(leftOut.GainOf(ranks.Ranks[m.RankIndex].Rank, m.RankIndex) - fromGain))).ToList();
            foreach (var (label, _, gainDb) in all) gainDiffs[label].Add(gainDb);
            fed.Add((from.RankIndex, rank.Rank.Pipes.Count, from.Label == source, all.Where(m => targets.Contains(m.Label)).ToList()));
        }

        var every = targets.Concat(madeFrom.Keys).ToList();
        // One lane feeds every simulated microphone: its width is the mean of what each one asks, by the energy of its direct part
        double sourceCorrelation = measures[source].StereoCorrelation, weight = 0, sideSquared = 0;
        foreach (var target in every)
        {
            double direct = DirectGain(measures[source], measures[target], 0);
            double side = SideFor(sourceCorrelation, measures[target].StereoCorrelation);
            weight += direct * direct;
            sideSquared += direct * direct * side * side;
        }
        double inputSide = weight > 0 ? Math.Sqrt(sideSquared / weight) : 1;
        double fedCorrelation = NarrowedCorrelation(sourceCorrelation, inputSide);

        var odf = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var target in every)
        {
            var diffs = gainDiffs[madeFrom.GetValueOrDefault(target, target)].Order().ToList();
            odf[target] = diffs.Count == 0 ? 0 : diffs[diffs.Count / 2];
        }
        var (response, perTarget, text) = Combine(measures[source], every.Select(t => (measures[t], odf[t])).ToList(), fedCorrelation, firstSeed);
        if (inputSide < 1) text.Append(string.Create(CultureInfo.InvariantCulture, $"; larghezza del suono diretto {inputSide * 100:0}% (stereo {sourceCorrelation:0.00} -> {fedCorrelation:0.00})"));
        // The trims make a stop as loud as with its real microphones: the invented ones are not part of that sum, they come on top
        var trims = FeedTrims(fed, profile.RankLevels, targets.ToDictionary(t => t, t => measures[t].LevelDb - measures[source].LevelDb, StringComparer.Ordinal), odf);
        if (trims.Count > 0) text.Append(string.Create(CultureInfo.InvariantCulture, $"; livello dei registri ritoccato lungo la tastiera da {trims.Values.Min(t => t.Min()):+0.0;-0.0} a {trims.Values.Max(t => t.Max()):+0.0;-0.0} dB ({trims.Count} registri)"));
        if (madeFrom.Count > 0) text.Append("; simulati (il set non li ha): " + string.Join(", ", madeFrom.Select(m => $"{m.Key} da {m.Value}")));
        return new MicrophoneSimulation(source, every, feed, response, text.ToString())
            { PerTarget = perTarget, OdfDb = odf, InputSide = inputSide, SourceCorrelation = sourceCorrelation, FeedTrimDb = trims, Invented = madeFrom.Keys.ToList() };
    }

    /// <summary>
    /// The one response of several simulated microphones made from <paramref name="source"/>, each one's own response
    /// (to check it alone) and the log lines: their rooms summed, their direct parts in one copy when they are several
    /// (<see cref="SharedDirect"/>), their delays kept apart (<see cref="SpreadDelays"/>).
    /// </summary>
    private static (ImpulseResponse Response, Dictionary<string, ImpulseResponse> PerTarget, StringBuilder Text) Combine(PerspectiveMeasure source,
        IReadOnlyList<(PerspectiveMeasure Target, double OdfDb)> targets, double fedCorrelation, int firstSeed)
    {
        float[] left = [], right = [];
        var perTarget = new Dictionary<string, ImpulseResponse>(StringComparer.Ordinal);
        var text = new StringBuilder();
        int seed = firstSeed;
        var delays = SpreadDelays(targets.Select(t => t.Target.DelayMs - source.DelayMs).ToList());
        bool shared = targets.Count > 1;
        foreach (var (target, odfDb) in targets)
        {
            double delay = delays[perTarget.Count];
            var (l, r, line) = Transfer(source, target, seed, odfDb, fedCorrelation, delay);
            perTarget[target.Label] = new ImpulseResponse(l, r, SampleRate);
            if (shared) (l, r, _) = Transfer(source, target, seed, odfDb, fedCorrelation, delay, withDirect: false);
            seed += 2;
            left = Sum(left, l);
            right = Sum(right, r);
            if (text.Length > 0) text.AppendLine();
            text.Append(line);
        }
        if (shared)
        {
            var direct = SharedDirect(targets.Select(t => (source, t.Target, t.OdfDb)).ToList(), delays.Min());
            left = Sum(left, direct);
            right = Sum(right, direct);
            text.Append(string.Create(CultureInfo.InvariantCulture, $"; suono diretto in una sola copia a {delays.Min():0} ms"));
        }
        return (new ImpulseResponse(left, right, SampleRate), perTarget, text);
    }

    /// <summary>The trim never goes beyond this: a stop measured on a few pipes, or with a microphone missing, is not turned upside down.</summary>
    internal const double MaxTrimDb = 6;

    /// <summary>
    /// The response is ONE for the whole organ: it adds to every stop the simulated microphones at their level on the whole
    /// organ (<paramref name="levelDb"/>, measured on the samples) plus the middle one of the ODF gains (<paramref name="odfDb"/>).
    /// A stop whose own microphones stand otherwise (its ranks' gains in the ODF, its samples louder or softer: the divisions
    /// of a composite set come from different recordings) would be louder or softer than with the real ones: the rank that
    /// feeds the simulation is turned so that source + simulated carry the power of source + real ones of THAT stop, pipe
    /// by pipe along its compass (between the measured pipes the level goes in a straight line, beyond them it stays). The
    /// balance between the source and the others stays the organ's; a microphone the stop does not have counts as silent.
    /// </summary>
    /// <param name="fed">Per stop: the feeding rank, its pipes, whether it is the source microphone's, and its simulated members with their ODF gain against it.</param>
    /// <param name="rankLevels"><see cref="PerspectiveProfile.RankLevels"/>; a stop not measured there is taken at the organ's levels.</param>
    internal static Dictionary<int, double[]> FeedTrims(IReadOnlyList<(int From, int Pipes, bool IsSource, List<(string Label, int Rank, double GainDb)> Targets)> fed,
        IReadOnlyDictionary<int, IReadOnlyList<PipeLevel>> rankLevels, IReadOnlyDictionary<string, double> levelDb, IReadOnlyDictionary<string, double> odfDb)
    {
        double simulated = 1 + levelDb.Sum(t => Math.Pow(10, (t.Value + odfDb.GetValueOrDefault(t.Key)) / 10));
        var trims = new Dictionary<int, double[]>();
        foreach (var (from, pipes, isSource, members) in fed)
        {
            if (!isSource || pipes == 0) continue;   // fed by another microphone: the measures say nothing about it
            rankLevels.TryGetValue(from, out var source);
            var trim = new double[pipes];
            for (int p = 0; p < pipes; p++)
            {
                // What the response gives on THIS pipe: its one timbre lands otherwise on a pipe whose energy sits elsewhere
                // than the organ's (PipeLevel.ThroughDb); where that was not measured, the organ's level
                double real = 1, given = simulated;
                foreach (var (label, rank, gainDb) in members)
                {
                    rankLevels.TryGetValue(rank, out var own);
                    double level = source != null && own != null ? LevelAt(own, p) - LevelAt(source, p) : levelDb[label];
                    real += Math.Pow(10, (level + gainDb) / 10);
                    double through = source != null && own != null ? LevelAt(own, p, l => l.ThroughDb ?? double.NaN) - LevelAt(source, p, l => l.ThroughDb ?? double.NaN) : double.NaN;
                    if (double.IsFinite(through))
                        given += Math.Pow(10, (through + odfDb.GetValueOrDefault(label)) / 10) - Math.Pow(10, (levelDb[label] + odfDb.GetValueOrDefault(label)) / 10);
                }
                trim[p] = Math.Clamp(10 * Math.Log10(real / Math.Max(given, 1e-6)), -MaxTrimDb, MaxTrimDb);
            }
            if (trim.Any(t => Math.Abs(t) >= 0.05)) trims[from] = trim;
        }
        return trims;
    }

    /// <summary>The level of a rank at one pipe: a straight line between the measured pipes, the first and last held beyond them.</summary>
    /// <param name="of">Which of the two numbers of a <see cref="PipeLevel"/>; null = its level as recorded.</param>
    internal static double LevelAt(IReadOnlyList<PipeLevel> levels, int pipe, Func<PipeLevel, double>? of = null)
    {
        of ??= l => l.Db;
        if (pipe <= levels[0].Pipe) return of(levels[0]);
        for (int i = 1; i < levels.Count; i++)
            if (pipe <= levels[i].Pipe)
                return of(levels[i - 1]) + (of(levels[i]) - of(levels[i - 1])) * (pipe - levels[i - 1].Pipe) / Math.Max(1, levels[i].Pipe - levels[i - 1].Pipe);
        return of(levels[^1]);
    }

    /// <summary>
    /// The invented microphones of a set recorded with one (<see cref="InventedMicrophones.All"/>, its only microphone
    /// standing for the direct one): every pipe feeds them. Until 7 Dec 2026 this was one microphone, «Lontano».
    /// </summary>
    public static MicrophoneSimulation? BuildInvented(PerspectiveMeasure? source, OrganRanks ranks)
    {
        if (source == null) return null;
        var targets = InventedMicrophones.All.Select(r => (InventedMicrophones.Measure(source, InventedMicrophones.Direct, r), 0.0)).ToList();
        var (response, perTarget, text) = Combine(source, targets, source.StereoCorrelation, 1);
        var feed = new bool[ranks.TotalPipes];
        Array.Fill(feed, true);
        var names = targets.Select(t => t.Item1.Label).ToList();
        return new MicrophoneSimulation(source.Label, names, feed, response, text.ToString()) { PerTarget = perTarget, Invented = names };
    }

    /// <summary>
    /// One invented microphone alone, under the name of a real one of the set: what RipienoCheck compares with that real
    /// one (<c>microfoni --lontano</c>), to tell how close the recipe gets to a microphone that was recorded.
    /// </summary>
    public static MicrophoneSimulation InventAs(PerspectiveMeasure source, MicrophoneRecipe from, MicrophoneRecipe to, string label, OrganRanks ranks)
    {
        var (response, perTarget, text) = Combine(source, [(InventedMicrophones.Measure(source, from, to) with { Label = label }, 0.0)], source.StereoCorrelation, 1);
        return new MicrophoneSimulation(source.Label, [label], new bool[ranks.TotalPipes], response, text.ToString()) { PerTarget = perTarget };
    }

    /// <summary>
    /// ONE copy of the source standing for the direct parts of several simulated microphones: per band as loud as their
    /// powers summed. Real microphones at different places add in power; copies of one source, however far apart in time,
    /// comb-filter each other (18 Nov 2026: NEOCLASSIC 2 kHz read +3.3 or -1.9 dB by two measures of the same mix, the
    /// teeth of the 12 ms spread landing on the harmonics by luck). The rooms stay one per microphone (unrelated noises).
    /// Placed like a direct part of <see cref="Transfer"/> at <paramref name="delayMs"/>.
    /// </summary>
    private const int SharedSeed = 7001;

    internal static float[] SharedDirect(IReadOnlyList<(PerspectiveMeasure Source, PerspectiveMeasure Target, double OdfDb)> parts, double delayMs)
    {
        var bands = PerspectiveAnalyzer.BandCentres.Length;
        var power = new double[bands];
        double total = 0;
        foreach (var (s, t, odfDb) in parts)
        {
            double direct = DirectGain(s, t, odfDb);
            var eqDb = EqDifference(s, t);
            total += direct * direct;
            for (int b = 0; b < bands; b++) power[b] += direct * direct * Math.Pow(10, eqDb[b] / 10);
        }
        int start = Math.Max(0, (int)(Math.Clamp(delayMs, 0, MaxDelayMs) * SampleRate / 1000) - EqTaps / 2);
        if (total <= 0) return new float[start + EqTaps];
        var eq = power.Select(p => Math.Clamp(10 * Math.Log10(Math.Max(p, 1e-12) / total), -MaxEqDb, MaxEqDb)).ToArray();
        var burst = Scatter(eq, Math.Sqrt(total), SharedSeed);
        var shaped = new float[start + burst.Length];
        burst.CopyTo(shaped, start);
        return shaped;
    }

    /// <summary>The timbre the direct part of <paramref name="t"/> has more than <paramref name="s"/>, per third-octave band, within ±<see cref="MaxEqDb"/>.</summary>
    private static double[] EqDifference(PerspectiveMeasure s, PerspectiveMeasure t) =>
        PerspectiveAnalyzer.BandCentres.Select((_, b) => Math.Clamp(t.EqDb[b] - s.EqDb[b], -MaxEqDb, MaxEqDb)).ToArray();

    private static float[] Sum(float[] a, float[] b)
    {
        var sum = new float[Math.Max(a.Length, b.Length)];
        for (int i = 0; i < a.Length; i++) sum[i] = a[i];
        for (int i = 0; i < b.Length; i++) sum[i] += b[i];
        return sum;
    }

    /// <summary>What turns microphone <paramref name="s"/> into microphone <paramref name="t"/>: the response of both channels and its log line.</summary>
    /// <param name="odfDb">Difference of the ODF gains of the two microphones' ranks (target - source).</param>
    /// <param name="fedCorrelation">L/R correlation of the sound that feeds the response (the source's, or narrower: <see cref="MicrophoneSimulation.InputSide"/>); NaN = the source's.</param>
    /// <param name="delayMs">Delay of the direct part when it is not the measured one (<see cref="SpreadDelays"/>); NaN = measured, at least <see cref="MinDelayMs"/>.</param>
    /// <param name="withDirect">False = the room alone (the direct part is shared by every simulated microphone, see <see cref="SharedDirect"/>).</param>
    internal static (float[] Left, float[] Right, string Line) Transfer(PerspectiveMeasure s, PerspectiveMeasure t, int seed, double odfDb = 0,
        double fedCorrelation = double.NaN, double delayMs = double.NaN, bool withDirect = true)
    {
        if (double.IsNaN(fedCorrelation)) fedCorrelation = s.StereoCorrelation;
        double levelDb = t.LevelDb - s.LevelDb + odfDb;
        double amplitude = Math.Pow(10, levelDb / 20);
        if (double.IsNaN(delayMs)) delayMs = Math.Max(t.DelayMs - s.DelayMs, MinDelayMs);
        delayMs = Math.Clamp(delayMs, 0, MaxDelayMs);
        double qS = ReverberantRatio(s), qT = ReverberantRatio(t);
        // Direct part as loud as the far microphone's direct sound; room = the reverberant energy it has more
        double direct = DirectGain(s, t, odfDb);
        double room = amplitude * amplitude * Math.Max(0, qT - qS) / (1 + qT);

        var eq = EqDifference(s, t);

        int delay = (int)(delayMs * SampleRate / 1000);
        var fir = Equaliser(eq);
        int firStart = Math.Max(0, delay - EqTaps / 2);   // the filter's own latency comes out of the delay when it can

        double fallback = t.DecaySeconds > 0 ? t.DecaySeconds : 2;
        var decays = t.OctaveDecaySeconds.Select(d => Math.Clamp(d > 0 ? d : fallback, 0.2, MaxSeconds)).ToArray();
        int roomStart = delay + SampleRate / 100;
        var residual = RoomResidual(s, t, direct, eq, odfDb);
        if (residual != null) room = residual.Sum() > 0 ? Math.Max(room, 1e-6) : 0;
        int roomFrames = room > 0 ? (int)(Math.Min(decays.Max() * 1.1, MaxSeconds) * SampleRate) : 0;
        var directTaps = Scatter(eq, direct, 7000 + seed);
        int frames = Math.Max(firStart + directTaps.Length, roomStart + roomFrames);

        var left = new float[frames];
        var right = new float[frames];
        if (withDirect)
        {
            directTaps.CopyTo(left, firStart);
            directTaps.CopyTo(right, firStart);
        }
        if (room > 0)
        {
            float gain = (float)Math.Sqrt(room);
            double directEnergy = ImpulseResponses.Energy(directTaps);
            double before = ImpulseResponses.Energy(left);
            AddRoom(left, roomStart, roomFrames, decays, eq, seed, gain, residual);
            double roomEnergy = Math.Max(0, ImpulseResponses.Energy(left) - before);
            double alike = RoomCorrelation(fedCorrelation, t.StereoCorrelation, directEnergy, roomEnergy);
            AddRoom(right, roomStart, roomFrames, decays, eq, seed + 1, gain, residual, seed, alike);
        }

        string roomText = room > 0 ? (10 * Math.Log10(room)).ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + " dB" : "nessuna";
        string line = string.Create(CultureInfo.InvariantCulture,
            $"microfono {t.Label} simulato da {s.Label}: livello {levelDb:+0.0;-0.0} dB, ritardo {delayMs:0.0} ms{(t.DelayReliable ? "" : " (incerto)")}, " +
            $"suono diretto {20 * Math.Log10(Math.Max(direct, 1e-6)):+0.0;-0.0} dB, sala aggiunta {roomText}, decadimento {(t.DecaySeconds > 0 ? t.DecaySeconds : decays.Average()):0.00} s");
        return (left, right, line);
    }

    /// <summary>
    /// What the added room must leave 50-150 ms after a note stops, per octave, as a share of the source's sustained power:
    /// the far microphone's room less what the source's own release already brings through the direct path (31 Oct 2026: a close
    /// microphone's release holds nearly all the room; the added part, scaled by one overall share, overshot by 8 dB at 500 Hz).
    /// Null when the rooms were not measured.
    /// </summary>
    internal static double[]? RoomResidual(PerspectiveMeasure s, PerspectiveMeasure t, double direct, double[] eqDb, double odfDb)
    {
        if (s.RoomOctaves is not { } rs || t.RoomOctaves is not { } rt || s.SustainOctaves is not { } sustain) return null;
        var octaves = PerspectiveAnalyzer.OctaveCentres;
        double odf = Math.Pow(10, odfDb / 10), audible = sustain.Max() * 1e-4;
        var residual = new double[octaves.Length];
        for (int o = 0; o < residual.Length; o++)
        {
            if (sustain[o] < audible) continue;
            double through = rs[o] * direct * direct * Math.Pow(10, GainAt(eqDb, octaves[o]) / 10);
            residual[o] = Math.Max(0, rt[o] * odf - through) / sustain[o];
        }
        return residual;
    }

    /// <summary>
    /// How alike the room added to the two channels must be for the simulated microphone to be as wide as the real one
    /// (11 Nov 2026: two unrelated noises made every simulated room as wide as can be, whatever the microphone; on the piece
    /// Dortmund's Raum came out at 0.40 against 0.55). The direct part keeps the source's own L/R correlation, the room gets
    /// what is missing to reach the target's: (target x whole - source x direct) / room, never below 0 (unrelated, as before)
    /// and never above <see cref="MaxRoomCorrelation"/>. 0 when either microphone was not measured.
    /// </summary>
    internal static double RoomCorrelation(double source, double target, double directEnergy, double roomEnergy)
    {
        if (!double.IsFinite(source) || !double.IsFinite(target) || roomEnergy <= 0) return 0;
        double wanted = (target * (directEnergy + roomEnergy) - source * directEnergy) / roomEnergy;
        // The two rooms are fed by the two channels: what comes out is as alike as the noises times as alike as the channels
        if (source <= 0) return 0;
        return Math.Clamp(wanted / source, 0, MaxRoomCorrelation);
    }

    /// <summary>Gain of the direct part: as loud as the far microphone's direct sound (see <see cref="Transfer"/>).</summary>
    internal static double DirectGain(PerspectiveMeasure s, PerspectiveMeasure t, double odfDb)
    {
        double amplitude = Math.Pow(10, (t.LevelDb - s.LevelDb + odfDb) / 20);
        return amplitude * Math.Sqrt((1 + ReverberantRatio(s)) / (1 + ReverberantRatio(t)));
    }

    /// <summary>
    /// How much of the difference between the channels to keep (0..1) so that a source whose channels are alike by
    /// <paramref name="source"/> becomes as narrow as <paramref name="target"/> (11 Nov 2026, Buckeburg: the source Front
    /// Diffuse is wider than the real Direct and Rear, the simulated ones came out at 0.14 against 0.40). Half sum M and half
    /// difference S carry (1 + c) / 2 and (1 - c) / 2 of the power: scaling S by k gives (M - k²S) / (M + k²S).
    /// 1 when the target is as wide or wider (a source is never widened) or something was not measured.
    /// </summary>
    internal static double SideFor(double source, double target)
    {
        if (!double.IsFinite(source) || !double.IsFinite(target) || target <= source || source >= 1) return 1;
        target = Math.Min(target, 0.999);
        return Math.Sqrt((1 + source) * (1 - target) / ((1 - source) * (1 + target)));
    }

    /// <summary>The L/R correlation of a source alike by <paramref name="source"/> once its difference is scaled by <paramref name="side"/>.</summary>
    internal static double NarrowedCorrelation(double source, double side)
    {
        if (!double.IsFinite(source)) return source;
        double mid = (1 + source) / 2, s2 = side * side * (1 - source) / 2;
        return (mid - s2) / (mid + s2);
    }

    /// <summary>A room is never the same in both ears: some difference always stays.</summary>
    internal const double MaxRoomCorrelation = 0.8;

    /// <summary>Reverberant over direct energy of a sustained note (<see cref="PerspectiveMeasure.ReverberantShare"/>); 0 when not measured.</summary>
    internal static double ReverberantRatio(PerspectiveMeasure m) =>
        double.IsNaN(m.ReverberantShare) ? 0 : Math.Min(20, m.ReverberantShare / (1 - m.ReverberantShare));

    /// <summary>Linear-phase FIR (<see cref="EqTaps"/> taps, centre in the middle) with the gains of the third-octave bands.</summary>
    internal static double[] Equaliser(double[] bandDb)
    {
        int n = EqTaps;
        var magnitude = new double[n / 2 + 1];
        for (int k = 0; k <= n / 2; k++) magnitude[k] = Math.Pow(10, GainAt(bandDb, k * (double)SampleRate / n) / 20);
        var h = new double[n];
        for (int i = 0; i < n; i++)
        {
            double x = i - n / 2, sum = magnitude[0];
            for (int k = 1; k < n / 2; k++) sum += 2 * magnitude[k] * Math.Cos(2 * Math.PI * k * x / n);
            sum += magnitude[n / 2] * Math.Cos(Math.PI * x);
            h[i] = sum / n * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n));
        }
        return h;
    }

    /// <summary>The band gains interpolated on a log-frequency scale, held flat beyond the first and last band.</summary>
    private static double GainAt(double[] bandDb, double hz)
    {
        var centres = PerspectiveAnalyzer.BandCentres;
        if (hz <= centres[0]) return bandDb[0];
        if (hz >= centres[^1]) return bandDb[^1];
        int b = 0;
        while (centres[b + 1] < hz) b++;
        double f = Math.Log(hz / centres[b]) / Math.Log(centres[b + 1] / centres[b]);
        return bandDb[b] + (bandDb[b + 1] - bandDb[b]) * f;
    }

    /// <summary>Decaying noise, one decay per octave band weighted by the timbre difference, faded in over 30 ms, energy gain².</summary>
    /// <param name="otherSeed">Seed of the other channel's noise, mixed in by <paramref name="alike"/> (the L/R correlation of the room).</param>
    private static void AddRoom(float[] h, int start, int frames, double[] decays, double[] eqDb, int seed, float gain, double[]? residual = null,
        int otherSeed = 0, double alike = 0)
    {
        var random = new Random(seed);
        var other = alike > 0 ? new Random(otherSeed) : null;
        float own = (float)Math.Sqrt(1 - alike * alike), shared = (float)alike;
        var noise = new float[frames];
        var band = new float[frames];
        var room = new float[frames];
        var octaves = PerspectiveAnalyzer.OctaveCentres;
        for (int o = 0; o < octaves.Length; o++)
        {
            double hz = octaves[o];
            for (int i = 0; i < frames; i++) noise[i] = (float)(random.NextDouble() * 2 - 1);
            // The same draws as the other channel, in the same order: same variance, the wanted share in common
            if (other != null)
                for (int i = 0; i < frames; i++) noise[i] = own * noise[i] + shared * (float)(other.NextDouble() * 2 - 1);
            ImpulseResponses.BandPass(noise, band, hz, SampleRate);
            ImpulseResponses.BandPass(band, noise, hz, SampleRate);
            double tau = decays[o] / 6.9078 * SampleRate;   // amplitude: 60 dB = e^-6.9078
            float weight = (float)Math.Pow(10, GainAt(eqDb, hz) / 20);
            if (residual != null)
            {
                // A tone through noise of variance 1/3 keeps ringing with the tail's remaining energy: mean over the 50-150 ms window = residual
                double left = 0;
                for (int ms = 50; ms < 150; ms++) left += tau / 2 * Math.Exp(-2 * ms * SampleRate / 1000.0 / tau);
                weight = (float)Math.Sqrt(residual[o] * 100 / (left / 3));
            }
            for (int i = 0; i < frames; i++) room[i] += noise[i] * weight * (float)Math.Exp(-i / tau);
        }
        int fadeIn = Math.Min(frames, SampleRate * 3 / 100);
        for (int i = 0; i < fadeIn; i++) room[i] *= (float)i / fadeIn;
        int fadeOut = Math.Min(frames, SampleRate / 20);
        for (int i = 0; i < fadeOut; i++) room[frames - 1 - i] *= (float)i / fadeOut;
        if (residual != null)
        {
            for (int i = 0; i < frames; i++) h[start + i] += room[i];
            return;
        }
        double energy = ImpulseResponses.Energy(room);
        if (energy <= 0) return;
        // The noise only fills the octave bands: for a pipe inside them the energy counts over that width, not up to Nyquist
        float scale = gain / (float)Math.Sqrt(energy) * (float)Math.Sqrt(2.0 * (octaves[^1] * Math.Sqrt(2)) / SampleRate);
        for (int i = 0; i < frames; i++) h[start + i] += room[i] * scale;
    }
}
