using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.IO;

/// <summary>Salva in MusicXML 4.0 partwise (una parte con N righi), compatibile con MuseScore.</summary>
public static class MusicXmlWriter
{
    static readonly string[] TypeNames = { "whole", "half", "quarter", "eighth", "16th", "32nd" };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>Altezza del rigo al 100% in mm (4 spazi da 7 DIP).</summary>
    public const double StaffMm = 4 * 7.0 * 25.4 / 96;

    public static void Save(Score sc, string path)
    {
        var doc = Build(sc);
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        // Written aside and then moved over: a save that fails half-way (disk full, the network share gone, a character
        // XML refuses) leaves the score saved before as it was
        string temp = path + ".tmp";
        try
        {
            using (var w = XmlWriter.Create(temp, settings)) doc.Save(w);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    public static XDocument Build(Score sc)
    {
        var root = new XElement("score-partwise", new XAttribute("version", "4.0"));
        if (!string.IsNullOrWhiteSpace(sc.Title)) root.Add(new XElement("work", new XElement("work-title", sc.Title)));
        if (!string.IsNullOrWhiteSpace(sc.Subtitle)) root.Add(new XElement("movement-title", sc.Subtitle));
        var ident = new XElement("identification");
        if (!string.IsNullOrWhiteSpace(sc.Composer)) ident.Add(new XElement("creator", new XAttribute("type", "composer"), sc.Composer));
        if (!string.IsNullOrWhiteSpace(sc.Rights)) ident.Add(new XElement("rights", sc.Rights));
        ident.Add(new XElement("encoding", new XElement("software", "Ripieno"),
            new XElement("encoding-date", DateTime.Now.ToString("yyyy-MM-dd", Inv))));
        if (!string.IsNullOrWhiteSpace(sc.Notes))
            ident.Add(new XElement("miscellaneous", new XElement("miscellaneous-field", new XAttribute("name", "notes"), sc.Notes.Replace("\r", ""))));
        root.Add(ident);
        // altezza del rigo: 7,41 mm al 100% (40 decimi = un rigo)
        root.Add(new XElement("defaults", new XElement("scaling",
            new XElement("millimeters", (StaffMm * sc.StaffScale).ToString("0.###", Inv)), new XElement("tenths", 40))));
        AddCredit(root, "title", sc.Title, 1700, 24);
        AddCredit(root, "subtitle", sc.Subtitle, 1640, 14);
        AddCredit(root, "composer", sc.Composer, 1580, 11);

        var groups = Parts(sc);
        var list = new XElement("part-list");
        for (int g = 0; g < groups.Count; g++)
        {
            string id = $"P{g + 1}", name = groups[g].Name;
            list.Add(new XElement("score-part", new XAttribute("id", id),
                new XElement("part-name", name),
                new XElement("score-instrument", new XAttribute("id", id + "-I1"), new XElement("instrument-name", name)),
                new XElement("midi-instrument", new XAttribute("id", id + "-I1"),
                    new XElement("midi-channel", g + 1), new XElement("midi-program", sc.MidiProgram + 1))));
        }
        root.Add(list);
        for (int g = 0; g < groups.Count; g++)
        {
            var part = new XElement("part", new XAttribute("id", $"P{g + 1}"));
            var slurs = new SlurNumbers();
            for (int m = 0; m < sc.Measures.Count; m++)
            {
                part.Add(WriteMeasure(sc, m, groups[g].First, groups[g].Count, tempo: g == 0, slurs));
                slurs.EndMeasure();
            }
            root.Add(part);
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XDocumentType("score-partwise", "-//Recordare//DTD MusicXML 4.0 Partwise//EN", "http://www.musicxml.org/dtds/partwise.dtd", null),
            root);
    }

    static void AddCredit(XElement root, string type, string text, int y, int size)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        bool right = type == "composer";
        root.Add(new XElement("credit", new XAttribute("page", 1),
            new XElement("credit-type", type),
            new XElement("credit-words",
                new XAttribute("default-x", right ? 1100 : 600), new XAttribute("default-y", y),
                new XAttribute("justify", right ? "right" : "center"), new XAttribute("valign", "top"),
                new XAttribute("font-size", size), text)));
    }

    /// <summary>
    /// The parts written: one with every staff, unless some staves are sung (<see cref="Score.IsSung"/>): then each sung staff
    /// is a part of its own and every run of the organ's staves another, under the names their parts had in the file read
    /// (3 Dec 2026, user: a hymn's «Soprano» came back from the editor as the right hand of one organ part; 4 Dec 2026: the
    /// choir's Soprano, Contralto, Tenore, Basso each a part).
    /// </summary>
    static List<(int First, int Count, string Name)> Parts(Score sc)
    {
        if (sc.FirstSung < 0 || sc.Staves.Count < 2) return [(0, sc.Staves.Count, sc.PartName)];
        var parts = new List<(int, int, string)>();
        string NameOf(int s, string fallback) => sc.Staves[s].PartName.Length > 0 ? sc.Staves[s].PartName : fallback;
        for (int s = 0; s < sc.Staves.Count;)
        {
            if (sc.IsSung(s)) { parts.Add((s, 1, NameOf(s, sc.Staves[s].Name))); s++; continue; }
            int first = s;
            while (s < sc.Staves.Count && !sc.IsSung(s)) s++;
            parts.Add((first, s - first, NameOf(first, "Organo")));
        }
        return parts;
    }

    /// <summary>
    /// The numbers of the slurs open in a part (MusicXML tells slurs apart only by number, 1 to 6): each slur takes the
    /// lowest free one, so a slur in the right hand and one in the left hand of the same part never get mixed up. A number
    /// let go is free again only from the next bar, as the voices of a bar are written one after the other, not in time.
    /// </summary>
    sealed class SlurNumbers
    {
        readonly Dictionary<(int Staff, int Voice), List<int>> _open = new();
        readonly List<int> _freed = new();

        public int Start(int staff, int voice)
        {
            var used = _open.Values.SelectMany(l => l).Concat(_freed).ToHashSet();
            int n = Enumerable.Range(1, 6).FirstOrDefault(i => !used.Contains(i));
            if (n == 0) n = 6;
            if (!_open.TryGetValue((staff, voice), out var list)) _open[(staff, voice)] = list = new();
            list.Add(n);
            return n;
        }

        public int Stop(int staff, int voice)
        {
            // the slur opened in this voice, else one opened in another voice of the staff, else any still open
            var list = _open.TryGetValue((staff, voice), out var own) && own.Count > 0 ? own
                : _open.Where(kv => kv.Key.Staff == staff && kv.Value.Count > 0).Select(kv => kv.Value).FirstOrDefault()
                  ?? _open.Values.FirstOrDefault(l => l.Count > 0);
            if (list == null) return 1;
            int n = list[^1];
            list.RemoveAt(list.Count - 1);
            _freed.Add(n);
            return n;
        }

        public void EndMeasure() => _freed.Clear();
    }

    /// <summary>
    /// A bar left out of the count (the pickup, or the second half of a bar split in two) is written implicit, so that
    /// MuseScore does not number it; the numbered first half of a split bar is not.
    /// </summary>
    static bool Uncounted(Score sc, int m) =>
        m == 0 ? sc.HasPickup : sc.MeasureNumber(m) == sc.MeasureNumber(m - 1);

    static XElement WriteMeasure(Score sc, int m, int firstStaff, int staffCount, bool tempo, SlurNumbers slurs)
    {
        int last = firstStaff + staffCount;
        var meas = sc.Measures[m];
        int len = sc.LengthOf(m);
        var x = new XElement("measure", new XAttribute("number", sc.MeasureNumber(m)));
        if (Uncounted(sc, m)) x.Add(new XAttribute("implicit", "yes"));
        if (m > 0 && sc.Measures[m - 1].SystemBreak) x.Add(new XElement("print", new XAttribute("new-system", "yes")));

        var attr = new XElement("attributes");
        if (m == 0) attr.Add(new XElement("divisions", Dur.Divisions));
        if (m == 0 || meas.KeyFifths != null) attr.Add(new XElement("key", new XElement("fifths", sc.KeyAt(m))));
        if (m == 0 || meas.Time != null)
        {
            var ts = sc.TimeAt(m);
            var time = new XElement("time", new XElement("beats", ts.Beats), new XElement("beat-type", ts.BeatType));
            if (ts.Symbol == TimeSymbol.Common) time.Add(new XAttribute("symbol", "common"));
            if (ts.Symbol == TimeSymbol.Cut) time.Add(new XAttribute("symbol", "cut"));
            attr.Add(time);
        }
        if (m == 0)
        {
            attr.Add(new XElement("staves", staffCount));
            for (int s = firstStaff; s < last; s++) attr.Add(Clef(sc.ClefAtStart(0, s), s - firstStaff + 1));
        }
        else
        {
            for (int s = firstStaff; s < last; s++)
                // The clef at the START of the bar: ClefAt is the one at its end, the mid-bar one when the bar has both
                if (sc.ClefChangesAt(m, s)) attr.Add(Clef(sc.ClefAtStart(m, s), s - firstStaff + 1));
        }
        if (attr.HasElements) x.Add(attr);

        if (m == 0 && tempo)
            x.Add(new XElement("direction", new XAttribute("placement", "above"),
                new XElement("direction-type", new XElement("metronome",
                    new XElement("beat-unit", "quarter"), new XElement("per-minute", sc.Tempo))),
                new XElement("staff", 1),
                new XElement("sound", new XAttribute("tempo", sc.Tempo))));

        if (tempo && meas.Rehearsal is string mark)
            x.Add(new XElement("direction", new XAttribute("placement", "above"),
                new XElement("direction-type", new XElement("rehearsal", new XAttribute("enclosure", "rectangle"), mark)), new XElement("staff", 1)));
        if (meas.Segno) x.Add(Jump(new XElement("segno"), new XAttribute("segno", "segno")));
        if (meas.Coda) x.Add(Jump(new XElement("coda"), new XAttribute("coda", "coda")));

        bool endingStart = meas.Ending is int en && (m == 0 || sc.Measures[m - 1].Ending != en);
        bool endingStop = meas.Ending is int en2 && (m + 1 >= sc.Measures.Count || sc.Measures[m + 1].Ending != en2);
        if (meas.RepeatStart || meas.DoubleBefore || endingStart)
        {
            var left = new XElement("barline", new XAttribute("location", "left"));
            if (meas.RepeatStart) left.Add(new XElement("bar-style", "heavy-light"));
            else if (meas.DoubleBefore) left.Add(new XElement("bar-style", "light-light"));
            if (endingStart) left.Add(new XElement("ending", new XAttribute("number", meas.Ending!.Value), new XAttribute("type", "start"), $"{meas.Ending}."));
            if (meas.RepeatStart) left.Add(new XElement("repeat", new XAttribute("direction", "forward")));
            x.Add(left);
        }

        bool first = true;
        for (int s = firstStaff; s < last; s++)
        {
            for (int v = 0; v < StaffMeasure.VoiceCount; v++)
            {
                var evs = meas.Staves[s].Voice(v);
                if (evs.Count == 0) continue;
                if (!first) x.Add(new XElement("backup", new XElement("duration", len)));
                first = false;
                WriteVoice(sc, x, m, s, v, evs, len, slurs, firstStaff);
            }
        }

        // the jumps at the end of the bar, after its notes
        if (meas.Fine) x.Add(Jump(new XElement("words", "Fine"), new XAttribute("fine", "yes")));
        if (meas.ToCoda) x.Add(Jump(new XElement("words", "Al Coda"), new XAttribute("tocoda", "coda")));
        if (meas.Jump != JumpType.None) x.Add(Jump(new XElement("words", sc.JumpWords(meas.Jump)),
            meas.Jump == JumpType.DaCapo ? new XAttribute("dacapo", "yes") : new XAttribute("dalsegno", "segno")));

        var bl = meas.Barline;
        if (bl != BarlineType.Normal || endingStop)
        {
            var b = new XElement("barline", new XAttribute("location", "right"));
            if (bl != BarlineType.Normal) b.Add(new XElement("bar-style", bl switch { BarlineType.Double => "light-light", _ => "light-heavy" }));
            if (endingStop)
                b.Add(new XElement("ending", new XAttribute("number", meas.Ending!.Value),
                    new XAttribute("type", bl == BarlineType.RepeatEnd ? "stop" : "discontinue")));
            if (bl == BarlineType.RepeatEnd) b.Add(new XElement("repeat", new XAttribute("direction", "backward")));
            x.Add(b);
        }
        return x;
    }

    static XElement Jump(XElement type, XAttribute sound) =>
        new("direction", new XAttribute("placement", "above"), new XElement("direction-type", type), new XElement("sound", sound));

    static XElement Clef(ClefType c, int number)
    {
        var (sign, line) = c switch { ClefType.Bass => ("F", 4), ClefType.Alto => ("C", 3), ClefType.Tenor => ("C", 4), _ => ("G", 2) };
        var clef = new XElement("clef", new XAttribute("number", number), new XElement("sign", sign), new XElement("line", line));
        if (c == ClefType.Treble8vb) clef.Add(new XElement("clef-octave-change", -1));
        return clef;
    }

    static bool TiedIn(Score sc, int m, int s, int v, int idx, int midi)
    {
        MusicEvent? prev = null;
        if (idx > 0) prev = sc.Measures[m].Staves[s].Voice(v)[idx - 1];
        else if (m > 0)
        {
            var pv = sc.Measures[m - 1].Staves[s].Voice(v);
            if (pv.Count > 0) prev = pv[^1];
        }
        return prev != null && prev.Notes.Any(n => n.Tie && n.Pitch.Midi == midi);
    }

    static void WriteVoice(Score sc, XElement x, int m, int s, int v, List<MusicEvent> evs, int len, SlurNumbers slurs, int firstStaff = 0)
    {
        int voiceNum = (s - firstStaff) * 4 + v + 1;
        int staffNum = s - firstStaff + 1;   // within its part
        var tuplets = VoiceOps.TupletGroups(evs);
        var sm = sc.Measures[m].Staves[s];
        var starts = VoiceOps.Starts(evs);
        for (int i = 0; i < evs.Count; i++)
        {
            var e = evs[i];
            if (v == 0 && sm.MidClef is ClefType mid && starts[i] == sm.MidClefTick && starts[i] > 0)
                x.Add(new XElement("attributes", Clef(mid, staffNum)));
            if (e.Text != null)
                x.Add(new XElement("direction", new XAttribute("placement", "above"),
                    new XElement("direction-type", new XElement("words", new XAttribute("font-style", "italic"), e.Text)),
                    new XElement("voice", voiceNum), new XElement("staff", staffNum)));
            if (e.Dynamic != null)
            {
                var dynEl = new XElement("dynamics");
                if (System.Text.RegularExpressions.Regex.IsMatch(e.Dynamic, "^(p{1,4}|f{1,4}|mp|mf|sf|sfz|fp|fz|rfz|sfp)$"))
                    dynEl.Add(new XElement(e.Dynamic));
                else dynEl.Add(new XElement("other-dynamics", e.Dynamic));
                x.Add(new XElement("direction", new XAttribute("placement", "below"),
                    new XElement("direction-type", dynEl), new XElement("voice", voiceNum), new XElement("staff", staffNum)));
            }
            if (e.Wedge != WedgeType.None)
                x.Add(Direction("below", new XElement("wedge", new XAttribute("type", e.Wedge == WedgeType.Crescendo ? "crescendo" : "diminuendo"), new XAttribute("number", 1)), voiceNum, staffNum));
            // 8va: the notes are shown an octave down from what sounds (MusicXML's «down»), 8vb up
            if (e.Ottava != 0)
                x.Add(Direction(e.Ottava > 0 ? "above" : "below", new XElement("octave-shift", new XAttribute("type", e.Ottava > 0 ? "down" : "up"), new XAttribute("size", 8), new XAttribute("number", 1)), voiceNum, staffNum));

            bool tupStart = tuplets.Any(t => t.First == i), tupStop = tuplets.Any(t => t.Last == i);
            // the slur's numbers: stop before start, for an event that ends one slur and begins the next
            int? slurStop = e.SlurStop ? slurs.Stop(s, v) : null;
            int? slurStart = e.SlurStart ? slurs.Start(s, v) : null;
            if (e.IsRest)
            {
                var n = new XElement("note");
                if (e.Invisible) n.Add(new XAttribute("print-object", "no"));
                n.Add(e.IsMeasureRest ? new XElement("rest", new XAttribute("measure", "yes")) : new XElement("rest"));
                n.Add(new XElement("duration", e.Ticks), new XElement("voice", voiceNum));
                if (!e.IsMeasureRest) AddType(n, e);
                n.Add(new XElement("staff", staffNum));
                var nots = Notations(e, tupStart, tupStop, false, false, slurStart, slurStop);
                if (nots.HasElements) n.Add(nots);
                x.Add(n);
                AddStops(x, e, voiceNum, staffNum);
                continue;
            }
            foreach (var g in e.Graces)
            {
                for (int k = 0; k < g.Notes.Count; k++)
                {
                    var gn = new XElement("note", new XElement("grace", g.Slash ? new XAttribute("slash", "yes") : null));
                    if (k > 0) gn.Add(new XElement("chord"));
                    gn.Add(PitchElement(g.Notes[k].Pitch), new XElement("voice", voiceNum),
                        new XElement("type", TypeNames[(int)g.Type]), new XElement("staff", staffNum));
                    x.Add(gn);
                }
            }
            for (int k = 0; k < e.Notes.Count; k++)
            {
                var note = e.Notes[k];
                var n = new XElement("note");
                if (k > 0) n.Add(new XElement("chord"));
                n.Add(PitchElement(note.Pitch), new XElement("duration", e.Ticks));
                bool tiedIn = TiedIn(sc, m, s, v, i, note.Pitch.Midi);
                if (tiedIn) n.Add(new XElement("tie", new XAttribute("type", "stop")));
                if (note.Tie) n.Add(new XElement("tie", new XAttribute("type", "start")));
                n.Add(new XElement("voice", voiceNum));
                AddType(n, e);
                n.Add(new XElement("staff", staffNum));
                var nots = Notations(e, k == 0 && tupStart, k == 0 && tupStop, tiedIn, note.Tie, slurStart, slurStop, k == 0);
                AddTechnical(nots, e, k);
                if (nots.HasElements) n.Add(nots);
                if (k == 0) AddLyrics(n, sc, m, s, v, i, e);
                x.Add(n);
            }
            // the ends of a hairpin and of an octave line come after their last note
            AddStops(x, e, voiceNum, staffNum);
        }
        // A clef changed at a place where the first voice has no note of its own (it holds a long one, the change was put on
        // a note of another voice): written there all the same, going back to it and forward again, or the save lost it
        if (v == 0 && evs.Count > 0 && sm.MidClef is ClefType late && sm.MidClefTick > 0 && !starts.Contains(sm.MidClefTick))
        {
            int back = starts[^1] + evs[^1].Ticks - sm.MidClefTick;
            if (back > 0)
            {
                x.Add(new XElement("backup", new XElement("duration", back)));
                x.Add(new XElement("attributes", Clef(late, staffNum)));
                x.Add(new XElement("forward", new XElement("duration", back)));
            }
        }
    }

    static void AddStops(XElement x, MusicEvent e, int voice, int staff)
    {
        if (e.WedgeStop) x.Add(Direction("below", new XElement("wedge", new XAttribute("type", "stop"), new XAttribute("number", 1)), voice, staff));
        if (e.OttavaStop) x.Add(Direction("above", new XElement("octave-shift", new XAttribute("type", "stop"), new XAttribute("size", 8), new XAttribute("number", 1)), voice, staff));
    }

    static XElement Direction(string placement, XElement type, int voice, int staff) =>
        new("direction", new XAttribute("placement", placement), new XElement("direction-type", type), new XElement("voice", voice), new XElement("staff", staff));

    /// <summary>Sillabe: "A-" + "ve" diventano begin/end; il trattino finale indica che la parola continua.</summary>
    static void AddLyrics(XElement n, Score sc, int m, int s, int v, int i, MusicEvent e)
    {
        for (int verse = 0; verse < e.Lyrics.Count; verse++)
        {
            string syl = e.Lyrics[verse];
            if (string.IsNullOrWhiteSpace(syl)) continue;
            bool continues = syl.EndsWith('-');
            bool continued = PreviousLyric(sc, m, s, v, i, verse)?.EndsWith('-') == true;
            string syllabic = (continued, continues) switch
            {
                (false, false) => "single", (false, true) => "begin", (true, true) => "middle", _ => "end",
            };
            // «mi‿ap»: two words on one note, written as MusicXML does (text, elision, text), so the tie is never lost
            var lyric = new XElement("lyric", new XAttribute("number", verse + 1), new XElement("syllabic", syllabic));
            var parts = (continues ? syl[..^1] : syl).Split('‿', StringSplitOptions.RemoveEmptyEntries);
            for (int k = 0; k < parts.Length; k++)
            {
                if (k > 0) lyric.Add(new XElement("elision", "‿"));
                lyric.Add(new XElement("text", parts[k]));
            }
            // a word's last syllable held on the next note (melisma): the extender line, as MuseScore writes it
            if (!continues && NextIsHeld(sc, m, s, v, i, verse)) lyric.Add(new XElement("extend", new XAttribute("type", "start")));
            n.Add(lyric);
        }
    }

    /// <summary>
    /// The next note of the voice is sung on the same syllable (no syllable of its own, not a rest), and the stanza does not
    /// simply stop there: a syllable comes later (the same rule as the drawing).
    /// </summary>
    static bool NextIsHeld(Score sc, int m, int s, int v, int i, int verse)
    {
        var after = Enumerable.Range(m, sc.Measures.Count - m)
            .SelectMany(mm => sc.Measures[mm].Staves[s].Voice(v).Skip(mm == m ? i + 1 : 0)).ToList();
        int held = after.TakeWhile(e => !e.IsRest && e.LyricAt(verse).Length == 0).Count();
        return held > 0 && after.Skip(held).Any(e => e.LyricAt(verse).Length > 0);
    }

    static string? PreviousLyric(Score sc, int m, int s, int v, int i, int verse)
    {
        for (int mm = m; mm >= 0; mm--)
        {
            var evs = sc.Measures[mm].Staves[s].Voice(v);
            for (int k = (mm == m ? i : evs.Count) - 1; k >= 0; k--)
            {
                var t = evs[k].LyricAt(verse);
                if (t.Length > 0) return t;
            }
        }
        return null;
    }

    static XElement PitchElement(Pitch pitch)
    {
        var p = new XElement("pitch", new XElement("step", Pitch.Letters[pitch.Step].ToString()));
        if (pitch.Alter != 0) p.Add(new XElement("alter", pitch.Alter));
        p.Add(new XElement("octave", pitch.Octave));
        return p;
    }

    static void AddType(XElement n, MusicEvent e)
    {
        n.Add(new XElement("type", TypeNames[(int)e.Type]));
        for (int d = 0; d < e.Dots; d++) n.Add(new XElement("dot"));
        if (e.Tuplet != null)
            n.Add(new XElement("time-modification",
                new XElement("actual-notes", e.Tuplet.Actual), new XElement("normal-notes", e.Tuplet.Normal)));
    }

    /// <summary>
    /// The fingering of note <paramref name="k"/> (the fingering's numbers go to the chord's notes from the bottom) and, on the
    /// first note, the pedal's toe or heel (over the note for the right foot, under it for the left).
    /// </summary>
    static void AddTechnical(XElement nots, MusicEvent e, int k)
    {
        var tech = new XElement("technical");
        var fingers = (e.Fingering ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // e.Notes runs from the bottom note up, as the fingering is written
        if (fingers.Length == 1 && k == 0) tech.Add(new XElement("fingering", fingers[0]));
        else if (fingers.Length > 1 && k < fingers.Length) tech.Add(new XElement("fingering", fingers[k]));
        if (k == 0 && e.Pedal != PedalMark.None)
        {
            bool right = e.Pedal is PedalMark.RightToe or PedalMark.RightHeel;
            bool toe = e.Pedal is PedalMark.RightToe or PedalMark.LeftToe;
            tech.Add(new XElement(toe ? "toe" : "heel", new XAttribute("placement", right ? "above" : "below")));
        }
        if (tech.HasElements) nots.Add(tech);
    }

    static XElement Notations(MusicEvent e, bool tupStart, bool tupStop, bool tieStop, bool tieStart, int? slurStart, int? slurStop, bool firstOfChord = true)
    {
        var nots = new XElement("notations");
        if (tieStop) nots.Add(new XElement("tied", new XAttribute("type", "stop")));
        if (tieStart) nots.Add(new XElement("tied", new XAttribute("type", "start")));
        if (firstOfChord)
        {
            if (slurStop is int stop) nots.Add(new XElement("slur", new XAttribute("type", "stop"), new XAttribute("number", stop)));
            if (slurStart is int start) nots.Add(new XElement("slur", new XAttribute("type", "start"), new XAttribute("number", start)));
            if (tupStart) nots.Add(new XElement("tuplet", new XAttribute("type", "start")));
            if (tupStop) nots.Add(new XElement("tuplet", new XAttribute("type", "stop")));
            if (e.Trill) nots.Add(new XElement("ornaments", new XElement("trill-mark")));
            if (e.Staccato || e.Accent || e.Breath)
            {
                var art = new XElement("articulations");
                if (e.Accent) art.Add(new XElement("accent"));
                if (e.Staccato) art.Add(new XElement("staccato"));
                if (e.Breath) art.Add(new XElement("breath-mark", "comma"));
                nots.Add(art);
            }
            if (e.Fermata) nots.Add(new XElement("fermata", new XAttribute("type", "upright")));
        }
        return nots;
    }
}
