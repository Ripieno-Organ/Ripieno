namespace Ripieno.Player.Services;

/// <summary>
/// «Cerca» (18 Dec 2026, user: «una casella dove scrivo la descrizione anche solo una parte e lui filtra in tutte le
/// cartelle»; «deve essere un punto unico la ricerca»): the ONE owner of how a piece is found by its name and of the words
/// of the box. Read by the song bar's picker (<c>TouchFilePicker</c>, with <see cref="Ripieno.Player.Views.PieceFolders"/>),
/// by the «Canti» page and by «Scegli canto…» of the Liturgia and of «Prove»; the box itself is <c>Pages/SearchBox</c>.
/// Every word typed must be in the name, in any order, without minding capitals or accents («allein hoh» finds
/// «Allein Gott in der Höh'»); the search looks in every folder below where it starts, not only in the one open.
/// </summary>
public static class PieceSearch
{
    private const System.Globalization.CompareOptions Loose =
        System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;

    /// <summary>The words of what was typed; none = no search (the folders are shown as usual).</summary>
    public static string[] Words(string? typed) =>
        (typed ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>True when every word is inside <paramref name="name"/>.</summary>
    public static bool Matches(string name, string[] words)
    {
        var compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        foreach (string w in words)
            if (compare.IndexOf(name, w, Loose) < 0) return false;
        return true;
    }

    /// <summary>The faint words inside the empty box: a piece of music, or any other file (organs, archives…).</summary>
    public static string Placeholder(bool music) => music ? L.T("Cerca un brano: anche una parte del nome") : L.T("Cerca un file: anche una parte del nome");

    /// <summary>The box's tooltip.</summary>
    public static string Tip => L.T("Bastano alcune lettere del nome, anche di parole diverse: cerca in tutte le cartelle, non solo in quella aperta. Svuota la casella per rivedere le cartelle.");

    /// <summary>While a slow search runs.</summary>
    public static string Searching => L.T("Cerco…");

    /// <summary>Nothing found.</summary>
    public static string NoneFound(string typed, bool music = true) =>
        music ? L.F("Nessun brano con «{0}» nel nome.", typed.Trim()) : L.F("Nessun file con «{0}» nel nome.", typed.Trim());

    /// <summary>The heading over what was found.</summary>
    public static string FoundHeading(int count) => L.F("Trovati ({0})", count);

    /// <summary>Nowhere to look (the PC's places with no song archive, a server alone).</summary>
    public static string NowhereToLook => L.T("Entra in una cartella (o nell'archivio dei canti) per cercarci dentro.");
}
