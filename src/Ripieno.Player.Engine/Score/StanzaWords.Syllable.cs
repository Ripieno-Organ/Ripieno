using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// One syllable at a time (9 Nov 2026, the user: «l'editor delle parole dobbiamo farlo direttamente nella partitura»):
/// the canto editor picks a note on the score and types the syllable of each stanza under it. The slots are the same as
/// the stanza text's, with every note of the melody counted (a syllable the reading lost has a place to be typed).
/// A syllable is written as in the stanza text: «quan-» = the word goes on, «che‿il» = two vowels on one note, empty = none.
/// </summary>
public static partial class StanzaWords
{
    /// <summary>The slots in the order they are sung, each as the index (among every <c>note</c> of the file) of the note that carries its words.</summary>
    public static IReadOnlyList<int> SlotNotes(byte[] music)
    {
        var root = Parse(music).Root!;
        var index = NoteIndex(root);
        return Slots(root, allMelodyNotes: true).Select(slot => index[slot[0]]).ToList();
    }

    /// <summary>How many stanzas the words have; at least one, so a score without words can get its first.</summary>
    public static int StanzaCount(byte[] music) =>
        Math.Max(1, Parse(music).Root!.Descendants().Where(e => e.Name.LocalName == "note").SelectMany(Lyrics).Select(l => l.Number).DefaultIfEmpty(0).Max());

    /// <summary>The syllable of stanza <paramref name="stanza"/> (1-based) on slot <paramref name="slot"/>, «» when it has none.</summary>
    public static string SyllableAt(byte[] music, int slot, int stanza)
    {
        var slots = Slots(Parse(music).Root!, allMelodyNotes: true);
        if (slot < 0 || slot >= slots.Count) return "";
        var lyrics = LyricsOf(slots[slot], stanza);
        if (lyrics.Count == 0) return "";
        string text = string.Join(Elision, lyrics.SelectMany(l => l.Elements().Where(e => e.Name.LocalName == "text")).Select(e => e.Value.Trim().Replace(' ', Elision)));
        return Continues(lyrics[^1]) ? text + "-" : text;
    }

    /// <summary>
    /// Writes the syllable of one stanza on one slot. The dashes around it stay right: the syllable continues the word when
    /// the one before goes on, and the next syllable learns whether this one goes on into it.
    /// </summary>
    public static byte[] SetSyllable(byte[] music, int slot, int stanza, string text)
    {
        var doc = Parse(music);
        var slots = Slots(doc.Root!, allMelodyNotes: true);
        if (slot < 0 || slot >= slots.Count || stanza < 1) return music;
        string typed = (text ?? "").Trim();
        bool after = typed.EndsWith('-');
        string core = string.Join(Elision, typed.Trim('-').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // «_» between letters is the elision tie typed from the keyboard («ta_im» -> «ta‿im»); «_» alone stays a note without words
        if (core != Blank) core = core.Trim('_').Replace("_", Elision.ToString());
        bool blank = core.Length == 0 || core == Blank;
        bool before = slot > 0 && LyricsOf(slots[slot - 1], stanza) is { Count: > 0 } prev && Continues(prev[^1]);

        SetLyric(slots[slot][0], stanza, new Syllable(blank ? Blank : core, Syllabic(before, after)));
        foreach (var other in slots[slot].Skip(1)) Lyrics(other).FirstOrDefault(l => l.Number == stanza).Element?.Remove();

        // The next syllable begins a word unless this one goes on into it
        if (slot + 1 < slots.Count && LyricsOf(slots[slot + 1], stanza) is { Count: > 0 } next)
        {
            bool nextGoesOn = Continues(next[^1]);
            var syllabic = Child(next[0], "syllabic");
            string value = Syllabic(!blank && after, nextGoesOn);
            if (syllabic != null) syllabic.Value = value;
            else next[0].AddFirst(new XElement(next[0].Name.Namespace + "syllabic", value));
        }
        return Serialize(doc, music);
    }

    private static string Syllabic(bool before, bool after) => (before, after) switch
    {
        (false, true) => "begin",
        (true, true) => "middle",
        (true, false) => "end",
        _ => "single",
    };

    private static bool Continues(XElement lyric) => Child(lyric, "syllabic")?.Value is "begin" or "middle";

    private static List<XElement> LyricsOf(List<XElement> slot, int stanza) =>
        slot.Select(n => Lyrics(n).FirstOrDefault(l => l.Number == stanza).Element).OfType<XElement>().ToList();

    /// <summary>Place of every note among all the <c>note</c> elements of the file (the handle <see cref="MusicXmlEdit"/> takes).</summary>
    private static Dictionary<XElement, int> NoteIndex(XElement root)
    {
        var index = new Dictionary<XElement, int>();
        int i = 0;
        foreach (var note in root.Descendants().Where(e => e.Name.LocalName == "note")) index[note] = i++;
        return index;
    }
}
