using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The microphones heard TOGETHER, as they are played: the source with every simulated one on top, against the source
/// with the real ones (18 Nov 2026: each simulated microphone faithful alone, the piece with all of them +3..4 dB at
/// 2 kHz on Buckeburg and NEOCLASSIC). Per octave (<see cref="PerspectiveAnalyzer.OctaveCentres"/>), NaN where not measured.
/// </summary>
/// <param name="MixDb">Sustained level of the simulated mix minus the real mix.</param>
/// <param name="RealTogetherDb">The real mix minus the sum of the powers of its microphones: 0 = they add in power, above = in phase, below = they cancel.</param>
/// <param name="SimTogetherDb">The same for the simulated mix.</param>
public sealed record MixCheck(int Pipes, double[] MixDb, double[] RealTogetherDb, double[] SimTogetherDb)
{
    /// <summary>
    /// <see cref="MixDb"/> on the low, middle and high third of each stop's compass apart (20 Nov 2026: the mix right over
    /// the whole compass, yet a piece in the middle of the keyboard +2..3 dB at 2 kHz on three organs: at one frequency
    /// the fundamental of a treble pipe and a harmonic of a middle one need not reach a far microphone alike).
    /// </summary>
    public IReadOnlyList<MixRegion> Regions { get; init; } = [];
}

/// <summary>The mix on one part of the compass: 0 = low third, 1 = middle, 2 = high.</summary>
public sealed record MixRegion(int Third, int Pipes, double[] MixDb);

public static partial class PerspectiveAnalyzer
{
    /// <summary>RipienoCheck <c>microfoni</c> measures the mix too (<see cref="CheckMix"/>); the player does not: one more convolution per microphone and pipe.</summary>
    public static bool MixChecked { get; set; }

    /// <summary>
    /// Plays pipes of the source through every simulated microphone, adds them to the source as the engine does and
    /// compares the sum with the real recordings summed frame by frame (every microphone's attack starts together in
    /// the engine too). Read in the last moments of the sustained sound all the recordings have.
    /// </summary>
    public static MixCheck? CheckMix(MicrophoneSimulation simulation, IReadOnlyList<PerspectiveGroup> groups,
        OrganRanks ranks, Func<int, int, PipeSound?> pipeOf, CancellationToken cancel = default)
    {
        var targets = simulation.Targets.Where(simulation.PerTarget.ContainsKey).ToList();
        var sets = groups
            .Select(g => (Source: g.Members.FirstOrDefault(m => m.Label == simulation.Source), Targets: targets.Select(t => g.Members.FirstOrDefault(m => m.Label == t)).ToList()))
            .Where(s => s.Source != null && s.Targets.All(t => t != null))
            .ToList();
        if (targets.Count == 0 || sets.Count == 0) return null;
        var responses = targets.Select(t => simulation.PerTarget[t]).ToList();
        var gains = targets.Select(t => Math.Pow(10, simulation.OdfDb.GetValueOrDefault(t) / 20)).ToList();
        var (mid, side) = simulation.InputGains(simulation.SourceCorrelation);

        int spots = Math.Max(3, CheckPipes / sets.Count + 1), step = Math.Max(1, sets.Count * spots / CheckPipes), pipes = 0;
        var sum = new double[4][];   // simulated mix, real mix, simulated powers summed, real powers summed
        for (int i = 0; i < sum.Length; i++) sum[i] = new double[OctaveCentres.Length];
        var thirds = Enumerable.Range(0, 3).Select(_ => (Sim: new double[OctaveCentres.Length], Real: new double[OctaveCentres.Length], Pipes: new int[1])).ToArray();
        for (int k = 0; k < sets.Count * spots && pipes < CheckPipes; k += step)
        {
            cancel.ThrowIfCancellationRequested();
            var (s, ts) = sets[k % sets.Count];
            int count = ts.Append(s).Min(m => ranks.Ranks[m!.RankIndex].Rank.Pipes.Count);
            if (count == 0) continue;
            // Every stop starts from another note (a fourth on at each one): a copy 25 ms late raises or cancels a held
            // note by its pitch alone, and the same few notes on every stop read that luck as a lack of bass (20 Nov 2026,
            // NEOCLASSIC 125 Hz -6.2 dB with the simulated ones «cancelling» by 4.2)
            int pipe = (count * (2 * (k / sets.Count % spots) + 1) / (2 * spots) + k % sets.Count * 5) % count;
            var source = pipeOf(s!.RankIndex, pipe);
            var reals = ts.Select(t => pipeOf(t!.RankIndex, pipe)).ToList();
            if (source is not { Attacks.Length: > 0 } || reals.Any(r => r is not { Attacks.Length: > 0 })) continue;
            if (MixPipe(source.Attacks[0].Sample, reals.Select(r => r!.Attacks[0].Sample).ToList(), gains, responses, simulation.Response, mid, side,
                    (float)Math.Pow(10, simulation.TrimOf(s.RankIndex, pipe) / 20)) is not { } energy) continue;
            pipes++;
            for (int i = 0; i < sum.Length; i++)
                for (int o = 0; o < OctaveCentres.Length; o++) sum[i][o] += energy[i][o];
            var third = thirds[Math.Min(2, 3 * pipe / count)];
            third.Pipes[0]++;
            for (int o = 0; o < OctaveCentres.Length; o++) { third.Sim[o] += energy[0][o]; third.Real[o] += energy[1][o]; }
        }
        if (pipes == 0) return null;
        double[] Ratio(double[] a, double[] b) => a.Select((e, o) => e > 0 && b[o] > 0 ? Db(e / b[o]) : double.NaN).ToArray();
        return new MixCheck(pipes, Ratio(sum[0], sum[1]), Ratio(sum[1], sum[3]), Ratio(sum[0], sum[2]))
        {
            Regions = thirds.Select((t, i) => new MixRegion(i, t.Pipes[0], Ratio(t.Sim, t.Real))).Where(r => r.Pipes > 0).ToList(),
        };
    }

    private static double[][]? MixPipe(SampleData source, IReadOnlyList<SampleData> reals, IReadOnlyList<double> realGains,
        IReadOnlyList<ImpulseResponse> responses, ImpulseResponse played, float mid, float side, float trim)
    {
        var holds = reals.Append(source).Select(s => s.Hold()).ToList();   // samples read on demand: decoded for the check
        try
        {
            int rate = source.SampleRate, window = SustainFrames * FftSize;
            if (reals.Any(r => r.SampleRate != rate)) return null;
            // The sustained sound ends at the last loop: after it many files hold the recorded release
            int end = reals.Append(source).Min(s => s.Loops.Count > 0 ? Math.Min(s.RawFrames, s.Loops.Max(l => l.End) + 1) : s.RawFrames);
            int start = end - window;
            if (start < rate / 2) return null;   // the room needs time to build up in the simulated one

            // The source from its first frame, narrowed as the engine feeds the response; zeros after it to flush the convolver's delay
            int late = ConvolutionReverb.HeadPartition;
            var input = new float[(end + late) * 2];
            for (int f = 0; f < end; f++)
            {
                var (l, r) = Frame(source, f);
                float m = (l + r) / 2 * mid, s = (l - r) / 2 * side;
                (input[2 * f], input[2 * f + 1]) = (m + s, m - s);
            }

            // Each microphone alone over the window: the source first, then simulated and real of every target
            float[] Window(Func<int, (float Left, float Right)> frame)
            {
                var data = new float[window * 2];
                for (int f = 0; f < window; f++) (data[2 * f], data[2 * f + 1]) = frame(start + f);
                return data;
            }
            var dry = Window(f => Frame(source, f));
            // In the simulated mix the source and what it feeds are turned by the trim of their stop (MicrophoneSimulator.FeedTrims)
            float[] Trimmed(float[] part) => trim == 1 ? part : part.Select(v => v * trim).ToArray();
            var fed = Trimmed(dry);
            var simulated = new List<float[]>();
            var real = new List<float[]>();
            float[] Through(ImpulseResponse response)
            {
                using var convolver = new ConvolutionReverb(MicrophoneSimulation.Resampled(response, rate), 0, backgroundTail: false);
                var wet = new float[input.Length];
                for (int at = 0; at < input.Length; at += 2048)
                {
                    int n = Math.Min(2048, input.Length - at);
                    convolver.Process(input.AsSpan(at, n), wet.AsSpan(at, n));
                }
                return Window(f => (wet[2 * (f + late)], wet[2 * (f + late) + 1]));
            }
            for (int t = 0; t < responses.Count; t++)
            {
                simulated.Add(Trimmed(Through(responses[t])));
                float gain = (float)realGains[t];
                var sample = reals[t];
                real.Add(Window(f => { var (l, r) = Frame(sample, f); return (l * gain, r * gain); }));
            }

            var fft = new Fft(FftSize);
            double[] Energy(IEnumerable<float[]> parts)
            {
                var mix = new float[window * 2];
                foreach (var part in parts)
                    for (int i = 0; i < mix.Length; i++) mix[i] += part[i];
                // A quarter of the level: several microphones together must not clip the 16 bits they are measured in
                var data = mix.Select(v => (short)Math.Clamp(Math.Round(v / 4), short.MinValue, short.MaxValue)).ToArray();
                return Octaves(SustainBands(new SampleData { Data = data, Channels = 2, SampleRate = rate, Loops = [new SampleLoop(0, window - 1)] }, fft));
            }
            double[] Powers(IEnumerable<float[]> parts) => parts.Select(p => Energy([p])).Aggregate((a, b) => a.Zip(b, (x, y) => x + y).ToArray());

            // The mix is what the engine plays: the one response of all of them (their direct parts are one copy there,
            // MicrophoneSimulator.SharedDirect), not the sum of each microphone's own; the powers are of each one alone
            var simMix = Energy([fed, Trimmed(Through(played))]);
            var realMix = Energy(real.Prepend(dry));
            var simPowers = Powers(simulated.Prepend(fed));
            var realPowers = Powers(real.Prepend(dry));
            // An octave the real mix hardly has holds only the noise of the recording
            double floor = realMix.Max() * MinOctaveShare;
            for (int o = 0; o < realMix.Length; o++)
                if (realMix[o] < floor) simMix[o] = realMix[o] = simPowers[o] = realPowers[o] = 0;
            return [simMix, realMix, simPowers, realPowers];
        }
        finally
        {
            foreach (var hold in holds) hold.Dispose();
        }
    }
}
