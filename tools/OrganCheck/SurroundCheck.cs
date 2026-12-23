using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>
/// «surround»: the organ on a surround card that is not there (6 Dec 2026). A chord with the plenum of every manual is
/// rendered as a card of 4, 6 and 8 channels would ask it (<see cref="SoundEngine.Render(Span{float}, int, Span{float})"/>):
/// which microphones <see cref="SurroundRouting"/> sends behind, the level of every channel, and the stereo that is
/// recorded against the stereo render of the same chord.
/// </summary>
internal static class SurroundCheck
{
    private const double Settle = 1.5, Window = 2.0;
    private static readonly string[][] Names =
    [
        ["sinistra", "destra", "dietro sin.", "dietro des."],
        ["sinistra", "destra", "centro", "subwoofer", "dietro sin.", "dietro des."],
        ["sinistra", "destra", "centro", "subwoofer", "dietro sin.", "dietro des.", "lato sin.", "lato des."],
    ];

    public static void Run(OrganRig rig, CheckOptions o, Report report)
    {
        var lines = new List<string>();
        var data = new List<object>();
        var microphones = rig.Loaded.Sound.Microphones;
        lines.Add($"- Microfoni dell'organo: {(microphones.Count == 0 ? "uno solo" : string.Join(", ", microphones))}"
            + (rig.Loaded.MicrophoneSimulation is { } s ? $"; simulati: {string.Join(", ", s.Targets)}" : ""));

        double stereoDb = Db(Chord(rig, o, 2, out _, out _), 2, 0, 2);
        foreach (var names in Names)
        {
            int channels = names.Length;
            var wide = Chord(rig, o, channels, out var down, out var routing);
            var levels = Enumerable.Range(0, channels).Select(c => Db(wide, channels, c, 1)).ToArray();
            double downDb = Db(down, 2, 0, 2);
            var rear = SurroundRouting.RearChannels(channels);
            lines.Add($"- **{channels} canali**: dietro {(routing.Behind.Length == 0 ? "niente (tutto davanti)" : routing.Behind)}");
            lines.Add("  - " + string.Join(", ", names.Select((n, c) => $"{n} {Text(levels[c])}")));
            lines.Add($"  - stereo registrato {downDb:0.0} dBFS, lo stesso accordo in stereo {stereoDb:0.0} dBFS");
            data.Add(new { channels, behind = routing.Behind, levels, downDb, stereoDb });

            bool silentElsewhere = Enumerable.Range(2, channels - 2).Where(c => !rear.Contains(c)).All(c => levels[c] < -100);
            bool rearSounds = rear.All(c => levels[c] > -80), rearSilent = rear.All(c => levels[c] < -100);
            if (Math.Abs(downDb - stereoDb) > 0.5) report.Add(Verdict.Fail, "surround", $"{channels} canali: lo stereo registrato è a {downDb - stereoDb:+0.0;-0.0} dB da quello di una scheda stereo");
            else if (!silentElsewhere) report.Add(Verdict.Fail, "surround", $"{channels} canali: suono su centro o subwoofer");
            else if (routing.Behind.Length == 0)
            {
                if (!rearSilent) report.Add(Verdict.Fail, "surround", $"{channels} canali: suono dietro senza microfoni posteriori");
                else report.Add(Verdict.Warn, "surround", $"{channels} canali: l'organo non ha microfoni lontani o posteriori caricati, suona tutto davanti");
            }
            else if (!rearSounds) report.Add(Verdict.Fail, "surround", $"{channels} canali: le casse dietro tacciono ({routing.Behind})");
            else report.Add(Verdict.Ok, "surround", $"{channels} canali: dietro {routing.Behind} a {rear.Average(c => levels[c]) - (levels[0] + levels[1]) / 2:+0.0;-0.0} dB dalle casse davanti");
        }
        report.Section("surround", data);
        report.Text("Surround", lines);
    }

    private static string Text(double db) => db < -100 ? "silenzio" : $"{db:0.0} dB";

    /// <summary>C major on every manual with its plenum, as a card of <paramref name="channels"/> channels gets it; the steady part only.</summary>
    private static float[] Chord(OrganRig rig, CheckOptions o, int channels, out float[] down, out SurroundRouting routing)
    {
        using var engine = rig.NewEngine(mixThreads: 0);
        var organ = rig.NewController(engine);
        for (int m = 0; m < organ.Manuals.Count; m++)
        {
            var manual = organ.Manuals[m];
            if (manual.Stops.All(s => s.IsNoise || s.IsForEffects)) continue;
            PlayCheck.Register(organ, o.Stops ?? "plenum", m);
            int c = Math.Max(manual.FirstAccessibleMidiNote, m == 0 && organ.Manuals.Count > 1 ? 36 : 60);
            foreach (int k in new[] { c, c + 4, c + 7 }) manual.SetMidiNoteState(k, 100);
        }
        int frames = 512, blocks = (int)Math.Ceiling((Settle + Window) * OrganRig.Rate / frames), skip = (int)(Settle * OrganRig.Rate / frames);
        var block = new float[frames * channels];
        var stereo = new float[frames * 2];
        var wide = new List<float>();
        var sum = new List<float>();
        for (int b = 0; b < blocks; b++)
        {
            if (channels == 2) { engine.Render(block); block.CopyTo(stereo, 0); }
            else engine.Render(block, channels, stereo);
            if (b < skip) continue;
            wide.AddRange(block);
            sum.AddRange(stereo);
        }
        down = sum.ToArray();
        routing = engine.Surround;
        return wide.ToArray();
    }

    /// <summary>RMS in dBFS of <paramref name="count"/> channels from <paramref name="first"/>.</summary>
    private static double Db(float[] interleaved, int channels, int first, int count)
    {
        double energy = 0;
        long n = 0;
        for (int f = 0; f + channels <= interleaved.Length; f += channels)
            for (int c = first; c < first + count; c++) { energy += (double)interleaved[f + c] * interleaved[f + c]; n++; }
        return n == 0 || energy == 0 ? -200 : 10 * Math.Log10(energy / n);
    }
}
