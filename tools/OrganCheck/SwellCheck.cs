using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>
/// «cassa»: the swell box that darkens (<see cref="SwellBox"/>) on a real organ. For every manual whose sound goes
/// through an expression pedal: a chord held with the box open, shut with the darkening, shut as GrandOrgue does it
/// (softer only); the level per octave of each, the darkening measured against the filter's own response, the clicks
/// while the shutters move, and two WAVs to listen to (open - closing - shut - opening, with and without darkening).
/// </summary>
internal static class SwellCheck
{
    private static readonly double[] Octaves = [125, 250, 500, 1000, 2000, 4000, 8000];
    private const double Settle = 1.5, Window = 2.0, Move = 3.0, Hold = 3.0;

    public static void Run(OrganRig rig, CheckOptions o, Report report, string folder)
    {
        var lines = new List<string>();
        var data = new List<object>();
        int boxes = 0;
        using (var probe = rig.NewEngine(mixThreads: 0))
        {
            var organ = rig.NewController(probe);
            var pedals = organ.ExpressionPedals;
            lines.Add($"- Pedali d'espressione: {(pedals.Count == 0 ? "nessuno" : string.Join(", ", pedals.Select(organ.EnclosureName)))}");
            if (pedals.Count == 0)
            {
                report.Add(Verdict.Warn, "cassa", "l'organo non ha pedali d'espressione veri: niente da misurare");
                report.Text("Cassa espressiva", lines);
                return;
            }
        }

        int manuals;
        using (var e = rig.NewEngine(mixThreads: 0)) manuals = rig.NewController(e).Manuals.Count;
        for (int m = 0; m < manuals; m++)
        {
            var open = Chord(rig, o, m, closed: false, darken: true, out string name, out int[] keys);
            if (open == null) continue;
            var shut = Chord(rig, o, m, closed: true, darken: true, out _, out _)!;
            double drop = Level(open) - Level(shut);
            if (drop < 1) { lines.Add($"- {name}: fuori dalla cassa (chiudere cambia {drop:0.0} dB)"); continue; }
            boxes++;
            var gainOnly = Chord(rig, o, m, closed: true, darken: false, out _, out _)!;
            double[] lo = OctaveDb(open), ld = OctaveDb(shut), lg = OctaveDb(gainOnly);
            var shade = ld.Zip(lg, (d, g) => d - g).ToArray();
            var expected = Octaves.Select(h => SwellBox.ResponseDb(h, 1, OrganRig.Rate)).ToArray();
            var fromOpen = ld.Zip(lo, (d, a) => d - a).ToArray();

            var moving = Sweep(rig, o, m, darken: true);
            var movingFlat = Sweep(rig, o, m, darken: false);
            string safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            string wav = Path.Combine(folder, $"cassa-{m}-{safe}.wav"), wavFlat = Path.Combine(folder, $"cassa-{m}-{safe}-solo-volume.wav");
            AudioMeasures.WriteWav(wav, moving, OrganRig.Rate);
            AudioMeasures.WriteWav(wavFlat, movingFlat, OrganRig.Rate);
            var stats = AudioMeasures.Measure(moving, OrganRig.Rate);

            lines.Add($"- **{name}** (accordo {string.Join(" ", keys)}): chiusa {drop:0.0} dB più piano in tutto");
            lines.Add($"  - ottave:                 {Row(Octaves.Select(h => h.ToString("0")))}");
            lines.Add($"  - chiusa meno aperta:     {Row(fromOpen)}");
            lines.Add($"  - scurimento misurato:    {Row(shade)}  (chiusa scura meno chiusa solo volume)");
            lines.Add($"  - scurimento del filtro:  {Row(expected)}");
            lines.Add($"  - mentre si muove: click {stats.Clicks}, picco {stats.PeakDb:0.0} dBFS; WAV `{wav}` e `{Path.GetFileName(wavFlat)}`");
            data.Add(new { manual = name, keys, dropDb = drop, octaves = Octaves, closedMinusOpen = fromOpen, shade, expected, stats.Clicks, wav, wavFlat });

            double highs = shade[^2], lows = shade[1];
            double worst = shade.Zip(expected, (a, b) => Math.Abs(a - b)).Take(Octaves.Length - 1).Max();
            if (stats.Clicks > 0) report.Add(Verdict.Fail, "cassa", $"{name}: {stats.Clicks} click mentre la cassa si muove (il primo a {stats.FirstClickSeconds:0.00} s)");
            if (highs > -3 || lows < -1.5) report.Add(Verdict.Fail, "cassa", $"{name}: chiusa non scurisce come deve (4 kHz {highs:+0.0;-0.0} dB, 250 Hz {lows:+0.0;-0.0} dB)");
            else if (worst > 2) report.Add(Verdict.Warn, "cassa", $"{name}: scurimento lontano dal filtro di {worst:0.0} dB in un'ottava");
            else if (stats.Clicks == 0) report.Add(Verdict.Ok, "cassa", $"{name}: chiusa scurisce ({lows:+0.0;-0.0} dB a 250 Hz, {highs:+0.0;-0.0} dB a 4 kHz oltre il volume), nessun click");
        }
        if (boxes == 0) report.Add(Verdict.Warn, "cassa", "nessuna tastiera suona dentro la cassa: niente da misurare");
        report.Section("cassa", data);
        report.Text("Cassa espressiva", lines);
    }

    /// <summary>A chord held on manual <paramref name="m"/> with every expression pedal open or shut; the steady part only. Null when the manual has nothing to play.</summary>
    private static float[]? Chord(OrganRig rig, CheckOptions o, int m, bool closed, bool darken, out string name, out int[] keys)
    {
        using var engine = rig.NewEngine(mixThreads: 0);
        engine.SwellBoxDarkens = darken;
        var organ = rig.NewController(engine);
        var manual = organ.Manuals[m];
        name = manual.Name;
        keys = [];
        if (manual.Stops.All(s => s.IsNoise || s.IsForEffects)) return null;
        foreach (int p in organ.ExpressionPedals) organ.SetEnclosure(p, closed ? 0 : 127);
        PlayCheck.Register(organ, o.Stops ?? "plenum", m);
        keys = KeysOf(manual);
        foreach (int k in keys) manual.SetMidiNoteState(k, 100);
        var audio = new List<float>();
        OrganRig.Render(engine, Settle + Window, audio);
        return audio.Skip((int)(Settle * OrganRig.Rate) * 2).ToArray();
    }

    /// <summary>The chord held while the box goes open, closes in <see cref="Move"/> s, stays shut, opens again.</summary>
    private static float[] Sweep(OrganRig rig, CheckOptions o, int m, bool darken)
    {
        using var engine = rig.NewEngine(mixThreads: 0);
        engine.SwellBoxDarkens = darken;
        var organ = rig.NewController(engine);
        var manual = organ.Manuals[m];
        foreach (int p in organ.ExpressionPedals) organ.SetEnclosure(p, 127);
        PlayCheck.Register(organ, o.Stops ?? "plenum", m);
        foreach (int k in KeysOf(manual)) manual.SetMidiNoteState(k, 100);
        var audio = new List<float>();
        double a = Hold, b = a + Move, c = b + Hold, d = c + Move, end = d + Hold;
        OrganRig.Render(engine, end, audio, t =>
        {
            double open = t < a ? 1 : t < b ? 1 - (t - a) / Move : t < c ? 0 : t < d ? (t - c) / Move : 1;
            foreach (int p in organ.ExpressionPedals) organ.SetEnclosure(p, (int)Math.Round(open * 127));
        });
        return audio.ToArray();
    }

    /// <summary>C major from middle C (or the manual's first key above it): C E G C.</summary>
    private static int[] KeysOf(ManualControl manual)
    {
        int c = Math.Max(manual.FirstAccessibleMidiNote, 60);
        return [c, c + 4, c + 7, c + 12];
    }

    private static double Level(float[] stereo)
    {
        double sum = 0;
        foreach (float x in stereo) sum += x * (double)x;
        return 10 * Math.Log10(Math.Max(sum / Math.Max(1, stereo.Length), 1e-20));
    }

    /// <summary>Power per octave in dB of the whole stretch (Hann windows of 8192, half overlap, both channels).</summary>
    private static double[] OctaveDb(float[] stereo)
    {
        const int size = 8192;
        var sum = new double[Octaves.Length];
        var re = new double[size];
        var im = new double[size];
        int frames = stereo.Length / 2;
        for (int at = 0; at + size <= frames; at += size / 2)
            for (int ch = 0; ch < 2; ch++)
            {
                for (int i = 0; i < size; i++)
                {
                    re[i] = stereo[2 * (at + i) + ch] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
                    im[i] = 0;
                }
                PieceCompare.Transform(re, im);
                for (int o = 0; o < Octaves.Length; o++)
                {
                    int from = (int)(Octaves[o] / Math.Sqrt(2) * size / OrganRig.Rate), to = (int)(Octaves[o] * Math.Sqrt(2) * size / OrganRig.Rate);
                    for (int k = Math.Max(1, from); k < to && k < size / 2; k++) sum[o] += re[k] * re[k] + im[k] * im[k];
                }
            }
        return sum.Select(s => 10 * Math.Log10(Math.Max(s, 1e-20))).ToArray();
    }

    private static string Row(IEnumerable<double> values) => Row(values.Select(v => v.ToString("+0.0;-0.0")));
    private static string Row(IEnumerable<string> cells) => string.Join(" ", cells.Select(c => c.PadLeft(6)));
}
