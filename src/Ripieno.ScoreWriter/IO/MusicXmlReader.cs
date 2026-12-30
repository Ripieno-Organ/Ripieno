using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.IO;

/// <summary>Legge MusicXML partwise (.musicxml/.xml) e compresso (.mxl). Tutte le parti diventano righi consecutivi.</summary>
public static class MusicXmlReader
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] TypeNames = { "whole", "half", "quarter", "eighth", "16th", "32nd" };

    /// <summary>The tempo of a &lt;sound&gt; (quarters a minute), 0 = none.</summary>
    static int TempoOf(XElement? sound) =>
        sound?.Attribute("tempo") is XAttribute t && double.TryParse(t.Value, NumberStyles.Float, Inv, out var v) ? (int)Math.Round(v) : 0;

    /// <summary>
    /// The jumps of a bar (5 Dec 2026) from a &lt;sound&gt; (dacapo, dalsegno, fine, tocoda, segno, coda) or from the signs and
    /// words of a direction (𝄋, 𝄌, «D.C.», «D.S.», «Fine», «Al Coda»). True = the element was one of them.
    /// </summary>
    static bool ReadJumps(XElement el, XElement? sound, MeasureData md)
    {
        bool found = false;
        if (sound != null)
        {
            if ((string?)sound.Attribute("dacapo") == "yes") { md.Jump = JumpType.DaCapo; found = true; }
            if (sound.Attribute("dalsegno") != null) { md.Jump = JumpType.DalSegno; found = true; }
            if (sound.Attribute("fine") != null) { md.Fine = true; found = true; }
            if (sound.Attribute("tocoda") != null) { md.ToCoda = true; found = true; }
            if (sound.Attribute("segno") != null) { md.Segno = true; found = true; }
            if (sound.Attribute("coda") != null) { md.Coda = true; found = true; }
        }
        foreach (var dt in el.Elements("direction-type"))
        {
            if (dt.Element("segno") != null) { md.Segno = true; found = true; }
            if (dt.Element("coda") != null) { if (!md.ToCoda) md.Coda = true; found = true; }
            string w = dt.Element("words")?.Value.Trim() ?? "";
            if (w.StartsWith("D.C.", StringComparison.OrdinalIgnoreCase) || w.StartsWith("Da Capo", StringComparison.OrdinalIgnoreCase)) { md.Jump = JumpType.DaCapo; found = true; }
            else if (w.StartsWith("D.S.", StringComparison.OrdinalIgnoreCase) || w.StartsWith("Dal Segno", StringComparison.OrdinalIgnoreCase)) { md.Jump = JumpType.DalSegno; found = true; }
            else if (w.Equals("Fine", StringComparison.OrdinalIgnoreCase)) { md.Fine = true; found = true; }
            else if (w.StartsWith("Al Coda", StringComparison.OrdinalIgnoreCase) || w.StartsWith("To Coda", StringComparison.OrdinalIgnoreCase)) { md.ToCoda = true; md.Coda = false; found = true; }
        }
        return found;
    }

    sealed class MeasureData
    {
        public Dictionary<int, Dictionary<string, List<(int Pos, MusicEvent Ev)>>> Staves = new();
        public List<string> VoiceOrder = new();
        public int? Key;
        public TimeSig? Time;
        public BarlineType Barline;
        public bool RepeatStart, DoubleBefore, Implicit, NewSystem;
        public int MaxPos;
        public int? Ending;
        public JumpType Jump;
        public bool Segno, Coda, Fine, ToCoda;
        public string? Rehearsal;
        public Dictionary<int, ClefType> Clefs = new();
        public Dictionary<int, (int Pos, ClefType Clef)> MidClefs = new();
    }

    sealed class PartData
    {
        public string Name = "";
        public List<StaffDef> Staves = new();
        public List<MeasureData> Measures = new();
    }

    public static Score Load(string path)
    {
        var doc = path.EndsWith(".mxl", StringComparison.OrdinalIgnoreCase) ? LoadMxl(path) : LoadXml(File.OpenRead(path));
        return Parse(doc);
    }

    static XDocument LoadXml(Stream s)
    {
        using (s)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var r = XmlReader.Create(s, settings);
            return XDocument.Load(r);
        }
    }

    static XDocument LoadMxl(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        string? root = null;
        var container = zip.GetEntry("META-INF/container.xml");
        if (container != null)
        {
            var c = LoadXml(container.Open());
            root = c.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
        }
        var entry = (root != null ? zip.GetEntry(root) : null)
            ?? zip.Entries.FirstOrDefault(e => !e.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase)
                && (e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".musicxml", StringComparison.OrdinalIgnoreCase)))
            ?? throw new InvalidDataException("Nessuna partitura nel file .mxl");
        return LoadXml(entry.Open());
    }

    static int Int(XElement? e, int def = 0) =>
        e != null && double.TryParse(e.Value.Trim(), NumberStyles.Float, Inv, out var d) ? (int)Math.Round(d) : def;

    public static Score Parse(XDocument doc)
    {
        var root = doc.Root ?? throw new InvalidDataException("File vuoto");
        if (root.Name.LocalName != "score-partwise")
            throw new InvalidDataException("Supportato solo MusicXML 'score-partwise' (quello esportato da MuseScore).");

        var sc = new Score { Staves = new(), Measures = new() };
        sc.Title = root.Element("work")?.Element("work-title")?.Value
            ?? Credit(root, "title") ?? root.Element("movement-title")?.Value ?? "Senza titolo";
        sc.Subtitle = Credit(root, "subtitle") ?? (root.Element("work") != null ? root.Element("movement-title")?.Value ?? "" : "");
        if (sc.Subtitle == sc.Title) sc.Subtitle = "";
        sc.Composer = root.Element("identification")?.Elements("creator").FirstOrDefault(c => (string?)c.Attribute("type") == "composer")?.Value
            ?? Credit(root, "composer") ?? "";
        sc.Rights = root.Element("identification")?.Element("rights")?.Value ?? Credit(root, "rights") ?? "";
        if (root.Element("defaults")?.Element("scaling") is XElement scaling
            && double.TryParse(scaling.Element("millimeters")?.Value, NumberStyles.Float, Inv, out var mm)
            && double.TryParse(scaling.Element("tenths")?.Value, NumberStyles.Float, Inv, out var tenths) && tenths > 0)
            sc.StaffScale = Math.Round(Math.Clamp(mm * 40 / tenths / MusicXmlWriter.StaffMm, 0.5, 1.5), 2);
        sc.Notes = root.Element("identification")?.Element("miscellaneous")?.Elements("miscellaneous-field")
            .FirstOrDefault(f => (string?)f.Attribute("name") == "notes")?.Value ?? "";

        var names = root.Element("part-list")?.Elements("score-part")
            .ToDictionary(p => (string?)p.Attribute("id") ?? "", p => p.Element("part-name")?.Value ?? "") ?? new();
        var program = root.Element("part-list")?.Descendants("midi-program").FirstOrDefault();
        if (program != null) sc.MidiProgram = Math.Clamp(Int(program, 20) - 1, 0, 127);

        var parts = new List<PartData>();
        int tempo = 0;
        foreach (var p in root.Elements("part"))
        {
            var pd = new PartData { Name = names.GetValueOrDefault((string?)p.Attribute("id") ?? "", "") };
            ParsePart(p, pd, ref tempo);
            if (pd.Staves.Count == 0) pd.Staves.Add(new StaffDef { Clef = ClefType.Treble });
            parts.Add(pd);
        }
        // A file with no tempo is played by Ripieno at 100 (MusicXmlSong): written back at the editor's own 80, the canto slowed down
        sc.Tempo = tempo > 0 ? tempo : 100;
        // A score saved by Ripieno: its bars are exactly as long as written (a bar shortened in the middle of the piece too)
        Assemble(sc, parts, own: root.Descendants("software").Any(s => s.Value.Trim() == "Ripieno"));
        return sc;
    }

    static string? Credit(XElement root, string type) =>
        root.Elements("credit").FirstOrDefault(c => c.Element("credit-type")?.Value == type)?.Element("credit-words")?.Value;

    static void ParsePart(XElement part, PartData pd, ref int tempo)
    {
        int divisions = 1;
        int? openEnding = null;
        var pendGrace = new Dictionary<(int, string), List<MusicEvent>>();
        // the last note read on each staff: the end of a hairpin or of an octave line written after it belongs to it
        var lastOnStaff = new Dictionary<int, MusicEvent>();
        foreach (var me in part.Elements("measure"))
        {
            var md = new MeasureData { Implicit = (string?)me.Attribute("implicit") == "yes" };
            pd.Measures.Add(md);
            md.Ending = openEnding;
            int pos = 0;
            MusicEvent? last = null;
            var pendText = new Dictionary<int, string>();
            var pendDyn = new Dictionary<int, string>();
            var pendWedge = new Dictionary<int, WedgeType>();
            var pendOttava = new Dictionary<int, int>();
            foreach (var el in me.Elements())
            {
                switch (el.Name.LocalName)
                {
                    case "attributes":
                        if (el.Element("divisions") is XElement dv) divisions = Math.Max(1, Int(dv, 1));
                        if (el.Element("key")?.Element("fifths") is XElement f) md.Key = Int(f);
                        if (el.Element("time") is XElement t)
                        {
                            var sym = (string?)t.Attribute("symbol");
                            md.Time = new TimeSig
                            {
                                Beats = Math.Max(1, Int(t.Element("beats"), 4)),
                                BeatType = Math.Max(1, Int(t.Element("beat-type"), 4)),
                                Symbol = sym == "common" ? TimeSymbol.Common : sym == "cut" ? TimeSymbol.Cut : TimeSymbol.Normal,
                            };
                        }
                        int staves = Int(el.Element("staves"), 0);
                        while (pd.Staves.Count < staves) pd.Staves.Add(new StaffDef { Clef = pd.Staves.Count == 0 ? ClefType.Treble : ClefType.Bass });
                        foreach (var c in el.Elements("clef"))
                        {
                            int num = c.Attribute("number") is XAttribute na && int.TryParse(na.Value, out var nn) ? nn : 1;
                            while (pd.Staves.Count < num) pd.Staves.Add(new StaffDef());
                            if (pd.Measures.Count == 1 && pos == 0) pd.Staves[num - 1].Clef = ParseClef(c);
                            else if (pos == 0) md.Clefs[num] = ParseClef(c);
                            else md.MidClefs[num] = (pos, ParseClef(c));
                        }
                        break;
                    case "backup":
                        pos = Math.Max(0, pos - Int(el.Element("duration")) * Dur.Divisions / divisions);
                        break;
                    case "forward":
                        pos += Int(el.Element("duration")) * Dur.Divisions / divisions;
                        md.MaxPos = Math.Max(md.MaxPos, pos);
                        break;
                    case "sound":
                        ReadJumps(el, el, md);
                        // a tempo on a bare <sound> (MuseScore and others write it outside a direction too)
                        if (tempo == 0) tempo = TempoOf(el);
                        break;
                    case "direction":
                        int ds = Int(el.Element("staff"), 1);
                        // D.C., D.S., segno, coda, Fine, Al Coda: marks of the bar, not words over a note
                        if (ReadJumps(el, el.Element("sound"), md)) break;
                        foreach (var dt in el.Elements("direction-type"))
                        {
                            if (dt.Element("words") is XElement w && !string.IsNullOrWhiteSpace(w.Value))
                                pendText[ds] = pendText.TryGetValue(ds, out var old) ? old + " " + w.Value.Trim() : w.Value.Trim();
                            if (dt.Element("dynamics") is XElement dy && dy.Elements().FirstOrDefault() is XElement d1)
                                pendDyn[ds] = d1.Name.LocalName == "other-dynamics" ? d1.Value : d1.Name.LocalName;
                            if (dt.Element("metronome")?.Element("per-minute") is XElement pm && tempo == 0) tempo = Int(pm);
                            if (dt.Element("rehearsal") is XElement reh && !string.IsNullOrWhiteSpace(reh.Value)) md.Rehearsal ??= reh.Value.Trim();
                            if (dt.Element("wedge") is XElement wedge)
                                switch ((string?)wedge.Attribute("type"))
                                {
                                    case "crescendo": pendWedge[ds] = WedgeType.Crescendo; break;
                                    case "diminuendo": pendWedge[ds] = WedgeType.Diminuendo; break;
                                    case "stop": if (lastOnStaff.TryGetValue(ds, out var lw)) lw.WedgeStop = true; break;
                                }
                            if (dt.Element("octave-shift") is XElement shift)
                                switch ((string?)shift.Attribute("type"))
                                {
                                    case "down": pendOttava[ds] = 1; break;
                                    case "up": pendOttava[ds] = -1; break;
                                    case "stop": if (lastOnStaff.TryGetValue(ds, out var lo)) lo.OttavaStop = true; break;
                                }
                        }
                        if (tempo == 0) tempo = TempoOf(el.Element("sound"));
                        break;
                    case "barline":
                        var loc = (string?)el.Attribute("location") ?? "right";
                        var style = el.Element("bar-style")?.Value;
                        var rep = (string?)el.Element("repeat")?.Attribute("direction");
                        if (el.Element("ending") is XElement endEl)
                        {
                            var et = (string?)endEl.Attribute("type");
                            var numText = ((string?)endEl.Attribute("number") ?? "1").Split(',', ' ')[0];
                            int en = int.TryParse(numText, out var parsed) ? parsed : 1;
                            if (et == "start") { md.Ending = en; openEnding = en; }
                            else { md.Ending ??= en; openEnding = null; }
                        }
                        if (loc == "left") { if (rep == "forward") md.RepeatStart = true; else if (style == "light-light") md.DoubleBefore = true; }
                        else if (rep == "backward") md.Barline = BarlineType.RepeatEnd;
                        else if (style == "light-heavy" || style == "heavy") md.Barline = BarlineType.Final;
                        else if (style == "light-light") md.Barline = BarlineType.Double;
                        break;
                    case "print":
                        if ((string?)el.Attribute("new-system") == "yes" || (string?)el.Attribute("new-page") == "yes") md.NewSystem = true;
                        break;
                    case "note":
                        ParseNote(el, md, divisions, ref pos, ref last, pendText, pendDyn, pendGrace);
                        if (last != null && el.Element("grace") == null && el.Element("cue") == null)
                        {
                            int ns = Int(el.Element("staff"), 1);
                            lastOnStaff[ns] = last;
                            if (pendWedge.Remove(ns, out var wk)) last.Wedge = wk;
                            if (pendOttava.Remove(ns, out var ok)) last.Ottava = ok;
                        }
                        break;
                }
            }
        }
    }

    /// <summary>The choir staff a part's name says (Italian or English, «S.», «Alto», «Tenori»…), null = none.</summary>
    internal static string? ChoirName(string partName)
    {
        string n = partName.Trim().TrimEnd('.').ToLowerInvariant();
        if (Score.SungNames.FirstOrDefault(x => string.Equals(x, partName.Trim(), StringComparison.OrdinalIgnoreCase)) is string exact) return exact;
        return n switch
        {
            "s" or "soprani" or "sopranos" => Score.Soprano,
            "a" or "c" or "alto" or "alti" or "contralti" or "altos" => Score.Alto,
            "t" or "tenor" or "tenori" or "tenors" => Score.Tenor,
            "b" or "bass" or "bassi" or "basses" => Score.Bass,
            "voice" or "voce" or "melodia" or "melody" => Score.Voice,
            "s a" or "sa" or "s. a" or "soprano alto" or "soprano e alto" => Score.SopranoAlto,
            "t b" or "tb" or "t. b" or "tenor bass" or "tenore e basso" => Score.TenorBass,
            _ => null,
        };
    }

    static ClefType ParseClef(XElement c)
    {
        var sign = c.Element("sign")?.Value;
        int line = Int(c.Element("line"), 0);
        return sign switch
        {
            "F" => ClefType.Bass,
            "C" => line == 4 ? ClefType.Tenor : ClefType.Alto,
            _ when Int(c.Element("clef-octave-change"), 0) == -1 => ClefType.Treble8vb,
            _ => ClefType.Treble,
        };
    }

    static void ParseNote(XElement el, MeasureData md, int divisions, ref int pos, ref MusicEvent? last,
        Dictionary<int, string> pendText, Dictionary<int, string> pendDyn, Dictionary<(int, string), List<MusicEvent>> pendGrace)
    {
        if (el.Element("cue") != null) return;
        var graceEl = el.Element("grace");
        bool chord = el.Element("chord") != null;
        var restEl = el.Element("rest");
        int staff = Int(el.Element("staff"), 1);
        string voice = el.Element("voice")?.Value.Trim() ?? "1";
        int ticks = Int(el.Element("duration")) * Dur.Divisions / divisions;

        Note? note = null;
        if (el.Element("pitch") is XElement pe)
        {
            int step = Pitch.Letters.IndexOf((pe.Element("step")?.Value ?? "C").Trim().ToUpperInvariant()[0]);
            note = new Note { Pitch = new Pitch(Math.Max(0, step), Int(pe.Element("alter")), Int(pe.Element("octave"), 4)) };
            note.Tie = el.Elements("tie").Any(t => (string?)t.Attribute("type") == "start")
                || el.Element("notations")?.Elements("tied").Any(t => (string?)t.Attribute("type") == "start") == true;
        }
        else if (el.Element("unpitched") is XElement up)
        {
            int step = Pitch.Letters.IndexOf((up.Element("display-step")?.Value ?? "B").Trim().ToUpperInvariant()[0]);
            note = new Note { Pitch = new Pitch(Math.Max(0, step), 0, Int(up.Element("display-octave"), 4)) };
        }

        if (graceEl != null)
        {
            // abbellimento: si accumula e si aggancia alla prossima nota della stessa voce
            if (note == null) return;
            note.Tie = false;
            var gkey = (staff, voice);
            if (!pendGrace.TryGetValue(gkey, out var glist)) pendGrace[gkey] = glist = new();
            if (chord && glist.Count > 0) { glist[^1].Notes.Add(note); return; }
            int gti = Array.IndexOf(TypeNames, el.Element("type")?.Value.Trim() ?? "16th");
            glist.Add(new MusicEvent
            {
                Type = gti >= 0 ? (DurationType)gti : DurationType.Sixteenth,
                Notes = { note },
                Slash = (string?)graceEl.Attribute("slash") == "yes",
            });
            return;
        }

        if (chord && last != null && note != null)
        {
            if (!last.Notes.Any(n => n.Pitch == note.Pitch)) last.Notes.Add(note);
            last.Notes.Sort((a, b) => a.Pitch.Diatonic.CompareTo(b.Pitch.Diatonic));
            if (el.Element("notations") is XElement chordNots) ReadTechnical(chordNots, last);
            return;
        }

        var ev = new MusicEvent();
        var typeName = el.Element("type")?.Value.Trim();
        int ti = typeName == null ? -1 : Array.IndexOf(TypeNames, typeName);
        if (ti >= 0)
        {
            ev.Type = (DurationType)ti;
            ev.Dots = el.Elements("dot").Count();
            if (el.Element("time-modification") is XElement tm)
                ev.Tuplet = new Tuplet { Actual = Int(tm.Element("actual-notes"), 3), Normal = Int(tm.Element("normal-notes"), 2) };
        }
        else if (typeName == "breve" || typeName == "long")
        {
            ev.FixedTicks = ticks;
        }
        else if (restEl != null)
        {
            ev.FixedTicks = -1; // pausa di battuta intera: la lunghezza vera si decide al montaggio
        }
        else
        {
            var pieces = Dur.Decompose(Math.Max(60, ticks));
            var d = pieces.FirstOrDefault((DurationType.Quarter, 0));
            // A length no single value has (8 quarters, 5 eighths): kept whole here, written as tied notes by BuildVoice
            if (note != null && pieces.Count > 1 && pieces.Sum(p => Dur.Ticks(p.Type, p.Dots)) == ticks) ev.FixedTicks = ticks;
            else { ev.Type = d.Item1; ev.Dots = d.Item2; }
        }
        if (restEl != null && (string?)restEl.Attribute("measure") == "yes") ev.FixedTicks = -1;
        if (note != null) ev.Notes.Add(note);
        if (note != null && pendGrace.Remove((staff, voice), out var graces)) ev.Graces = graces;

        if (el.Element("notations") is XElement nots)
        {
            foreach (var s in nots.Elements("slur"))
            {
                var t = (string?)s.Attribute("type");
                if (t == "start") ev.SlurStart = true;
                if (t == "stop") ev.SlurStop = true;
            }
            if (nots.Element("fermata") != null) ev.Fermata = true;
            if (nots.Element("ornaments")?.Element("trill-mark") != null) ev.Trill = true;
            if (nots.Element("articulations") is XElement art)
            {
                ev.Staccato = art.Element("staccato") != null || art.Element("staccatissimo") != null;
                ev.Accent = art.Element("accent") != null || art.Element("strong-accent") != null;
                ev.Breath = art.Element("breath-mark") != null || art.Element("caesura") != null;
            }
            ReadTechnical(nots, ev);
        }
        if (restEl != null && (string?)el.Attribute("print-object") == "no") ev.Invisible = true;
        foreach (var ly in el.Elements("lyric"))
        {
            int verse = int.TryParse((string?)ly.Attribute("number"), out var vn) ? vn - 1 : 0;
            // Two words sung on one note (<text/><elision/><text/>) keep their tie «‿» (3 Dec 2026, user: the ties put in the
            // canto's words were lost every time the canto went through the editor: «mi‿ap» came back «miap»)
            var text = string.Join("‿", ly.Elements("text").Select(t => t.Value.Trim()).Where(t => t.Length > 0));
            if (verse < 0 || verse > 9 || text.Length == 0) continue;
            var syllabic = ly.Elements("syllabic").LastOrDefault()?.Value;
            ev.SetLyric(verse, syllabic is "begin" or "middle" ? text + "-" : text);
        }
        if (pendText.Remove(staff, out var txt)) ev.Text = txt;
        if (pendDyn.Remove(staff, out var dyn)) ev.Dynamic = dyn;

        if (!md.Staves.TryGetValue(staff, out var voices)) md.Staves[staff] = voices = new();
        if (!voices.TryGetValue(voice, out var list)) voices[voice] = list = new();
        list.Add((pos, ev));
        last = ev;
        int adv = ev.FixedTicks == -1 ? ticks : (ev.FixedTicks ?? ev.Ticks);
        if (adv <= 0) adv = ticks;
        pos += ticks > 0 ? ticks : adv;
        md.MaxPos = Math.Max(md.MaxPos, pos);
    }

    /// <summary>The fingering and the organ pedal's toe/heel of a note (the first note of an event; a chord's notes add theirs).</summary>
    static void ReadTechnical(XElement nots, MusicEvent ev)
    {
        if (nots.Element("technical") is not XElement tech) return;
        foreach (var f in tech.Elements("fingering"))
            if (!string.IsNullOrWhiteSpace(f.Value)) ev.Fingering = ev.Fingering == null ? f.Value.Trim() : ev.Fingering + " " + f.Value.Trim();
        bool above = (string?)(tech.Element("toe") ?? tech.Element("heel"))?.Attribute("placement") != "below";
        if (tech.Element("toe") != null) ev.Pedal = above ? PedalMark.RightToe : PedalMark.LeftToe;
        else if (tech.Element("heel") != null) ev.Pedal = above ? PedalMark.RightHeel : PedalMark.LeftHeel;
    }

    static void Assemble(Score sc, List<PartData> parts, bool own)
    {
        foreach (var pd in parts)
        {
            int k = pd.Staves.Count;
            for (int i = 0; i < k; i++)
            {
                var def = pd.Staves[i];
                def.BraceWithNext = k == 2 ? i == 0 : k == 3 ? i == 0 : k > 3 && i < k - 1;
                def.BarlineToNext = def.BraceWithNext;
                def.PartName = pd.Name;
                sc.Staves.Add(def);
            }
        }
        sc.PartName = parts.FirstOrDefault()?.Name ?? "";
        static bool OrganName(string name) => name.Contains("organ", StringComparison.OrdinalIgnoreCase) || name.Contains("orgel", StringComparison.OrdinalIgnoreCase);
        bool organ = OrganName(sc.PartName);
        // The sung line is a staff with words standing alone (3 Dec 2026, user: «Soprano» + «Organo» on two staves was read as
        // right hand, left hand and pedal): a part of one staff with words, or the first staff of a part that is not the organ's
        // when only that staff has words (what 0.8.77 and before wrote back: «Soprano» with the organ's staves inside). It is
        // the «Canto» staff, the staves left are the organ's.
        static bool HasWords(PartData pd, int localStaff) => pd.Measures.Any(m => m.Staves.TryGetValue(localStaff, out var voices)
            && voices.Values.Any(list => list.Any(x => x.Item2.Lyrics.Count > 0)));
        int sung = -1;
        var sungStaves = new HashSet<int>();
        int at0 = 0;
        foreach (var pd in parts)
        {
            if (pd.Staves.Count == 1 && (HasWords(pd, 1) || ChoirName(pd.Name) != null)) { sungStaves.Add(at0); if (sung < 0) sung = at0; }
            else if (pd.Staves.Count > 1 && !OrganName(pd.Name) && HasWords(pd, 1)
                && !Enumerable.Range(2, pd.Staves.Count - 1).Any(ls => HasWords(pd, ls)))
            {
                sungStaves.Add(at0); if (sung < 0) sung = at0;
                pd.Staves[0].BraceWithNext = pd.Staves[0].BarlineToNext = false;
            }
            at0 += pd.Staves.Count;
        }
        if (sung >= 0)
        {
            // each sung staff by its choir name (Soprano … Basso, 4 Dec 2026), the others the sung line
            foreach (int ss in sungStaves) sc.Staves[ss].Name = ChoirName(sc.Staves[ss].PartName) ?? Score.Voice;
            var hands = sc.Staves.Where((s, i) => !sungStaves.Contains(i)).ToList();
            if (hands.Count is 2 or 3)
            {
                hands[0].Name = Score.RightHand; hands[1].Name = Score.LeftHand;
                hands[0].BraceWithNext = hands[0].BarlineToNext = true;
                hands[1].BraceWithNext = hands[1].BarlineToNext = false;
                if (hands.Count == 3) hands[2].Name = Score.Pedal;
                // The organ's staves keep the organ's name when written back (they came inside the sung part)
                foreach (var h in hands) if (h.PartName == sc.Staves[sung].PartName) h.PartName = "Organo";
            }
            if (parts.Any(p => OrganName(p.Name)) || hands.Count is 2 or 3) sc.MidiProgram = 19;
        }
        else if (sc.Staves.Count == 3 && (organ || parts.Count == 2))
        {
            sc.Staves[0].Name = Score.RightHand; sc.Staves[1].Name = Score.LeftHand; sc.Staves[2].Name = Score.Pedal;
            sc.Staves[0].BraceWithNext = sc.Staves[0].BarlineToNext = true;
            sc.Staves[1].BraceWithNext = sc.Staves[1].BarlineToNext = false;
            if (organ) sc.MidiProgram = 19;
        }

        int count = parts.Max(p => p.Measures.Count);
        var first = parts[0];
        var curClef = sc.Staves.Select(s => s.Clef).ToArray();
        var pendingClef = new ClefType?[sc.Staves.Count];
        int curKey = 0;
        var curTime = new TimeSig();
        for (int mi = 0; mi < count; mi++)
        {
            var m = new Measure();
            var md0 = mi < first.Measures.Count ? first.Measures[mi] : null;
            if (mi == 0) { curKey = md0?.Key ?? 0; curTime = md0?.Time ?? new TimeSig(); m.KeyFifths = curKey; m.Time = curTime.Clone(); }
            else
            {
                if (md0?.Key is int k && k != curKey) { curKey = k; m.KeyFifths = k; }
                if (md0?.Time is TimeSig t && (t.Beats != curTime.Beats || t.BeatType != curTime.BeatType || t.Symbol != curTime.Symbol)) { curTime = t; m.Time = t.Clone(); }
            }
            if (md0 != null)
            {
                m.Barline = md0.Barline; m.RepeatStart = md0.RepeatStart; m.DoubleBefore = md0.DoubleBefore && !md0.RepeatStart; m.Ending = md0.Ending;
                m.Jump = md0.Jump; m.Segno = md0.Segno; m.Coda = md0.Coda; m.Fine = md0.Fine; m.ToCoda = md0.ToCoda; m.Rehearsal = md0.Rehearsal;
                if (md0.NewSystem && mi > 0) sc.Measures[mi - 1].SystemBreak = true;
            }
            int nominal = curTime.MeasureTicks;
            int content = parts.Where(p => mi < p.Measures.Count).Select(p => p.Measures[mi].MaxPos).DefaultIfEmpty(0).Max();
            // A short last bar (a hymn ending on 2 quarters of a 4/4) stays short, as MuseScore writes it with no new metre
            if (content > 0 && content < nominal && (own || mi == 0 || mi == count - 1 || md0?.Implicit == true)) m.LengthOverride = content;
            // A bar really longer than its metre (a chant's phrase, with no metre at all; a free psalm bar) keeps all its notes
            // (30 Dec 2026: cut to 4/4, and «Fatto» wrote the canto back without them)
            else if (content >= nominal + Dur.Base(DurationType.ThirtySecond)) m.LengthOverride = content;
            int len = m.LengthOverride ?? nominal;
            sc.Measures.Add(m);

            int gs = 0;
            foreach (var pd in parts)
            {
                var md = mi < pd.Measures.Count ? pd.Measures[mi] : null;
                for (int ls = 1; ls <= pd.Staves.Count; ls++, gs++)
                {
                    var sm = new StaffMeasure();
                    ClefType? startClef = pendingClef[gs];
                    pendingClef[gs] = null;
                    if (md != null && md.Clefs.TryGetValue(ls, out var clef)) startClef = clef;
                    if (startClef is ClefType sc0 && sc0 != curClef[gs]) { sm.Clef = sc0; curClef[gs] = sc0; }
                    if (md != null && md.MidClefs.TryGetValue(ls, out var mc) && mc.Clef != curClef[gs])
                    {
                        // una chiave scritta in fondo alla battuta vale dalla battuta seguente
                        if (mc.Pos >= len) pendingClef[gs] = mc.Clef;
                        else { sm.MidClef = mc.Clef; sm.MidClefTick = mc.Pos; curClef[gs] = mc.Clef; }
                    }
                    if (md != null && md.Staves.TryGetValue(ls, out var voices))
                    {
                        // MusicXML numbers the voices 1-4 on the first staff of a part, 5-8 on the second (MuseScore and
                        // our writer): the number says the voice, so a voice 3 with no voice 2 stays voice 3. Names that
                        // are not numbers fill the voices left free, in order; a fifth voice is lost.
                        var free = new Queue<int>();
                        var placed = new HashSet<int>();
                        var byNumber = voices.Select(v => (v.Value, Index: int.TryParse(v.Key, out var n) && n > 0 ? (n - 1) % StaffMeasure.VoiceCount : -1)).ToList();
                        foreach (var (items, index) in byNumber.Where(x => x.Index >= 0).OrderBy(x => x.Index))
                            if (placed.Add(index)) sm.Voice(index).AddRange(BuildVoice(items, len));
                        for (int v = 0; v < StaffMeasure.VoiceCount; v++) if (!placed.Contains(v)) free.Enqueue(v);
                        foreach (var (items, _) in byNumber.Where(x => x.Index < 0))
                            if (free.TryDequeue(out int v)) sm.Voice(v).AddRange(BuildVoice(items, len));
                    }
                    if (sm.V1.Count == 0) sm.V1 = new List<MusicEvent> { MusicEvent.MeasureRest(len) };
                    else if (sm.V1.Count == 1 && sm.V1[0].IsRest && !sm.V1[0].IsMeasureRest)
                    {
                        // un'unica pausa che riempie la battuta diventa pausa di battuta, tenendo testi e dinamiche
                        sm.V1[0].FixedTicks = len;
                        sm.V1[0].Type = DurationType.Whole;
                        sm.V1[0].Dots = 0;
                    }
                    foreach (var other in new[] { sm.V2, sm.V3, sm.V4 })
                        if (other.Count > 0 && VoiceOps.AllRests(other)) other.Clear();
                    m.Staves.Add(sm);
                }
            }
        }
        if (sc.Measures.Count == 0)
        {
            if (sc.Staves.Count == 0) sc.Staves.Add(new StaffDef());
            sc.Measures.Add(sc.NewMeasure(1920));
            sc.Measures[0].KeyFifths = 0; sc.Measures[0].Time = new TimeSig();
        }
    }

    static List<MusicEvent> Tied(MusicEvent ev, int ticks)
    {
        var pieces = VoiceOps.SplitHead(ev, ticks);
        for (int i = 1; i < pieces.Count; i++) { pieces[i].Lyrics.Clear(); pieces[i].Graces.Clear(); }
        if (pieces.Count == 0) return pieces;
        pieces[0].SlurStop = ev.SlurStop;
        for (int n = 0; n < ev.Notes.Count; n++) pieces[^1].Notes[n].Tie = ev.Notes[n].Tie;
        return pieces;
    }

    static List<MusicEvent> BuildVoice(List<(int Pos, MusicEvent Ev)> items, int len)
    {
        var v = new List<MusicEvent>();
        int cur = 0;
        foreach (var (pos, ev) in items.OrderBy(i => i.Pos))
        {
            if (pos < cur || pos >= len) continue;
            if (pos > cur) v.AddRange(VoiceOps.RestsFor(pos - cur));
            if (ev.FixedTicks == -1)
            {
                if (pos == 0) ev.FixedTicks = len;
                else { ev.FixedTicks = null; var d = Dur.Decompose(len - pos)[0]; ev.Type = d.Type; ev.Dots = d.Dots; }
            }
            // A breve, or a note of a length no value has: tied notes of plain values (FixedTicks is a bar's rest and nothing else:
            // left on a note, it was saved as a quarter)
            if (!ev.IsRest && ev.FixedTicks is int whole) v.AddRange(Tied(ev, whole));
            else v.Add(ev);
            cur = pos + ev.Ticks;
        }
        VoiceOps.Fit(v, len, true);
        return v;
    }
}
