namespace Ripieno.Core.Synthesis;

/// <summary>
/// The numbers of one pipe laid out for the live generator of the native engine (native/ripieno-audio/src/synth.rs,
/// which reads this very layout): harmonics only, the breath is not in it yet. Made from the same draw as
/// <see cref="CopySynth.Make"/>, so the generator can be checked sample by sample against the WAV.
/// Trial layout (21 Nov 2026): the format kept inside an organ is still to be decided.
/// </summary>
public static class LiveTable
{
    private const uint Magic = 0x33595352; // "RSY3"
    private const int Control = 64, EaseHops = 25;
    /// <summary>The sines under this rate are turned once every <see cref="DriftEvery"/> control steps (synth.rs DRIFT_EVERY).</summary>
    private const double DriftHz = 2;
    private const int DriftEvery = 8;

    /// <summary>A slow sine by its rate: amp * sin(2 pi * Hz * t + Phase).</summary>
    private readonly record struct Sine(double Hz, double Phase, double Amp);

    /// <param name="floorDb">
    /// Null = the slow movements are the very sines of the WAV (thousands per pipe, closing in its 6 s loop): the table
    /// the generator is checked with. A number = the light ones for playing: one shared and one own sine per band at
    /// random rates, so they never repeat, and only for the harmonics within that many dB of the side's strongest
    /// (a weaker one is left still: its movement is not heard).
    /// </param>
    public static byte[] Make(PipeCopy m, int note, int rate, int seed, double? hz = null, double? floorDb = null)
    {
        // The light table draws its own movements below: those of the WAV are not made for it
        var draw = CopySynth.Plan(m, note, rate, seed, hz, movements: floorDb == null);
        // Played live, the harmonics nobody can hear are not made; the check table keeps them all, as the WAV does
        int sides = m.Channels.Count, harmonics = floorDb == null ? draw.Harmonics : CompactCopy.Audible(m, draw.Harmonics);
        Sine Looped(CopySynth.Slow p) => new(p.Cycles * (double)rate / draw.Loop, p.Phase, p.Amp);
        var pitch = draw.PitchParts.Select(Looped).ToList();
        // Per value ([side][harmonic][level, phase]) its sines; an empty list = the value stands still
        var sway = floorDb != null ? Enumerable.Range(0, sides * harmonics * 2).Select(_ => new List<Sine>()).ToList()
            : draw.Sides.SelectMany(s => Enumerable.Range(0, harmonics).SelectMany(k => new[] { s.AmpParts[k].Select(Looped).ToList(), s.PhaseParts[k].Select(Looped).ToList() })).ToList();
        if (floorDb is { } floor)
        {
            pitch = Light(m.PitchSway, 1, new Random(seed), 2);
            for (int side = 0; side < sides; side++)
            {
                var ch = m.Channels[side];
                double least = ch.Amp.Take(harmonics).Max() * Math.Pow(10, -floor / 20);
                for (int k = 0; k < harmonics; k++)
                    for (int kind = 0; kind < 2; kind++)
                    {
                        var std = kind == 0 ? ch.AmpSway : ch.PhaseSway;
                        var list = sway[(side * harmonics + k) * 2 + kind] = new List<Sine>();
                        if (ch.Amp[k] < least || k >= std.Length) continue;
                        double g = sides < 2 ? 1 : k < (kind == 0 ? m.AmpTogether : m.PhaseTogether).Length ? Math.Clamp((kind == 0 ? m.AmpTogether : m.PhaseTogether)[k], -1, 1) : 0;
                        // The shared part: the same draw on every side (the same sine), turned over where the sides oppose
                        list.AddRange(Light(std[k], Math.Sqrt(Math.Abs(g)) * (side > 0 && g < 0 ? -1 : 1), new Random(HashCode.Combine(seed, k, kind)), 1));
                        list.AddRange(Light(std[k], Math.Sqrt(1 - Math.Abs(g)), new Random(HashCode.Combine(seed, k, kind, side + 1)), 1));
                    }
            }
        }
        var moving = Enumerable.Range(0, sway.Count).Where(v => sway[v].Count > 0).ToArray();
        // The check table turns every sine at every step, as the WAV's table has a point per step
        var quick = moving.Select(v => sway[v].Where(s => floorDb == null || s.Hz >= DriftHz).ToList()).ToList();
        var drift = moving.Select(v => sway[v].Where(s => floorDb != null && s.Hz < DriftHz).ToList()).ToList();
        // As CopySynth: no measured attack = the steady sound from the first sample
        int attackHops = m.Channels.Any(c => c.AttackAmp.Length == 0) ? 0
            : Math.Max(1, m.Channels.Max(c => c.AttackAmp.Concat(c.AttackPhase).Max(x => x.Length)));
        int releaseHops = ReleaseHops(m);
        using var bytes = new MemoryStream();
        using var w = new BinaryWriter(bytes);
        w.Write(Magic);
        foreach (int v in new[] { rate, sides, harmonics, Control, CopyLayout.AttackHop, attackHops, CopyLayout.AttackFrames, EaseHops * CopyLayout.AttackHop,
                     CopyLayout.ReleaseHop, releaseHops, m.ReleaseWindow, rate / 20, pitch.Count, moving.Length,
                     quick.Count == 0 ? 0 : quick.Max(l => l.Count), drift.Count == 0 ? 0 : drift.Max(l => l.Count), floorDb == null ? 1 : 0 })
            w.Write(v);
        w.Write(draw.Turn);

        void Each(Func<ChannelCopy, CopySynth.Draw.Side, int, float> value)
        {
            for (int side = 0; side < sides; side++)
                for (int k = 0; k < harmonics; k++) w.Write(value(m.Channels[side], draw.Sides[side], k));
        }
        // A curve per harmonic, the last measured one for the harmonics beyond it, held at its last value
        void Curves(Func<ChannelCopy, double[][]> of, int hops)
        {
            // A curve at a time as one run of bytes (Synth.Curve at whole hops): number by number this was most of the table's time
            if (hops == 0) return;
            var row = new float[hops];
            foreach (var ch in m.Channels)
            {
                var curves = of(ch);
                for (int k = 0; k < harmonics; k++)
                {
                    for (int h = 0; h < hops; h++) row[h] = (float)Level(curves, k, h);
                    w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(row.AsSpan()));
                }
            }
        }
        Each((ch, _, k) => (float)ch.Amp[k]);
        Each((_, s, k) => (float)Math.IEEERemainder(s.Phase0[k], 2 * Math.PI));
        Curves(ch => ch.AttackAmp, attackHops);
        Curves(ch => ch.AttackPhase, attackHops);
        // The release by hop, each row with the harmonics it keeps; the check table keeps them all, as the WAV does
        int[] kept = floorDb == null ? Enumerable.Repeat(harmonics, releaseHops).ToArray() : ReleaseRows(m, harmonics, rate);
        // A row at a time as one run of bytes, as the curves above
        var releaseRow = new float[sides * harmonics];
        for (int h = 0; h < releaseHops; h++)
        {
            w.Write(kept[h]);
            for (int side = 0; side < sides; side++)
                for (int k = 0; k < kept[h]; k++) releaseRow[side * kept[h] + k] = (float)Level(m.Channels[side].ReleaseAmp, k, h);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(releaseRow.AsSpan(0, sides * kept[h])));
        }
        for (int h = 0; h < releaseHops; h++) w.Write((float)(m.ReleasePitch.Length > 0 ? Synth.Curve(m.ReleasePitch, h) : 0));

        // A slow sine as a point turning once every control step: its turn, where it starts, its strength
        foreach (var p in pitch)
        {
            double step = 2 * Math.PI * p.Hz * Control / rate;
            w.Write(Math.Cos(step)); w.Write(Math.Sin(step)); w.Write(Math.Cos(p.Phase)); w.Write(Math.Sin(p.Phase)); w.Write(p.Amp);
        }
        foreach (int v in moving) w.Write(v);
        // The sines of the harmonics: [sine][moving value], a value with fewer sines padded with silent ones
        void Tier(List<List<Sine>> lists, int every)
        {
            int count = lists.Count == 0 ? 0 : lists.Max(l => l.Count);
            foreach (var field in new Func<Sine, double>[] { s => Math.Cos(2 * Math.PI * s.Hz * Control * every / rate), s => Math.Sin(2 * Math.PI * s.Hz * Control * every / rate),
                         s => Math.Cos(s.Phase), s => Math.Sin(s.Phase), s => s.Amp })
                for (int j = 0; j < count; j++)
                    foreach (var l in lists) w.Write((float)(j < l.Count ? field(l[j]) : field(new Sine(0, 0, 0))));
        }
        Tier(quick, 1);
        Tier(drift, DriftEvery);
        w.Flush();
        return bytes.ToArray();
    }

    private static int ReleaseHops(PipeCopy m) => m.Channels.Count > 0 && m.Channels[0].ReleaseAmp.Length > 0 ? m.Channels[0].ReleaseAmp[0].Length : 0;

    /// <summary>A harmonic's curve at a hop: the last measured curve for the harmonics beyond it, held at its last value.</summary>
    private static double Level(double[][] curves, int k, int hop)
    {
        var c = curves[Math.Min(k, curves.Length - 1)];
        return c.Length == 0 ? 1 : c[Math.Min(hop, c.Length - 1)];
    }

    /// <summary>A note let go while a harmonic is this many times over its steady level still gets that harmonic's whole tail.</summary>
    private const double ChiffKept = 2;

    /// <summary>
    /// How many harmonics each release hop of the table keeps (15 Dec 2026). A release dies from the top: after the
    /// first tenths of a second most of its rows are harmonics under <see cref="CompactCopy.SilentDb"/>, which the
    /// engine does not make. On Pibrac the release rows were 81 MB of the 267 of the tables; kept so, 23.
    /// The first rows stay whole: there the harmonic lands on its curve from where it is (synth.rs, 20 ms).
    /// </summary>
    public static int[] ReleaseRows(PipeCopy m, int harmonics, int rate)
    {
        var rows = new int[ReleaseHops(m)];
        double least = m.Channels.Max(c => c.Amp.Take(harmonics).Max()) * Math.Pow(10, -CompactCopy.SilentDb / 20);
        int whole = (int)(0.02 * rate / CopyLayout.ReleaseHop) + 1;
        // The loudest a harmonic can be when the key goes up: its steady level, or its chiff up to ChiffKept times that
        var loudest = m.Channels.Select(ch => Enumerable.Range(0, harmonics).Select(k => ch.Amp[k] * Math.Min(ChiffKept, CompactCopy.Most(ch.AttackAmp, k))).ToArray()).ToArray();
        bool Heard(int k, int hop)
        {
            for (int side = 0; side < loudest.Length; side++)
                if (loudest[side][k] * Level(m.Channels[side].ReleaseAmp, k, hop) >= least) return true;
            return false;
        }
        for (int h = 0; h < rows.Length; h++)
        {
            int n = harmonics;
            if (h >= whole)
                while (n > 0 && !Heard(n - 1, h)) n--;
            rows[h] = n;
        }
        return rows;
    }

    /// <summary>
    /// A movement with the measured strength per band made of <paramref name="perBand"/> sines at random rates inside
    /// each band: with no common period, it never comes back the same.
    /// </summary>
    private static List<Sine> Light(double[] bandStd, double scale, Random rnd, int perBand)
    {
        var sines = new List<Sine>();
        var edges = CopyLayout.SwayEdges;
        for (int b = 0; b < Math.Min(bandStd.Length, edges.Length - 1); b++)
            for (int c = 0; c < perBand; c++)
            {
                double hz = edges[b] + (edges[b + 1] - edges[b]) * (c + rnd.NextDouble()) / perBand, phase = rnd.NextDouble() * 2 * Math.PI;
                double amp = scale * bandStd[b] * Math.Sqrt(2.0 / perBand);
                if (amp != 0) sines.Add(new Sine(hz, phase, amp));
            }
        return sines;
    }
}
