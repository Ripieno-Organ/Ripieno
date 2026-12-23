using System.Text.RegularExpressions;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// What catalogues a piece beyond its title (19 Dec 2026, user: «se uno importa Mozart o altri ci sia la possibilità di
/// catalogare con più informazioni possibili e che le ricerche siano fatte … su tutti i campi»): composer, form (Corale,
/// Preludio e fuga, Toccata…), collection (Orgelbüchlein…), catalogue number (BWV 565, K. 594, Op. 37…) and free labels.
/// Written in the canto (<see cref="Canto.Card"/>); what the canto leaves empty is read off the title
/// (<see cref="Recognise"/>), so a piece never catalogued by hand is found all the same. The ONE owner of these fields.
/// </summary>
public sealed partial record PieceCard(string Composer = "", string Form = "", string Collection = "", string Catalogue = "", IReadOnlyList<string>? Labels = null)
{
    public static readonly PieceCard Empty = new();

    public IReadOnlyList<string> Labels { get; init; } = Labels ?? [];

    /// <summary>The fields in the order they are shown and asked, with their Italian names (shown through L.T).</summary>
    public static readonly IReadOnlyList<string> FieldNames = ["Compositore", "Forma", "Raccolta", "Catalogo", "Etichette"];

    /// <summary>A field by its place in <see cref="FieldNames"/> (the labels joined by commas).</summary>
    public string Field(int index) => index switch { 0 => Composer, 1 => Form, 2 => Collection, 3 => Catalogue, _ => string.Join(", ", Labels) };

    /// <summary>This card with one field written (the labels split at the commas).</summary>
    public PieceCard With(int index, string value)
    {
        value = value.Trim();
        return index switch
        {
            0 => this with { Composer = value },
            1 => this with { Form = value },
            2 => this with { Collection = value },
            3 => this with { Catalogue = value },
            _ => this with { Labels = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList() },
        };
    }

    /// <summary>This card, each empty field taken from <paramref name="other"/> (what was written wins over what was recognised).</summary>
    public PieceCard Or(PieceCard other) => new(
        Composer.Length > 0 ? Composer : other.Composer, Form.Length > 0 ? Form : other.Form,
        Collection.Length > 0 ? Collection : other.Collection, Catalogue.Length > 0 ? Catalogue : other.Catalogue,
        Labels.Count > 0 ? Labels : other.Labels);

    /// <summary>
    /// The label that sends a confirmed canto back among those «Da sistemare» (21 Dec 2026, user: «l'opzione che riporta il
    /// canto da confermato a invece da confermare perché c'è qualcosa da rivedere»): the canto keeps everything set up in it,
    /// the Canti page lists it with the files still to set up until it is confirmed again. A label like the others, so
    /// «Cerca» finds it too.
    /// </summary>
    public const string ToFixLabel = "Da sistemare";

    /// <summary>The canto is marked <see cref="ToFixLabel"/>.</summary>
    public bool ToFix => Labels.Any(IsToFix);

    /// <summary>This card with the <see cref="ToFixLabel"/> mark put on or taken off, the other labels kept.</summary>
    public PieceCard WithToFix(bool on) =>
        this with { Labels = on ? (ToFix ? Labels : [.. Labels, ToFixLabel]) : Labels.Where(l => !IsToFix(l)).ToList() };

    private static bool IsToFix(string label) => string.Equals(label.Trim(), ToFixLabel, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Everything in the card as one text, for «Cerca».</summary>
    public string Words => string.Join(" ", new[] { Composer, Form, Collection, Catalogue }.Concat(Labels).Where(w => w.Length > 0));

    /// <summary>
    /// What a title says by itself: «Bach, Ach Gott und Herr BWV 693» gives the composer before the comma and the
    /// catalogue number; for Bach's organ works the number gives the form and the collection too. Nothing is guessed
    /// beyond that: an empty field stays empty.
    /// </summary>
    public static PieceCard Recognise(string title)
    {
        string composer = "";
        int comma = title.IndexOf(',');
        // «Surname, title»: one to three words before the first comma, none of them a number
        if (comma > 1 && title[..comma].Trim() is { } before && before.Split(' ').Length <= 3 && !before.Any(char.IsDigit)) composer = before;
        string catalogue = "", form = "", collection = "";
        if (CatalogueNumber().Match(title) is { Success: true } m)
        {
            string kind = m.Groups[1].Value.TrimEnd('.').ToUpperInvariant() switch
            {
                "BWV" => "BWV", "BUXWV" => "BuxWV", "HWV" => "HWV", "KV" or "K" => "K.", "HOB" => "Hob.", "OP" => "Op.", "SWV" => "SWV", "TWV" => "TWV",
                var other => other,
            };
            catalogue = $"{kind} {m.Groups[2].Value}";
            if (kind == "BWV" && int.TryParse(m.Groups[2].Value, out int bwv))
            {
                if (composer.Length == 0) composer = "Bach";
                (form, collection) = Bach(bwv);
            }
            else if (kind == "BuxWV" && composer.Length == 0) composer = "Buxtehude";
            else if (kind == "HWV" && composer.Length == 0) composer = "Händel";
        }
        return new PieceCard(composer, form, collection, catalogue);
    }

    [GeneratedRegex(@"\b(BWV|BuxWV|HWV|KV|K\.|Hob\.?|Op\.?|SWV|TWV)\s*(\d+[a-z]?)", RegexOptions.IgnoreCase)]
    private static partial Regex CatalogueNumber();

    /// <summary>Form and collection of Bach's organ works by BWV number (the Schmieder catalogue's own groups).</summary>
    private static (string Form, string Collection) Bach(int bwv) => bwv switch
    {
        >= 525 and <= 530 => ("Sonata a tre", "Sonate a tre"),
        >= 531 and <= 552 => ("Preludio e fuga", ""),
        >= 553 and <= 560 => ("Preludio e fuga", "Otto piccoli preludi e fughe"),
        >= 561 and <= 563 => ("Fantasia", ""),
        >= 564 and <= 566 => ("Toccata", ""),
        >= 567 and <= 569 => ("Preludio", ""),
        >= 570 and <= 573 => ("Fantasia", ""),
        >= 574 and <= 581 => ("Fuga", ""),
        582 => ("Passacaglia", ""),
        >= 583 and <= 591 => ("Pezzo libero", ""),
        >= 592 and <= 597 => ("Concerto", "Concerti trascritti"),
        598 => ("Esercizio di pedale", ""),
        >= 599 and <= 644 => ("Corale", "Orgelbüchlein"),
        >= 645 and <= 650 => ("Corale", "Corali Schübler"),
        >= 651 and <= 668 => ("Corale", "Corali di Lipsia"),
        >= 669 and <= 689 => ("Corale", "Clavier-Übung III"),
        >= 690 and <= 713 => ("Corale", "Corali Kirnberger"),
        >= 714 and <= 765 => ("Corale", ""),
        >= 766 and <= 771 => ("Partita su corale", ""),
        >= 802 and <= 805 => ("Duetto", "Clavier-Übung III"),
        1080 => ("Fuga", "L'arte della fuga"),
        >= 1090 and <= 1120 => ("Corale", "Corali Neumeister"),
        _ => ("", ""),
    };
}
