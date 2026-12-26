using System.Text.RegularExpressions;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Abbellimenti scritti come testo: "si do", "fa#4 sol4", "do+mi" (accordo).
/// Nomi italiani (do re mi fa sol la si) o lettere (C D E F G A B); alterazioni # b x bb;
/// senza ottava si prende quella piu' vicina alla nota precedente.
/// </summary>
public static class GraceText
{
    static readonly string[] Names = { "do", "re", "mi", "fa", "sol", "la", "si" };
    static readonly Regex Token = new(@"^(do|re|mi|fa|sol|la|si|[a-g])(##|#|x|bb|b)?(\d)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Format(IEnumerable<MusicEvent> graces) =>
        string.Join(" ", graces.Select(g => string.Join("+", g.Notes.Select(n => Name(n.Pitch)))));

    static string Name(Pitch p)
    {
        string acc = p.Alter switch { 1 => "#", 2 => "x", -1 => "b", -2 => "bb", _ => "" };
        return $"{L.Pick(Names[p.Step], Pitch.Letters[p.Step].ToString().ToLowerInvariant())}{acc}{p.Octave}";
    }

    /// <summary>Restituisce null (con il messaggio in <paramref name="error"/>) se il testo non e' valido.</summary>
    public static List<MusicEvent>? Parse(string text, int referenceDiatonic, int key, DurationType type, bool slash, out string error)
    {
        error = "";
        var res = new List<MusicEvent>();
        int refD = referenceDiatonic;
        var groups = text.Replace("♯", "#").Replace("♭", "b").Replace("𝄪", "x").Replace("𝄫", "bb")
            .Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var grp in groups)
        {
            var ev = new MusicEvent { Type = type, Slash = slash };
            int chordRef = refD;
            foreach (var tok in grp.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                var m = Token.Match(tok.Trim());
                if (!m.Success) { error = L.F("Nota non riconosciuta: «{0}»", tok); return null; }
                string name = m.Groups[1].Value.ToLowerInvariant();
                int step = name.Length == 1 ? "cdefgab".IndexOf(name[0]) : Array.IndexOf(Names, name);
                int alter = m.Groups[2].Value.ToLowerInvariant() switch
                {
                    "#" => 1, "##" or "x" => 2, "b" => -1, "bb" => -2, _ => Pitch.KeyAlter(key, step),
                };
                int d;
                if (m.Groups[3].Success) d = int.Parse(m.Groups[3].Value) * 7 + step;
                else
                {
                    // ottava piu' vicina alla nota di riferimento
                    int o = (int)Math.Floor(chordRef / 7.0);
                    d = new[] { o - 1, o, o + 1 }.Select(x => x * 7 + step).OrderBy(x => Math.Abs(x - chordRef)).First();
                }
                ev.Notes.Add(new Note { Pitch = Pitch.FromDiatonic(d, alter) });
                chordRef = d;
            }
            ev.Notes.Sort((a, b) => a.Pitch.Diatonic.CompareTo(b.Pitch.Diatonic));
            refD = ev.Notes[0].Pitch.Diatonic;
            res.Add(ev);
        }
        return res;
    }
}
