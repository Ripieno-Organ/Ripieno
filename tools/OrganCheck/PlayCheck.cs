using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>A note or a registration change at a time in seconds, on a manual (index in the organ model).</summary>
internal readonly record struct Cue(double Seconds, int Manual, int Midi, bool On, string? Stop = null, bool StopOn = false);

/// <summary>
/// Plays music on the organ through the organ model (stops, couplers, keys) as the player does, renders it offline,
/// writes the WAV and measures it: level, clipping, clicks, blocks without sound while notes were held.
/// </summary>
internal static class PlayCheck
{
    public static void Run(OrganRig rig, CheckOptions o, Report report, string folder)
    {
        using var engine = rig.NewEngine(o.Threads);   // 1 = the same bits at every run: over more threads the voices add up in another order
        var organ = rig.NewController(engine);
        List<Cue> cues;
        string what;
        if (o.MidiPath != null)
        {
            cues = FromFile(o.MidiPath, organ, rig.Loaded.Odf.HasPedals);
            what = Path.GetFileName(o.MidiPath);
            if (!cues.Any(c => c.Stop != null)) Register(organ, o.Stops ?? "plenum", null);
        }
        else
        {
            cues = DemoPiece(organ, rig.Loaded.Odf.HasPedals);
            what = "scale e cadenze su ogni tastiera, poi tutto l'organo";
        }
        if (o.From > 0 || o.Until < double.MaxValue)
        {
            // Only a stretch of the piece: the stops moved before it are moved at its start, the notes before it are left out
            cues = cues.Where(c => c.Seconds <= o.Until && (c.Seconds >= o.From || c.Stop != null))
                .Select(c => c with { Seconds = Math.Max(0, c.Seconds - o.From) }).ToList();
            what += string.Create(System.Globalization.CultureInfo.InvariantCulture, $", da {o.From:0} s a {Math.Min(o.Until, o.From + (cues.Count == 0 ? 0 : cues[^1].Seconds)):0} s");
        }
        Console.WriteLine($"Suono: {what} ({cues.LastOrDefault().Seconds:0} s)…");

        var audio = new List<float>();
        int next = 0, silentBlocks = 0, heldBlocks = 0, maxVoices = 0;
        var sides = new Dictionary<int, (double Left, double Right)>();   // energy per MIDI key while it sounds alone
        var block = new float[512 * 2];
        double end = (cues.Count == 0 ? 0 : cues[^1].Seconds) + 4;
        for (double t = 0; t < end; t += 512.0 / OrganRig.Rate)
        {
            while (next < cues.Count && cues[next].Seconds <= t) Apply(organ, cues[next++], o);
            engine.Render(block);
            audio.AddRange(block);
            maxVoices = Math.Max(maxVoices, engine.ActiveVoices);
            if (organ.Manuals.Any(m => Enumerable.Range(0, m.LogicalKeyCount).Any(m.IsKeyDown)))
            {
                heldBlocks++;
                if (block.All(s => s == 0)) silentBlocks++;
                if (SoleKey(organ) is { } key)
                {
                    var side = sides.GetValueOrDefault(key);
                    for (int i = 0; i < block.Length; i += 2) { side.Left += (double)block[i] * block[i]; side.Right += (double)block[i + 1] * block[i + 1]; }
                    sides[key] = side;
                }
            }
        }

        string wav = Path.Combine(folder, "brano.wav");
        AudioMeasures.WriteWav(wav, audio.ToArray(), OrganRig.Rate);
        var stats = AudioMeasures.Measure(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(audio), OrganRig.Rate);
        var stereo = StereoImage(rig, o, sides, AudioMeasures.Correlation(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(audio)), report);
        report.Section("play", new { piece = what, wav, stats, maxVoices, heldBlocks, silentBlocksWhileHeld = silentBlocks, stolenVoices = engine.StolenVoices, stereo });
        report.Text("Brano", [
            $"- Suonato: {what}; WAV: `{wav}`",
            $"- Picco {stats.PeakDb:0.0} dBFS, campioni oltre il fondo scala {stats.OverFullScale}, RMS {stats.RmsDb:0.0} dBFS, offset DC {stats.DcOffset:0.00000}",
            $"- Click {stats.Clicks}{(stats.Clicks > 0 ? $" (il primo a {stats.FirstClickSeconds:0.00} s)" : "")}, voci al massimo {maxVoices}, voci rubate {engine.StolenVoices}",
            $"- Blocchi muti con tasti premuti: {silentBlocks} di {heldBlocks}",
            $"- Stereo: {stereo.Text}",
        ]);

        if (stats.OverFullScale > 0) report.Add(Verdict.Fail, "brano", $"{stats.OverFullScale} campioni oltre 0 dBFS: distorce (picco {stats.PeakDb:+0.0} dBFS)");
        else if (stats.PeakDb > -1) report.Add(Verdict.Warn, "brano", $"picco a {stats.PeakDb:0.0} dBFS, poco margine");
        if (stats.Clicks > 0) report.Add(Verdict.Warn, "brano", $"{stats.Clicks} click, il primo a {stats.FirstClickSeconds:0.00} s");
        if (silentBlocks > 0) report.Add(Verdict.Fail, "brano", $"{silentBlocks} blocchi senza suono mentre si suonava");
        if (stats.RmsDb < -60) report.Add(Verdict.Fail, "brano", $"quasi silenzio: RMS {stats.RmsDb:0} dBFS");
        if (Math.Abs(stats.DcOffset) > 0.01) report.Add(Verdict.Warn, "brano", $"offset DC {stats.DcOffset:0.000}");
        if (stats.PeakDb <= -1 && stats.Clicks == 0 && silentBlocks == 0 && stats.RmsDb >= -60 && Math.Abs(stats.DcOffset) <= 0.01)
            report.Add(Verdict.Ok, "brano", $"pulito: picco {stats.PeakDb:0.0} dBFS, RMS {stats.RmsDb:0.0} dBFS, nessun click");
    }

    /// <summary>The MIDI key held when exactly one key is down on the whole organ, else null.</summary>
    private static int? SoleKey(OrganController organ)
    {
        int? key = null;
        foreach (var m in organ.Manuals)
            for (int k = 0; k < m.LogicalKeyCount; k++)
                if (m.IsKeyDown(k))
                {
                    if (key != null) return null;
                    key = m.FirstAccessibleMidiNote + k;
                }
        return key;
    }

    /// <summary>
    /// Where the single notes of the piece came from: right over left energy per key, split into the C side (even keys)
    /// and the C# side (odd keys) as the simulated stereo lays the pipes out. On a mono set with the enrichment on,
    /// the C side must sit clearly left and the C# side right; as recorded, a mono set sits in the middle.
    /// </summary>
    private static (string Text, double Correlation, double CSideDb, double CSharpSideDb, int Notes) StereoImage(OrganRig rig, CheckOptions o,
        Dictionary<int, (double Left, double Right)> sides, double correlation, Report report)
    {
        var measured = sides.Where(s => s.Value.Left > 0 && s.Value.Right > 0).ToList();
        double Median(IEnumerable<double> v) { var l = v.Order().ToList(); return l.Count == 0 ? double.NaN : l[l.Count / 2]; }
        double Db(KeyValuePair<int, (double Left, double Right)> s) => 10 * Math.Log10(s.Value.Right / s.Value.Left);
        double cSide = Median(measured.Where(s => s.Key % 2 == 0).Select(Db)), cSharpSide = Median(measured.Where(s => s.Key % 2 == 1).Select(Db));
        string Side(double db) => double.IsNaN(db) ? "-" : db.ToString("+0.0;-0.0") + " dB";
        string text = $"correlazione L/R {correlation:0.00}; note sole {measured.Count}: lato Do {Side(cSide)}, lato Do# {Side(cSharpSide)} (destra meno sinistra)";
        bool mono = rig.Loaded.Analysis?.IsMono == true;
        if (o.Enrichment && mono)
        {
            text += "; stereo simulato atteso";
            if (measured.Count == 0) report.Add(Verdict.Warn, "stereo", "nessuna nota sola nel brano: stereo simulato non misurabile");
            else if (cSide <= -3 && cSharpSide >= 3) report.Add(Verdict.Ok, "stereo", $"stereo simulato in opera: lato Do a sinistra {Side(cSide)}, lato Do# a destra {Side(cSharpSide)}, correlazione {correlation:0.00}");
            else report.Add(Verdict.Fail, "stereo", $"stereo simulato non in opera su un set mono: lato Do {Side(cSide)}, lato Do# {Side(cSharpSide)} (attesi oltre 3 dB per parte)");
        }
        else if (mono && measured.Count > 0 && (Math.Abs(cSide) > 1 || Math.Abs(cSharpSide) > 1))
            report.Add(Verdict.Warn, "stereo", $"set mono ma le note non stanno al centro: lato Do {Side(cSide)}, lato Do# {Side(cSharpSide)}");
        return (text, correlation, cSide, cSharpSide, measured.Count);
    }

    private static void Apply(OrganController organ, Cue cue, CheckOptions o)
    {
        // "*" draws the chosen registration: on one manual, or on all of them for a negative manual
        if (cue.Stop == "*") { Register(organ, o.Stops ?? "plenum", cue.Manual < 0 ? null : cue.Manual); return; }
        if (cue.Stop != null)
        {
            foreach (var d in organ.AllDrawstops.Where(d => string.Equals(d.Name, cue.Stop, StringComparison.OrdinalIgnoreCase))) d.Set(cue.StopOn);
            return;
        }
        if ((uint)cue.Manual < (uint)organ.Manuals.Count) organ.Manuals[cue.Manual].SetMidiNoteState(cue.Midi, cue.On ? 100 : 0);
    }

    /// <summary>
    /// Draws the stops of <paramref name="manual"/> (every manual when null): "all", "plenum" (every flue and reed but
    /// tremulants, noises and effects; on the organ model it is the same as all), or names separated by commas.
    /// </summary>
    /// <summary>--tremoli (CheckOptions): <see cref="Register"/> pulls the tremulants too.</summary>
    public static bool DrawTremulants { get; set; }

    public static void Register(OrganController organ, string stops, int? manual)
    {
        organ.GeneralCancel();
        // --tremoli: every tremulant the organist can pull beats while the piece plays (no stop draws one by itself)
        if (DrawTremulants)
        {
            foreach (var t in organ.Tremulants.Where(t => !t.IsReadOnly)) t.Set(true);
            Console.WriteLine("Tremoli tirati: " + string.Join(", ", organ.Tremulants.Where(t => t.IsEngaged).Select(t => t.Name)));
        }
        var names = stops is "all" or "plenum" ? null : stops.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        organ.DrawEveryStop(manual, names);
        // a coupler is never drawn by «plenum» nor by part of a name: only when its whole name is given (the composition of the videos, 23 Dec 2026)
        if (names != null)
            foreach (var c in organ.Manuals.SelectMany(m => m.Couplers).Where(c => !c.IsReadOnly && names.Contains(c.Name, StringComparer.OrdinalIgnoreCase))) c.Set(true);
        if (names != null) Console.WriteLine("Registri tirati: " + string.Join(", ", organ.AllDrawstops.Where(d => d.IsEngaged && !d.IsReadOnly).Select(d => d.Name)));
    }

    /// <summary>On each manual: its plenum, a scale up and down an octave, I-IV-V-I; then every manual together.</summary>
    private static List<Cue> DemoPiece(OrganController organ, bool hasPedals)
    {
        var cues = new List<Cue>();
        double t = 0.2;
        int[] scale = [0, 2, 4, 5, 7, 9, 11, 12, 11, 9, 7, 5, 4, 2, 0];
        int[][] chords = [[0, 4, 7, 12], [0, 5, 9, 12], [-1, 2, 7, 11], [0, 4, 7, 12]];
        for (int m = 0; m < organ.Manuals.Count; m++)
        {
            var manual = organ.Manuals[m];
            if (manual.Stops.All(s => s.IsNoise || s.IsForEffects)) continue;
            bool pedal = hasPedals && m == 0;
            int c = Math.Max(manual.FirstAccessibleMidiNote, pedal ? 36 : 60);
            cues.Add(new Cue(t, m, 0, false, "*"));
            t += 0.3;
            foreach (int step in scale) { Note(cues, m, c + step, t, 0.24); t += 0.25; }
            t += 0.3;
            foreach (var chord in chords)
            {
                foreach (int step in pedal ? chord.Take(1) : chord) Note(cues, m, c + step, t, 0.95);
                t += 1.0;
            }
            t += 1.5;
        }
        // Tutti: the plenum of every manual, the same cadence on all of them, the bass on the pedal
        cues.Add(new Cue(t, -1, 0, false, "*"));
        t += 0.3;
        foreach (var chord in chords)
        {
            for (int m = 0; m < organ.Manuals.Count; m++)
            {
                bool pedal = hasPedals && m == 0;
                int c = Math.Max(organ.Manuals[m].FirstAccessibleMidiNote, pedal ? 36 : 60);
                foreach (int step in pedal ? chord.Take(1) : chord) Note(cues, m, c + step, t, 1.45);
            }
            t += 1.5;
        }
        cues.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.On.CompareTo(b.On));
        return cues;
    }

    private static void Note(List<Cue> cues, int manual, int midi, double at, double length)
    {
        cues.Add(new Cue(at, manual, midi, true));
        cues.Add(new Cue(at + length, manual, midi, false));
    }

    /// <summary>
    /// The piece of --midi. An organ piece of the Canti («Solo musica», 17 Dec 2026: the Passacaglia played with its 7 channels
    /// spread over the keyboards left half of it on manuals with no stop drawn) is played as Ripieno plays it: without the
    /// octave copies (<see cref="OrganPiece"/>), hands on the first manual and feet on the pedal (<see cref="HymnVoicing"/>).
    /// </summary>
    public static List<Cue> FromFile(string path, OrganController organ, bool hasPedals)
    {
        var song = MusicXmlSong.LoadAny(path);
        if (Canto.Beside(path) is not { MusicOnly: true } canto) return FromMidi(song, organ, hasPedals);
        song = OrganPiece.Clean(song);
        int main = hasPedals && organ.Manuals.Count > 1 ? 1 : 0;
        int second = main + 1 < organ.Manuals.Count ? main + 1 : -1;
        var voicing = HymnVoicing.PlanOrganPiece(song, organ.Manuals.Count, hasPedals, main, second, canto.PedalTrack, canto.SecondManualTrack);
        var cues = new List<Cue>();
        var held = new Dictionary<(int Manual, int Key), int>();   // two voices on one key: it goes up with the last of them
        foreach (var e in song.Events)
        {
            if (e.Kind is not (MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)) continue;
            bool on = e.Kind == MidiSongEventKind.NoteOn;
            foreach (int m in voicing.ManualsFor(e.Track))
            {
                int before = held.GetValueOrDefault((m, e.Data1)), after = Math.Max(0, before + (on ? 1 : -1));
                held[(m, e.Data1)] = after;
                if (before == 0 != (after == 0)) cues.Add(new Cue(e.Seconds, m, e.Data1, on));
            }
        }
        Console.WriteLine("Brano per organo: " + string.Join(", ", cues.Where(c => c.On).GroupBy(c => c.Manual).OrderBy(g => g.Key)
            .Select(g => $"{organ.Manuals[g.Key].Name} {g.Count()} note ({g.Min(c => c.Midi)}-{g.Max(c => c.Midi)})")));
        return cues;
    }

    /// <summary>MIDI channels as the player numbers them: 1, 2, 3... the manuals from the first above the pedal, then the pedal.</summary>
    public static List<Cue> FromMidi(MidiSong song, OrganController organ, bool hasPedals)
    {
        int count = organ.Manuals.Count;
        var byChannel = new Dictionary<int, int>();
        int channel = 1;
        for (int m = hasPedals ? 1 : 0; m < count; m++) byChannel[channel++] = m;
        if (hasPedals && count > 0) byChannel[channel] = 0;
        var cues = new List<Cue>();
        foreach (var e in song.Events)
            switch (e.Kind)
            {
                case MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff when count > 0:
                    // a channel not listed plays as Ripieno plays it (channel n = keyboard n, clamped to the last one)
                    int m = byChannel.TryGetValue(e.Channel, out int mapped) ? mapped : Math.Clamp(e.Channel - 1, 0, count - 1);
                    cues.Add(new Cue(e.Seconds, m, e.Data1, e.Kind == MidiSongEventKind.NoteOn));
                    break;
                case MidiSongEventKind.StopChange:
                    cues.Add(new Cue(e.Seconds, 0, 0, false, e.Text, e.Data1 == 1));
                    break;
            }
        return cues;
    }
}
