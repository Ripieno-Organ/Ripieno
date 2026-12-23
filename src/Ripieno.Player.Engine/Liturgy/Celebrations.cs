namespace Ripieno.Player.Engine.Liturgy;

/// <summary>A kind of celebration a new repertoire starts from: its name, group on the chooser, a hint and the sung moments in order.</summary>
public sealed record Celebration(string Name, string Group, string Hint, IReadOnlyList<string> Moments);

/// <summary>
/// The usual celebrations of an Italian parish (6 Nov 2026, user: "facciamo delle messe da scegliere, tipo ordinaria, di
/// Natale..."), each with the moments usually sung, following the Roman Missal (Italian edition 2020) and the rituals:
/// no Gloria in Advent and Lent, no Alleluia in Lent, sprinkling instead of the Kyrie at Easter, the proper rites of the
/// Holy Week and of the sacraments. The organist then adds or removes moments for the parish's custom.
/// </summary>
public static class Celebrations
{
    private const string Domeniche = "Domeniche e feste", Tempi = "Tempi forti", Santa = "Settimana santa", Riti = "Sacramenti e altri riti";

    private static readonly string[] Eucharist = ["Offertorio", "Santo", "Mistero della fede", "Padre nostro", "Agnello di Dio", "Comunione"];

    private static string[] Mass(string[] opening, string[] word, string[] after, params string[] end) =>
        [.. opening, .. word, .. Eucharist, .. after, .. end];

    public static readonly IReadOnlyList<Celebration> All =
    [
        new("Domenica", Domeniche, "Domenica del Tempo Ordinario",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Alleluia"], [], "Finale")),
        new("Solennità", Domeniche, "Solennità e grandi feste: tutto cantato, con Credo, Amen e Tuo è il regno",
            ["Ingresso", "Kyrie", "Gloria", "Salmo", "Alleluia", "Credo", "Offertorio", "Santo", "Mistero della fede", "Amen",
             "Padre nostro", "Tuo è il regno", "Agnello di Dio", "Comunione", "Dopo la comunione", "Finale"]),
        new("Messa feriale", Domeniche, "Giorno feriale: pochi canti",
            ["Ingresso", "Salmo", "Alleluia", "Santo", "Agnello di Dio", "Comunione", "Finale"]),
        new("Festa mariana", Domeniche, "Solennità e feste della Madonna",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Alleluia"], ["Dopo la comunione"], "Canto mariano")),
        new("Corpus Domini", Domeniche, "Con la sequenza e la processione eucaristica",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Sequenza", "Alleluia"], ["Dopo la comunione"],
                "Processione eucaristica", "Tantum ergo", "Finale")),
        new("Presentazione del Signore", Domeniche, "2 febbraio, Candelora: processione con le candele",
            Mass(["Processione delle candele", "Gloria"], ["Salmo", "Alleluia"], [], "Finale")),

        new("Avvento", Tempi, "Senza Gloria",
            Mass(["Ingresso", "Kyrie"], ["Salmo", "Alleluia"], [], "Finale")),
        new("Natale (notte)", Tempi, "Messa della notte: Kalenda, Gloria, il Bambino al presepe",
            Mass(["Kalenda", "Ingresso", "Kyrie", "Gloria"], ["Salmo", "Alleluia"], ["Dopo la comunione"], "Al presepe", "Finale")),
        new("Natale (giorno)", Tempi, "Natale e tempo di Natale",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Alleluia"], ["Dopo la comunione"], "Finale")),
        new("Quaresima", Tempi, "Senza Gloria e senza Alleluia: Acclamazione al Vangelo",
            Mass(["Ingresso", "Kyrie"], ["Salmo", "Acclamazione al Vangelo"], [], "Finale")),
        new("Mercoledì delle Ceneri", Tempi, "Imposizione delle ceneri dopo l'omelia, senza atto penitenziale",
            Mass(["Ingresso"], ["Salmo", "Acclamazione al Vangelo", "Imposizione delle ceneri"], [])),
        new("Pasqua", Tempi, "Domenica di Pasqua: aspersione, sequenza Victimae paschali",
            Mass(["Ingresso", "Aspersione", "Gloria"], ["Salmo", "Sequenza", "Alleluia"], ["Dopo la comunione"], "Finale", "Canto mariano")),
        new("Tempo di Pasqua", Tempi, "Domeniche di Pasqua: aspersione al posto del Kyrie, Regina caeli",
            Mass(["Ingresso", "Aspersione", "Gloria"], ["Salmo", "Alleluia"], [], "Finale")),
        new("Pentecoste", Tempi, "Con la sequenza Veni Sancte Spiritus",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Sequenza", "Alleluia"], ["Dopo la comunione"], "Finale")),

        new("Domenica delle Palme", Santa, "Processione con le palme, poi la Passione",
            Mass(["Processione delle palme", "Ingresso"], ["Salmo", "Acclamazione al Vangelo"], [], "Finale")),
        new("Giovedì santo", Santa, "Messa in Cena Domini: Gloria con le campane, lavanda dei piedi, traslazione",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Acclamazione al Vangelo", "Lavanda dei piedi"], [], "Traslazione del Santissimo")),
        new("Venerdì santo", Santa, "Passione del Signore: niente Messa, l'organo solo per sostenere il canto",
            ["Salmo", "Acclamazione al Vangelo", "Adorazione della croce", "Comunione"]),
        new("Veglia pasquale", Santa, "Lucernario, Gloria, Alleluia solenne, liturgia battesimale",
            ["Lucernario", "Salmo", "Gloria", "Alleluia", "Litanie dei santi", "Benedizione dell'acqua", "Aspersione",
             "Offertorio", "Santo", "Mistero della fede", "Padre nostro", "Agnello di Dio", "Comunione", "Finale", "Canto mariano"]),

        new("Matrimonio", Riti, "Ingresso della sposa, Veni Creator, firme, uscita degli sposi",
            Mass(["Matrimonio", "Gloria"], ["Salmo", "Alleluia", "Invocazione dello Spirito", "Dopo il consenso"],
                ["Dopo la comunione"], "Firma dei registri", "Uscita")),
        new("Esequie", Riti, "Funerale: ultimo saluto e uscita (In paradisum)",
            Mass(["Ingresso"], ["Salmo", "Alleluia"], [], "Ultimo saluto", "Uscita")),
        new("Battesimo", Riti, "Battesimo nella Messa: litanie, benedizione dell'acqua, acclamazione",
            Mass(["Ingresso", "Gloria"], ["Salmo", "Alleluia", "Litanie dei santi", "Benedizione dell'acqua", "Dopo il battesimo"], [], "Finale")),
        new("Prima Comunione", Riti, "Con il canto di ringraziamento",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Alleluia"], ["Dopo la comunione"], "Finale")),
        new("Cresima", Riti, "Veni Creator prima dell'imposizione delle mani",
            Mass(["Ingresso", "Kyrie", "Gloria"], ["Salmo", "Alleluia", "Invocazione dello Spirito"], ["Dopo la comunione"], "Finale")),
        new("Adorazione eucaristica", Riti, "Esposizione, canti, Tantum ergo e benedizione (non è una Messa)",
            ["Esposizione eucaristica", "Tantum ergo", "Finale"]),
        new("Vuota", Riti, "Nessun momento: li aggiungi tu", []),
    ];

    /// <summary>The groups in the order the chooser shows them.</summary>
    public static IReadOnlyList<string> Groups { get; } = [Domeniche, Tempi, Santa, Riti];

    public static Celebration? Find(string name) =>
        All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase));

    // ------------------------------------------------------------------ well defined celebrations (user 6 Nov 2026:
    // «le celebrazioni devono essere ben definite», Kalenda three times in a Sunday Mass was possible)

    /// <summary>What every Mass may add to its usual moments; Gloria and Alleluia never: they depend on the season.</summary>
    private static readonly string[] MassExtras =
        ["Aspersione", "Kyrie", "Credo", "Preghiera dei fedeli", "Amen", "Tuo è il regno", "Dopo la comunione", "Finale", "Canto mariano", "Uscita"];

    /// <summary>The celebration of a repertoire; the ones made before 6 Nov 2026 by their name, else a Sunday.</summary>
    public static Celebration Of(Repertoire repertoire) =>
        Find(repertoire.Celebration ?? "") ?? Find(repertoire.Name) ?? All[0];

    /// <summary>The moments that may be added to <paramref name="celebration"/> besides its own.</summary>
    public static IReadOnlyList<string> Extras(Celebration celebration)
    {
        bool mass = celebration.Moments.Contains("Santo");
        if (!mass)
            return celebration.Name switch
            {
                "Venerdì santo" => ["Preghiera dei fedeli", "Dopo la comunione"],
                "Adorazione eucaristica" => ["Canto mariano", "Uscita"],
                _ => [],
            };
        var extras = MassExtras.AsEnumerable();
        // the sprinkling is a Sunday rite; on Ash Wednesday the ashes take the place of the penitential act
        if (celebration.Name is "Messa feriale" or "Esequie" or "Mercoledì delle Ceneri") extras = extras.Where(m => m != "Aspersione");
        if (celebration.Name == "Mercoledì delle Ceneri") extras = extras.Where(m => m != "Kyrie");
        // the Vigil has no penitential act (the Gloria follows the readings) and the baptismal promises take the Credo's place
        if (celebration.Name == "Veglia pasquale") extras = extras.Where(m => m is not ("Kyrie" or "Credo"));
        return extras.ToList();
    }

    /// <summary>A moment that belongs to <paramref name="celebration"/>: its own, its extras, or one named by the organist.</summary>
    public static bool Allows(Celebration celebration, string moment) =>
        celebration.Name == "Vuota" || MassMoments.Find(moment) is not { } m
        || celebration.Moments.Contains(m.Name) || Extras(celebration).Contains(m.Name);

    /// <summary>Only the Comunione may be sung more than once.</summary>
    public static bool Repeatable(string moment) => MassMoments.Find(moment)?.Name == "Comunione";

    public static bool CanAdd(Celebration celebration, IReadOnlyList<RepertoireItem> items, string moment) =>
        Allows(celebration, moment) && (Repeatable(moment) || !items.Any(i => Same(i.Moment, moment)));

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Sets a list right: moments without a song that do not belong to the celebration or come twice go away (a moment
    /// with its song stays: the organist chose it), then the order of the liturgy. True when something changed.
    /// </summary>
    public static bool Tidy(Celebration celebration, List<RepertoireItem> items)
    {
        bool changed = false;
        var kept = new List<RepertoireItem>();
        foreach (var item in items)
        {
            bool song = !string.IsNullOrEmpty(item.Path);
            var twin = Repeatable(item.Moment) ? null : kept.FirstOrDefault(k => Same(k.Moment, item.Moment));
            if (!song && (!Allows(celebration, item.Moment) || twin != null)) { changed = true; continue; }
            if (song && twin != null && string.IsNullOrEmpty(twin.Path)) { kept[kept.IndexOf(twin)] = item; changed = true; continue; }
            kept.Add(item);
        }
        if (changed) { items.Clear(); items.AddRange(kept); }
        return MassMoments.Sort(items) | changed;
    }

    /// <summary>
    /// The repertoire becomes a <paramref name="celebration"/>: its moments are that celebration's, and the songs already
    /// chosen go to the same moment there. Returns the moments with a song that the new celebration has not.
    /// </summary>
    public static IReadOnlyList<string> ChangeTo(Repertoire repertoire, Celebration celebration)
    {
        var old = repertoire.Items.ToList();
        var items = new List<RepertoireItem>();
        foreach (string moment in celebration.Moments)
        {
            var same = old.FirstOrDefault(i => Same(i.Moment, moment) && !string.IsNullOrEmpty(i.Path));
            if (same != null) old.Remove(same);
            items.Add(same ?? new RepertoireItem { Moment = moment });
        }
        var lost = new List<string>();
        foreach (var item in old.Where(i => !string.IsNullOrEmpty(i.Path)))
        {
            if (CanAdd(celebration, items, item.Moment)) items.Add(item);
            else lost.Add(item.Moment);
        }
        MassMoments.Sort(items);
        repertoire.Items = items;
        repertoire.Celebration = celebration.Name;
        return lost;
    }

    /// <summary>A new repertoire with the moments of <paramref name="celebration"/>, all empty.</summary>
    public static Repertoire NewRepertoire(string name, Celebration celebration) => new()
    {
        Name = name,
        Celebration = celebration.Name,
        Items = celebration.Moments.Select(m => new RepertoireItem { Moment = m }).ToList(),
    };
}
