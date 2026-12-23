namespace Ripieno.Player.Engine.Loading;

/// <summary>One rung of the loading quality: what is loaded and how the tails after the loop are kept.</summary>
/// <param name="Microphones">Every microphone real or simulated (never off: a simulated one costs no memory); empty for a set with one.</param>
/// <param name="CompressKbps">Tails after the loop compressed up front: Opus at this rate (a little less faithful, far less
/// memory), 0 = lossless (the same sound at 16 bit, half the memory on them); null = raw.</param>
public sealed record QualityStep(string Name, string Detail, IReadOnlyDictionary<string, MicMode> Microphones, bool FullResolution, bool Mono, int? CompressKbps)
{
    public LoadCost Cost => LoadCost.From(FullResolution, Mono,
        CompressKbps is int kbps ? new SampleCompression(CompressionMode.On, kbps) : new SampleCompression(CompressionMode.Off));

    public long Bytes(MicrophonePlan plan) => plan.Estimate(Microphones, Cost);
}

/// <summary>
/// The loading choices as one bar to raise, for someone who does not know bits, microphones or mono (29 Oct 2026, user:
/// "una gradazione di qualità ... in ordine di importanza", then "solo 2 punti?" on a one-microphone 16-bit set). Each
/// rung adds what the ear notices most next: stereo, then the tails from Opus 128 to 256 kbps to untouched, then the
/// microphones from simulated to real (closest first), then 24 bit. The microphones not loaded are always simulated.
/// </summary>
public static class QualityLadder
{
    /// <summary>Share of the free RAM a choice may take and still load at the speed of the disk.</summary>
    public const double Comfortable = 0.75;

    private static readonly string[] Names = ["Minima", "Discreta", "Buona", "Ottima", "Eccellente", "Superiore", "Superba"];

    /// <param name="freeBytes">RAM the samples can have; a rung with untouched tails that does not fit gets them losslessly compressed.</param>
    public static List<QualityStep> Steps(MicrophonePlan plan, long freeBytes)
    {
        var labels = plan.Labels;
        var rungs = new List<(int Real, bool Mono, bool Full, int? Kbps)>
        {
            (1, true, false, 128),
            (1, false, false, 128),
            (1, false, false, 256),
            (1, false, false, null),
        };
        for (int real = 2; real <= labels.Count; real++) rungs.Add((real, false, false, null));
        if (IsDeep(plan)) rungs.Add((Math.Max(1, labels.Count), false, true, null));

        var steps = new List<QualityStep>();
        for (int i = 0; i < rungs.Count; i++)
        {
            string name = i == rungs.Count - 1 ? "Massima" : Names[Math.Min(i, Names.Length - 1)];
            var (real, mono, full, kbps) = rungs[i];
            steps.Add(Step(plan, freeBytes, name, real, mono, full, kbps));
        }
        return steps;
    }

    /// <summary>The highest rung that fits comfortably, or the first one.</summary>
    public static int Recommended(IReadOnlyList<QualityStep> steps, MicrophonePlan plan, long freeBytes)
    {
        for (int i = steps.Count - 1; i > 0; i--)
            if (steps[i].Bytes(plan) <= freeBytes * Comfortable) return i;
        return 0;
    }

    /// <summary>
    /// The rung these settings are, or -1 when they were set by hand to something else. Tails compressed losslessly sound
    /// the same as untouched ones (14 Nov 2026: «Compressione» lit by hand with every microphone and 24 bit lit no rung,
    /// though it is «Massima»), so the two count as one.
    /// </summary>
    public static int Matching(IReadOnlyList<QualityStep> steps, IReadOnlyDictionary<string, MicMode>? microphones, bool full, bool mono, int? compressKbps)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.FullResolution != full || s.Mono != mono || Lossy(s.CompressKbps) != Lossy(compressKbps)) continue;
            if (s.Microphones.All(m => (microphones != null && microphones.TryGetValue(m.Key, out var mode) ? Heard(mode) : MicMode.Real) == m.Value))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// The rung closest to settings made by hand: the highest one that takes no more memory than they would loaded whole
    /// (every rung adds what costs memory). Never -1, so the bar always shows where a hand-made choice stands
    /// (14 Nov 2026, user: «se accendo tutto scompare»).
    /// </summary>
    public static int Nearest(IReadOnlyList<QualityStep> steps, MicrophonePlan plan, long chosenBytes)
    {
        for (int i = steps.Count - 1; i > 0; i--)
            if (steps[i].Bytes(plan) <= chosenBytes * 1.02) return i;
        return 0;
    }

    /// <summary>The tails lose something only with Opus; lossless or untouched sound the same.</summary>
    private static int? Lossy(int? kbps) => kbps is > 0 ? kbps : null;

    /// <summary>A microphone switched off by an older version is simulated now.</summary>
    public static MicMode Heard(MicMode mode) => mode == MicMode.Off ? MicMode.Simulated : mode;

    private static QualityStep Step(MicrophonePlan plan, long freeBytes, string name, int real, bool mono, bool full, int? kbps)
    {
        var labels = plan.Labels;
        var mics = labels.Select((l, i) => (l, i < real ? MicMode.Real : MicMode.Simulated)).ToDictionary(x => x.l, x => x.Item2, StringComparer.Ordinal);
        var step = new QualityStep(L.T(name), "", mics, full, mono, kbps);
        // Untouched tails when they fit, else the same sound with the tails losslessly compressed (at 24 bit they lose the low byte)
        if (kbps == null && !full && step.Bytes(plan) > freeBytes * Comfortable) step = step with { CompressKbps = 0 };
        return step with { Detail = Describe(plan, mics, full, mono, step.CompressKbps) };
    }

    /// <summary>What a choice loads, in words: stereo or mono, bits, tails, the microphones real and simulated.</summary>
    public static string Describe(MicrophonePlan plan, IReadOnlyDictionary<string, MicMode>? microphones, bool full, bool mono, int? kbps)
    {
        var labels = plan.Labels;
        var parts = new List<string> { mono ? "mono" : "stereo", full ? "24 bit" : "16 bit" };
        parts.Add(kbps switch
        {
            null => L.T("code intatte"),
            0 => L.T("code compresse senza perdita"),
            int k => L.F("code compresse Opus {0} kbps", k),
        });
        if (labels.Count > 0)
        {
            bool IsReal(string l) => microphones == null || !microphones.TryGetValue(l, out var m) || Heard(m) == MicMode.Real;
            var named = labels.Select((l, i) => (Name: Model.PerspectiveFinder.ItalianName(l, i, labels.Count), Real: IsReal(l))).ToList();
            var reals = named.Where(n => n.Real).Select(n => n.Name).ToList();
            var simulated = named.Where(n => !n.Real).Select(n => n.Name).ToList();
            if (reals.Count > 0) parts.Add(reals.Count == 1 ? L.F("{0} vero", Join(reals)) : L.F("{0} veri", Join(reals)));
            if (simulated.Count > 0) parts.Add(simulated.Count == 1 ? L.F("{0} simulato", Join(simulated)) : L.F("{0} simulati", Join(simulated)));
        }
        return string.Join(" · ", parts);
    }

    private static string Join(IReadOnlyList<string> labels) =>
        labels.Count <= 1 ? string.Concat(labels) : L.F("{0} e {1}", string.Join(", ", labels.Take(labels.Count - 1)), labels[^1]);

    /// <summary>The set has more than 16 bits to give (24-bit or float files); unknown counts as yes.</summary>
    public static bool IsDeep(MicrophonePlan plan) =>
        plan.Samples.Count == 0 ? plan.BytesPerSampleOnDisk > 2 : plan.Samples.Values.Any(s => s.Files.Any(f => f.Deep));
}
