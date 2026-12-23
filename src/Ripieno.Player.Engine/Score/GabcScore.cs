using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// A Gregorian chant written in GABC (the text format of GregoBase and Gregorio) turned into a MusicXML score of one
/// voice with its words (14 Nov 2026, user: «Ubi caritas» from GregoBase was refused as «non è un file MIDI»). Chant
/// has no metre: every note is an eighth, a dotted note (punctum mora) a quarter; each bar of the chant («,» «;» «:»
/// «::») closes a measure of its own length, and the longer ones leave a breath (an eighth rest, a quarter after «::»).
/// Pitches follow the clef (c4 = C on the fourth line, f3 = F on the third), C clef around middle C; «x» flats, «y»
/// naturals and «#» sharps hold until the next bar or the end of the word, as in chant. Rubrics (&lt;i&gt;Ant.&lt;/i&gt;,
/// &lt;sp&gt;V/&lt;/sp&gt;) and the markers of Gregorio are left out of the words.
/// </summary>
public static partial class GabcScore
{
    public const string Extension = ".gabc";

    public static bool IsGabc(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name of the chant's part: the score view draws a part so named in square Gregorian notation.</summary>
    public const string ChantPartName = "Canto gregoriano";

    /// <summary>The name of the accompaniment's part (not an «organ» name: the organ plays the melody as well).</summary>
    public const string ChordsPartName = "Accordi";

    /// <summary>Notes per minute of quarter value: an eighth (one chant note) lasts 60/(2*Tempo) s.</summary>
    private const int Tempo = 80;

    private static readonly string[] Steps = ["C", "D", "E", "F", "G", "A", "B"];

    private sealed record Note(int Step, int Octave, int Alter, int Duration, string? Syllable, string? Syllabic);

    /// <param name="Bar">The bar that closes it: 0 none (end), 1 quarter bar «,» or virgula, 2 half bar «;», 3 full bar «:», 4 double bar «::».</param>
    private sealed record Measure(List<Note> Notes, int RestAfter, int Bar = 0);

    /// <summary>The title in the header («name:»), or null.</summary>
    public static string? Title(string text) =>
        Regex.Match(text, @"^name:\s*(.*?);?\s*$", RegexOptions.Multiline) is { Success: true } m && m.Groups[1].Value.Trim().Length > 0
            ? m.Groups[1].Value.Trim() : null;

    /// <summary>Reads a .gabc file and writes the MusicXML score at <paramref name="target"/>.</summary>
    public static void Convert(string gabcPath, string target, bool accompany = false, bool pedal = false)
    {
        string text = File.ReadAllText(gabcPath, Encoding.UTF8);
        ToMusicXml(text, Path.GetFileNameWithoutExtension(gabcPath), accompany, pedal).Save(target);
    }

    /// <summary>
    /// The MusicXML of a GABC text; <paramref name="fallbackTitle"/> when the header has no name. With
    /// <paramref name="accompany"/> an organ accompaniment in the chant's mode is written under the melody (two held
    /// voices on the same staff, the bass on a second staff), as in a hymn book (14 Nov 2026).
    /// </summary>
    /// <param name="pedal">The bass of the accompaniment on a staff for the feet («Pedale»), the hands keep the two held voices.</param>
    public static XDocument ToMusicXml(string text, string fallbackTitle, bool accompany = false, bool pedal = false)
    {
        int split = text.IndexOf("%%", StringComparison.Ordinal);
        string header = split >= 0 ? text[..split] : "";
        string body = split >= 0 ? text[(split + 2)..] : text;
        var measures = Parse(body);
        if (measures.Sum(m => m.Notes.Count) == 0) throw new InvalidDataException("Nel file GABC non ci sono note.");
        int mode = ModeOf(header, measures);
        var accompaniment = accompany ? Accompany(measures, mode) : null;
        return Write(measures, Title(header) ?? fallbackTitle, accompaniment, mode, pedal);
    }

    private static List<Measure> Parse(string body)
    {
        // Comments to the end of the line, then the rubrics and the markers that are not words
        body = Regex.Replace(body, @"%[^\n]*", "");
        body = Regex.Replace(body, @"<sp>.*?</sp>\.?", "", RegexOptions.Singleline);
        body = Regex.Replace(body, @"<i>.*?</i>", "", RegexOptions.Singleline);
        body = Regex.Replace(body, @"<[^>]+>", "");
        body = body.Replace("{", "").Replace("}", "");

        var measures = new List<Measure>();
        var current = new List<Note>();
        var alters = new Dictionary<int, int>();   // pitch position -> alteration until the next bar or word end
        int clefLine = 3, clefStep = 0;           // default c4: C on the fourth line (position j)
        SetClef("c4", ref clefLine, ref clefStep);

        // Syllables: text before each «(», notes inside; a blank before the text starts a new word
        var groups = Regex.Matches(body, @"([^()]*)\(([^)]*)\)");
        var syllables = new List<(string Text, bool NewWord, string Notes)>();
        foreach (Match g in groups)
        {
            string raw = g.Groups[1].Value;
            bool newWord = raw.Length == 0 || char.IsWhiteSpace(raw[0]) || syllables.Count == 0;
            string word = Regex.Replace(raw, @"[\s*†]+", " ").Trim();
            syllables.Add((word, newWord, g.Groups[2].Value));
        }

        for (int s = 0; s < syllables.Count; s++)
        {
            var (word, newWord, notes) = syllables[s];
            if (newWord) alters.Clear();
            // The syllable's place in its word: the next syllable with text says whether the word goes on
            bool next = false;
            for (int t = s + 1; t < syllables.Count; t++)
                if (syllables[t].Text.Length > 0) { next = !syllables[t].NewWord; break; }
                else if (syllables[t].Notes.Trim().Length > 0 && IsBarOnly(syllables[t].Notes)) break;
            string? syllabic = word.Length == 0 ? null : newWord ? (next ? "begin" : "single") : (next ? "middle" : "end");
            bool first = true, held = false;   // held: the next note of the neume is under the same episema

            for (int i = 0; i < notes.Length; i++)
            {
                char c = notes[i];
                // Attributes [..] and spacing
                if (c == '[') { int close = notes.IndexOf(']', i); i = close < 0 ? notes.Length : close; continue; }
                // Clef: c1-c4 / f1-f4, maybe with a flat (cb3)
                if (c is 'c' or 'f' && i + 1 < notes.Length && (char.IsDigit(notes[i + 1]) || notes[i + 1] == 'b' && i + 2 < notes.Length && char.IsDigit(notes[i + 2])))
                {
                    int len = notes[i + 1] == 'b' ? 3 : 2;
                    SetClef(notes.Substring(i, len).Replace("b", ""), ref clefLine, ref clefStep);
                    i += len - 1;
                    continue;
                }
                // Bars: , ; : :: ` (with optional digits); each closes a measure
                if (c is ',' or ';' or ':' or '`')
                {
                    // Every bar is a breath (14 Nov 2026, user on the quarter bar after «a-mor,»: «qui ci sono i respiri»):
                    // a short one (an eighth) at the quarter and half bars, a longer one (a quarter) at the full and double bars
                    int bar = c is ',' or '`' ? 1 : c == ';' ? 2 : 3;
                    if (c == ':' && i + 1 < notes.Length && notes[i + 1] == ':') { bar = 4; i++; }
                    int rest = bar >= 3 ? 2 : 1;
                    while (i + 1 < notes.Length && (char.IsDigit(notes[i + 1]) || notes[i + 1] == '?')) i++;
                    if (current.Count > 0) measures.Add(new Measure(current, rest, bar));
                    else if (measures.Count > 0)
                        measures[^1] = measures[^1] with { RestAfter = Math.Max(measures[^1].RestAfter, rest), Bar = Math.Max(measures[^1].Bar, bar) };
                    current = new List<Note>();
                    alters.Clear();
                    continue;
                }
                char lower = char.ToLowerInvariant(c);
                if (lower is < 'a' or > 'm') continue;
                int position = lower - 'a';
                // An accidental: pitch letter followed by x (flat), y (natural), # (sharp): no note
                if (i + 1 < notes.Length && notes[i + 1] is 'x' or 'y' or '#')
                {
                    alters[position] = notes[i + 1] switch { 'x' => -1, '#' => 1, _ => 0 };
                    i++;
                    continue;
                }
                // A custos (pitch followed by +) shows the next note, it is not sung
                if (i + 1 < notes.Length && notes[i + 1] == '+') { i++; continue; }
                int duration = held ? 2 : 1;
                held = false;
                int j = i + 1;
                bool episema = false, spaced = false;
                while (j < notes.Length && notes[j] is not ('(' or ')') && !IsPitch(notes[j]) && notes[j] is not (',' or ';' or ':' or '`' or '['))
                {
                    if (notes[j] == '.') duration = 2;
                    if (notes[j] == '_') episema = true;
                    if (notes[j] is '/' or '!' or ' ') spaced = true;
                    j++;
                }
                // The horizontal episema lengthens its note to double (14 Nov 2026, user: «dove c'è quel trattino si
                // allunga la nota … entrambe le note, dura il doppio»): on a two-note neume (h_g, d_c) the next one too
                if (episema)
                {
                    duration = 2;
                    held = !spaced && j < notes.Length && IsPitch(notes[j]);
                }
                i = j - 1;
                // Diatonic steps from the clef's note (the clef line position is C or F)
                int steps = position - clefLine;
                int index = clefStep + steps;
                int octave = 4 + (int)Math.Floor(index / 7.0) - (clefStep == 3 ? 1 : 0);
                int step = ((index % 7) + 7) % 7;
                current.Add(new Note(step, octave, alters.TryGetValue(position, out int a) ? a : 0, duration,
                    first && syllabic != null ? word : null, first ? syllabic : null));
                first = false;
            }
        }
        if (current.Count > 0) measures.Add(new Measure(current, 0));
        // Chant has no absolute pitch: the melody goes to the octave where its middle lies in E4..D#5, comfortable to sing
        var all = measures.SelectMany(m => m.Notes).ToList();
        if (all.Count > 0)
        {
            double mean = all.Average(n => (n.Octave + 1) * 12 + new[] { 0, 2, 4, 5, 7, 9, 11 }[n.Step]);   // MIDI number
            int shift = (int)Math.Round((67 - mean) / 12.0, MidpointRounding.AwayFromZero);
            if (shift != 0)
                for (int m = 0; m < measures.Count; m++)
                    measures[m] = measures[m] with { Notes = measures[m].Notes.Select(n => n with { Octave = n.Octave + shift }).ToList() };
        }
        return measures;
    }

    private static bool IsPitch(char c) => char.ToLowerInvariant(c) is >= 'a' and <= 'm';

    private static bool IsBarOnly(string notes) => notes.Trim().Trim(',', ';', ':', '`', ' ', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Length == 0;

    /// <summary>The clef: its line as a GABC position (lines are d f h j = 3 5 7 9) and the step it names (C = 0, F = 3).</summary>
    private static void SetClef(string clef, ref int line, ref int step)
    {
        int number = clef[1] - '0';
        line = 1 + 2 * number;
        step = clef[0] == 'c' ? 0 : 3;
    }

    private static XDocument Write(List<Measure> measures, string title, List<Chord>? accompaniment, int mode, bool pedal)
    {
        // The chant is a part of its own, «Canto gregoriano» (drawn in square notation above the organ, 14 Nov 2026); the
        // chords another, «Accordi». Not named «Organo»: the organ plays the melody too (an «organ» part would leave the
        // melody to the singers alone)
        var part = new XElement("part", new XAttribute("id", "P1"));
        // One flat when the chant sings B flat more than B natural (mode 5, 6...): the organ's B flats are written as such, not A sharp
        var sung = measures.SelectMany(x => x.Notes).ToList();
        int fifths = sung.Count(n => n.Step == 6 && n.Alter == -1) > sung.Count(n => n.Step == 6 && n.Alter == 0) ? -1 : 0;
        var bars = new List<(string Number, int Length)>();
        for (int m = 0; m < measures.Count; m++)
        {
            string number = (m + 1).ToString(CultureInfo.InvariantCulture);
            var measure = new XElement("measure", new XAttribute("number", number));
            bars.Add((number, measures[m].Notes.Sum(n => n.Duration) + measures[m].RestAfter));
            if (m == 0)
            {
                measure.Add(new XElement("attributes", new XElement("divisions", 2), new XElement("key", new XElement("fifths", fifths)),
                    new XElement("clef", new XElement("sign", "G"), new XElement("line", 2))));
                measure.Add(new XElement("direction", new XAttribute("placement", "above"),
                    new XElement("direction-type", new XElement("metronome", new XElement("beat-unit", "quarter"), new XElement("per-minute", Tempo))),
                    new XElement("sound", new XAttribute("tempo", Tempo))));
            }
            foreach (var n in measures[m].Notes)
            {
                var pitch = new XElement("pitch", new XElement("step", Steps[n.Step]));
                if (n.Alter != 0) pitch.Add(new XElement("alter", n.Alter));
                pitch.Add(new XElement("octave", n.Octave));
                var note = new XElement("note", pitch, new XElement("duration", n.Duration), new XElement("voice", 1),
                    new XElement("type", n.Duration == 2 ? "quarter" : "eighth"));
                if (n.Alter != 0) note.Add(new XElement("accidental", n.Alter < 0 ? "flat" : "sharp"));
                if (n.Syllable != null)
                    note.Add(new XElement("lyric", new XAttribute("number", 1), new XElement("syllabic", n.Syllabic), new XElement("text", n.Syllable)));
                measure.Add(note);
            }
            if (measures[m].RestAfter > 0)
            {
                measure.Add(new XElement("note", new XElement("rest"), new XElement("duration", measures[m].RestAfter), new XElement("voice", 1),
                    new XElement("type", measures[m].RestAfter == 2 ? "quarter" : "eighth")));
            }
            if (m == measures.Count - 1)
                measure.Add(new XElement("barline", new XAttribute("location", "right"), new XElement("bar-style", "light-heavy")));
            part.Add(measure);
        }
        var list = new XElement("part-list", new XElement("score-part", new XAttribute("id", "P1"), new XElement("part-name", ChantPartName)));
        // The mode goes with the score: an accompaniment written later (from the canto editor) is made in the same mode
        var root = new XElement("score-partwise", new XAttribute("version", "3.1"), new XElement("work", new XElement("work-title", title)),
            new XElement("identification", new XElement("miscellaneous",
                new XElement("miscellaneous-field", new XAttribute("name", ModeField), mode.ToString(CultureInfo.InvariantCulture)))),
            list, part);
        if (accompaniment != null) AddAccompaniment(root, bars, accompaniment, fifths, pedal);
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }
}