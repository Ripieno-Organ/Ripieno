using System.Text;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.OrganCheck;

/// <summary>
/// "grandorgue" (8 Dec 2026, user: «registra la stessa musica con GrandOrgue, che le ascolto»): the organ of a Ripieno
/// package written back as a GrandOrgue organ, to play the same piece with the same stops in GrandOrgue and compare.
/// The stops are drawn as <c>play --stops</c> draws them (<see cref="PlayCheck.Register"/>); only their ranks get their
/// WAVs back (from the package, bit for bit as the loader reads them, with the smpl and cue chunks), the other pipes
/// become DUMMY. The drawn stops start engaged in GrandOrgue (DefaultToEngaged), everything else off, and three keys
/// work the recorder panel without a mouse: J = audio REC, K = MIDI PLAY, L = audio STOP.
/// </summary>
internal static class GrandOrgueExport
{
    public const int RecordKey = 'J', PlayKey = 'K', StopKey = 'L';

    private sealed class NoSink : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    public static int Run(CheckOptions o, string packagePath)
    {
        if (o.OutDir == null) { Console.Error.WriteLine("grandorgue: serve --out <cartella>."); return 2; }
        using var pack = WholeOrganPack.TryOpen(packagePath);
        if (pack == null) { Console.Error.WriteLine("grandorgue: serve il pacchetto .ripienoCache dell'organo: " + packagePath); return 2; }

        string baseDir = Path.GetDirectoryName(Path.GetFullPath(o.OrganPath)) ?? ".";
        var odf = new OdfReader().Read(o.OrganPath);

        // The same registration play draws, read back from the organ model
        var organ = new OrganController(odf, new NoSink());
        PlayCheck.Register(organ, o.Stops ?? "plenum", null);
        var drawn = new List<GoStop>();
        for (int m = 0; m < odf.Manuals.Count; m++)
        {
            for (int i = 0; i < odf.Manuals[m].Stops.Count; i++)
            {
                var stop = odf.Manuals[m].Stops[i];
                bool on = organ.Manuals[m].Stops[i].IsEngaged;
                if (on) drawn.Add(stop);
                stop.DefaultToEngaged = on && !organ.Manuals[m].Stops[i].IsReadOnly;
            }
        }
        for (int s = 0; s < odf.Switches.Count; s++) odf.Switches[s].DefaultToEngaged = organ.Switches[s].IsEngaged;
        foreach (var t in odf.Tremulants) t.DefaultToEngaged = false;
        foreach (var c in odf.Manuals.SelectMany(m => m.Couplers)) c.DefaultToEngaged = false;
        if (drawn.Count == 0) { Console.Error.WriteLine("grandorgue: nessun registro tirato con --stops " + o.Stops); return 2; }

        var kept = new HashSet<GoRank>();
        foreach (var stop in drawn)
        {
            foreach (var r in stop.RankRefs) if (r.RankNumber >= 1 && r.RankNumber <= odf.Ranks.Count) kept.Add(odf.Ranks[r.RankNumber - 1]);
            if (stop.InlineRank != null) kept.Add(stop.InlineRank);
        }
        int silenced = 0;
        foreach (var rank in odf.Ranks.Where(r => !kept.Contains(r)))
            foreach (var pipe in rank.Pipes.Where(p => !p.IsDummy && !p.IsReference))
            {
                pipe.SamplePath = "DUMMY";
                pipe.Attacks.Clear();
                pipe.Releases.Clear();
                silenced++;
            }

        Directory.CreateDirectory(o.OutDir);
        string? oneChannelMidi = o.MidiPath == null ? null : OneChannel(o, odf, organ, drawn);
        if (o.MidiPath != null && oneChannelMidi == null) return 2;
        var files = kept.SelectMany(r => Extract.FilesOf(baseDir, r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Console.WriteLine($"Registri tirati ({drawn.Count}): {string.Join(", ", drawn.Select(s => s.Name))}");
        Console.WriteLine($"Ranghi con i suoni: {kept.Count} ({string.Join(", ", kept.Select(r => r.Name))}); canne mute: {silenced}");
        Console.WriteLine($"Scrivo {files.Count} WAV in {o.OutDir}…");
        long bytes = 0;
        int done = 0, missing = 0;
        foreach (string file in files)
        {
            string rel = Path.GetRelativePath(baseDir, file);
            var sample = pack.Read(WholeOrganPack.KeyFor(baseDir, file), fullResolution: true, mono: false);
            if (sample == null) { missing++; continue; }
            string target = Path.Combine(o.OutDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            bytes += WriteWav(target, sample);
            if (++done % 1000 == 0) Console.WriteLine($"  {done}/{files.Count}");
        }
        // The pictures of the panels, kept in the package beside the .organ
        foreach (string key in pack.Attachments.Where(k => k != pack.OrganFile))
        {
            string target = Path.GetFullPath(Path.Combine(o.OutDir, key));
            if (!target.StartsWith(Path.GetFullPath(o.OutDir), StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, pack.ReadAttachment(key));
        }

        string organPath = Path.Combine(o.OutDir, Path.GetFileName(o.OrganPath));
        new OdfWriter().Write(odf, organPath);
        File.AppendAllText(organPath, $"""

            [AudioRecorderRecord]
            ShortcutKey={RecordKey}

            [MidiPlayerPlay]
            ShortcutKey={PlayKey}

            [AudioRecorderStop]
            ShortcutKey={StopKey}

            """, Encoding.Latin1);
        Console.WriteLine($"WAV scritti: {done} ({bytes / 1048576.0:N0} MB), non nel pacchetto: {missing}");
        Console.WriteLine($"Organo per GrandOrgue: {organPath}");
        if (oneChannelMidi != null) Console.WriteLine($"MIDI per questo organo (un solo canale): {oneChannelMidi}");
        Console.WriteLine("In GrandOrgue: Ctrl+P carica il MIDI, poi J registra, K suona, L ferma la registrazione.");
        return missing > 0 ? 1 : 0;
    }

    /// <summary>
    /// GrandOrgue 3.16.3's MIDI player drives every manual from ONE channel, the last it sets up (= the number of
    /// manuals, pedal included): <c>GOMidiPlayerContent::SetupManual</c> names the manuals through a map that never adds
    /// names, so every setup overwrites the one before. A manual still takes only the notes from its
    /// FirstAccessibleKeyMIDINoteNumber over its accessible keys (<c>GOManual::SetMidiNoteState</c>), so each manual the
    /// piece plays gets a MIDI range of its own, one after the other, pedal last, and the piece is written again on that
    /// one channel with every note moved into its manual's range. Channels map to manuals as <c>play</c> maps them
    /// (<see cref="PlayCheck.FromMidi"/>), so both programs play the same keys. 8 Dec 2026: done by hand the first time,
    /// the pedal went 8 semitones too high; here the shift comes from the organ and every note is checked against it.
    /// </summary>
    private static string? OneChannel(CheckOptions o, GoOrgan odf, OrganController organ, List<GoStop> drawn)
    {
        var cues = PlayCheck.FromFile(o.MidiPath!, organ, odf.HasPedals).Where(c => c.Stop == null).ToList();
        var played = cues.Select(c => c.Manual).Distinct().OrderBy(m => odf.HasPedals && m == 0 ? int.MaxValue : m).ToList();
        if (played.Count == 0) { Console.Error.WriteLine("grandorgue: il MIDI non suona nessuna tastiera."); return null; }

        // One range after the other, from where the first played manual starts; every manual but the last keeps its keys
        // only up to the highest the piece plays (61 + 32 keys from C do not fit in 128 notes)
        var shift = new Dictionary<int, int>();
        int cursor = odf.Manuals[played[0]].FirstAccessibleKeyMIDINoteNumber;
        foreach (int m in played)
        {
            var manual = odf.Manuals[m];
            int highest = cues.Where(c => c.Manual == m && c.On).Max(c => c.Midi);
            if (m != played[^1]) Trim(odf, m, Math.Clamp(highest - manual.FirstAccessibleKeyMIDINoteNumber + 1, 1, manual.NumberOfAccessibleKeys));
            shift[m] = cursor - manual.FirstAccessibleKeyMIDINoteNumber;
            manual.FirstAccessibleKeyMIDINoteNumber = cursor;
            cursor += manual.NumberOfAccessibleKeys;
        }
        if (cursor > 128) { Console.Error.WriteLine($"grandorgue: le tastiere suonate non stanno insieme nelle 128 note MIDI (servirebbero fino a {cursor - 1})."); return null; }
        foreach (var (manual, m) in odf.Manuals.Select((x, i) => (x, i)).Where(p => !played.Contains(p.i) && p.x.Stops.Any(drawn.Contains)))
            Console.WriteLine($"  Attenzione: «{manual.Name}» ha registri tirati ma il brano non la suona; in GrandOrgue sentirebbe le note delle altre.");

        // The notes on one channel, each checked against the keys of its manual
        var notes = new List<NoteEvent>();
        var open = new Dictionary<(int, int), double>();
        int outside = 0;
        foreach (var c in cues)
        {
            var manual = odf.Manuals[c.Manual];
            int note = c.Midi + shift[c.Manual];
            if (note < manual.FirstAccessibleKeyMIDINoteNumber || note >= manual.FirstAccessibleKeyMIDINoteNumber + manual.NumberOfAccessibleKeys)
            {
                if (c.On) outside++;
                continue;
            }
            if (c.On) open[(c.Manual, note)] = c.Seconds;
            else if (open.Remove((c.Manual, note), out double on)) notes.Add(new NoteEvent(c.Manual, manual.Name, note, on, c.Seconds));
        }
        double end = cues.Count == 0 ? 0 : cues[^1].Seconds;
        notes.AddRange(open.Select(n => new NoteEvent(n.Key.Item1, odf.Manuals[n.Key.Item1].Name, n.Key.Item2, n.Value, end)));
        int channel = odf.Manuals.Count;
        var midi = new MidiFileBuilder(960).AddTempoTrack(120, 4, 4)
            .AddNoteTrack("GrandOrgue", channel, notes.OrderBy(n => n.OnSeconds), end).Build();
        string path = Path.Combine(o.OutDir!, Path.GetFileNameWithoutExtension(o.MidiPath) + " - GrandOrgue.mid");
        File.WriteAllBytes(path, midi);
        Console.WriteLine($"MIDI su un canale ({channel}): {notes.Count} note, " + string.Join(", ", played.Select(m =>
            $"«{odf.Manuals[m].Name}» MIDI {odf.Manuals[m].FirstAccessibleKeyMIDINoteNumber}-{odf.Manuals[m].FirstAccessibleKeyMIDINoteNumber + odf.Manuals[m].NumberOfAccessibleKeys - 1} ({shift[m]:+0;-0})")));
        if (outside > 0) Console.WriteLine($"  Attenzione: {outside} note fuori dalla loro tastiera, non suonano né qui né in Ripieno.");
        return path;
    }

    /// <summary>
    /// Fewer accessible keys on manual <paramref name="m"/>, and no more keys drawn than that: GrandOrgue refuses a
    /// panel keyboard whose DisplayKeys exceeds them (GOGUIManual, «Out of range value»).
    /// </summary>
    private static void Trim(GoOrgan odf, int m, int keys)
    {
        var manual = odf.Manuals[m];
        manual.NumberOfAccessibleKeys = keys;
        if (manual.DisplayKeys > keys) manual.DisplayKeys = keys;
        int section = odf.HasPedals ? m : m + 1;
        foreach (var el in odf.Panels.SelectMany(p => p.Elements).Where(e => e.ElementType == PanelElementType.Manual && e.ManualIndex == section))
        {
            if (el.ExtraSettings.TryGetValue("DisplayKeys", out var text) && int.TryParse(text, out int shown) && shown > keys)
                el.ExtraSettings["DisplayKeys"] = keys.ToString();
            // the settings of the keys no longer drawn (Key054ImageOn, DisplayKey054Note...) would be unused-entry warnings
            foreach (string name in el.ExtraSettings.Keys.Where(k => KeyNumber(k) > keys).ToList()) el.ExtraSettings.Remove(name);
        }
    }

    private static int KeyNumber(string setting)
    {
        int at = setting.StartsWith("DisplayKey", StringComparison.Ordinal) ? 10 : setting.StartsWith("Key", StringComparison.Ordinal) ? 3 : -1;
        return at >= 0 && setting.Length >= at + 3 && int.TryParse(setting.AsSpan(at, 3), out int n) ? n : 0;
    }

    /// <summary>A PCM WAV of the sample as the loader gave it: 24 bits when it has its low byte, smpl and cue chunks as read.</summary>
    private static long WriteWav(string path, SampleData s)
    {
        int ch = s.Channels, frames = s.Data.Length / ch, bits = s.Low != null ? 24 : 16, width = bits / 8;
        int dataBytes = frames * ch * width;
        int smpl = 36 + s.Loops.Count * 24;
        bool cue = s.CuePoint >= 0;
        int cueBytes = 4 + 24;
        int riff = 4 + (8 + 16) + (8 + dataBytes + (dataBytes & 1)) + (8 + smpl) + (cue ? 8 + cueBytes : 0);
        using var w = new BinaryWriter(new BufferedStream(File.Create(path), 1 << 20));
        w.Write("RIFF"u8); w.Write(riff); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)ch); w.Write(s.SampleRate);
        w.Write(s.SampleRate * ch * width); w.Write((short)(ch * width)); w.Write((short)bits);
        w.Write("data"u8); w.Write(dataBytes);
        var data = s.Data;
        var low = s.Low;
        for (int i = 0; i < data.Length; i++)
        {
            if (low != null) { w.Write(low[i]); w.Write(data[i]); }
            else w.Write(data[i]);
        }
        if ((dataBytes & 1) != 0) w.Write((byte)0);
        w.Write("smpl"u8); w.Write(smpl);
        w.Write(0); w.Write(0);                                       // manufacturer, product
        w.Write((int)(1e9 / s.SampleRate));                           // sample period, ns
        w.Write(s.MidiUnityNote);
        w.Write((uint)Math.Clamp(Math.Round(s.MidiPitchFraction / 100.0 * 4294967296.0), 0, uint.MaxValue));
        w.Write(0); w.Write(0);                                       // SMPTE format, offset
        w.Write(s.Loops.Count); w.Write(0);
        for (int i = 0; i < s.Loops.Count; i++)
        {
            w.Write(i); w.Write(0); w.Write(s.Loops[i].Start); w.Write(s.Loops[i].End); w.Write(0); w.Write(0);
        }
        if (cue)
        {
            w.Write("cue "u8); w.Write(cueBytes);
            w.Write(1);
            w.Write(1); w.Write(s.CuePoint); w.Write("data"u8); w.Write(0); w.Write(0); w.Write(s.CuePoint);
        }
        return 8 + riff;
    }
}
