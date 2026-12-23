using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The level of an organ, measured on the organ itself (Hauptwerk's "organ trim", found instead of asked): the full
/// organ is played on an engine of its own, off the audio thread, and when its peak at the normal volume would reach
/// the limiter the whole organ is turned down by a fixed amount. A fixed level keeps the organ's own dynamics (one
/// stop against the tutti) that a limiter at work flattens; the limiter stays as a safety net for what is louder
/// still (couplers, both hands full). An organ that fits is left alone: the level is only ever lowered.
/// </summary>
public static class OrganLevel
{
    /// <summary>The master volume the measure refers to: the player's default, -12 dB.</summary>
    public const float ReferenceMaster = 0.25f;

    /// <summary>Where the peak of the full organ is brought, in dBFS at the reference volume.</summary>
    public const double TargetDb = -3;

    /// <summary>The most an organ is ever turned down.</summary>
    public const double MaxTrimDb = 18;

    /// <summary>
    /// Ripieno's blower under the measured level by default (9 Dec 2026: the user had to set «Volume elettroventilatore» to -11
    /// on the first organ heard and asked for it as the standard, the per-organ control back at 0).
    /// </summary>
    public const double StandardBlowerDb = -11;

    private const double Seconds = 2.5, SettleSeconds = 0.3;
    private static readonly int[] Chord = [0, 4, 7, 12];

    /// <summary>
    /// How much Ripieno's blower (<see cref="SyntheticBlower"/>, made for an organ whose full organ peaks at
    /// <see cref="TargetDb"/>) is moved so it stands as far under this organ as under that one: the organ's correction
    /// turns it down with the organ, this gives it back and follows the organ's own loudness instead (9 Dec 2026, the user:
    /// «allo stesso volume dell'organo caricato e regolato, né fastidioso né inudibile»). <paramref name="fullDb"/> is the
    /// full organ's peak at the reference volume before the correction; organs measured before it was kept give it back
    /// from their correction (exact unless it was 0 or the largest).
    /// </summary>
    public static double SyntheticBlowerDb(double? fullDb, double? trimDb) => RipienoNoiseDb(fullDb, trimDb) + StandardBlowerDb;

    /// <summary>
    /// The move that keeps a noise made by Ripieno (its blower, its drawstop noise: <see cref="SyntheticStopAction"/>) as far
    /// under this organ as under one whose full organ peaks at <see cref="TargetDb"/>; see <see cref="SyntheticBlowerDb"/>.
    /// </summary>
    public static double RipienoNoiseDb(double? fullDb, double? trimDb)
    {
        double? full = fullDb ?? (trimDb is < 0 and var t ? TargetDb - t : null);
        return full is { } f ? Math.Clamp(f - TargetDb, -MaxTrimDb, MaxTrimDb) : 0;
    }

    /// <summary>The full organ's peak in dBFS at the reference volume, from <see cref="FullOrganPeak"/>; null when not measured.</summary>
    public static double? FullDb(double peak) => double.IsNaN(peak) || peak <= 0 ? null : Math.Round(20 * Math.Log10(peak * ReferenceMaster), 1);

    /// <summary>The correction for a full organ peaking at <paramref name="peak"/> (linear, master volume 1): 0 or negative dB.</summary>
    public static double TrimDb(double peak) =>
        double.IsNaN(peak) || peak <= 0 ? 0 : Math.Clamp(TargetDb - 20 * Math.Log10(peak * ReferenceMaster), -MaxTrimDb, 0);

    // ------------------------------------------------------------------ the same loudness for every organ

    /// <summary>
    /// Where the loudness (RMS) of the full organ is brought, dBFS at the reference volume, when every organ plays at the
    /// same level (9 Dec 2026, the user: «alcuni a -15 altri a +6 suonano come il -15»: the same slider, the same loudness).
    /// </summary>
    public const double TargetRmsDb = -15;

    /// <summary>The most a quiet organ is raised.</summary>
    public const double MaxRaiseDb = 18;

    /// <summary>The full organ's peak at the reference volume never goes past this once raised: the default volume stays clear of the limiter.</summary>
    public const double PeakCeilingDb = -1;

    /// <summary>The full organ's RMS in dBFS at the reference volume; null when not measured.</summary>
    public static double? FullRmsDb(double rms) => double.IsNaN(rms) || rms <= 0 ? null : Math.Round(20 * Math.Log10(rms * ReferenceMaster), 1);

    /// <summary>
    /// The correction that brings every organ to the same loudness: its full organ's RMS to <see cref="TargetRmsDb"/>,
    /// up or down, its peak never left past <see cref="PeakCeilingDb"/>: an organ at the right loudness whose full organ
    /// peaks higher is turned down as far as the peak asks (else the limiter would flatten its tutti). Both in dBFS at
    /// the reference volume.
    /// </summary>
    /// <remarks>
    /// With the organ's reference stop measured (<paramref name="stopRmsDb"/>, its Principale 8' alone) the loudness wanted
    /// is halfway between «full organ to <see cref="TargetRmsDb"/>» and «Principale to <see cref="TargetStopRmsDb"/>»
    /// (11 Dec 2026, the user: one stop sounded far louder on SP Modern than on QT8, the full organ alone evened them).
    /// </remarks>
    public static double EvenTrimDb(double fullPeakDb, double fullRmsDb, double? stopRmsDb = null)
    {
        double want = TargetRmsDb - fullRmsDb;
        if (stopRmsDb is { } stop && stop > fullRmsDb - MaxStopBelowFullDb) want = (want + TargetStopRmsDb - stop) / 2;
        return Math.Round(Math.Clamp(Math.Min(want, PeakCeilingDb - fullPeakDb), -MaxTrimDb, MaxRaiseDb), 1);
    }

    /// <summary>
    /// Where the Principale 8' alone is brought: the full-organ target less the median distance between full organ and
    /// Principale over the 40 organs of the office PC (11.7 dB, 11 Dec 2026, from 5.9 on QT8 to 23 on Forcalquier).
    /// </summary>
    public const double TargetStopRmsDb = TargetRmsDb - 12;

    /// <summary>
    /// The way <see cref="ReferenceStopLevel"/> finds its stop: 2 = through the switches too, never a bass half (11 Dec 2026;
    /// way 1 missed it on 29 organs of 40). A level kept by an older way is measured again.
    /// </summary>
    public const int ReferenceStopWay = 2;

    /// <summary>A reference stop further than this under its full organ is not a fair yardstick (a half stop, a wrong pick): ignored.</summary>
    private const double MaxStopBelowFullDb = 30;

    /// <summary>
    /// The one rule for the level an organ plays at, dB: the same loudness for all (<paramref name="even"/>, the default)
    /// or the older way, only turned down when its full organ would reach the limiter. 0 while not measured.
    /// </summary>
    public static double PlayTrimDb(bool even, double? fullPeakDb, double? fullRmsDb, double? oldTrimDb, double? stopRmsDb = null) =>
        even && fullPeakDb is { } peak && fullRmsDb is { } rms ? EvenTrimDb(peak, rms, stopRmsDb)
        : oldTrimDb ?? (fullPeakDb is { } p ? Math.Round(Math.Clamp(TargetDb - p, -MaxTrimDb, 0), 1) : 0);

    /// <summary>What the full organ gives at master volume 1, before the limiter (linear); NaN when not measured.</summary>
    public readonly record struct FullOrgan(double Peak, double Rms)
    {
        public static readonly FullOrgan None = new(double.NaN, double.NaN);
        public bool Measured => !double.IsNaN(Peak) && Peak > 0;
    }

    /// <summary>Peak of the full organ at master volume 1 (<see cref="FullOrganLevel"/>).</summary>
    public static double FullOrganPeak(GoOrgan odf, OrganSound sound, int sampleRate, MicrophoneSimulation? simulation = null,
        CancellationToken cancel = default, int mixThreads = 1) =>
        FullOrganLevel(odf, sound, sampleRate, simulation, cancel, mixThreads).Peak;

    /// <summary>
    /// Peak and RMS of the full organ at master volume 1, before the limiter: every stop of every manual drawn (no couplers),
    /// a four-note chord on each manual and the bass note on the pedal, held for a couple of seconds. The engine plays at
    /// -24 dB so its limiter never acts, and the figures are given back at master volume 1. Samples read on demand are
    /// decoded for the measure only when <paramref name="decodeOnDemand"/> (at load, before the organ plays: the ones the
    /// chord uses, given back after), else the measure is NaN.
    /// </summary>
    /// <param name="mixThreads">1 = this thread alone (behind an organ being played); 0 = every core, while the organ is still loading.</param>
    public static FullOrgan FullOrganLevel(GoOrgan odf, OrganSound sound, int sampleRate, MicrophoneSimulation? simulation = null,
        CancellationToken cancel = default, int mixThreads = 1, bool decodeOnDemand = false) =>
        Measure(odf, sound, sampleRate, simulation, cancel, mixThreads, decodeOnDemand, organ =>
        {
            organ.DrawEveryStop();
            for (int m = 0; m < organ.Manuals.Count; m++)
            {
                bool pedal = odf.HasPedals && m == 0;
                int c = Math.Max(organ.Manuals[m].FirstAccessibleMidiNote, pedal ? 36 : 60);
                foreach (int step in pedal ? Chord.Take(1) : Chord) organ.Manuals[m].SetMidiNoteState(c + step, 100);
            }
            return true;
        });

    /// <summary>
    /// The yardstick of one stop (10 Dec 2026, the user: «la misura del principale, così hai il metro»): the Principale 8'
    /// alone (any 8' flue when the organ names none, never a reed; <see cref="Liturgy.HymnRegistration"/> knows the names) under the same
    /// chord on its manual, measured as <see cref="FullOrganLevel"/>. Tells how loud this organ is with few stops, where
    /// the full organ tells how loud with all. Not measured, and no name, when no manual has such a stop.
    /// </summary>
    public static (FullOrgan Level, string? Stop) ReferenceStopLevel(GoOrgan odf, OrganSound sound, int sampleRate, MicrophoneSimulation? simulation = null,
        CancellationToken cancel = default, int mixThreads = 1, bool decodeOnDemand = false)
    {
        string? stop = null;
        var level = Measure(odf, sound, sampleRate, simulation, cancel, mixThreads, decodeOnDemand, organ =>
        {
            // A manual with a principal 8' first, then any manual with an 8'; the pedal never
            foreach (bool principalOnly in new[] { true, false })
                for (int m = odf.HasPedals ? 1 : 0; m < organ.Manuals.Count; m++)
                {
                    var stops = organ.Manuals[m].Stops;
                    var names = stops.Select(s => s.IsNoise || s.IsForEffects || !s.IsReachable ? "" : s.Name).ToList();
                    if (principalOnly && !Liturgy.HymnRegistration.HasPrincipal8(names)) continue;
                    if (Liturgy.HymnRegistration.ForManual(names, Liturgy.HymnSound.Principale) is not [var index, ..]) continue;
                    stops[index].Engage(true);
                    stop = stops[index].Name;
                    int c = Math.Max(organ.Manuals[m].FirstAccessibleMidiNote, 60);
                    foreach (int step in Chord) organ.Manuals[m].SetMidiNoteState(c + step, 100);
                    return true;
                }
            return false;
        });
        return (level, level.Measured ? stop : null);
    }

    /// <summary>What <paramref name="play"/> draws and holds on an engine of its own, measured (false = nothing to play).</summary>
    private static FullOrgan Measure(GoOrgan odf, OrganSound sound, int sampleRate, MicrophoneSimulation? simulation,
        CancellationToken cancel, int mixThreads, bool decodeOnDemand, Func<OrganController, bool> play)
    {
        bool onDemand = sound.Pipes.Any(p => p != null && p.Attacks.Any(a => a.Sample.Demand != null));
        if (onDemand && !decodeOnDemand) return FullOrgan.None;

        const float master = 1f / 16;
        var holds = new List<IDisposable>();
        try
        {
            using var engine = new SoundEngine(sampleRate) { MasterGain = master, MixThreads = mixThreads, RandomDetuneCents = 0, Quality = QualityMode.Exact };
            engine.SetOrgan(sound);
            var block = new float[512 * 2];
            engine.Render(block);   // takes the organ
            if (simulation != null)
            {
                engine.SetMicrophoneSimulation(sound, simulation);
                while (engine.MicrophoneSimulationBuilding && !cancel.IsCancellationRequested) { engine.Render(block); Thread.Sleep(10); }
            }

            var organ = new OrganController(odf, engine, engine.SetTremulant, engine.SetWindchestGain);
            organ.Start();
            if (!play(organ)) return FullOrgan.None;

            int blocks = (int)(Seconds * sampleRate / 512), settle = (int)(SettleSeconds * sampleRate / 512);
            float peak = 0f;
            double sum = 0;
            long count = 0;
            for (int b = 0; b < blocks; b++)
            {
                if (cancel.IsCancellationRequested) return FullOrgan.None;
                engine.Render(block);
                if (b == 0 && onDemand)
                {
                    // The voices have started on the starts in memory: the whole of each sample they play is decoded now,
                    // so they move onto it instead of asking the decoders (SampleData.Hold)
                    var samples = engine.DemandSamplesPlaying();
                    var held = new IDisposable[samples.Count];
                    Parallel.For(0, samples.Count, new ParallelOptions { CancellationToken = cancel }, i => held[i] = samples[i].Hold(giveBack: true));
                    holds.AddRange(held.Where(h => h != null));
                }
                if (b < settle) continue;
                peak = Math.Max(peak, engine.Peak);
                foreach (float s in block) sum += (double)s * s;
                count += block.Length;
            }
            return peak > 0f && count > 0 ? new FullOrgan(peak / master, Math.Sqrt(sum / count) / master) : FullOrgan.None;
        }
        catch (OperationCanceledException) { return FullOrgan.None; }
        finally
        {
            foreach (var h in holds) h.Dispose();
        }
    }
}
