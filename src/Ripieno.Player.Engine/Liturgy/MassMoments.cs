namespace Ripieno.Player.Engine.Liturgy;

/// <summary>A part of the celebration the moments are grouped under (the order of the Roman Missal).</summary>
public enum MassPart { Introduzione, Parola, Eucaristia, Comunione, Conclusione, RitiPropri }

/// <summary>
/// One moment that can be sung or played: its name as shown, where it falls (Order, used to insert it in the right place),
/// whether the choir sings stanzas by default, and other folder names the hymn archive may use for it.
/// </summary>
public sealed record MassMoment(string Name, MassPart Part, int Order, bool Strophic, string Hint, params string[] Folders);

/// <summary>
/// Every moment of a Catholic celebration (Roman Rite, Italian Missal 2020) where the organ plays or the assembly sings
/// (6 Nov 2026, user: "prendi tutti i possibili momenti del canto della chiesa cattolica"). The proper rites of the
/// seasons and sacraments are inserted at their place in the Mass (Order), so a list built by hand stays in order.
/// </summary>
public static class MassMoments
{
    public static readonly IReadOnlyList<MassMoment> All =
    [
        // Riti di introduzione
        new("Kalenda", MassPart.RitiPropri, 5, false, "Annuncio del Natale, prima della Messa della notte"),
        new("Lucernario", MassPart.RitiPropri, 6, false, "Veglia pasquale: Lumen Christi e Preconio (Exsultet)", "Preconio", "Exsultet"),
        new("Processione delle palme", MassPart.RitiPropri, 7, true, "Domenica delle Palme: Osanna al Figlio di Davide", "Palme"),
        new("Processione delle candele", MassPart.RitiPropri, 8, true, "Presentazione del Signore (2 febbraio)", "Candelora"),
        new("Ingresso", MassPart.Introduzione, 10, true, "Canto d'ingresso"),
        // 16 Nov 2026, user: «ingresso della sposa modifica in Matrimonio» - one moment for the wedding music, old name kept as folder name
        new("Matrimonio", MassPart.RitiPropri, 11, false, "Matrimonio: ingresso della sposa e musiche per gli sposi", "Ingresso della sposa"),
        new("Aspersione", MassPart.Introduzione, 15, true, "Domenica, soprattutto nel Tempo di Pasqua: al posto dell'atto penitenziale", "Vidi aquam"),
        new("Kyrie", MassPart.Introduzione, 20, false, "Signore, pietà", "Signore pietà"),
        new("Gloria", MassPart.Introduzione, 25, false, "Domeniche (non in Avvento e Quaresima), solennità e feste"),

        // Liturgia della Parola
        new("Salmo", MassPart.Parola, 30, true, "Salmo responsoriale", "Salmi", "Salmo responsoriale"),
        new("Sequenza", MassPart.Parola, 35, true, "Pasqua e Pentecoste; facoltativa a Corpus Domini e Addolorata"),
        new("Alleluia", MassPart.Parola, 40, false, "Canto al Vangelo (non in Quaresima)", "Canto al Vangelo"),
        new("Acclamazione al Vangelo", MassPart.Parola, 41, false, "In Quaresima, al posto dell'Alleluia: Lode a te, o Cristo", "Alleluia"),
        new("Credo", MassPart.Parola, 45, false, "Professione di fede, domeniche e solennità"),
        new("Imposizione delle ceneri", MassPart.RitiPropri, 46, true, "Mercoledì delle Ceneri", "Ceneri"),
        new("Lavanda dei piedi", MassPart.RitiPropri, 46, true, "Giovedì santo", "Giovedì santo"),
        new("Invocazione dello Spirito", MassPart.RitiPropri, 46, true, "Cresima e Matrimonio: Veni Creator, prima del rito", "Spirito Santo", "Veni Creator"),
        new("Litanie dei santi", MassPart.RitiPropri, 47, false, "Veglia pasquale, Battesimo, Ordinazioni", "Litanie"),
        new("Benedizione dell'acqua", MassPart.RitiPropri, 48, false, "Veglia pasquale e Battesimo"),
        new("Dopo il battesimo", MassPart.RitiPropri, 49, true, "Acclamazione dopo il Battesimo", "Battesimo"),
        new("Dopo il consenso", MassPart.RitiPropri, 49, false, "Matrimonio: acclamazione e scambio degli anelli", "Matrimonio"),
        new("Adorazione della croce", MassPart.RitiPropri, 49, true, "Venerdì santo: Improperi, Ti adoriamo o Cristo", "Venerdì santo", "Croce"),
        new("Preghiera dei fedeli", MassPart.Parola, 50, false, "Il ritornello cantato dell'assemblea", "Preghiera universale"),

        // Liturgia eucaristica
        new("Offertorio", MassPart.Eucaristia, 60, true, "Presentazione dei doni", "Presentazione dei doni", "Offertorio"),
        new("Santo", MassPart.Eucaristia, 65, false, "Santo, santo, santo"),
        new("Mistero della fede", MassPart.Eucaristia, 70, false, "Acclamazione dopo la consacrazione", "Anamnesi"),
        new("Amen", MassPart.Eucaristia, 75, false, "Il grande Amen dopo la dossologia"),

        // Riti di comunione
        new("Padre nostro", MassPart.Comunione, 80, false, "Preghiera del Signore"),
        new("Tuo è il regno", MassPart.Comunione, 82, false, "Acclamazione dopo l'embolismo", "Padre nostro"),
        new("Agnello di Dio", MassPart.Comunione, 85, false, "Frazione del pane"),
        new("Comunione", MassPart.Comunione, 90, true, "Canto di comunione (si può aggiungere più volte)"),
        new("Dopo la comunione", MassPart.Comunione, 95, true, "Canto di ringraziamento", "Ringraziamento", "Comunione"),

        // Riti di conclusione e riti propri dopo la Messa
        new("Traslazione del Santissimo", MassPart.RitiPropri, 96, true, "Giovedì santo: Pange lingua all'altare della reposizione", "Pange lingua"),
        new("Ultimo saluto", MassPart.RitiPropri, 96, true, "Esequie: commiato del defunto", "Esequie", "Commiato"),
        new("Firma dei registri", MassPart.RitiPropri, 97, false, "Matrimonio: musica durante le firme", "Matrimonio"),
        new("Processione eucaristica", MassPart.RitiPropri, 97, true, "Corpus Domini", "Corpus Domini"),
        new("Esposizione eucaristica", MassPart.RitiPropri, 97, true, "Adorazione: O salutaris, canti di adorazione", "Adorazione"),
        new("Tantum ergo", MassPart.RitiPropri, 98, true, "Prima della benedizione eucaristica", "Adorazione"),
        new("Finale", MassPart.Conclusione, 100, true, "Canto finale o musica d'uscita", "Congedo"),
        new("Canto mariano", MassPart.Conclusione, 102, true, "Salve Regina, Regina caeli, Alma Redemptoris Mater, Ave Regina", "Mariani", "Mariano"),
        new("Al presepe", MassPart.RitiPropri, 103, true, "Natale: il Bambino portato al presepe", "Natale"),
        new("Uscita", MassPart.Conclusione, 105, false, "Musica d'organo per l'uscita (sposi, feretro: In paradisum)", "Finale"),
    ];

    private static readonly Dictionary<string, MassMoment> ByName = Names();

    private static Dictionary<string, MassMoment> Names()
    {
        var names = All.ToDictionary(m => m.Name, StringComparer.CurrentCultureIgnoreCase);
        names["Ingresso della sposa"] = names["Matrimonio"];   // renamed 16 Nov 2026: lists saved before still find it
        return names;
    }

    /// <summary>The moment called <paramref name="name"/> (case ignored), or null for a name the organist made up.</summary>
    public static MassMoment? Find(string name) => ByName.GetValueOrDefault(name.Trim());

    /// <summary>
    /// The moments whose canto is «a risposta» unless the canto says otherwise (19 Dec 2026, user): the assembly's refrain
    /// sung between parts read aloud, the Salmo responsoriale and the Preghiera dei fedeli.
    /// </summary>
    public static bool AnswersByDefault(string? moment) => moment != null && Find(moment)?.Name is "Salmo" or "Preghiera dei fedeli";

    /// <summary>Where a moment falls in the celebration; one made up by hand goes before the end.</summary>
    public static int OrderOf(string name) => Find(name)?.Order ?? 99;

    /// <summary>The folder names the hymn archive may use for this moment: its own name first.</summary>
    public static IEnumerable<string> FolderNames(string name) =>
        Find(name) is { } m ? new[] { m.Name }.Concat(m.Folders) : new[] { name.Trim() };

    /// <summary>
    /// Adds <paramref name="moment"/> to the list at its place in the celebration: after every item that comes before it
    /// or at the same point (a second Comunione goes after the first), before the first that comes after it.
    /// </summary>
    public static RepertoireItem Insert(List<RepertoireItem> items, string moment)
    {
        int order = OrderOf(moment);
        int at = items.Count;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (OrderOf(items[i].Moment) <= order) { at = i + 1; break; }
            at = i;
        }
        var item = new RepertoireItem { Moment = Find(moment)?.Name ?? moment.Trim() };
        items.Insert(at, item);
        return item;
    }

    /// <summary>
    /// Puts the list in the order of the celebration (user 6 Nov 2026: «devi fare come prevede la liturgia»): moments at
    /// the same point keep the order they had (two Comunioni). True when something moved.
    /// </summary>
    public static bool Sort(List<RepertoireItem> items)
    {
        var sorted = items.Select((item, i) => (item, i)).OrderBy(x => OrderOf(x.item.Moment)).ThenBy(x => x.i).Select(x => x.item).ToList();
        if (sorted.SequenceEqual(items)) return false;
        items.Clear();
        items.AddRange(sorted);
        return true;
    }
}
