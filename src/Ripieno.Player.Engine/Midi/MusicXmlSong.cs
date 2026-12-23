using System.IO.Compression;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Midi;

/// <summary>
/// Reads a MusicXML score (partwise .musicxml/.xml or compressed .mxl) into a <see cref="MidiSong"/>, so it plays and
/// is drawn like a MIDI file, lyrics included. Each staff of each part becomes a track on its own channel. Repeats are
/// listed in <see cref="MidiSong.Repeats"/> (a canto plays them twice; the bars are left as written) and
/// grace notes are ignored; ties are merged into one note.
/// </summary>
public static class MusicXmlSong
{
    private const int Division = 480;
    private const int DefaultMicrosPerQuarter = 600_000; // 100 BPM: hymns have no tempo when they come from a PDF

    public static bool IsMusicXml(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mxl" or ".musicxml" or ".xml";

    public static MidiSong Load(string path) => Read(File.ReadAllBytes(path));

    /// <summary>A song from either kind of file: MusicXML by its extension, else a MIDI file.</summary>
    public static MidiSong LoadAny(string path) =>
        Liturgy.CantoPackage.IsPackage(path) ? Liturgy.CantoPackage.LoadSong(path) : IsMusicXml(path) ? Load(path) : MidiSong.Load(path);

    public static MidiSong Read(byte[] bytes)
    {
        XDocument doc;
        if (bytes.Length > 1 && bytes[0] == 'P' && bytes[1] == 'K') doc = ReadCompressed(bytes);
        else
        {
            using var ms = new MemoryStream(bytes);
            doc = XDocument.Load(ms);
        }
        var root = doc.Root;
        if (root == null || root.Name.LocalName != "score-partwise")
            throw new InvalidDataException(L.T("Non è una partitura MusicXML (score-partwise)."));
        return Build(root);
    }

    private static XDocument ReadCompressed(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var s = RootEntry(zip).Open();
        return XDocument.Load(s);
    }

    /// <summary>The score inside a compressed .mxl: the file META-INF/container.xml names, else the first .xml.</summary>
    internal static ZipArchiveEntry RootEntry(ZipArchive zip)
    {
        string? name = null;
        var container = zip.GetEntry("META-INF/container.xml");
        if (container != null)
        {
            using var cs = container.Open();
            name = XDocument.Load(cs).Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
        }
        return (name == null ? null : zip.GetEntry(name))
               ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                                                  && !e.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidDataException(L.T("File .mxl senza partitura."));
    }

    private sealed class NoteRec(long start, long end, int pitch, int track, int channel)
    {
        public long Start = start, End = end;
        public int Pitch = pitch, Track = track, Channel = channel;
    }

    private static MidiSong Build(XElement score)
    {
        var notes = new List<NoteRec>();
        var lyrics = new List<(long Tick, int Track, int Verse, string Text, bool Held)>();
        var tempos = new SortedDictionary<long, int>();
        var meters = new SortedDictionary<long, MidiTimeSignature>();
        var keys = new SortedDictionary<long, MidiKeySignature>();
        var names = new List<string>();
        var barStarts = new List<long>();   // of the first part: every part has the same bars
        // Written repeats (14 Nov 2026, «Te lodiamo, Trinità»: the refrain between |: and :|): from the forward barline (or
        // the start, or the last backward one) to the backward one, in ticks; the canto plays them twice
        var repeats = new List<(long From, long To)>();
        long repeatFrom = 0;
        var firstEndings = new List<(long From, long To)>();
        long? endingFrom = null;
        var partNames = score.Elements().FirstOrDefault(e => e.Name.LocalName == "part-list")?
            .Elements().Where(e => e.Name.LocalName == "score-part")
            .ToDictionary(e => (string?)e.Attribute("id") ?? "", e => Child(e, "part-name")?.Value ?? "") ?? [];

        var trackOf = new Dictionary<(int Part, int Staff), int>();
        int partIndex = 0;
        long writtenEnd = 0;   // end of the last written bar, rests included
        foreach (var part in score.Elements().Where(e => e.Name.LocalName == "part"))
        {
            string partName = partNames.GetValueOrDefault((string?)part.Attribute("id") ?? "", "");
            int TrackFor(int staff)
            {
                if (trackOf.TryGetValue((partIndex, staff), out int t)) return t;
                t = names.Count;
                trackOf[(partIndex, staff)] = t;
                string baseName = string.IsNullOrWhiteSpace(partName) ? $"Parte {partIndex + 1}" : partName;
                names.Add(staff > 1 ? $"{baseName} (rigo {staff})" : baseName);
                return t;
            }
            int Channel(int track) { int c = track % 15 + 1; return c >= 10 ? c + 1 : c; } // channel 10 is drums

            double divisions = 1; // MusicXML units per quarter
            int transpose = 0;    // semitones the part sounds away from what is written (a trumpet in B flat: -2)
            long measureStart = 0, cursor = 0, lastStart = 0;
            var open = new Dictionary<(int Staff, int Voice, int Pitch), NoteRec>();
            foreach (var measure in part.Elements().Where(e => e.Name.LocalName == "measure"))
            {
                cursor = measureStart;
                long extent = measureStart;
                if (partIndex == 0) barStarts.Add(measureStart);
                bool repeatForward = partIndex == 0 && measure.Elements().Any(b => b.Name.LocalName == "barline" && Child(b, "repeat")?.Attribute("direction")?.Value == "forward");
                bool repeatBackward = partIndex == 0 && measure.Elements().Any(b => b.Name.LocalName == "barline" && Child(b, "repeat")?.Attribute("direction")?.Value == "backward");
                if (repeatForward) repeatFrom = measureStart;
                // A first ending «1.» (or «1, 2.» on a repeat sung three times: still left out on the last time only - not read)
                if (partIndex == 0 && measure.Elements().Any(b => b.Name.LocalName == "barline" && Child(b, "ending") is { } en
                        && en.Attribute("type")?.Value == "start" && (en.Attribute("number")?.Value ?? "").Split(',', ' ').Contains("1")))
                    endingFrom = measureStart;
                foreach (var el in measure.Elements())
                {
                    switch (el.Name.LocalName)
                    {
                        case "attributes":
                            if (Child(el, "divisions") is { } dv && double.TryParse(dv.Value, System.Globalization.CultureInfo.InvariantCulture, out double d) && d > 0) divisions = d;
                            if (Child(el, "time") is { } tm
                                && int.TryParse(Child(tm, "beats")?.Value, out int beats) && int.TryParse(Child(tm, "beat-type")?.Value, out int unit) && beats > 0 && unit > 0)
                                meters[cursor] = new MidiTimeSignature(cursor, beats, unit);
                            if (Child(el, "transpose") is { } tr)
                                transpose = (int.TryParse(Child(tr, "chromatic")?.Value, out int chromatic) ? chromatic : 0)
                                    + 12 * (int.TryParse(Child(tr, "octave-change")?.Value, out int octaves) ? octaves : 0);
                            // (the key of a transposing part is not the key the piece sounds in)
                            if (transpose == 0 && Child(el, "key") is { } ky && int.TryParse(Child(ky, "fifths")?.Value, out int fifths))
                                keys[cursor] = new MidiKeySignature(cursor, Math.Clamp(fifths, -7, 7), Child(ky, "mode")?.Value == "minor");
                            break;
                        case "direction":
                            ReadTempo(el, cursor, tempos);
                            break;
                        case "sound":
                            ReadTempo(el, cursor, tempos);
                            break;
                        case "backup":
                            cursor -= Ticks(Child(el, "duration"), divisions);
                            break;
                        case "forward":
                            cursor += Ticks(Child(el, "duration"), divisions);
                            extent = Math.Max(extent, cursor);
                            break;
                        case "note":
                            if (Child(el, "grace") != null) break;
                            bool chord = Child(el, "chord") != null;
                            long dur = Ticks(Child(el, "duration"), divisions);
                            long start = chord ? lastStart : cursor;
                            if (Child(el, "rest") == null && Child(el, "pitch") is { } pitchEl)
                            {
                                int midi = Math.Clamp(MidiPitch(pitchEl) + transpose, 0, 127);
                                int staff = int.TryParse(Child(el, "staff")?.Value, out int st) && st > 0 ? st : 1;
                                int voice = int.TryParse(Child(el, "voice")?.Value, out int vc) ? vc : 1;
                                int track = TrackFor(staff);
                                var ties = el.Elements().Where(e => e.Name.LocalName == "tie").Select(e => (string?)e.Attribute("type")).ToList();
                                var key = (staff, voice, midi);
                                // A tie may end in another voice of the staff (a held note under moving parts changes voice
                                // at the barline): any tie on the same staff and pitch that ends right here is the one
                                var other = open.ContainsKey(key) ? null
                                    : open.Keys.Where(k => k.Staff == staff && k.Pitch == midi && open[k].End == start).Cast<(int Staff, int Voice, int Pitch)?>().FirstOrDefault();
                                // 13 Nov 2026, user («Dell'aurora tu sorgi», bar 6-7: «in questo punto non lega ma slega»): a tie started
                                // and not closed in the file still holds into the same note that follows at once on the staff, as a
                                // reader of the score would play it; before, the upper chord was struck again
                                bool stop = ties.Contains("stop")
                                    || (open.TryGetValue(key, out var waiting) ? waiting.End == start : other != null);
                                if (stop && other is { } moved)
                                {
                                    open[key] = open[moved];
                                    open.Remove(moved);
                                }
                                if (stop && open.TryGetValue(key, out var held))
                                {
                                    held.End = start + dur;
                                    if (!ties.Contains("start")) open.Remove(key);
                                }
                                else
                                {
                                    var rec = new NoteRec(start, start + dur, midi, track, Channel(track));
                                    notes.Add(rec);
                                    if (ties.Contains("start")) open[key] = rec;
                                    else open.Remove(key);
                                }
                                if (!chord) AddLyrics(el, start, track, lyrics);
                            }
                            lastStart = start;
                            if (!chord) cursor += dur;
                            extent = Math.Max(extent, cursor);
                            break;
                    }
                }
                measureStart = Math.Max(extent, cursor);
                writtenEnd = Math.Max(writtenEnd, measureStart);
                if (repeatBackward)
                {
                    repeats.Add((repeatFrom, measureStart));
                    if (endingFrom is { } ef && ef >= repeatFrom && ef < measureStart) firstEndings.Add((ef, measureStart));
                    repeatFrom = measureStart;
                    endingFrom = null;
                }
            }
            partIndex++;
        }

        // Syllables on a staff with far fewer than the main one are page credits (title, licence) written under the music,
        // not words - unless they are sung where the main voice is silent: OMR splits a voice into "Solo" for the first
        // system and "S." for the rest, and the first one's words are the hymn's opening
        var perTrack = lyrics.GroupBy(l => l.Track).ToDictionary(g => g.Key, g => g.Count());
        int most = perTrack.Count == 0 ? 0 : perTrack.Values.Max();
        int mainTrack = perTrack.Count == 0 ? -1 : perTrack.First(kv => kv.Value == most).Key;
        long mainFrom = lyrics.Where(l => l.Track == mainTrack).Select(l => l.Tick).DefaultIfEmpty().Min();
        long mainTo = lyrics.Where(l => l.Track == mainTrack).Select(l => l.Tick).DefaultIfEmpty().Max();
        bool Elsewhere(int track) => lyrics.Where(l => l.Track == track).All(l => l.Tick < mainFrom || l.Tick > mainTo);
        lyrics = lyrics.Where(l => perTrack[l.Track] * 2 >= most || Elsewhere(l.Track) || InsideMainWord(l)).ToList();

        // A syllable written on another staff in the middle of a word of the main voice (18 Nov 2026, «Acclamate al
        // Signore»: the melody holds «Ac-» for two beats and «cla» was put on the bass note of beat 2; the rule above took it
        // for a page credit and the score showed «Ac - ma»): it belongs to the main line, where the word goes on
        bool InsideMainWord((long Tick, int Track, int Verse, string Text, bool Held) l)
        {
            if (l.Track == mainTrack) return true;
            var line = lyrics.Where(m => m.Track == mainTrack && m.Verse == l.Verse).ToList();
            if (line.Any(m => m.Tick == l.Tick)) return false;
            var before = line.Where(m => m.Tick < l.Tick).Select(m => (long?)m.Tick).Max();
            var after = line.Where(m => m.Tick > l.Tick).OrderBy(m => m.Tick).Select(m => m.Text).FirstOrDefault();
            return before != null && after != null && !after.StartsWith(' ') && !l.Text.StartsWith(' ');
        }
        for (int k = 0; k < lyrics.Count; k++)
            if (lyrics[k].Track != mainTrack && perTrack[lyrics[k].Track] * 2 < most && !Elsewhere(lyrics[k].Track))
                lyrics[k] = lyrics[k] with { Track = mainTrack };

        MergeSplitVoices(notes, lyrics, names);

        if (tempos.Count == 0 || !tempos.ContainsKey(0)) tempos[0] = tempos.Count == 0 ? DefaultMicrosPerQuarter : tempos.First().Value;

        var raw = new List<(long Tick, int Order, MidiSongEvent Event)>();
        foreach (var n in notes.Where(n => n.End > n.Start))
        {
            raw.Add((n.Start, 2, new MidiSongEvent(0, MidiSongEventKind.NoteOn, n.Channel, n.Pitch, 80, n.Track)));
            raw.Add((n.End, 0, new MidiSongEvent(0, MidiSongEventKind.NoteOff, n.Channel, n.Pitch, 0, n.Track)));
        }
        // The song lasts to the end of its last written bar, not to its last note: a closing rest is kept (12 Nov 2026, «Noi
        // canteremo»: the final half rest was cut, the score lost it and the next stanza came in at once)
        raw.Add((writtenEnd, 5, new MidiSongEvent(0, MidiSongEventKind.Marker, 0, 0, 0, 0, "")));
        foreach (var (tick, track, verse, text, held) in lyrics)
            raw.Add((tick, 3, new MidiSongEvent(0, MidiSongEventKind.Lyric, 0, verse, held ? MidiSong.HeldSyllable : 0, track, text)));

        var song = new MidiSong
        {
            Events = new List<MidiSongEvent>(raw.Count), TrackNames = names, Division = Division,
            Tempos = tempos.Select(t => (t.Key, t.Value)).ToList(),
            TimeSignatures = meters.Values.ToList(), KeySignatures = keys.Values.ToList(),
            BarStarts = barStarts.Distinct().ToList(), Repeats = repeats, FirstEndings = firstEndings,
        };
        var events = (List<MidiSongEvent>)song.Events;
        foreach (var (tick, _, e) in raw.OrderBy(x => x.Tick).ThenBy(x => x.Order))
            events.Add(e with { Seconds = song.SecondsAt(tick), Tick = tick });
        if (events.Count == 0) throw new InvalidDataException(L.T("La partitura MusicXML non contiene note."));
        return song;

        long Ticks(XElement? duration, double div) =>
            duration != null && double.TryParse(duration.Value, System.Globalization.CultureInfo.InvariantCulture, out double v)
                ? (long)Math.Round(v * Division / div) : 0;
    }

    /// <summary>Two parts of one voice lie this close (average pitch, semitones): soprano and alto parts are further apart than that only rarely.</summary>
    private const double SameVoiceSemitones = 6;

    /// <summary>
    /// One sung line that OMR split in parts - "Solo" on the first system and "S." on the others (4 Nov 2026, Bonfitto's
    /// Santo), "Ass." and "Assemblea", "C." and "Contralti" (the parish repertoire) - becomes one staff again: two
    /// single-staff parts that are not the organ's, whose notes never sound at the same time and lie in the same range,
    /// are joined into the first one. The second keeps its name but no notes, so it draws no staff.
    /// </summary>
    private static void MergeSplitVoices(List<NoteRec> notes, List<(long Tick, int Track, int Verse, string Text, bool Held)> lyrics, List<string> names)
    {
        var voices = Enumerable.Range(0, names.Count)
            .Where(t => !names[t].Contains("(rigo", StringComparison.Ordinal) && !Liturgy.HymnVoicing.IsOrganName(names[t])).ToList();
        for (int i = 0; i < voices.Count; i++)
            for (int j = i + 1; j < voices.Count; j++)
            {
                int a = voices[i], b = voices[j];
                var na = notes.Where(n => n.Track == a).ToList();
                var nb = notes.Where(n => n.Track == b).ToList();
                if (na.Count == 0 || nb.Count == 0) continue;
                if (Math.Abs(na.Average(n => n.Pitch) - nb.Average(n => n.Pitch)) > SameVoiceSemitones) continue;
                bool overlap = na.Any(x => nb.Any(y => x.Start < y.End && y.Start < x.End));
                if (overlap) continue;
                int channel = na[0].Channel;
                foreach (var n in nb) { n.Track = a; n.Channel = channel; }
                for (int k = 0; k < lyrics.Count; k++)
                    if (lyrics[k].Track == b) lyrics[k] = lyrics[k] with { Track = a };
            }
    }

    private static void AddLyrics(XElement note, long tick, int track, List<(long, int, int, string, bool)> lyrics)
    {
        int order = 0;
        foreach (var ly in note.Elements().Where(e => e.Name.LocalName == "lyric"))
        {
            order++;
            int verse = int.TryParse((string?)ly.Attribute("number"), out int n) && n > 0 ? n : order;
            // Several texts on one note are an elision («che‿il»): shown with the tie, not glued together
            string text = string.Join("‿", ly.Elements().Where(e => e.Name.LocalName == "text").Select(e => e.Value.Trim())).Trim();
            if (text.Length == 0) continue;
            // The engine's convention (karaoke): a leading space starts a new word, no space continues the previous one
            string syllabic = Child(ly, "syllabic")?.Value ?? "single";
            // <extend> (start, or no type): the syllable is held over the next notes, the score draws its line (melisma)
            string? extend = Child(ly, "extend") is { } x ? (string?)x.Attribute("type") ?? "start" : null;
            lyrics.Add((tick, track, verse, syllabic is "begin" or "single" ? " " + text : text, extend == "start"));
        }
    }

    private static void ReadTempo(XElement el, long tick, SortedDictionary<long, int> tempos)
    {
        var sound = el.Name.LocalName == "sound" ? el : Child(el, "sound");
        if (sound?.Attribute("tempo") is { } t && double.TryParse(t.Value, System.Globalization.CultureInfo.InvariantCulture, out double bpm) && PlausibleBpm(bpm))
            tempos[tick] = (int)Math.Round(60_000_000 / bpm);
        else if (el.Descendants().FirstOrDefault(e => e.Name.LocalName == "metronome") is { } metronome && MetronomeBpm(metronome) is { } printed)
            tempos[tick] = (int)Math.Round(60_000_000 / printed);
    }

    /// <summary>
    /// Quarters a minute of a printed metronome mark whose number was misread (11 Nov 2026, «zx-801»: «𝅗𝅥 = 1 = 80-84» came out
    /// as beat-unit half, per-minute «1=so-84», tempo="2"): the numbers of the text that can be beats a minute (30..300; a range
    /// «80-84» gives its middle) for the note value the mark names. Null when no such number is there.
    /// </summary>
    internal static double? MetronomeBpm(XElement metronome)
    {
        double beat = Child(metronome, "beat-unit")?.Value.Trim() switch
        {
            "whole" => 4, "half" => 2, "quarter" => 1, "eighth" => 0.5, "16th" => 0.25, _ => 0,
        };
        if (beat == 0) return null;
        // Dots that follow the first note value (a second beat-unit is the other side of «♩ = ♪»: not a number a minute)
        foreach (var next in Child(metronome, "beat-unit")!.ElementsAfterSelf())
        {
            if (next.Name.LocalName != "beat-unit-dot") break;
            beat *= 1.5;
        }
        var numbers = System.Text.RegularExpressions.Regex.Matches(Child(metronome, "per-minute")?.Value ?? "", "[0-9]+")
            .Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).Where(PlausibleBpm).ToList();
        if (numbers.Count == 0) return null;
        double bpm = numbers.Average() * beat;
        return PlausibleBpm(bpm) ? bpm : null;
    }

    /// <summary>
    /// A tempo music is played at. 10 Nov 2026 («zx-801»): Audiveris read the page's «♩=80-90» as «1=so-s4» and wrote
    /// tempo="2", the first note lasted a minute and the canto 57 minutes. A tempo out of these bounds is a misreading: ignored.
    /// </summary>
    internal static bool PlausibleBpm(double bpm) => bpm is >= 30 and <= 300;

    private static int MidiPitch(XElement pitch)
    {
        int step = Child(pitch, "step")?.Value switch { "C" => 0, "D" => 2, "E" => 4, "F" => 5, "G" => 7, "A" => 9, "B" => 11, _ => 0 };
        int alter = (int)Math.Round(double.TryParse(Child(pitch, "alter")?.Value, System.Globalization.CultureInfo.InvariantCulture, out double a) ? a : 0);
        int octave = int.TryParse(Child(pitch, "octave")?.Value, out int o) ? o : 4;
        return Math.Clamp(12 * (octave + 1) + step + alter, 0, 127);
    }

    private static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
}
