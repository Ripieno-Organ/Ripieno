namespace Ripieno.Player.Views;

/// <summary>
/// The stanzas' box without its drawing (5 Nov 2026, user: where do I read the stanzas to decide which to sing?): how many
/// columns, the texts, and which stanzas are left out once «Fatto» is touched. ONE source for the WPF box
/// (Views/StanzaChooser.cs) and the Avalonia one (src/Ripieno.Avalonia/Pages/StanzaChooser.cs).
/// </summary>
public static class StanzaChoice
{
    /// <summary>Columns instead of a long list, so every stanza fits the screen without scrolling.</summary>
    public static int Columns(int stanzas) => stanzas <= 2 ? stanzas : stanzas <= 6 ? 3 : 4;

    /// <summary>The width of a column of stanzas.</summary>
    public const double ColumnWidth = 380;

    public static string Title(string canto) => L.F("Strofe · {0}", canto);

    public static string Explanation => L.T("Accesa = si canta. Tocca una strofa per toglierla o rimetterla: ne resta sempre almeno una; quelle tolte restano per «Ancora una strofa».");

    /// <summary>The text of stanza <paramref name="index"/> (0-based) on its button.</summary>
    public static string Label(int index, string stanza) => $"{index + 1}.  {stanza}";

    /// <summary>The stanzas (1-based) left out: those not lit; at least the first one is always sung.</summary>
    public static List<int> Skipped(IReadOnlyList<bool> sung)
    {
        var result = Enumerable.Range(1, sung.Count).Where(k => !sung[k - 1]).ToList();
        if (result.Count == sung.Count && result.Count > 0) result.RemoveAt(0);
        return result;
    }
}
