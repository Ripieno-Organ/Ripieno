using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// How a microphone standing at one of the four places hears the organ against the direct one: the recipe.
/// </summary>
/// <param name="Kind"><see cref="PerspectiveFinder.Direct"/>...<see cref="PerspectiveFinder.Rear"/>.</param>
/// <param name="LevelDb">Default level; the two sets disagree on it (+2.4 to -6.6 dB), so it is a choice, on the soft side.</param>
/// <param name="ShareUp">How much more of the sustained sound is room, as a share (0.12 = 12 points).</param>
/// <param name="Stereo">L/R correlation as a part of the direct one's.</param>
/// <param name="Decay">Broadband release decay as a multiple of the direct one's.</param>
/// <param name="OctaveDecay">The same per octave (<see cref="PerspectiveAnalyzer.OctaveCentres"/>), each octave against the direct one's own.</param>
/// <param name="BassFromMid">
/// The release decay at 125, 250 and 500 Hz as a multiple of the direct one's at 1 kHz: what the bass rings at least
/// (<see cref="InventedMicrophones.DecayRatios"/>). Empty = no such floor.
/// </param>
/// <param name="HighsDb">Timbre at 2, 4 and 8 kHz, dB (flat below, held above).</param>
public sealed record MicrophoneRecipe(string Name, int Kind, double LevelDb, double DelayMs, double ShareUp, double Stereo, double Decay,
    double[] OctaveDecay, double[] BassFromMid, double[] HighsDb);

/// <summary>
/// THE owner of the microphones a set was not recorded with (7 Dec 2026, user: «ricavare anche gli altri da uno solo»,
/// all four on every organ with Noordbroek's names). Each one a set lacks is a <see cref="PerspectiveMeasure"/> made
/// from the measure of the nearest real microphone and the difference between two recipes; from there on it is a
/// simulated microphone like any other (<see cref="MicrophoneSimulator"/>).
/// The numbers: «Buckeburg Surround Demo» (Direct / Diffuse / Rear, 47 stops) and «Noordbroek Surround DEMO» (Direct /
/// Diffuse / Distant / Rear, 9 stops) measured at home with <c>RipienoCheck microfoni --ricetta</c>
/// (docs/wip/ricette-microfoni), the mean of the two; Distant, which only Noordbroek has, half way between Diffuse and
/// Rear on the decays as it stands there. Numbers measured on those sets, never a sample or a response of theirs.
/// The bass tails (7 Dec 2026 night, the invented ones against the real ones at home: x1.56 at 125 Hz on Buckeburg,
/// x0.80 at 250 Hz on Noordbroek with one ratio per octave): the two sets disagree on «bass decay far / bass decay
/// close» (1.19 against 2.09 at 125 Hz for the rear one) because Noordbroek's close microphone hears a bass that dies
/// in half the time of its middle (1.70 s against 3.39 s), Buckeburg's does not (2.00 against 2.31). They agree on
/// «bass decay far / 1 kHz decay close» (1.05 and 1.03): a far microphone hears the room, whose bass rings about as
/// long as its middle whatever the close one caught. So each bass octave is the longer of the two: its own times a
/// small ratio (Buckeburg's), or the 1 kHz one times <see cref="MicrophoneRecipe.BassFromMid"/>.
/// The direct microphone is never invented: the room cannot be taken out of a recording.
/// </summary>
public static class InventedMicrophones
{
    /// <summary>The microphone the others are told from: the recipe that changes nothing.</summary>
    public static readonly MicrophoneRecipe Direct = new("Diretto", PerspectiveFinder.Direct, 0, 0, 0, 1, 1, [1, 1, 1, 1, 1, 1, 1], [], [0, 0, 0]);

    /// <summary>The ones that can be invented, the closest first.</summary>
    public static readonly IReadOnlyList<MicrophoneRecipe> All =
    [
        new("Diffuso", PerspectiveFinder.Diffuse, -3, 3, 0.12, 0.55, 1.17, [1.12, 1.12, 1.15, 1.15, 1.11, 1.13, 1.20], [0.86, 1.08, 1.12], [0, -1.5, -2]),
        new("Distante", PerspectiveFinder.Distant, -4, 7, 0.15, 0.30, 1.21, [1.15, 1.15, 1.18, 1.20, 1.17, 1.19, 1.27], [0.90, 1.19, 1.17], [-0.5, -2, -4]),
        new("Posteriore", PerspectiveFinder.Rear, -5, 40, 0.14, 0.10, 1.25, [1.18, 1.15, 1.20, 1.24, 1.22, 1.24, 1.34], [1.04, 1.19, 1.23], [-0.5, -2, -3.5]),
    ];

    /// <summary>1 kHz in <see cref="PerspectiveAnalyzer.OctaveCentres"/>: the octave the bass floor is told from.</summary>
    private const int MidOctave = 3;

    /// <summary>
    /// The simulator's room is fed by the source's own release, which rings on by itself: what comes out lasts longer
    /// than the decay asked for (7 Dec 2026, Pibrac, each invented one against the recipe: x1.07-1.19 on 125 Hz-4 kHz,
    /// 1.12 in the middle; the same excess at home on Buckeburg). The decays asked of the simulator are shortened by this.
    /// </summary>
    internal const double SimulatorLengthens = 1.12;

    /// <summary>
    /// How much longer than <paramref name="s"/> the release of the microphone <paramref name="to"/> rings, per octave:
    /// the ratio of the two recipes, and in the bass at least the source's 1 kHz decay (taken back to the direct place)
    /// times <see cref="MicrophoneRecipe.BassFromMid"/>. The one place that says it (the measure and RipienoCheck read it).
    /// </summary>
    public static double[] DecayRatios(PerspectiveMeasure s, MicrophoneRecipe from, MicrophoneRecipe to)
    {
        double Own(int o) => OwnDecay(s, o);
        return to.OctaveDecay.Select((far, o) =>
        {
            double ratio = far / from.OctaveDecay[o];
            if (o < to.BassFromMid.Length && Own(o) > 0)
                ratio = Math.Max(ratio, Own(MidOctave) / from.OctaveDecay[MidOctave] * to.BassFromMid[o] / Own(o));
            return ratio;
        }).ToArray();
    }

    public static MicrophoneRecipe Of(int kind) => kind == PerspectiveFinder.Direct ? Direct : All.First(r => r.Kind == kind);

    /// <summary>
    /// The names of the ones invented for a set, for the pages, in the language of the program: all of them for a set recorded with one microphone
    /// (<paramref name="labels"/> null or empty), else the ones it lacks (<see cref="For"/>).
    /// </summary>
    public static IReadOnlyList<string> NamesFor(IReadOnlyList<string>? labels) =>
        labels is { Count: > 0 } ? For(labels).Select(i => L.T(i.Recipe.Name)).ToList() : All.Select(r => L.T(r.Name)).ToList();

    /// <summary>
    /// The microphones to invent for a set recorded with <paramref name="labels"/> (the closest first), each with the
    /// real one it is made from: the nearest one closer than it, else the closest there is.
    /// </summary>
    public static IReadOnlyList<(MicrophoneRecipe Recipe, string From, int FromKind)> For(IReadOnlyList<string> labels)
    {
        var kinds = PerspectiveFinder.KindsOf(labels);
        var result = new List<(MicrophoneRecipe, string, int)>();
        foreach (var recipe in All.Where(r => !kinds.Contains(r.Kind)))
        {
            int from = Enumerable.Range(0, kinds.Length).Where(i => kinds[i] < recipe.Kind).OrderByDescending(i => kinds[i]).DefaultIfEmpty(-1).First();
            if (from < 0) from = Array.IndexOf(kinds, kinds.Min());
            // A real microphone standing beyond it: nothing closer to make it from, and what is there already hears more room
            if (kinds[from] > recipe.Kind) continue;
            result.Add((recipe, labels[from], kinds[from]));
        }
        return result;
    }

    /// <summary>The release decay of one octave as measured; the broadband one where that octave was not.</summary>
    private static double OwnDecay(PerspectiveMeasure s, int o) =>
        o < s.OctaveDecaySeconds.Length && s.OctaveDecaySeconds[o] > 0 ? s.OctaveDecaySeconds[o] : s.DecaySeconds;

    /// <summary>A source that hardly rings (a dry set) gets at least this much longer a tail: 1.15 of nothing is nothing (31 Oct 2026).</summary>
    private const double DryDecay = 1.5;

    /// <summary>
    /// The measure of the microphone <paramref name="to"/> from the one of a real microphone standing at
    /// <paramref name="from"/> (<see cref="Direct"/> for the only microphone of a set): what the recipes differ in,
    /// on top of what was measured.
    /// </summary>
    public static PerspectiveMeasure Measure(PerspectiveMeasure s, MicrophoneRecipe from, MicrophoneRecipe to)
    {
        // Never less room than the real one hears (17 Nov 2026: a set whose only microphone is already far, over 80% room,
        // got a target with less room than its source: the direct part came out raised, +2 dB instead of -4)
        double up = Math.Max(0, to.ShareUp - from.ShareUp);
        double share = double.IsNaN(s.ReverberantShare) ? 0.3 + up : Math.Max(s.ReverberantShare, Math.Min(0.85, s.ReverberantShare + up));
        var eq = PerspectiveAnalyzer.BandCentres.Select((hz, b) => s.EqDb[b] + Highs(to, hz) - Highs(from, hz)).ToArray();
        bool dry = s.DecaySeconds > 0 && s.DecaySeconds < 0.8;
        double Longer(double ratio) => dry ? Math.Max(DryDecay, ratio) : ratio;
        double decay = Longer(to.Decay / from.Decay);
        var octaveRatios = DecayRatios(s, from, to);
        return s with
        {
            Label = to.Name,
            LevelDb = s.LevelDb + to.LevelDb - from.LevelDb,
            DelayMs = s.DelayMs + Math.Max(0, to.DelayMs - from.DelayMs),
            DelayReliable = true,
            StereoCorrelation = s.StereoCorrelation * to.Stereo / from.Stereo,
            ReverberantShare = share,
            EqDb = eq,
            DecaySeconds = s.DecaySeconds * decay,
            // What the simulator is asked for, not what is heard: see SimulatorLengthens
            OctaveDecaySeconds = octaveRatios.Select((ratio, o) => OwnDecay(s, o) * Longer(ratio) / SimulatorLengthens).ToArray(),
            // The room per octave was measured on the real microphone: the invented one's is told by its share alone
            RoomOctaves = null,
            SustainOctaves = null,
        };
    }

    /// <summary>The recipe's timbre at a frequency: 0 up to 1 kHz, a straight line (in octaves) through 2, 4 and 8 kHz, held above.</summary>
    public static double Highs(MicrophoneRecipe recipe, double hz)
    {
        if (hz <= 1000) return 0;
        double octaves = Math.Log2(hz / 1000);
        if (octaves >= 3) return recipe.HighsDb[2];
        int below = (int)octaves;
        double low = below == 0 ? 0 : recipe.HighsDb[below - 1];
        return low + (recipe.HighsDb[below] - low) * (octaves - below);
    }
}
