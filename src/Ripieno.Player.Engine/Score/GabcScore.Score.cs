using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// The accompaniment of a chant written, written again or taken away on the score itself (25 Nov 2026, user: «avere già
/// una partitura a voce singola e poter inserire l'armonizzazione», for Gregorian chant too): the melody is read back
/// from the part «Canto gregoriano» and harmonised as at the import. With the pedal the bass goes to a staff for the
/// feet, «Pedale», and the hands keep the two held voices: the feet are a voice of the harmony, not a doubling.
/// </summary>
public static partial class GabcScore
{
    /// <summary>Where the chant's mode is kept in the score (identification / miscellaneous).</summary>
    private const string ModeField = "ripieno-modo";

    private static string NameOf(XElement root, XElement part) =>
        root.Elements().FirstOrDefault(e => e.Name.LocalName == "part-list")?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "score-part" && (string?)e.Attribute("id") == (string?)part.Attribute("id"))?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "part-name")?.Value.Trim() ?? "";

    private static bool Ours(XElement root, XElement part) =>
        NameOf(root, part) == ChordsPartName || (string?)part.Attribute("id") == MelodyAccompaniment.PedalId;

    /// <summary>
    /// True for the score of a chant whose accompaniment can be written here: the part «Canto gregoriano» and nothing
    /// else but what Ripieno wrote under it.
    /// </summary>
    public static bool CanAccompany(byte[] music)
    {
        try
        {
            var root = StanzaWords.Parse(music).Root!;
            var others = root.Elements().Where(e => e.Name.LocalName == "part" && !Ours(root, e)).ToList();
            return others.Count == 1 && NameOf(root, others[0]) == ChantPartName && others[0].Descendants().Any(e => e.Name.LocalName == "pitch");
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException) { return false; }
    }

    /// <summary>The chant's score with the accompaniment written under the melody; one written before is replaced.</summary>
    public static byte[] Accompany(byte[] music, bool pedal)
    {
        if (!CanAccompany(music)) throw new InvalidDataException(L.T("L'accompagnamento si scrive solo sotto una melodia sola, a una voce."));
        var doc = StanzaWords.Parse(music);
        var root = doc.Root!;
        foreach (var old in root.Elements().Where(e => e.Name.LocalName == "part" && Ours(root, e)).ToList())
        {
            root.Elements().FirstOrDefault(e => e.Name.LocalName == "part-list")?.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "score-part" && (string?)e.Attribute("id") == (string?)old.Attribute("id"))?.Remove();
            old.Remove();
        }
        var chant = root.Elements().First(e => e.Name.LocalName == "part");
        var (measures, bars, fifths) = ReadChant(chant);
        if (measures.Sum(m => m.Notes.Count) == 0) throw new InvalidDataException(L.T("Nel canto non ci sono note."));
        string? kept = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "miscellaneous-field" && (string?)e.Attribute("name") == ModeField)?.Value.Trim();
        int mode = int.TryParse(kept, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && m is >= 1 and <= 8 ? m : ModeOf("", measures);
        AddAccompaniment(root, bars, Accompany(measures, mode), fifths, pedal);
        return StanzaWords.Serialize(doc, music);
    }

    /// <summary>The melody of the chant's part back as phrases: notes in eighths, the rest that ends each (2 = a full bar, the phrase closes).</summary>
    private static (List<Measure> Measures, List<(string Number, int Length)> Bars, int Fifths) ReadChant(XElement part)
    {
        var measures = new List<Measure>();
        var bars = new List<(string, int)>();
        double divisions = 2;
        int fifths = 0;
        XElement? Child(XElement el, string name) => el.Elements().FirstOrDefault(e => e.Name.LocalName == name);
        double Number(XElement? el, double fallback) => el != null && double.TryParse(el.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
        foreach (var measure in part.Elements().Where(e => e.Name.LocalName == "measure"))
        {
            var notes = new List<Note>();
            int rest = 0, length = 0;
            void Close()
            {
                if (notes.Count > 0) measures.Add(new Measure(notes, rest, rest >= 2 ? 3 : rest == 1 ? 1 : 0));
                else if (measures.Count > 0 && rest > 0) measures[^1] = measures[^1] with { RestAfter = measures[^1].RestAfter + rest };
                notes = new List<Note>();
                rest = 0;
            }
            foreach (var el in measure.Elements())
            {
                if (el.Name.LocalName == "attributes")
                {
                    if (Child(el, "divisions") is { } d && Number(d, 0) > 0) divisions = Number(d, 2);
                    if (Child(el, "key") is { } k) fifths = (int)Number(Child(k, "fifths"), 0);
                }
                if (el.Name.LocalName != "note" || Child(el, "grace") != null || Child(el, "chord") != null) continue;
                int duration = (int)Math.Round(Number(Child(el, "duration"), 0) * 2 / divisions);
                length += duration;
                if (Child(el, "pitch") is not { } pitch) { rest += duration; continue; }
                // A rest inside the bar (a note changed by hand) ends a phrase like a bar of the chant
                if (rest > 0) Close();
                string letter = Child(pitch, "step")?.Value.Trim() ?? "C";
                var lyric = Child(el, "lyric");
                notes.Add(new Note(Math.Max(0, Array.IndexOf(Steps, letter)), (int)Number(Child(pitch, "octave"), 4), (int)Math.Round(Number(Child(pitch, "alter"), 0)),
                    Math.Max(1, duration), lyric == null ? null : Child(lyric, "text")?.Value, lyric == null ? null : Child(lyric, "syllabic")?.Value.Trim()));
            }
            Close();
            bars.Add(((string?)measure.Attribute("number") ?? (bars.Count + 1).ToString(CultureInfo.InvariantCulture), length));
        }
        return (measures, bars, fifths);
    }

    /// <summary>
    /// The parts of the accompaniment added after the chant: «Accordi» (the two held voices on a treble staff and the bass
    /// on a bass staff; with <paramref name="pedal"/> the held voices alone) and then «Pedale», the bass for the feet.
    /// </summary>
    private static void AddAccompaniment(XElement root, List<(string Number, int Length)> bars, List<Chord> chords, int fifths, bool pedal)
    {
        var ids = root.Elements().Where(e => e.Name.LocalName == "part").Select(e => (string?)e.Attribute("id")).ToHashSet();
        string handsId = Enumerable.Range(2, 100).Select(i => "P" + i.ToString(CultureInfo.InvariantCulture)).First(x => !ids.Contains(x));
        var hands = new XElement("part", new XAttribute("id", handsId));
        var feet = new XElement("part", new XAttribute("id", MelodyAccompaniment.PedalId));
        int start = 0;
        for (int b = 0; b < bars.Count; b++)
        {
            var (number, length) = bars[b];
            var above = new XElement("measure", new XAttribute("number", number));
            var below = new XElement("measure", new XAttribute("number", number));
            if (b == 0)
            {
                var attributes = new XElement("attributes", new XElement("divisions", 2), new XElement("key", new XElement("fifths", fifths)));
                if (pedal) attributes.Add(new XElement("clef", new XElement("sign", "G"), new XElement("line", 2)));
                else attributes.Add(new XElement("staves", 2),
                    new XElement("clef", new XAttribute("number", 1), new XElement("sign", "G"), new XElement("line", 2)),
                    new XElement("clef", new XAttribute("number", 2), new XElement("sign", "F"), new XElement("line", 4)));
                above.Add(attributes);
                below.Add(new XElement("attributes", new XElement("divisions", 2), new XElement("key", new XElement("fifths", fifths)),
                    new XElement("clef", new XElement("sign", "F"), new XElement("line", 4))));
            }
            if (length > 0)
            {
                AddVoice(above, chords, start, length, voice: 1, staff: 1, c => c.Inner);
                if (pedal) AddVoice(below, chords, start, length, voice: 1, staff: 1, c => [c.Bass]);
                else
                {
                    above.Add(new XElement("backup", new XElement("duration", length)));
                    AddVoice(above, chords, start, length, voice: 2, staff: 2, c => [c.Bass]);
                }
            }
            start += length;
            if (b == bars.Count - 1)
            {
                above.Add(new XElement("barline", new XAttribute("location", "right"), new XElement("bar-style", "light-heavy")));
                below.Add(new XElement("barline", new XAttribute("location", "right"), new XElement("bar-style", "light-heavy")));
            }
            hands.Add(above);
            feet.Add(below);
        }
        var list = root.Elements().First(e => e.Name.LocalName == "part-list");
        var added = new List<XElement> { new("score-part", new XAttribute("id", handsId), new XElement("part-name", ChordsPartName)), hands };
        if (pedal) added.AddRange([new("score-part", new XAttribute("id", MelodyAccompaniment.PedalId), new XElement("part-name", MelodyAccompaniment.PedalPartName)), feet]);
        // A score with a namespace of its own (saved by another program) keeps it on what is added
        var ns = root.Name.Namespace;
        if (ns != XNamespace.None)
            foreach (var el in added.SelectMany(a => a.DescendantsAndSelf())) el.Name = ns + el.Name.LocalName;
        list.Add(added.Where(a => a.Name.LocalName == "score-part"));
        root.Add(added.Where(a => a.Name.LocalName == "part"));
    }
}
