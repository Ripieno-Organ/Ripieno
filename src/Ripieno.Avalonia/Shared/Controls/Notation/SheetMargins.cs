namespace Ripieno.Player.Controls.Notation;

/// <summary>
/// The room above the first staff and below the last one (or its words), in staff spaces. The usual margins hold most
/// scores; one whose notes, stems, rests or beams were drawn past the edge of its row, where they are cut, gets what it
/// really needs and no more (24 Dec 2026, user: the book of two pages cut the high notes of the first staff).
/// </summary>
public readonly record struct SheetMargins(double Top, double Bottom)
{
    /// <summary>Tight (4 Nov 2026, the user: "avvicina i righi per vedere tutto"): every staff must fit the stand, even a hymn of five staves.</summary>
    public static readonly SheetMargins Usual = new(3.2, 4.0);

    /// <summary>Air left between the outermost ink and the edge.</summary>
    private const double Air = 0.4;

    /// <summary>
    /// The margins for a score engraved with these on a drawing <paramref name="height"/> tall: the same ones when all the
    /// ink (<paramref name="inkTop"/>..<paramref name="inkBottom"/>) is inside it. <paramref name="staffTop"/> and
    /// <paramref name="musicBottom"/> are where the margins were counted from; all but <paramref name="space"/> (one staff
    /// space) in the same pixels.
    /// </summary>
    public SheetMargins For(double inkTop, double inkBottom, double staffTop, double musicBottom, double height, double space) => new(
        inkTop < 0 ? Math.Max(Top, (staffTop - inkTop) / space + Air) : Top,
        inkBottom > height ? Math.Max(Bottom, (inkBottom - musicBottom) / space + Air) : Bottom);
}
