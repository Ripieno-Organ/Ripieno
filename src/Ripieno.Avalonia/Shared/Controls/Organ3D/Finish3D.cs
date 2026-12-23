
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// How a part of the console looks: its colour, how much wood grain shows (0 = plain, like bone or plastic), and how
/// much it shines (ebony and polished bone shine, oak hardly). The grain is drawn by the program, not from a photo, so
/// it never repeats visibly and any wood can be made by changing two colours.
/// <para>The data of a finish, shared with the Avalonia program; the WPF materials and the wood pictures made from it
/// are in Finish3D.Materials.cs (WPF only).</para>
/// </summary>
public sealed partial record Finish3D(string Name, Color Colour, double Grain = 0, double Gloss = 0)
{
    /// <summary>One tile of the wood texture, in millimetres (the meshes of the 3D model lay it by this).</summary>
    public static readonly Size GrainTile = new(120, 480);

    /// <summary>0 for wood, bone and ebony; 1 for the tin of the façade pipes (reflects the church around it).</summary>
    public double Metal { get; init; }

    /// <summary>How the board was sawn: straight fine lines (keys, oak) or arches (case boards, walnut, cherry).</summary>
    public WoodFigure Figure { get; init; }

    /// <summary>Organ metal: tin with a little lead, polished, the façade pipes.</summary>
    public static readonly Finish3D Tin = new("Stagno", Color.FromRgb(0xE8, 0xE8, 0xE4), Gloss: 0.9) { Metal = 1 };

    /// <summary>Porcelain of the drawknob faces.</summary>
    public static readonly Finish3D Porcelain = new("Porcellana", Color.FromRgb(0xF2, 0xEE, 0xE4), Gloss: 0.8);

    /// <summary>A picture painted on the part instead of the colour (the lettering of a drawknob face); null = colour or wood.</summary>
    public Bitmap? Picture { get; init; }
}

/// <summary>How a board was cut from the trunk, which decides the figure of its grain.</summary>
public enum WoodFigure
{
    /// <summary>Quarter-sawn: fine straight lines along the board (oak with its ray flecks, boxwood, maple).</summary>
    Quarter,

    /// <summary>Flat-sawn: arches up the board («cathedrals»), book-matched, as on the walnut panels of a case.</summary>
    Flat,
}

/// <summary>
/// A look for the 3D console: naturals, sharps, and the case (cheeks, slips, name board). Chosen as a whole, but made of
/// three finishes so any natural can go with any case later.
/// </summary>
public sealed record ConsoleLook3D(string Name, Finish3D Naturals, Finish3D Sharps, Finish3D Case)
{
    /// <summary>The wood of the organ case around the console (towers, panels); null = the same as the console.</summary>
    public Finish3D? Cabinet { get; init; }

    private static Color C(string hex) => Paint.ParseColor(hex, Colors.Gray);

    /// <summary>The first photo (6 Nov 2026): ebony naturals, bone-capped sharps, light oak terraces.</summary>
    public static readonly ConsoleLook3D EbonyAndOak = new("Ebano e osso, rovere chiaro",
        new Finish3D("Ebano", C("#241F1B"), Grain: 0.3, Gloss: 0.8),
        new Finish3D("Osso", C("#E9E2D2"), Gloss: 0.7),
        new Finish3D("Rovere chiaro", C("#B9844F"), Grain: 1.0, Gloss: 0.4));

    /// <summary>
    /// The user's photos of a new organ (6 Nov 2026): light quarter-sawn oak console, boxwood naturals and ebony sharps,
    /// the case in flame-figured walnut; 6 Dec 2026, user: «fa tutto un colore come il chiaro della tastiera» = the case in the
    /// console's light oak too (no Cabinet: the case takes the console wood).
    /// </summary>
    public static readonly ConsoleLook3D OakAndWalnut = new("Rovere e noce",
        new Finish3D("Bosso", C("#E2C48E"), Grain: 0.22, Gloss: 0.55),
        new Finish3D("Ebano", C("#1A1614"), Grain: 0.2, Gloss: 0.85),
        new Finish3D("Rovere", C("#D2B48C"), Grain: 0.9, Gloss: 0.35));

    /// <summary>The second photo: boxwood naturals, ebony sharps, warm cherry case.</summary>
    public static readonly ConsoleLook3D BoxwoodAndCherry = new("Bosso ed ebano, ciliegio",
        new Finish3D("Bosso", C("#D6B078"), Grain: 0.22, Gloss: 0.55),
        new Finish3D("Ebano", C("#1D1714"), Grain: 0.25, Gloss: 0.85),
        new Finish3D("Ciliegio", C("#A0592E"), Grain: 1.0, Gloss: 0.45) { Figure = WoodFigure.Flat });

    /// <summary>The classic look: ivory naturals, ebony sharps, dark mahogany.</summary>
    public static readonly ConsoleLook3D IvoryAndMahogany = new("Avorio ed ebano, mogano",
        new Finish3D("Avorio", C("#F0E7D2"), Gloss: 0.7),
        new Finish3D("Ebano", C("#1D1714"), Grain: 0.25, Gloss: 0.85),
        new Finish3D("Mogano", C("#5E2617"), Grain: 1.0, Gloss: 0.5) { Figure = WoodFigure.Flat });

    public static IReadOnlyList<ConsoleLook3D> All { get; } = [EbonyAndOak, BoxwoodAndCherry, IvoryAndMahogany, OakAndWalnut];
}
