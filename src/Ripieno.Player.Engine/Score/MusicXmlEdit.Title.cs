using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

public static partial class MusicXmlEdit
{
    /// <summary>
    /// The title written on the score becomes <paramref name="title"/> (17 Dec 2026, user: a canto called «Veni, veni»
    /// opened in the Editor partiture as «14 e 15», the name of the PDF it was imported from). The canto's name is the one
    /// owner of the title; the score's own is kept only when it says the same words (a file name cannot hold «?» or «:»,
    /// and the printed capitals may stay).
    /// </summary>
    public static byte[] SetTitle(byte[] music, string title)
    {
        title = title.Trim();
        if (title.Length == 0) return music;
        var doc = StanzaWords.Parse(music);
        var root = doc.Root!;
        var work = Child(root, "work");
        var workTitle = work == null ? null : Child(work, "work-title");
        var movement = Child(root, "movement-title");
        var credits = root.Elements().Where(e => e.Name.LocalName == "credit").ToList();
        var titleCredit = credits.Where(c => Child(c, "credit-type")?.Value.Trim() == "title").Select(c => Child(c, "credit-words")).FirstOrDefault(w => w != null);
        // The same order the Editor partiture reads them in (MusicXmlReader)
        string old = (workTitle ?? titleCredit ?? movement)?.Value.Trim() ?? "";
        if (Words(old) == Words(title) && (titleCredit == null || Words(titleCredit.Value) == Words(title))) return music;

        if (work == null) root.AddFirst(work = new XElement(root.Name.Namespace + "work"));
        if (workTitle == null)
        {
            workTitle = new XElement(root.Name.Namespace + "work-title");
            if (Child(work, "work-number") is { } number) number.AddAfterSelf(workTitle); else work.AddFirst(workTitle);
        }
        workTitle.Value = title;
        if (titleCredit != null) titleCredit.Value = title;
        // The old title written elsewhere too (as the piece's movement, or printed with no kind) would stay on the page
        if (old.Length == 0) return StanzaWords.Serialize(doc, music);
        if (movement != null && movement.Value.Trim() == old) movement.Value = title;
        foreach (var words in credits.Where(c => Child(c, "credit-type") == null).Select(c => Child(c, "credit-words")))
            if (words != null && words.Value.Trim() == old) words.Value = title;
        return StanzaWords.Serialize(doc, music);
    }

    /// <summary>The letters and digits only, to tell whether two titles say the same.</summary>
    private static string Words(string title) => new string(title.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
