using System.Globalization;
using System.Text;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>The deviation of one simulated microphone from the real one, medians over the pipes checked.</summary>
/// <param name="OctaveDb">Level of the sustained sound, simulated minus real, per octave (<see cref="PerspectiveAnalyzer.OctaveCentres"/>); NaN where not measured.</param>
/// <param name="DecayRatio">Release decay, simulated over real, per octave; NaN where not measured.</param>
public sealed record SimulationCheck(string Label, int Pipes, double[] OctaveDb, double[] DecayRatio, double[]? RoomDb = null)
{
    /// <summary>Room noises the figures are the mean of (<see cref="PerspectiveAnalyzer.CheckSeeds"/>); 1 = the simulation that is played.</summary>
    public int Seeds { get; init; } = 1;

    /// <summary>How far apart the noises are on <see cref="OctaveDb"/>, highest minus lowest per octave; null with one noise.</summary>
    public double[]? OctaveSpreadDb { get; init; }

    /// <summary>
    /// The mean of the same check made with different room noises (31 Oct 2026: with one noise the verdict of NEOCLASSIC
    /// changed with the seed, a few strong partials through one random room; a real room is as random, so what tells
    /// the simulator apart from the luck of one noise is the mean). Octaves not measured in a run are left out of it.
    /// </summary>
    public static IReadOnlyList<SimulationCheck> MeanOf(IReadOnlyList<IReadOnlyList<SimulationCheck>> runs)
    {
        if (runs.Count == 0) return [];
        if (runs.Count == 1) return runs[0];
        static double[] Mean(IEnumerable<double[]> rows, int length) => Enumerable.Range(0, length)
            .Select(o => rows.Select(r => r[o]).Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Average()).ToArray();
        var mean = new List<SimulationCheck>();
        foreach (var first in runs[0])
        {
            var same = runs.Select(r => r.FirstOrDefault(c => c.Label == first.Label)).Where(c => c != null).Select(c => c!).ToList();
            int octaves = first.OctaveDb.Length;
            var spread = Enumerable.Range(0, octaves).Select(o =>
            {
                var seen = same.Select(c => c.OctaveDb[o]).Where(v => !double.IsNaN(v)).ToList();
                return seen.Count < 2 ? double.NaN : seen.Max() - seen.Min();
            }).ToArray();
            mean.Add(first with
            {
                OctaveDb = Mean(same.Select(c => c.OctaveDb), octaves),
                DecayRatio = Mean(same.Select(c => c.DecayRatio), first.DecayRatio.Length),
                RoomDb = first.RoomDb == null ? null : Mean(same.Where(c => c.RoomDb != null).Select(c => c.RoomDb!), first.RoomDb.Length),
                Seeds = same.Count,
                OctaveSpreadDb = spread,
            });
        }
        return mean;
    }

    /// <summary>Within 3 dB on 125 Hz-4 kHz and 20% on the decays (where both were measured).</summary>
    public bool Faithful =>
        Enumerable.Range(0, 6).All(o => double.IsNaN(OctaveDb[o]) || Math.Abs(OctaveDb[o]) <= 3) &&
        DecayRatio.Take(6).All(r => double.IsNaN(r) || Math.Abs(r - 1) <= 0.2);

    public override string ToString()
    {
        var ci = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.Append(ci, $"verifica {Label} simulato contro vero su {Pipes} canne: timbro");
        for (int o = 0; o < OctaveDb.Length; o++) text.Append(ci, $" {Hz(PerspectiveAnalyzer.OctaveCentres[o])} {(double.IsNaN(OctaveDb[o]) ? "-" : OctaveDb[o].ToString("+0.0;-0.0", ci))}");
        text.Append(" dB; decadimento simulato/vero");
        for (int o = 0; o < DecayRatio.Length; o++) text.Append(ci, $" {Hz(PerspectiveAnalyzer.OctaveCentres[o])} {(double.IsNaN(DecayRatio[o]) ? "-" : DecayRatio[o].ToString("0.00", ci))}");
        text.Append(Faithful ? " -> fedele (entro 3 dB e 20%)" : " -> si discosta (oltre 3 dB o 20%)");
        return text.ToString();
    }

    private static string Hz(double hz) => hz >= 1000 ? (hz / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : hz.ToString("0", CultureInfo.InvariantCulture);
}

public static partial class PerspectiveAnalyzer
{
    /// <summary>Pipes compared per simulated microphone. Few at load; a number to read needs hundreds (31 Oct 2026: with 36 a few loud pipes gave +7 dB at 500 Hz, with 300 under +5).</summary>
    public static int CheckPipes { get; set; } = 36;

    /// <summary>
    /// Room noises the check is made with: 1 at load (the simulation that is played, for the log), 3 in RipienoCheck
    /// <c>microfoni</c>, where the verdict must not depend on the luck of one noise (<see cref="SimulationCheck.MeanOf"/>).
    /// </summary>
    public static int CheckSeeds { get; set; } = 1;

    /// <summary>
    /// The check is made also when the measures came from the cache (RipienoCheck <c>microfoni</c>: 17 Nov 2026, an organ
    /// measured before gave «nessuna canna confrontabile»). The player checks only what it has just measured: the check
    /// reads hundreds of files of the microphones left out.
    /// </summary>
    public static bool CheckCached { get; set; }
    /// <summary>An octave counts when it reaches this share of the energy of the loudest one (-40 dB).</summary>
    private const double MinOctaveShare = 1e-4;
    private const double CheckSustainSeconds = 1.5, CheckReleaseSeconds = 4;

    /// <summary>
    /// Plays a few pipes of the source microphone through the simulation of each target and measures them as the real
    /// ones were measured (sustained timbre per octave, decay of the release per octave): a number, not an impression,
    /// of how close the simulated microphone gets. The release is played after <see cref="CheckSustainSeconds"/> of
    /// sustained sound, so the room it carries is built up as in the real recording.
    /// </summary>
    /// <param name="pipeOf">The sound of a pipe (rank index, 0-based pipe), loaded or read for the check; null when missing.</param>
    public static IReadOnlyList<SimulationCheck> Check(MicrophoneSimulation simulation, IReadOnlyList<PerspectiveGroup> groups,
        OrganRanks ranks, Func<int, int, PipeSound?> pipeOf, CancellationToken cancel = default)
    {
        var checks = new List<SimulationCheck>();
        foreach (var target in simulation.Targets)
        {
            if (!simulation.PerTarget.TryGetValue(target, out var response)) continue;
            var pairs = groups
                .Select(g => (Source: g.Members.FirstOrDefault(m => m.Label == simulation.Source), Target: g.Members.FirstOrDefault(m => m.Label == target)))
                .Where(p => p.Source != null && p.Target != null)
                .ToList();
            if (pairs.Count == 0) continue;
            var spots = Math.Max(3, CheckPipes / pairs.Count + 1);   // positions along each compass: low, middle, high and between
            double[] simEnergy = new double[OctaveCentres.Length], realEnergy = new double[OctaveCentres.Length], simRoomEnergy = new double[OctaveCentres.Length], realRoomEnergy = new double[OctaveCentres.Length];
            var decay = OctaveCentres.Select(_ => new List<double>()).ToArray();
            int pipes = 0;
            var step = Math.Max(1, pairs.Count * spots / CheckPipes);
            for (int k = 0; k < pairs.Count * spots && pipes < CheckPipes; k += step)
            {
                cancel.ThrowIfCancellationRequested();
                var (s, t) = pairs[k % pairs.Count];
                int count = Math.Min(ranks.Ranks[s!.RankIndex].Rank.Pipes.Count, ranks.Ranks[t!.RankIndex].Rank.Pipes.Count);
                if (count == 0) continue;
                int i = count * (2 * (k / pairs.Count % spots) + 1) / (2 * spots);   // low, middle and high pipes: each octave needs pipes that have it
                var source = pipeOf(s.RankIndex, i);
                var real = pipeOf(t.RankIndex, i);
                if (source is not { Attacks.Length: > 0, Releases.Length: > 0 } || real is not { Attacks.Length: > 0, Releases.Length: > 0 }) continue;
                if (CheckPipe(source, real, response) is not { } result) continue;
                pipes++;
                for (int o = 0; o < OctaveCentres.Length; o++)
                {
                    simEnergy[o] += result.Sim[o];
                    realEnergy[o] += result.Real[o];
                    simRoomEnergy[o] += result.SimRoom[o];
                    realRoomEnergy[o] += result.RealRoom[o];
                    if (!double.IsNaN(result.Decay[o])) decay[o].Add(result.Decay[o]);
                }
            }
            if (pipes == 0) continue;
            checks.Add(new SimulationCheck(target, pipes,
                // Energies summed, as the profile does: one partial of one pipe through a room is a lottery, the sum is what the ear gets
                simEnergy.Select((e, o) => e > 0 && realEnergy[o] > 0 ? Db(e / realEnergy[o]) - simulation.OdfDb.GetValueOrDefault(target) : double.NaN).ToArray(),
                decay.Select(v => v.Count == 0 ? double.NaN : Median(v)).ToArray(),
                simRoomEnergy.Select((e, o) => e > 0 && realRoomEnergy[o] > 0 ? Db(e / realRoomEnergy[o]) - simulation.OdfDb.GetValueOrDefault(target) : double.NaN).ToArray()));
        }
        return checks;
    }

    private static (double[] Sim, double[] Real, double[] Decay, double[] SimRoom, double[] RealRoom)? CheckPipe(PipeSound source, PipeSound real, ImpulseResponse response)
    {
        var attack = source.Attacks[0].Sample;
        var release = source.Releases[0];
        using var holdAttack = attack.Hold();   // samples read on demand: decoded for the check (SampleData.Hold)
        using var holdRelease = release.Sample.Hold();
        int rate = attack.SampleRate;
        if (attack.RawFrames < FftSize) return null;

        // The source: sustained sound (looped when it can be), then its release. The sustain holds the fade-in, half a
        // second for the room to build up and the whole measuring window of SustainBands, whatever the sample rate:
        // a window running into the release would read the room dying away as sustained level
        int fadeIn = rate / 5, window = SustainFrames * FftSize;
        int sustain = Math.Max((int)(CheckSustainSeconds * rate), fadeIn + rate / 2 + window);
        int releaseFrames = Math.Min(release.Sample.RawFrames - release.Start, (int)(CheckReleaseSeconds * rate));
        if (releaseFrames < ReleaseFft * 4) return null;
        var input = new float[(sustain + releaseFrames) * 2];
        int loopStart = attack.Loops.Count > 0 ? attack.Loops[0].Start : (int)(attack.RawFrames * 0.3);
        int loopEnd = attack.Loops.Count > 0 ? attack.Loops[0].End : attack.RawFrames - 1;
        for (int f = 0, at = loopStart; f < sustain; f++, at = at >= loopEnd ? loopStart : at + 1)
            (input[2 * f], input[2 * f + 1]) = Frame(attack, at);
        for (int f = 0; f < releaseFrames; f++)
            (input[2 * (sustain + f)], input[2 * (sustain + f) + 1]) = Frame(release.Sample, release.Start + f);

        // Faded in: a note starting from nothing is a click, and the room would ring with it in octaves the pipe does not have
        for (int f = 0; f < fadeIn; f++)
        {
            float g = (float)(0.5 - 0.5 * Math.Cos(Math.PI * f / fadeIn));
            input[2 * f] *= g;
            input[2 * f + 1] *= g;
        }

        // Through the simulation, as the engine plays it (the convolver's head partition late)
        var ir = MicrophoneSimulation.Resampled(response, rate);
        using var convolver = new ConvolutionReverb(ir, 0, backgroundTail: false);
        var wet = new float[input.Length];
        for (int at = 0; at < input.Length; at += 2048)
        {
            int n = Math.Min(2048, input.Length - at);
            convolver.Process(input.AsSpan(at, n), wet.AsSpan(at, n));
        }
        int late = ConvolutionReverb.HeadPartition;
        var simulated = new SampleData
        {
            Data = wet.Select(v => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue)).ToArray(),
            Channels = 2,
            SampleRate = rate,
            Loops = [new SampleLoop(sustain - window, sustain - 1)],   // SustainBands measures from the loop start
        };

        var fft = new Fft(FftSize);
        var releaseFft = new Fft(ReleaseFft);
        var simBands = SustainBands(simulated, fft);
        using var holdReal = real.Attacks[0].Sample.Hold();
        using var holdRealRelease = real.Releases[0].Sample.Hold();
        var realBands = SustainBands(real.Attacks[0].Sample, fft);
        var (_, simDecay, _) = ReleaseRoom(simulated, sustain + late, releaseFft);
        var (_, realDecay, _) = ReleaseRoom(real.Releases[0].Sample, Math.Max(0, real.Releases[0].Start), releaseFft);

        // An octave the real pipe hardly has (under its fundamental) holds only the noise of the recording: nothing to compare
        var realOctaves = Octaves(realBands);
        var simRoom = Octaves(RoomBands(simulated, sustain + late, fft));
        var realRoom = Octaves(RoomBands(real.Releases[0].Sample, Math.Max(0, real.Releases[0].Start), fft));
        double floor = realOctaves.Max() * MinOctaveShare;
        double[] simEnergy = new double[OctaveCentres.Length], realEnergy = new double[OctaveCentres.Length], simRoomEnergy = new double[OctaveCentres.Length], realRoomEnergy = new double[OctaveCentres.Length];
        var ratio = new double[OctaveCentres.Length];
        for (int o = 0; o < OctaveCentres.Length; o++)
        {
            double sim = 0, rl = 0;
            for (int b = 0; b < BandCentres.Length; b++)
                if (Math.Abs(Math.Log2(BandCentres[b] / OctaveCentres[o])) <= 0.5) { sim += simBands[b]; rl += realBands[b]; }
            bool audible = realOctaves[o] >= floor;
            if (audible) { simEnergy[o] = sim; realEnergy[o] = rl; simRoomEnergy[o] = simRoom[o]; realRoomEnergy[o] = realRoom[o]; }
            ratio[o] = audible && simDecay[o] > 0 && realDecay[o] > 0 ? simDecay[o] / realDecay[o] : double.NaN;
        }
        return (simEnergy, realEnergy, ratio, simRoomEnergy, realRoomEnergy);
    }

    /// <summary>Power per band 50-150 ms after the release: the pipe has stopped, what is left is the room alone.</summary>
    internal static double[] RoomBands(SampleData sample, int start, Fft fft)
    {
        int rate = sample.SampleRate, ch = sample.Channels, from = start + rate / 20, frames = rate / 10;
        if (from + frames > sample.RawFrames) return new double[BandCentres.Length];
        var data = new short[frames * ch];
        for (int i = 0; i < data.Length; i++) data[i] = (short)Math.Clamp(Math.Round((double)sample[from * ch + i]), short.MinValue, short.MaxValue);
        return SustainBands(new SampleData { Data = data, Channels = ch, SampleRate = rate, Loops = [new SampleLoop(0, frames - 1)] }, fft);
    }

    /// <summary>One frame of a sample as stereo (a mono one on both sides).</summary>
    private static (float Left, float Right) Frame(SampleData sample, int frame)
    {
        if ((uint)frame >= (uint)sample.RawFrames) return (0, 0);
        return sample.Channels == 1
            ? (sample[frame], sample[frame])
            : (sample[frame * sample.Channels], sample[frame * sample.Channels + 1]);
    }
}
