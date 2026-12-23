using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

public static partial class MusicXmlEdit
{
    private static readonly string[] AttributeOrder = ["divisions", "key", "time", "staves", "part-symbol", "instruments", "clef", "staff-details", "transpose"];

    /// <summary>
    /// Writes a copy of bars <paramref name="fromBar"/>..<paramref name="fromBar"/>+<paramref name="count"/>-1 (1-based, every
    /// part) before the first bar (11 Nov 2026, user: the bars Ripieno plays as the attack must go into the canto, to be seen and
    /// changed with the note editor). The copy has no words, no repeats or directions and no ties into or out of it; it starts
    /// with the key, time and clefs in force where it was taken, and the tempo marks of the old start. Bars are numbered again.
    /// Returns the bytes unchanged when there is nothing to copy.
    /// </summary>
    public static byte[] PrependBars(byte[] music, int fromBar, int count) => PrependBars(music, [(fromBar, count)]);

    /// <summary>
    /// The same for several runs of bars written one after the other (17 Nov 2026, the introduction Ripieno proposes: the
    /// first phrase and the close of the hymn): each run is cut from the music around it, no tie crosses from one to the next.
    /// </summary>
    public static byte[] PrependBars(byte[] music, IReadOnlyList<(int From, int Count)> runs)
    {
        var doc = StanzaWords.Parse(music);
        bool changed = false;
        foreach (var part in doc.Root!.Elements().Where(e => e.Name.LocalName == "part"))
        {
            var measures = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            var ns = part.Name.Namespace;
            var clones = new List<XElement>();
            int from = -1;
            foreach (var (fromBar, count) in runs)
            {
                int begin = Math.Max(1, fromBar) - 1;
                int n = Math.Min(count, measures.Count - begin);
                if (n <= 0) continue;
                if (from < 0) from = begin;
                var run = measures.Skip(begin).Take(n).Select(m => new XElement(m)).ToList();
                CutTies(run[0], "stop");
                CutTies(run[^1], "start");
                clones.AddRange(run);
            }
            if (clones.Count == 0) continue;
            var first = measures[0];
            var before = AttributesInForce(measures.Take(from + 1));
            foreach (var clone in clones)
            {
                foreach (var gone in clone.Elements().Where(e => e.Name.LocalName is "direction" or "barline" or "print" or "sound").ToList()) gone.Remove();
                foreach (var lyric in clone.Descendants().Where(e => e.Name.LocalName == "lyric").ToList()) lyric.Remove();
            }
            foreach (var a in clones[0].Elements().Where(e => e.Name.LocalName == "attributes").ToList()) a.Remove();

            var attributes = new XElement(ns + "attributes", before.Values
                .OrderBy(e => Array.IndexOf(AttributeOrder, e.Name.LocalName) is var i and >= 0 ? i : AttributeOrder.Length)
                .Select(e => new XElement(e)));
            var tempos = first.Elements().Where(e => e.Name.LocalName == "direction" && e.Descendants().Any(d => d.Name.LocalName == "sound" && d.Attribute("tempo") != null))
                .Select(e => new XElement(e)).ToList();
            clones[0].AddFirst(attributes, tempos);

            // The old first bar repeats only what the copy changed (a key change inside the copied bars)
            var after = AttributesInForce([.. measures.Take(from + 1), .. clones.Skip(1)]);
            if (first.Elements().FirstOrDefault(e => e.Name.LocalName == "attributes") is { } old)
            {
                foreach (var child in old.Elements().ToList())
                    if (after.TryGetValue(KeyOf(child), out var same) && XNode.DeepEquals(Normal(same), Normal(child))) child.Remove();
                if (!old.HasElements) old.Remove();
            }
            first.AddBeforeSelf(clones);

            var all = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            int start = int.TryParse((string?)first.Attribute("number"), out int s) ? s : 1;
            for (int i = 0; i < all.Count; i++) all[i].SetAttributeValue("number", start + i);
            changed = true;
        }
        return changed ? StanzaWords.Serialize(doc, music) : music;
    }

    /// <summary>
    /// Takes the first <paramref name="count"/> bars out of every part (17 Nov 2026: an introduction written before the hymn
    /// and not wanted any more). The bar that becomes the first gets the key, time, clefs and tempo that were in force,
    /// where it does not set them itself; a tie coming out of the removed bars is cut. Bars are numbered again.
    /// Unchanged when the score has no more bars than that.
    /// </summary>
    public static byte[] RemoveFirstBars(byte[] music, int count)
    {
        var doc = StanzaWords.Parse(music);
        bool changed = false;
        foreach (var part in doc.Root!.Elements().Where(e => e.Name.LocalName == "part"))
        {
            var measures = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            if (count <= 0 || measures.Count <= count) continue;
            var ns = part.Name.Namespace;
            var gone = measures.Take(count).ToList();
            var next = measures[count];
            var before = AttributesInForce(gone);
            var own = AttributesInForce([next]);
            var missing = before.Where(kv => !own.ContainsKey(kv.Key)).Select(kv => new XElement(kv.Value)).ToList();
            var attributes = next.Elements().FirstOrDefault(e => e.Name.LocalName == "attributes");
            if (attributes == null && missing.Count > 0) next.AddFirst(attributes = new XElement(ns + "attributes"));
            if (attributes != null && missing.Count > 0)
            {
                var all = attributes.Elements().Concat(missing)
                    .OrderBy(e => Array.IndexOf(AttributeOrder, e.Name.LocalName) is var i and >= 0 ? i : AttributeOrder.Length).ToList();
                attributes.ReplaceNodes(all);
            }
            bool HasTempo(XElement m) => m.Elements().Any(e => e.Name.LocalName == "direction" && e.Descendants().Any(d => d.Name.LocalName == "sound" && d.Attribute("tempo") != null));
            if (!HasTempo(next))
            {
                var tempos = gone.SelectMany(m => m.Elements()).Where(e => e.Name.LocalName == "direction" && e.Descendants().Any(d => d.Name.LocalName == "sound" && d.Attribute("tempo") != null))
                    .Select(e => new XElement(e)).ToList();
                if (tempos.Count > 0)
                {
                    if (attributes != null) attributes.AddAfterSelf(tempos[^1]);
                    else next.AddFirst(tempos[^1]);
                }
            }
            CutTies(next, "stop");
            int start = int.TryParse((string?)gone[0].Attribute("number"), out int s) ? s : 1;
            foreach (var m in gone) m.Remove();
            var left = part.Elements().Where(e => e.Name.LocalName == "measure").ToList();
            for (int i = 0; i < left.Count; i++) left[i].SetAttributeValue("number", start + i);
            changed = true;
        }
        return changed ? StanzaWords.Serialize(doc, music) : music;
    }

    /// <summary>The last of every attribute (divisions, key, time, staves, each clef) set in these bars.</summary>
    private static Dictionary<string, XElement> AttributesInForce(IEnumerable<XElement> measures)
    {
        var state = new Dictionary<string, XElement>();
        foreach (var m in measures)
            foreach (var a in m.Elements().Where(e => e.Name.LocalName == "attributes"))
                foreach (var child in a.Elements().Where(e => Array.IndexOf(AttributeOrder, e.Name.LocalName) >= 0))
                    state[KeyOf(child)] = child;
        return state;
    }

    private static string KeyOf(XElement e) => e.Name.LocalName + "#" + ((string?)e.Attribute("number") ?? "1");

    private static XElement Normal(XElement e) => XElement.Parse(e.ToString(SaveOptions.DisableFormatting));

    /// <summary>Ties of one kind taken out of a bar (a copied bar is not tied to the music around it).</summary>
    private static void CutTies(XElement measure, string type)
    {
        foreach (var tie in measure.Descendants().Where(e => e.Name.LocalName is "tie" or "tied" && (string?)e.Attribute("type") == type).ToList())
        {
            var parent = tie.Parent;
            tie.Remove();
            if (parent is { Name.LocalName: "notations", HasElements: false }) parent.Remove();
        }
    }
}
