using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>What a recognised score holds and what in it needs the organist's eye.</summary>
public sealed record OmrScoreReport
{
    public int Measures { get; init; }
    public int Notes { get; init; }
    public int Stanzas { get; init; }
    public IReadOnlyList<string> Parts { get; init; } = [];
    /// <summary>Measures whose beats do not add up, in words («Battuta 8, Soprano e Contralto: 4 tempi invece di 3»).</summary>
    public IReadOnlyList<string> Doubts { get; init; } = [];
    /// <summary>What was put right on its own (a lost dot, a parked note), in words.</summary>
    public IReadOnlyList<string> Repairs { get; init; } = [];
    /// <summary>The bar numbers (1-based) in <see cref="Doubts"/>, for the editor to mark.</summary>
    public IReadOnlyList<int> DoubtfulBars { get; init; } = [];

    /// <summary>
    /// The reader could not read the page: no note found, or more than half the bars do not add up. 3 Dec 2026, user: a scan is
    /// refused because it cannot be read, not because of its size (the size check refused a readable last page with a short staff).
    /// </summary>
    public bool Unreadable => Measures == 0 || Notes == 0 || DoubtfulBars.Distinct().Count() * 2 > Measures;

    public string Summary() =>
        L.F("{0} battute, {1} note, {2} {3} ({4}), ", Measures, Notes, Parts.Count, Parts.Count == 1 ? L.T("parte") : L.T("parti"), string.Join(", ", Parts)) +
        (Stanzas == 0 ? L.T("senza parole") : Stanzas == 1 ? L.T("una strofa") : L.F("{0} strofe", Stanzas)) + ".";
}

/// <summary>
/// Tidies the MusicXML Audiveris wrote and checks it: page credits read as words are dropped, parts get Italian
/// names from their clefs, and every measure is summed voice by voice against the time signature, because a wrong
/// or missing note is what optical recognition gets wrong most, and a measure that does not add up shows it.
/// </summary>
public static class OmrScoreCheck
{
    /// <summary>Reads <paramref name="source"/> (.mxl or .musicxml), cleans it and writes it to <paramref name="target"/> (.mxl).</summary>
    public static OmrScoreReport CleanAndCheck(string source, string target)
    {
        var doc = Load(source);
        var root = doc.Root ?? throw new InvalidDataException(L.T("MusicXML vuoto"));
        DropCredits(root);
        var clefs = OmrMeasureRepair.Clefs(root);   // before the parts are named: the name comes from the clef
        NameParts(root);
        var names = root.Element("part-list")?.Elements("score-part").Select(s => L.T(s.Element("part-name")?.Value ?? "?")).ToList() ?? [];
        var repairs = clefs.Select(c => (c.From == c.To ? L.F("Battuta {0}", c.From) : L.F("Battute {0}-{1}", c.From, c.To))
            + L.F(", {0}: la chiave all'inizio del rigo era letta male, le note sono rilette in chiave di {1} come negli altri righi.", c.Part < names.Count ? names[c.Part] : L.F("parte {0}", c.Part + 1), L.T(c.Clef))).ToList();
        repairs.AddRange(OmrMeasureRepair.Repair(root, names));
        var report = Check(root);
        report = report with { Repairs = repairs };
        Save(doc, target);
        return report;
    }

    /// <summary>
    /// Checks again a score already cleaned (bytes of .mxl or MusicXML), after the organist changed its notes: the bars that
    /// add up now lose their «?» (15 Nov 2026, the user: «fa in modo che possa sistemare il ? e che poi sparisca»).
    /// </summary>
    public static OmrScoreReport Recheck(byte[] music)
    {
        var root = Load(music).Root ?? throw new InvalidDataException(L.T("MusicXML vuoto"));
        return Check(root);
    }

    // ------------------------------------------------------------------ cleaning

    /// <summary>
    /// Words on a part with far fewer syllables than the main one are the publisher's line under the music. So are words
    /// under a few notes only of a part that is not the one with the most («Nunc dimittis», 10 Nov 2026: the
    /// stanzas printed below the music, «Cristo… Manda… Vieni… Editrice», read as four stanzas under six notes of the bass).
    /// </summary>
    private static void DropCredits(XElement root)
    {
        var parts = root.Elements("part").ToList();
        var counts = parts.ToDictionary(p => p, p => p.Descendants("lyric").Count());
        int most = counts.Count == 0 ? 0 : counts.Values.Max();
        foreach (var part in parts)
        {
            int notes = part.Descendants("note").Count(n => n.Element("rest") == null), worded = part.Descendants("note").Count(n => n.Element("lyric") != null);
            bool few = counts[part] * 4 < most || counts[part] < most && worded * 4 < notes;
            foreach (var lyric in part.Descendants("lyric").ToList())
            {
                string text = string.Concat(lyric.Elements("text").Select(t => t.Value));
                if (few || text.Contains('©') || text.Contains("Editrice", StringComparison.OrdinalIgnoreCase) || text.Contains("Copyright", StringComparison.OrdinalIgnoreCase))
                    lyric.Remove();
            }
        }
    }

    /// <summary>
    /// «Voice», «P1» or a single letter say nothing: the clef and the number of voices do. A page either names its staves
    /// or does not: when one part has no name worth keeping, a name read on another is a word of the page taken for one
    /// («QUI» on the treble staff of «Nunc dimittis», 10 Nov 2026), and every part is named by its clef.
    /// </summary>
    private static void NameParts(XElement root)
    {
        var list = root.Element("part-list");
        if (list == null) return;
        static bool SaysNothing(string name) => name.Length <= 2 || name.StartsWith("Voice", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Part", StringComparison.OrdinalIgnoreCase) || name.StartsWith("MusicXML", StringComparison.OrdinalIgnoreCase);
        var scoreParts = list.Elements("score-part").ToList();
        bool unnamed = scoreParts.Count > 1 && scoreParts.Any(s => SaysNothing(s.Element("part-name")?.Value.Trim() ?? ""));
        int trebles = 0;   // staves of one voice in the plain treble clef met so far: the first is the soprano, the second the alto
        foreach (var part in root.Elements("part"))
        {
            string id = part.Attribute("id")?.Value ?? "";
            var score = list.Elements("score-part").FirstOrDefault(s => s.Attribute("id")?.Value == id);
            if (score == null) continue;
            var name = score.Element("part-name");
            string current = name?.Value.Trim() ?? "";
            if (!unnamed && !SaysNothing(current)) continue;
            var clef = part.Descendants("clef").FirstOrDefault();
            string sign = clef?.Element("sign")?.Value ?? "G";
            // (the treble clef with an 8 under it is the tenor's: 6 Dec 2026, a choir on four staves was three «Soprano»)
            bool lower = clef?.Element("clef-octave-change")?.Value.Trim() == "-1";
            int voices = part.Descendants("voice").Select(v => v.Value).Distinct().Count();
            string better = IsKeyboard(part) ? "Organo" : (sign, voices > 1) switch
            {
                ("F", true) => "Tenore e Basso",
                ("F", false) => "Basso",
                (_, false) when lower => "Tenore",
                (_, true) => "Soprano e Contralto",
                _ => trebles++ == 1 ? "Contralto" : "Soprano",
            };
            if (name == null) score.AddFirst(new XElement("part-name", better));
            else name.Value = better;
        }
    }

    // ------------------------------------------------------------------ checking

    private static OmrScoreReport Check(XElement root)
    {
        var doubts = new List<string>();
        var bars = new SortedSet<int>();
        var names = root.Element("part-list")?.Elements("score-part").Select(s => L.T(s.Element("part-name")?.Value ?? "?")).ToList() ?? [];
        int notes = 0, measures = 0;
        var stanzas = new HashSet<string>();
        int partIndex = 0;
        foreach (var part in root.Elements("part"))
        {
            string partName = partIndex < names.Count ? names[partIndex] : L.F("parte {0}", partIndex + 1);
            partIndex++;
            int divisions = 1, beats = 0, beatType = 4;
            bool freeBars = false;   // no time signature on the page: the length written is the longest voice's
            var list = part.Elements("measure").ToList();
            measures = Math.Max(measures, list.Count);
            var voicesByMeasure = new List<ICollection<string>>();
            // On the two staves of a keyboard the inner voices come and go without rests: a voice that does not fill its
            // bar, or lives for a bar only, is how the page is written («Symbolum '77», 14 Nov 2026: six doubts on an organ
            // part read right). It is no doubt as long as each of its notes sounds with the notes printed in its column.
            bool keyboard = IsKeyboard(part);
            var inStep = new HashSet<(int Measure, string Voice)>();
            // How long each bar is (its longest voice, in quarters) and the voices that do not fill their bar: judged once
            // the whole part is read, because a short bar may be half of a bar cut in two
            var lengths = new double[list.Count];
            var closed = new bool[list.Count];   // ends on a double or final bar line, or a repeat: where a section ends
            var uneven = new List<(int Measure, string Voice, double Got, double Expected, int Beats, int BeatType, int Voices)>();
            for (int m = 0; m < list.Count; m++)
            {
                var struck = new List<(string Voice, int Onset, float? X)>();
                int lastOnset = 0;
                var measure = list[m];
                if (measure.Element("attributes") is { } attr)
                {
                    if (int.TryParse(attr.Element("divisions")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) && d > 0) divisions = d;
                    if (attr.Element("time") is { } time
                        && int.TryParse(time.Element("beats")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)
                        && int.TryParse(time.Element("beat-type")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bt) && b > 0 && bt > 0)
                    { beats = b; beatType = bt; freeBars = (string?)time.Attribute("print-object") == "no"; }
                }
                var voiceEnds = new Dictionary<string, int>(StringComparer.Ordinal);
                int cursor = 0;
                foreach (var el in measure.Elements())
                {
                    switch (el.Name.LocalName)
                    {
                        case "backup": cursor -= Duration(el); break;
                        case "forward": cursor += Duration(el); break;
                        case "note":
                            if (el.Element("rest") == null) notes++;
                            foreach (var lyric in el.Elements("lyric")) stanzas.Add(lyric.Attribute("number")?.Value ?? "1");
                            if (el.Element("grace") != null) break;
                            string voice = el.Element("voice")?.Value ?? "1";
                            bool chord = el.Element("chord") != null;
                            if (!chord) lastOnset = cursor;
                            if (el.Element("rest") == null) struck.Add((voice, lastOnset, (float?)el.Attribute("default-x")));
                            if (chord) break;
                            cursor += Duration(el);
                            voiceEnds[voice] = Math.Max(voiceEnds.GetValueOrDefault(voice), cursor);
                            break;
                    }
                }
                voicesByMeasure.Add(voiceEnds.Keys);
                if (keyboard)
                    foreach (string voice in voiceEnds.Keys)
                    {
                        var own = struck.Where(n => n.Voice == voice).ToList();
                        if (own.Count > 0 && own.All(n => n.X is { } x && struck.Any(o => o.Voice != voice && o.Onset == n.Onset && o.X is { } ox && Math.Abs(ox - x) <= SameColumn)))
                            inStep.Add((m, voice));
                    }
                if (beats == 0 || divisions == 0 || voiceEnds.Count == 0) continue;
                double expected = beats * 4.0 / beatType;   // in quarters
                bool first = m == 0, last = m == list.Count - 1;
                lengths[m] = voiceEnds.Values.Max() / (double)divisions;
                closed[m] = measure.Elements("barline").Any(b => b.Element("repeat") != null || b.Element("bar-style")?.Value is "light-light" or "light-heavy" or "heavy-light" or "heavy-heavy");
                foreach (var (voice, end) in voiceEnds)
                {
                    double got = end / (double)divisions;
                    if (Math.Abs(got - expected) < 0.01) continue;
                    if ((first || last || freeBars) && got < expected) continue;   // pickup and its complement; a free bar's voice without its last rest
                    if (got < expected && inStep.Contains((m, voice))) continue;
                    if (measure.Elements("note").Any(n => n.Element("rest") != null && n.Element("type") == null)) continue;   // whole-measure rest
                    uneven.Add((m, voice, got, expected, beats, beatType, voiceEnds.Count));
                }
            }
            foreach (var (m, voice, got, expected, barBeats, barBeatType, voices) in uneven)
            {
                if (got < expected && Math.Abs(lengths[m] - got) < 0.01 && CutBar(lengths, closed, m, expected)) continue;
                bars.Add(m + 1);
                doubts.Add(L.F("Battuta {0}, {1}{2}: {3} invece di {4}.", m + 1, partName, voices > 1 ? L.F(" voce {0}", voice) : "", Beats(got, barBeatType), barBeats));
            }
            StrayVoices(voicesByMeasure, partName, doubts, bars, inStep);
        }
        return new OmrScoreReport
        {
            Measures = measures, Notes = notes, Stanzas = stanzas.Count, Parts = names,
            Doubts = doubts, DoubtfulBars = bars.ToList(),
        };
    }

    /// <summary>
    /// A bar shorter than the measure that is how the page is written (11 Nov 2026, «Dell'aurora tu sorgi»: the refrain
    /// ends on a bar of one beat that completes its upbeat, then the stanza begins; it was «1 tempo invece di 2»): the
    /// whole bar is short and it adds up to a measure with the short bar beside it (a bar cut in two where a section
    /// ends), or - when it ends on a double bar line or a repeat - with the upbeat that opens the piece. Without that bar
    /// line a bar one upbeat short is still a doubt: a half note read as a quarter looks just the same.
    /// </summary>
    private static bool CutBar(double[] lengths, bool[] closed, int m, double expected)
    {
        bool Whole(double a, double b) => a > 0 && b > 0 && Math.Abs(a + b - expected) < 0.01;
        return m > 0 && closed[m] && Whole(lengths[0], lengths[m])
            || m + 1 < lengths.Length && Whole(lengths[m], lengths[m + 1])
            || m > 0 && Whole(lengths[m - 1], lengths[m]);
    }

    /// <summary>
    /// A voice the part uses in a bar or two only is where the recognition parks a note it could not fit: the bar
    /// then adds up voice by voice, but a neighbouring note has the wrong length (a half read for a quarter).
    /// A voice that goes on for three bars or more in a row is a real second voice (the refrain's left hand in two
    /// voices, 11 Nov 2026), however few bars of the whole piece it sings.
    /// </summary>
    private static void StrayVoices(List<ICollection<string>> voicesByMeasure, string partName, List<string> doubts, SortedSet<int> bars,
        HashSet<(int Measure, string Voice)> inStep)
    {
        if (voicesByMeasure.Count < 4) return;
        var uses = voicesByMeasure.SelectMany(v => v).GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        for (int m = 0; m < voicesByMeasure.Count; m++)
            foreach (string voice in voicesByMeasure[m])
            {
                if (uses[voice] * 4 > voicesByMeasure.Count || inStep.Contains((m, voice))) continue;
                int run = 1;
                for (int k = m - 1; k >= 0 && voicesByMeasure[k].Contains(voice); k--) run++;
                for (int k = m + 1; k < voicesByMeasure.Count && voicesByMeasure[k].Contains(voice); k++) run++;
                if (run >= 3) continue;
                bars.Add(m + 1);
                doubts.Add(L.F("Battuta {0}, {1}: una nota messa a parte (voce {2}), forse una durata vicina è sbagliata.", m + 1, partName, voice));
            }
    }

    /// <summary>Two staves joined by a brace are a keyboard, whatever is sung over them.</summary>
    private static bool IsKeyboard(XElement part) =>
        part.Descendants("staves").Any(s => int.TryParse(s.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 1);

    /// <summary>Notes printed closer than this (tenths of a staff space: less than a note head) stand in one column.</summary>
    private const float SameColumn = 8;

    private static string Beats(double quarters, int beatType)
    {
        double b = quarters * beatType / 4;
        string count = b.ToString(Math.Abs(b - Math.Round(b)) < 0.01 ? "0" : "0.##", L.Culture);
        return Math.Abs(b - 1) < 0.01 ? L.F("{0} tempo", count) : L.F("{0} tempi", count);
    }

    private static int Duration(XElement el) =>
        int.TryParse(el.Element("duration")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) ? d : 0;

    // ------------------------------------------------------------------ files

    private static XDocument Load(string path) => Load(File.ReadAllBytes(path));

    private static XDocument Load(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes[0] != 'P' || bytes[1] != 'K')
        {
            var plain = XDocument.Load(new MemoryStream(bytes));
            plain.DocumentType?.Remove();
            return plain;
        }
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entry = Midi.MusicXmlSong.RootEntry(zip);
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        doc.DocumentType?.Remove();   // the DTD points to the net: nobody needs to fetch it
        return doc;
    }

    private static void Save(XDocument doc, string target)
    {
        string temp = target + ".tmp";
        using (var stream = File.Create(temp))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open(), new UTF8Encoding(false)))
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><container><rootfiles><rootfile full-path=\"score.xml\"/></rootfiles></container>");
            using var s = zip.CreateEntry("score.xml").Open();
            doc.Save(s);
        }
        File.Move(temp, target, overwrite: true);
    }
}
