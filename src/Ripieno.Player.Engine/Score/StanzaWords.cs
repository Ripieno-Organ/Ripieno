using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Score;

/// <summary>A stanza whose syllables do not match the notes that carry words; the message says by how many.</summary>
public sealed class StanzaWordsException(string message) : Exception(message);

/// <summary>
/// The words of a MusicXML hymn as the organist reads them in a hymn book, one stanza at a time, syllables split by
/// hyphens («Tu, quan-do ver-rai, Si-gno-re») so the slips of a scan's text recognition can be fixed by hand (6 Nov 2026).
/// The slots are the notes of the melody that carry a word in any stanza: a note without a syllable in this stanza
/// shows as <see cref="Blank"/>, so a syllable the recognition lost has a place to be typed in. Only the words of the
/// stanza written back change; notes, other stanzas and everything else in the file stay as they are.
/// </summary>
public static partial class StanzaWords
{
    /// <summary>A note of the melody with no syllable in this stanza.</summary>
    public const string Blank = "_";
    private const char Elision = '‿';   // two vowels sung on one note («glo-ria‿e»)

    /// <summary>MusicXML scores can be fixed; MIDI files keep their words as they are.</summary>
    public static bool CanEdit(string path)
    {
        if (CantoPackage.IsPackage(path)) return CantoPackage.Music(path).Extension is ".mxl" or ".musicxml" or ".xml";
        return MusicXmlSong.IsMusicXml(path);
    }

    /// <summary>Every stanza of the file at <paramref name="path"/> (a loose MusicXML or a canto package); index 0 = stanza 1.</summary>
    public static IReadOnlyList<string> Read(string path) => Read(LoadMusic(path));

    /// <summary>
    /// The stanzas that are sung: <see cref="Read(string)"/> without the lines of chord symbols written under the notes
    /// (13 Nov 2026, user: «alleluia ne ha solo una ma in liturgia me ne fa vedere 2» - the Alleluia irlandese has its
    /// chords «Fa Dom Sib…» as lyric line 2). The words editor still shows every line of the file.
    /// </summary>
    public static IReadOnlyList<string> Sung(string path)
    {
        var lines = Read(path).ToList();
        while (lines.Count > 0 && Liturgy.CantoRender.IsChordLine(lines[^1])) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>Writes the stanza back into the file at <paramref name="path"/>, replaced only when everything went right.</summary>
    public static void Write(string path, int stanza, string text) => SaveMusic(path, Write(LoadMusic(path), stanza, text));

    /// <summary>The score inside a loose MusicXML or a canto package, as bytes to read and write with the methods below.</summary>
    public static byte[] LoadMusic(string path) => CantoPackage.IsPackage(path) ? CantoPackage.Music(path).Bytes : File.ReadAllBytes(path);

    /// <summary>Puts the score back where <see cref="LoadMusic"/> found it; the old file stays until the new one is written.</summary>
    /// <remarks><paramref name="extension"/>: a new kind for a package's music; a loose file keeps the kind of its name.</remarks>
    public static void SaveMusic(string path, byte[] music, string? extension = null)
    {
        if (CantoPackage.IsPackage(path)) { CantoPackage.ReplaceMusic(path, music, extension); return; }
        Ripieno.Core.Io.SafeFile.WriteAllBytes(path, music);
    }

    /// <summary>How many notes carry words: every stanza must have this many syllables (<see cref="Blank"/> included).</summary>
    public static int NoteCount(byte[] music, bool allMelodyNotes = false) => Slots(Parse(music).Root!, allMelodyNotes).Count;

    /// <summary>The syllables in a stanza as typed, counted the way <see cref="Write(byte[], int, string, bool)"/> splits them.</summary>
    public static int SyllableCount(string text) => Split(text).Count;

    public static IReadOnlyList<string> Read(byte[] music, bool allMelodyNotes = false)
    {
        var slots = Slots(Parse(music).Root!, allMelodyNotes);
        int stanzas = slots.SelectMany(slot => slot.SelectMany(Lyrics)).Select(l => l.Number).DefaultIfEmpty(0).Max();
        var result = new List<string>();
        for (int s = 1; s <= stanzas; s++)
        {
            var text = new StringBuilder();
            foreach (var slot in slots)
            {
                // Two voices with a syllable at the same moment are one sung note: «che» + «il» = «che‿il»
                var lyrics = slot.Select(n => Lyrics(n).FirstOrDefault(l => l.Number == s).Element).OfType<XElement>().ToList();
                if (text.Length > 0 && text[^1] != '-') text.Append(' ');
                if (lyrics.Count == 0) { text.Append(Blank); continue; }
                text.Append(string.Join(Elision, lyrics.SelectMany(l => l.Elements().Where(e => e.Name.LocalName == "text")).Select(e => e.Value.Trim().Replace(' ', Elision))));
                if (Child(lyrics[^1], "syllabic")?.Value is "begin" or "middle") text.Append('-');
            }
            result.Add(text.ToString().TrimEnd('-'));
        }
        return result;
    }

    public static byte[] Write(byte[] music, int stanza, string text, bool allMelodyNotes = false)
    {
        var doc = Parse(music);
        var slots = Slots(doc.Root!, allMelodyNotes);
        var syllables = Split(text);
        if (syllables.Count != slots.Count)
            throw new StanzaWordsException(
                L.F("Nella partitura le note con parole sono {0}, nel testo della strofa {1} ci sono {2} sillabe ({3}). Separa le sillabe con il trattino e metti {4} sulle note senza sillaba.",
                    slots.Count, stanza, syllables.Count, syllables.Count > slots.Count ? L.T("troppe") : L.T("troppo poche"), Blank));
        for (int i = 0; i < slots.Count; i++)
        {
            // The whole syllable (an elision too) goes on the melody note; the others at that onset lose this stanza
            SetLyric(slots[i][0], stanza, syllables[i]);
            foreach (var other in slots[i].Skip(1)) Lyrics(other).FirstOrDefault(l => l.Number == stanza).Element?.Remove();
        }
        return Serialize(doc, music);
    }

    // ------------------------------------------------------------------ syllables

    private sealed record Syllable(string Text, string Syllabic);

    /// <summary>«Tu, quan-do ver-rai» -> Tu (single), quan (begin), do (end), ver (begin), rai, (end).</summary>
    private static List<Syllable> Split(string text)
    {
        var pieces = new List<(string Text, bool Continues)>();
        foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.StartsWith('-') && pieces.Count > 0) pieces[^1] = pieces[^1] with { Continues = true };   // «-lo» goes on the previous word
            var parts = word.Split('-');
            for (int k = 0; k < parts.Length; k++)
            {
                if (parts[k].Length == 0) continue;
                bool continues = k < parts.Length - 1 && parts.Skip(k + 1).Any(p => p.Length > 0) || word.EndsWith('-');
                pieces.Add((parts[k], continues));
            }
        }
        var result = new List<Syllable>(pieces.Count);
        for (int i = 0; i < pieces.Count; i++)
        {
            bool before = i > 0 && pieces[i - 1].Continues, after = pieces[i].Continues;
            result.Add(new Syllable(pieces[i].Text, (before, after) switch
            {
                (false, true) => "begin",
                (true, true) => "middle",
                (true, false) => "end",
                _ => "single",
            }));
        }
        return result;
    }

    private static void SetLyric(XElement note, int stanza, Syllable syllable)
    {
        var lyrics = Lyrics(note).ToList();
        var lyric = lyrics.FirstOrDefault(l => l.Number == stanza).Element;
        if (syllable.Text == Blank) { lyric?.Remove(); return; }
        XNamespace ns = note.Name.Namespace;
        if (lyric == null)
        {
            lyric = new XElement(ns + "lyric", new XAttribute("number", stanza));
            if (lyrics.FirstOrDefault(l => l.Number > stanza).Element is { } next) next.AddBeforeSelf(lyric);
            else if (lyrics.Count > 0) lyrics[^1].Element.AddAfterSelf(lyric);
            else note.Add(lyric);
        }
        lyric.Elements().Where(e => e.Name.LocalName is "syllabic" or "text" or "elision").Remove();
        var content = new List<XElement>();
        var parts = syllable.Text.Split(Elision, StringSplitOptions.RemoveEmptyEntries);
        for (int k = 0; k < parts.Length; k++)
        {
            if (k > 0) content.Add(new XElement(ns + "elision", Elision.ToString()));
            if (k == 0) content.Add(new XElement(ns + "syllabic", syllable.Syllabic));
            content.Add(new XElement(ns + "text", parts[k]));
        }
        lyric.AddFirst(content);
    }

    // ------------------------------------------------------------------ slots

    /// <summary>
    /// The notes that carry words, in the order they are sung: in the part with the most syllables (the hymn's words sit
    /// under one staff), every voice of it, ordered by bar and onset. Every voice, because the recognition puts some
    /// syllables on another voice (an upbeat, a parked note). A slot is all the notes with words at one onset: first the
    /// one with the most syllables (the melody note, it gets the words written), then the others in voice order, because
    /// a lone syllable on another voice is the second half of an elision (stanza 3 of «Te Deum»: «che» on the
    /// melody, «il» alone on voice 1 = «che‿il»; the file gives no horizontal position to tell); grace notes left out.
    /// </summary>
    private static List<List<XElement>> Slots(XElement root, bool allMelodyNotes) => SlotsAt(root, allMelodyNotes).Select(slot => slot.Notes).ToList();

    /// <summary>
    /// The slots with where they sit. <paramref name="allMelodyNotes"/> (for a reader that knows the words from the page,
    /// 6 Nov 2026): the melody's notes with no word in any stanza count too, because the recognition sometimes leaves a
    /// syllable off its note in every stanza («“Il Re-gno è qui!”» with only «“Il» and «qui!”» attached). The melody is
    /// the voice with the most notes carrying words; its rests and tied continuations are no slot.
    /// </summary>
    private static List<(int Measure, double Onset, List<XElement> Notes)> SlotsAt(XElement root, bool allMelodyNotes = false)
    {
        var best = new List<(int, double, List<XElement>)>();
        int bestWithWords = 0;
        foreach (var part in root.Elements().Where(e => e.Name.LocalName == "part"))
        {
            var all = Onsets(part).ToList();
            var withWords = all.Where(x => Lyrics(x.Note).Any()).ToList();
            if (withWords.Count == 0) continue;
            string melody = withWords.GroupBy(x => Child(x.Note, "voice")?.Value ?? "1").OrderByDescending(g => g.Count()).First().Key;
            bool Slot((int Measure, double Onset, XElement Note) x) =>
                Lyrics(x.Note).Any()
                || allMelodyNotes && (Child(x.Note, "voice")?.Value ?? "1") == melody && Child(x.Note, "rest") == null && !TiedOn(x.Note);
            var slots = all.Where(Slot)
                .GroupBy(x => (x.Measure, x.Onset)).OrderBy(g => g.Key.Measure).ThenBy(g => g.Key.Onset)
                .Select(g => (g.Key.Measure, g.Key.Onset, g.OrderByDescending(x => Lyrics(x.Note).Count()).ThenBy(x => int.TryParse(Child(x.Note, "voice")?.Value, out int v) ? v : 1)
                    .Select(x => x.Note).ToList())).ToList();
            if (withWords.Count > bestWithWords) { best = slots; bestWithWords = withWords.Count; }
        }
        return best;
    }

    /// <summary>A note that only goes on sounding the one before it (tied, not struck again).</summary>
    private static bool TiedOn(XElement note)
    {
        var ties = note.Elements().Where(e => e.Name.LocalName == "tie").Select(e => (string?)e.Attribute("type")).ToList();
        return ties.Contains("stop") && !ties.Contains("start");
    }

    /// <summary>
    /// Every note and rest of a part with its measure ordinal and onset in quarters (so parts with different divisions
    /// agree): backup/forward move the time, chord notes sound at their head's onset, grace notes are left out.
    /// </summary>
    private static IEnumerable<(int Measure, double Onset, XElement Note)> Onsets(XElement part)
    {
        int m = 0, divisions = 1;
        foreach (var measure in part.Elements().Where(e => e.Name.LocalName == "measure"))
        {
            int cursor = 0, last = 0;
            foreach (var el in measure.Elements())
            {
                switch (el.Name.LocalName)
                {
                    case "attributes":
                        if (int.TryParse(Child(el, "divisions")?.Value, out int d) && d > 0) divisions = d;
                        break;
                    case "backup": cursor -= Duration(el); break;
                    case "forward": cursor += Duration(el); break;
                    case "note":
                        if (Child(el, "grace") != null) break;
                        int onset = Child(el, "chord") != null ? last : cursor;
                        if (Child(el, "chord") == null) { last = cursor; cursor += Duration(el); }
                        yield return (m, Math.Round(onset / (double)divisions, 6), el);
                        break;
                }
            }
            m++;
        }
    }

    private static int Duration(XElement el) =>
        int.TryParse(Child(el, "duration")?.Value, out int d) ? d : 0;

    /// <summary>The lyrics of a note with their stanza number (as <see cref="MusicXmlSong"/> numbers them: the attribute, else the order).</summary>
    private static IEnumerable<(int Number, XElement Element)> Lyrics(XElement note)
    {
        int order = 0;
        foreach (var lyric in note.Elements().Where(e => e.Name.LocalName == "lyric"))
        {
            order++;
            yield return (int.TryParse((string?)lyric.Attribute("number"), out int n) && n > 0 ? n : order, lyric);
        }
    }

    private static XElement? Child(XElement el, string name) => el.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    // ------------------------------------------------------------------ files

    private static bool Compressed(byte[] bytes) => bytes.Length > 1 && bytes[0] == 'P' && bytes[1] == 'K';

    internal static XDocument Parse(byte[] music)
    {
        if (!Compressed(music))
        {
            using var ms = new MemoryStream(music);
            return Check(XDocument.Load(ms, LoadOptions.PreserveWhitespace));
        }
        using var zip = new ZipArchive(new MemoryStream(music), ZipArchiveMode.Read);
        using var s = MusicXmlSong.RootEntry(zip).Open();
        return Check(XDocument.Load(s, LoadOptions.PreserveWhitespace));
    }

    private static XDocument Check(XDocument doc) =>
        doc.Root?.Name.LocalName == "score-partwise" ? doc : throw new InvalidDataException(L.T("Non è una partitura MusicXML (score-partwise)."));

    /// <summary>The score again in the same form it came in: a compressed .mxl keeps every other entry it had.</summary>
    internal static byte[] Serialize(XDocument doc, byte[] original)
    {
        using var output = new MemoryStream();
        if (!Compressed(original))
        {
            doc.Save(output, SaveOptions.DisableFormatting);
            return output.ToArray();
        }
        using (var source = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            string root = MusicXmlSong.RootEntry(source).FullName;
            foreach (var entry in source.Entries)
            {
                using var w = target.CreateEntry(entry.FullName, CompressionLevel.Optimal).Open();
                if (entry.FullName == root) doc.Save(w, SaveOptions.DisableFormatting);
                else
                {
                    using var r = entry.Open();
                    r.CopyTo(w);
                }
            }
        }
        return output.ToArray();
    }
}
