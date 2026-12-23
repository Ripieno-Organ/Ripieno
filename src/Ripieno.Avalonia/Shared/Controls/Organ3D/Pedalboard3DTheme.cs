
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// A pedalboard of the 3D organ (8 Nov 2026, user: «nel tema 3D solo quella arcata è diversa dalle altre»): the 3D console
/// has its own pedalboards, apart from the drawn ones of the flat console, and each one really looks different:
/// straight or concave or radiating, in its own woods.
/// </summary>
public sealed record Pedalboard3DTheme(string Name, string Description, Func<int, int, PedalSpec3D> Make)
{
    private static Finish3D Wood(string name, byte r, byte g, byte b, WoodFigure figure = WoodFigure.Flat) =>
        new(name, Color.FromRgb(r, g, b), Grain: 1, Gloss: 0.1) { Figure = figure };

    public static IReadOnlyList<Pedalboard3DTheme> BuiltIn { get; } =
    [
        new("Dritta, acero e ciliegio", "Pedali paralleli e piani, in acero con i diesis neri, cassa in ciliegio",
            (lo, hi) => PedalSpec3D.Straight(lo, hi)),
        new("Concava, acero e ciliegio", "Pedali paralleli, i più esterni più alti, in acero, cassa in ciliegio",
            (lo, hi) => PedalSpec3D.ConcaveOnly(lo, hi)),
        new("Radiale e concava AGO, noce", "Pedali a ventaglio e concavi come lo standard AGO, cassa in noce",
            (lo, hi) => PedalSpec3D.Ago(lo, hi)),
        new("Radiale e concava, ciliegio", "A ventaglio e concava come l'AGO, ma con la cassa in ciliegio chiaro",
            (lo, hi) => PedalSpec3D.Ago(lo, hi) with { Case = Wood("Ciliegio chiaro", 0xA8, 0x62, 0x33) }),
        new("Dritta, rovere chiaro", "Pedali paralleli e piani in rovere chiaro, diesis in ebano, cassa in rovere",
            (lo, hi) => PedalSpec3D.Straight(lo, hi) with
            {
                Naturals = new Finish3D("Rovere", Color.FromRgb(0xCB, 0xAA, 0x78), Grain: 0.8, Gloss: 0.4) { Figure = WoodFigure.Quarter },
                Case = Wood("Rovere chiaro", 0xC8, 0xA2, 0x6C, WoodFigure.Quarter),
            }),
        new("Concava, noce scuro", "Pedali paralleli e concavi in legno scuro (noce), diesis in ebano, cassa in noce",
            (lo, hi) => PedalSpec3D.ConcaveOnly(lo, hi) with
            {
                Naturals = new Finish3D("Noce", Color.FromRgb(0x7A, 0x4E, 0x2C), Grain: 1, Gloss: 0.4) { Figure = WoodFigure.Flat },
                Case = Wood("Noce", 0x5E, 0x38, 0x1E),
            }),
    ];

    /// <summary>The shapes a kit's pedalboard can have (13 Nov 2026): the shape is chosen, the wood is the kit's.</summary>
    public static IReadOnlyList<(string Name, Func<int, int, PedalSpec3D> Make)> Shapes { get; } =
    [
        ("Dritta", (lo, hi) => PedalSpec3D.Straight(lo, hi)),
        ("Concava", (lo, hi) => PedalSpec3D.ConcaveOnly(lo, hi)),
        ("Radiale e concava AGO", (lo, hi) => PedalSpec3D.Ago(lo, hi)),
    ];

    /// <summary>
    /// The pedalboard of a kit (13 Nov 2026, user: «una pedaliera = una tastiera, stesso legno esterno … un kit unico così
    /// non abbini legni diversi»): one of the <see cref="Shapes"/> with its frame in the very wood of the keyboards' case.
    /// </summary>
    public static Pedalboard3DTheme ForKit(string shape, ConsoleLook3D look)
    {
        var make = Shapes.FirstOrDefault(s => s.Name == shape) is { Make: { } found } ? found : Shapes[0].Make;
        return new(shape + " · " + look.Name, shape + ", cassa come le tastiere", (lo, hi) => make(lo, hi) with { Case = look.Case });
    }

    /// <summary>
    /// The shape kept for the 3D organ's pedalboard (6 Dec 2026, user: «fa solo scegliere la forma, il colore lo prende dalla
    /// scelta precedente del legno»). A name saved before then (a pedalboard with its own woods) gives its shape.
    /// </summary>
    public static string ShapeOf(string? name) =>
        Shapes.FirstOrDefault(s => s.Name == name).Name
        ?? (name?.StartsWith("Radiale", StringComparison.Ordinal) == true ? Shapes[2].Name
            : name?.StartsWith("Concava", StringComparison.Ordinal) == true ? Shapes[1].Name : Shapes[0].Name);

    /// <summary>The 3D organ's pedalboard: the shape chosen, its case in the wood of the look chosen for the organ.</summary>
    public static Pedalboard3DTheme Of3D(string? shape, ConsoleLook3D look) => ForKit(ShapeOf(shape), look);

    public static IReadOnlyList<Pedalboard3DTheme> Kits { get; } =
        (from look in ConsoleLook3D.All from shape in Shapes select ForKit(shape.Name, look)).ToList();

    /// <summary>The pedalboard called so (a kit's too); the first for an unknown name (null = not chosen).</summary>
    public static Pedalboard3DTheme Named(string? name) =>
        BuiltIn.FirstOrDefault(p => p.Name == name) ?? Kits.FirstOrDefault(p => p.Name == name) ?? BuiltIn[0];
}

/// <summary>
/// What pedalboard to build: its compass, its shape and its woods. The shapes of the makers' catalogues (6 Nov 2026,
/// user's picture): straight (parallel, flat), concave (parallel, outer pedals higher), and radiating and concave (RCO,
/// AGO: the pedals draw together towards the bench, the sharps longer at the sides).
/// </summary>
public sealed record PedalSpec3D(int Lowest, int Highest, bool Radiating, bool Concave, Finish3D Naturals, Finish3D Sharps, Finish3D Case)
{
    /// <summary>From the user's photos (6 Nov 2026): maple pedals, black sharps, cherry case, black felt toe rail.</summary>
    public static PedalSpec3D Straight(int lowest = 36, int highest = 67) => new(lowest, highest, false, false,
        new Finish3D("Acero", Color.FromRgb(0xD4, 0xB8, 0x8E), Grain: 0.7, Gloss: 0.4),
        new Finish3D("Ebano", Color.FromRgb(0x17, 0x15, 0x16), Grain: 0.15, Gloss: 0.85),
        new Finish3D("Ciliegio", Color.FromRgb(0x8E, 0x4C, 0x22), Grain: 1, Gloss: 0.4) { Figure = WoodFigure.Flat });

    /// <summary>Parallel pedals, the outer ones higher.</summary>
    public static PedalSpec3D ConcaveOnly(int lowest = 36, int highest = 67) => Straight(lowest, highest) with { Concave = true };

    /// <summary>The arched one of the photos (AGO): radiating and concave, the same pedals in a walnut case.</summary>
    public static PedalSpec3D Ago(int lowest = 36, int highest = 67) => Straight(lowest, highest) with
    {
        Radiating = true,
        Concave = true,
        Case = new Finish3D("Noce", Color.FromRgb(0x5E, 0x38, 0x1E), Grain: 1, Gloss: 0.4) { Figure = WoodFigure.Flat },
    };
}
