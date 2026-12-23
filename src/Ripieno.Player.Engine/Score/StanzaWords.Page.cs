using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// The words written from a reading of the page itself (10 Nov 2026): every syllable comes with the bar and the beat of
/// the note it is printed under, so nothing of the words the file had before is needed, and they are all replaced.
/// </summary>
public static partial class StanzaWords
{
    /// <summary>A syllable read on the page: the note it is printed under (bar ordinal and column of the bar, see <see cref="PageNote"/>), its stanza, whether its word goes on.</summary>
    internal readonly record struct PageSyllable(int Measure, int Column, int Stanza, string Text, bool Continues);

    /// <summary>
    /// A place of the file where a syllable can be sung, as the page shows it: the bar (ordinal), the column of the bar
    /// (the notes printed one above the other, counted left to right) and how far from the start of its bar the column
    /// stands (<c>default-x</c>, in tenths of a staff space).
    /// </summary>
    internal readonly record struct PageNote(int Measure, int Column, float X);

    /// <summary>
    /// The struck notes of one staff of a part (0-based part, 1-based staff inside it) gathered in columns, by where the
    /// file says they are printed and not by when they sound: when the rhythm of a voice was misread, two notes printed apart
    /// may fall on the same beat, and a syllable under the second would have no note of its own («fat-to‿or-mai,» lost
    /// «mai,»). Each column gives the note that carries the words: of the first voice that strikes there.
    /// </summary>
    private static List<(PageNote Place, XElement Note)> Columns(XElement root, int part, int staff)
    {
        var result = new List<(PageNote, XElement)>();
        var parts = root.Elements().Where(e => e.Name.LocalName == "part").ToList();
        if (part < 0 || part >= parts.Count) return result;
        const float SameColumn = 8;   // tenths: less than a note head
        var notes = Onsets(parts[part])
            .Where(x => Child(x.Note, "rest") == null && !TiedOn(x.Note) && x.Note.Attribute("default-x") != null
                        && (int.TryParse(Child(x.Note, "staff")?.Value, out int s) ? s : 1) == staff)
            .Select(x => (x.Measure, X: (float)x.Note.Attribute("default-x")!, Voice: int.TryParse(Child(x.Note, "voice")?.Value, out int v) ? v : 1, x.Note));
        foreach (var measure in notes.GroupBy(x => x.Measure))
        {
            var column = new List<(float X, int Voice, XElement Note)>();
            int index = 0;
            void Close()
            {
                if (column.Count == 0) return;
                var first = column.MinBy(n => n.Voice);
                result.Add((new PageNote(measure.Key, index++, column[0].X), first.Note));
                column.Clear();
            }
            foreach (var n in measure.OrderBy(x => x.X))
            {
                if (column.Count > 0 && n.X - column[0].X > SameColumn) Close();
                column.Add((n.X, n.Voice, n.Note));
            }
            Close();
        }
        return result;
    }

    /// <summary>Where a syllable can be sung on that staff, in order (the notes the file gives no position for are left out).</summary>
    internal static IReadOnlyList<PageNote> PageNotes(byte[] music, int part, int staff) =>
        Columns(Parse(music).Root!, part, staff).Select(c => c.Place).ToList();

    /// <summary>How wide the file says every bar is printed (tenths of a staff space; 0 when it does not say), in order.</summary>
    internal static IReadOnlyList<float> MeasureWidths(byte[] music) =>
        Parse(music).Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "part")?.Elements().Where(e => e.Name.LocalName == "measure")
            .Select(m => (float?)m.Attribute("width") ?? 0f).ToList() ?? [];

    /// <summary>
    /// Replaces every word of the file with <paramref name="syllables"/>, each on its note of the given staff. Returns the
    /// new file and how many syllables found no note (none when they were placed on <see cref="PageNotes"/>).
    /// </summary>
    internal static (byte[] Music, int Unplaced) WritePage(byte[] music, int part, int staff, IReadOnlyList<PageSyllable> syllables) =>
        WritePage(music, [(part, staff, syllables)]);

    /// <summary>The same with words on more than one staff (a voice with its words and a melody in the keyboard staff with its own).</summary>
    internal static (byte[] Music, int Unplaced) WritePage(byte[] music, IReadOnlyList<(int Part, int Staff, IReadOnlyList<PageSyllable> Syllables)> staves)
    {
        var doc = Parse(music);
        var columns = staves.Select(s => Columns(doc.Root!, s.Part, s.Staff).ToDictionary(c => (c.Place.Measure, c.Place.Column), c => c.Note)).ToList();
        doc.Root!.Descendants().Where(e => e.Name.LocalName == "lyric").ToList().ForEach(e => e.Remove());
        int unplaced = 0;
        for (int i = 0; i < staves.Count; i++)
            foreach (var stanza in staves[i].Syllables.GroupBy(s => s.Stanza))
            {
                bool before = false;
                foreach (var s in stanza.OrderBy(s => s.Measure).ThenBy(s => s.Column))
                {
                    if (columns[i].TryGetValue((s.Measure, s.Column), out var note)) SetLyric(note, s.Stanza, new Syllable(s.Text, Syllabic(before, s.Continues)));
                    else unplaced++;
                    before = s.Continues;
                }
            }
        return (Serialize(doc, music), unplaced);
    }
}
