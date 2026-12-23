using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

public static partial class MusicXmlEdit
{
    /// <summary>
    /// Writes <paramref name="count"/> empty bars before bar <paramref name="beforeBar"/> (1-based; past the last = at the
    /// end) in every part (25 Nov 2026, user: «devo poter inserire le battute all'inizio per creare l'intro … le battute
    /// che inseriamo si possono cancellare o aggiungere a piacimento»): a whole-bar rest on every staff, in the time in
    /// force there, to be filled with the note editor. Before bar 1 the new first bar takes the key, time, clefs and tempo
    /// of the old one. Bars are numbered again. Unchanged when the score has no time signature there (a chant).
    /// </summary>
    public static byte[] InsertEmptyBars(byte[] music, int beforeBar, int count)
    {
        if (count <= 0) return music;
        var doc = StanzaWords.Parse(music);
        bool changed = false;
        foreach (var part in doc.Root!.Elements().Where(e => e.Name.LocalName == "part"))
        {
            var measures = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            if (measures.Count == 0) continue;
            var ns = part.Name.Namespace;
            int at = Math.Clamp(beforeBar - 1, 0, measures.Count);
            // Before bar 1 the time is the one the first bar sets; elsewhere the one in force when the bar before ends
            var state = AttributesInForce(measures.Take(Math.Max(1, at)));
            double Value(string key, string child, double fallback) =>
                state.TryGetValue(key, out var el) && el.Elements().FirstOrDefault(e => e.Name.LocalName == child) is { } c
                && double.TryParse(c.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
            double divisions = state.TryGetValue("divisions#1", out var d) && double.TryParse(d.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv) && dv > 0 ? dv : 1;
            double beats = Value("time#1", "beats", 0), beatType = Value("time#1", "beat-type", 0);
            if (beats <= 0 || beatType <= 0) return music;
            int length = (int)Math.Round(divisions * 4 * beats / beatType);
            int staves = state.TryGetValue("staves#1", out var st) && int.TryParse(st.Value, out int sv) ? Math.Max(1, sv) : 1;
            // The voice each staff writes in, so the note editor finds the rests where the part's notes are
            string VoiceOf(int staff) => part.Descendants().Where(e => e.Name.LocalName == "note")
                .Where(n => (n.Elements().FirstOrDefault(e => e.Name.LocalName == "staff")?.Value.Trim() ?? "1") == staff.ToString(CultureInfo.InvariantCulture))
                .Select(n => n.Elements().FirstOrDefault(e => e.Name.LocalName == "voice")?.Value.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v))
                ?? staff.ToString(CultureInfo.InvariantCulture);

            var added = new List<XElement>();
            for (int i = 0; i < count; i++)
            {
                var bar = new XElement(ns + "measure");
                for (int staff = 1; staff <= staves; staff++)
                {
                    if (staff > 1) bar.Add(new XElement(ns + "backup", new XElement(ns + "duration", length)));
                    var rest = new XElement(ns + "note", new XElement(ns + "rest", new XAttribute("measure", "yes")),
                        new XElement(ns + "duration", length), new XElement(ns + "voice", VoiceOf(staff)));
                    if (staves > 1) rest.Add(new XElement(ns + "staff", staff));
                    bar.Add(rest);
                }
                added.Add(bar);
            }
            int start = int.TryParse((string?)measures[0].Attribute("number"), out int s) ? s : 1;
            if (at == 0)
            {
                var first = measures[0];
                var attributes = new XElement(ns + "attributes", AttributesInForce([first]).Values
                    .OrderBy(e => Array.IndexOf(AttributeOrder, e.Name.LocalName) is var i and >= 0 ? i : AttributeOrder.Length)
                    .Select(e => new XElement(e)));
                var tempos = first.Elements().Where(e => e.Name.LocalName == "direction" && e.Descendants().Any(x => x.Name.LocalName == "sound" && x.Attribute("tempo") != null))
                    .Select(e => new XElement(e)).ToList();
                added[0].AddFirst(attributes, tempos);
                // The old first bar says nothing twice
                foreach (var old in first.Elements().Where(e => e.Name.LocalName == "attributes").ToList()) old.Remove();
                CutTies(first, "stop");
                first.AddBeforeSelf(added);
            }
            else measures[at - 1].AddAfterSelf(added);
            var all = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            for (int i = 0; i < all.Count; i++) all[i].SetAttributeValue("number", start + i);
            changed = true;
        }
        return changed ? StanzaWords.Serialize(doc, music) : music;
    }

    /// <summary>
    /// Takes <paramref name="count"/> bars out of every part from bar <paramref name="fromBar"/> (1-based): the first ones
    /// as <see cref="RemoveFirstBars"/>; elsewhere what they set (a key, a time, a clef) goes to the bar after them, and no
    /// tie is left hanging. Unchanged when it would leave no bar.
    /// </summary>
    public static byte[] RemoveBars(byte[] music, int fromBar, int count)
    {
        if (fromBar <= 1) return RemoveFirstBars(music, count);
        var doc = StanzaWords.Parse(music);
        bool changed = false;
        foreach (var part in doc.Root!.Elements().Where(e => e.Name.LocalName == "part"))
        {
            var measures = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            var gone = measures.Skip(fromBar - 1).Take(count).ToList();
            if (count <= 0 || gone.Count == 0 || gone.Count == measures.Count) continue;
            var ns = part.Name.Namespace;
            var next = measures.Skip(fromBar - 1 + gone.Count).FirstOrDefault();
            if (next != null)
            {
                var own = AttributesInForce([next]);
                var missing = AttributesInForce(gone).Where(kv => !own.ContainsKey(kv.Key)).Select(kv => new XElement(kv.Value)).ToList();
                if (missing.Count > 0)
                {
                    var attributes = next.Elements().FirstOrDefault(e => e.Name.LocalName == "attributes");
                    if (attributes == null) next.AddFirst(attributes = new XElement(ns + "attributes"));
                    attributes.ReplaceNodes(attributes.Elements().Concat(missing)
                        .OrderBy(e => Array.IndexOf(AttributeOrder, e.Name.LocalName) is var i and >= 0 ? i : AttributeOrder.Length).ToList());
                }
                CutTies(next, "stop");
            }
            CutTies(measures[fromBar - 2], "start");
            int start = int.TryParse((string?)measures[0].Attribute("number"), out int s) ? s : 1;
            foreach (var m in gone) m.Remove();
            var left = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            for (int i = 0; i < left.Count; i++) left[i].SetAttributeValue("number", start + i);
            changed = true;
        }
        return changed ? StanzaWords.Serialize(doc, music) : music;
    }
}
