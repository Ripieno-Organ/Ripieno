using System.Globalization;
using System.Text;
using System.Xml;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// Writes a <see cref="ScoreModel"/> as a MusicXML 3.1 partwise file, written for Score Creator's reader (type names,
/// dots, voice, chord, tie) and MuseScore.
/// </summary>
internal static class ScoreXmlWriter
{
    public static string Write(ScoreModel score)
    {
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false };
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, settings))
        {
            w.WriteStartDocument();
            w.WriteDocType("score-partwise", "-//Recordare//DTD MusicXML 3.1 Partwise//EN", "http://www.musicxml.org/dtds/partwise.dtd", null);
            w.WriteStartElement("score-partwise");
            w.WriteAttributeString("version", "3.1");
            w.WriteStartElement("work");
            w.WriteElementString("work-title", score.Title);
            w.WriteEndElement();

            w.WriteStartElement("part-list");
            for (int p = 0; p < score.Parts.Count; p++)
            {
                w.WriteStartElement("score-part");
                w.WriteAttributeString("id", "P" + (p + 1));
                w.WriteElementString("part-name", score.Parts[p].Name);
                w.WriteEndElement();
            }
            w.WriteEndElement();

            for (int p = 0; p < score.Parts.Count; p++)
                WritePart(w, score, score.Parts[p], p, writeTempo: p == 0);

            w.WriteEndElement();
            w.WriteEndDocument();
        }
        // The XmlWriter declares its own encoding; the StringBuilder holds UTF-16, so state UTF-8 for the file
        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"UTF-8\"");
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static void WritePart(XmlWriter w, ScoreModel score, ScorePart part, int index, bool writeTempo)
    {
        w.WriteStartElement("part");
        w.WriteAttributeString("id", "P" + (index + 1));
        bool twoStaves = part.Staves.Count > 1;
        for (int bar = 0; bar < score.Bars; bar++)
        {
            w.WriteStartElement("measure");
            w.WriteAttributeString("number", Number(bar + 1));
            if (bar == 0)
            {
                WriteAttributes(w, score, part, twoStaves);
                if (writeTempo) WriteTempo(w, score.Bpm);
            }

            bool first = true;
            for (int s = 0; s < part.Staves.Count; s++)
            {
                int? staffNumber = twoStaves ? s + 1 : null;
                foreach (var voice in part.Staves[s].Voices)
                {
                    if (!first)
                    {
                        w.WriteStartElement("backup");
                        w.WriteElementString("duration", Number(score.BarUnits));
                        w.WriteEndElement();
                    }
                    foreach (var e in voice.Bars[bar]) WriteElement(w, e, voice.Number, staffNumber);
                    first = false;
                }
            }

            if (bar == score.Bars - 1)
            {
                w.WriteStartElement("barline");
                w.WriteAttributeString("location", "right");
                w.WriteElementString("bar-style", "light-heavy");
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteAttributes(XmlWriter w, ScoreModel score, ScorePart part, bool twoStaves)
    {
        w.WriteStartElement("attributes");
        w.WriteElementString("divisions", Number(score.Units));
        w.WriteStartElement("key");
        w.WriteElementString("fifths", Number(score.Fifths));
        w.WriteElementString("mode", score.Minor ? "minor" : "major");
        w.WriteEndElement();
        w.WriteStartElement("time");
        w.WriteElementString("beats", Number(score.BeatsPerBar));
        w.WriteElementString("beat-type", Number(score.BeatUnit));
        w.WriteEndElement();
        if (twoStaves) w.WriteElementString("staves", "2");
        for (int s = 0; s < part.Staves.Count; s++)
        {
            w.WriteStartElement("clef");
            if (twoStaves) w.WriteAttributeString("number", Number(s + 1));
            w.WriteElementString("sign", part.Staves[s].Bass ? "F" : "G");
            w.WriteElementString("line", part.Staves[s].Bass ? "4" : "2");
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteTempo(XmlWriter w, double bpm)
    {
        w.WriteStartElement("direction");
        w.WriteAttributeString("placement", "above");
        w.WriteStartElement("direction-type");
        w.WriteStartElement("metronome");
        w.WriteElementString("beat-unit", "quarter");
        w.WriteElementString("per-minute", bpm.ToString("0.##", CultureInfo.InvariantCulture));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("sound");
        w.WriteAttributeString("tempo", bpm.ToString("0.##", CultureInfo.InvariantCulture));
        w.WriteEndElement();
        w.WriteEndElement();
    }

    /// <summary>A rest, or a chord as one &lt;note&gt; per pitch (the tuplet marks on the first only).</summary>
    private static void WriteElement(XmlWriter w, ScoreElement e, int voice, int? staff)
    {
        if (e.MeasureRest)
        {
            w.WriteStartElement("note");
            w.WriteStartElement("rest");
            w.WriteAttributeString("measure", "yes");
            w.WriteEndElement();
            w.WriteElementString("duration", Number(e.Units));
            w.WriteElementString("voice", Number(voice));
            if (staff != null) w.WriteElementString("staff", Number(staff.Value));
            w.WriteEndElement();
            return;
        }
        if (e.IsRest)
        {
            WriteNote(w, null, false, e, voice, staff, tupletMarks: true);
            return;
        }
        for (int n = 0; n < e.Pitches.Count; n++)
            WriteNote(w, e.Pitches[n], n > 0, e, voice, staff, tupletMarks: n == 0);
    }

    /// <summary>One &lt;note&gt;, children in the order MusicXML requires.</summary>
    private static void WriteNote(XmlWriter w, ScorePitch? pitch, bool inChord, ScoreElement e, int voice, int? staff, bool tupletMarks)
    {
        w.WriteStartElement("note");
        if (inChord) { w.WriteStartElement("chord"); w.WriteEndElement(); }
        if (pitch is not { } p) { w.WriteStartElement("rest"); w.WriteEndElement(); }
        else
        {
            w.WriteStartElement("pitch");
            w.WriteElementString("step", p.Step);
            if (p.Alter != 0) w.WriteElementString("alter", Number(p.Alter));
            w.WriteElementString("octave", Number(p.Octave));
            w.WriteEndElement();
        }
        w.WriteElementString("duration", Number(e.Units));
        if (e.TieStop) { w.WriteStartElement("tie"); w.WriteAttributeString("type", "stop"); w.WriteEndElement(); }
        if (e.TieStart) { w.WriteStartElement("tie"); w.WriteAttributeString("type", "start"); w.WriteEndElement(); }
        w.WriteElementString("voice", Number(voice));
        w.WriteElementString("type", e.Type);
        for (int d = 0; d < e.Dots; d++) { w.WriteStartElement("dot"); w.WriteEndElement(); }
        if (e.Tuplet)
        {
            w.WriteStartElement("time-modification");
            w.WriteElementString("actual-notes", "3");
            w.WriteElementString("normal-notes", "2");
            w.WriteEndElement();
        }
        if (staff != null) w.WriteElementString("staff", Number(staff.Value));

        bool tupletStart = tupletMarks && e.TupletStart, tupletStop = tupletMarks && e.TupletStop;
        if (e.TieStop || e.TieStart || tupletStart || tupletStop)
        {
            w.WriteStartElement("notations");
            if (tupletStart)
            {
                w.WriteStartElement("tuplet");
                w.WriteAttributeString("type", "start");
                w.WriteAttributeString("bracket", "yes");
                w.WriteEndElement();
            }
            if (e.TieStop) { w.WriteStartElement("tied"); w.WriteAttributeString("type", "stop"); w.WriteEndElement(); }
            if (e.TieStart) { w.WriteStartElement("tied"); w.WriteAttributeString("type", "start"); w.WriteEndElement(); }
            if (tupletStop) { w.WriteStartElement("tuplet"); w.WriteAttributeString("type", "stop"); w.WriteEndElement(); }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }
}
