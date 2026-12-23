using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score.Pdf;

/// <summary>Writes a <see cref="PdfScore"/> as MusicXML (partwise, version 4.0), plain or compressed (.mxl).</summary>
public static class PdfScoreXml
{
    private static readonly string[] Letters = ["C", "D", "E", "F", "G", "A", "B"];

    public static XDocument ToXml(PdfScore score)
    {
        var root = new XElement("score-partwise", new XAttribute("version", "4.0"));
        if (score.Title.Length > 0) root.Add(new XElement("work", new XElement("work-title", score.Title)));
        var id = new XElement("identification");
        if (score.Composer.Length > 0) id.Add(new XElement("creator", new XAttribute("type", "composer"), score.Composer));
        id.Add(new XElement("encoding", new XElement("software", "Ripieno - lettura del PDF di MuseScore")));
        root.Add(id);
        var list = new XElement("part-list");
        for (int p = 0; p < score.Parts.Count; p++)
            list.Add(new XElement("score-part", new XAttribute("id", $"P{p + 1}"), new XElement("part-name", score.Parts[p].Name)));
        root.Add(list);

        for (int p = 0; p < score.Parts.Count; p++)
        {
            var part = score.Parts[p];
            var xp = new XElement("part", new XAttribute("id", $"P{p + 1}"));
            var byMeasure = part.Notes.GroupBy(n => n.Measure).ToDictionary(g => g.Key, g => g.ToList());
            for (int m = 0; m < score.MeasureLengths.Count; m++)
            {
                var xm = new XElement("measure", new XAttribute("number", m + 1));
                int length = score.MeasureLengths[m];
                var attributes = new XElement("attributes");
                if (m == 0) attributes.Add(new XElement("divisions", PdfScore.Divisions));
                if (score.Keys.TryGetValue(m, out int fifths)) attributes.Add(new XElement("key", new XElement("fifths", fifths)));
                if (score.Meters.TryGetValue(m, out var meter))
                {
                    var time = new XElement("time", new XElement("beats", meter.Beats), new XElement("beat-type", meter.BeatType));
                    attributes.Add(time);
                }
                if (m == 0)
                {
                    if (part.Staves > 1) attributes.Add(new XElement("staves", part.Staves));
                    for (int s = 0; s < part.Staves; s++) attributes.Add(Clef(part.Clefs.ElementAtOrDefault(s) ?? "G", part.Staves > 1 ? s + 1 : 0));
                }
                if (attributes.HasElements) xm.Add(attributes);
                if (m == 0 && p == 0 && score.Tempo is int bpm)
                    xm.Add(new XElement("direction", new XAttribute("placement", "above"),
                        new XElement("direction-type", new XElement("metronome", new XElement("beat-unit", "quarter"), new XElement("per-minute", bpm))),
                        new XElement("sound", new XAttribute("tempo", bpm))));

                var notes = byMeasure.GetValueOrDefault(m) ?? [];
                bool firstVoice = true;
                foreach (var voice in notes.GroupBy(n => (n.Staff, n.Voice)).OrderBy(g => g.Key.Staff).ThenBy(g => g.Key.Voice))
                {
                    int at = 0;
                    if (!firstVoice) { }
                    var line = voice.OrderBy(n => n.Onset).ThenBy(n => n.Chord).ToList();
                    foreach (var n in line)
                    {
                        if (!n.Chord && n.Onset > at) { xm.Add(new XElement("forward", new XElement("duration", n.Onset - at), new XElement("voice", n.Voice), part.Staves > 1 ? new XElement("staff", n.Staff) : null)); at = n.Onset; }
                        if (!n.Chord && n.Onset < at) { xm.Add(new XElement("backup", new XElement("duration", at - n.Onset))); at = n.Onset; }
                        xm.Add(Note(n, part.Staves > 1));
                        if (!n.Chord) at += n.Duration;
                    }
                    if (at > 0) xm.Add(new XElement("backup", new XElement("duration", at)));
                    firstVoice = false;
                }
                // The last backup is not needed; a measure without notes gets a whole-measure rest
                if (xm.Elements("backup").LastOrDefault() is { } last && ReferenceEquals(xm.Elements().Last(), last)) last.Remove();
                if (notes.Count == 0)
                    xm.Add(new XElement("note", new XElement("rest", new XAttribute("measure", "yes")), new XElement("duration", length), new XElement("voice", 1)));
                xp.Add(xm);
            }
            root.Add(xp);
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static XElement Clef(string name, int number)
    {
        var (sign, line, octave) = name switch
        {
            "F" => ("F", 4, 0), "F8vb" => ("F", 4, -1), "G8vb" => ("G", 2, -1), "G8va" => ("G", 2, 1), "C" => ("C", 3, 0), _ => ("G", 2, 0),
        };
        var clef = new XElement("clef", new XElement("sign", sign), new XElement("line", line));
        if (octave != 0) clef.Add(new XElement("clef-octave-change", octave));
        if (number > 0) clef.Add(new XAttribute("number", number));
        return clef;
    }

    private static XElement Note(PdfNote n, bool staves)
    {
        var x = new XElement("note");
        if (n.Chord) x.Add(new XElement("chord"));
        if (n.Rest) x.Add(n.WholeMeasureRest ? new XElement("rest", new XAttribute("measure", "yes")) : new XElement("rest"));
        else
        {
            var pitch = new XElement("pitch", new XElement("step", Letters[n.Step % 7]));
            if (n.Alter != 0) pitch.Add(new XElement("alter", n.Alter));
            pitch.Add(new XElement("octave", n.Step / 7));
            x.Add(pitch);
        }
        x.Add(new XElement("duration", n.Duration));
        if (n.TieStop) x.Add(new XElement("tie", new XAttribute("type", "stop")));
        if (n.TieStart) x.Add(new XElement("tie", new XAttribute("type", "start")));
        x.Add(new XElement("voice", n.Voice));
        x.Add(new XElement("type", n.Type));
        for (int i = 0; i < n.Dots; i++) x.Add(new XElement("dot"));
        if (n.TupletActual > 0)
            x.Add(new XElement("time-modification", new XElement("actual-notes", n.TupletActual), new XElement("normal-notes", n.TupletNormal)));
        if (!n.Rest) x.Add(new XElement("stem", n.StemUp ? "up" : "down"));
        if (staves) x.Add(new XElement("staff", n.Staff));
        if (n.TieStart || n.TieStop)
        {
            var notations = new XElement("notations");
            if (n.TieStop) notations.Add(new XElement("tied", new XAttribute("type", "stop")));
            if (n.TieStart) notations.Add(new XElement("tied", new XAttribute("type", "start")));
            x.Add(notations);
        }
        foreach (var (verse, (syllabic, text)) in n.Lyrics)
            x.Add(new XElement("lyric", new XAttribute("number", verse), new XElement("syllabic", syllabic), new XElement("text", text)));
        return x;
    }

    /// <summary>Writes .mxl (compressed) or .musicxml/.xml by the extension of <paramref name="path"/>.</summary>
    public static void Save(PdfScore score, string path)
    {
        var doc = ToXml(score);
        if (!path.EndsWith(".mxl", StringComparison.OrdinalIgnoreCase)) { doc.Save(path); return; }
        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open(), new UTF8Encoding(false)))
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><container><rootfiles><rootfile full-path=\"score.xml\"/></rootfiles></container>");
            using var s = zip.CreateEntry("score.xml").Open();
            doc.Save(s);
        }
        File.Move(temp, path, overwrite: true);
    }
}
