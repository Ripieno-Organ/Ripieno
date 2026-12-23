namespace Ripieno.Player.Themes;

/// <summary>How the pedalboard is built around its pedals.</summary>
public enum PedalFrame
{
    /// <summary>No frame: the pedals on a dark floor, a black band at the back.</summary>
    Dark,
    /// <summary>A wooden back rail, side boards and a front rail around a black floor.</summary>
    Framed,
    /// <summary>A light back rail with a moulding and curved brackets at both sides, a brown floor.</summary>
    Bracketed,
    /// <summary>Radiating and concave: the pedals draw closer towards the bench, the front rail is an arc, shaped side brackets.</summary>
    Radial,
}

/// <summary>
/// A pedalboard seen from above, chosen apart from the keyboards (26 Oct 2026, one for each of the user's pictures):
/// wooden bars at an equal pitch with a wider gap at E-F and B-C, the sharps told by a black cap at the far end.
/// Colours are the ones measured on the pictures.
/// </summary>
public sealed class PedalboardTheme
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public PedalFrame Frame { get; init; } = PedalFrame.Framed;

    /// <summary>A natural bar across: the lit shoulder, the body, the shaded edge.</summary>
    public string Highlight { get; init; } = "#E9A76B";
    public string Wood { get; init; } = "#D89858";
    public string Edge { get; init; } = "#8C5A39";

    /// <summary>The bar of a sharp beyond its cap, darker than the naturals.</summary>
    public string SharpWood { get; init; } = "#763306";
    public string Cap { get; init; } = "#2C1F16";

    /// <summary>The metal band where the cap ends; null = the cap simply ends, no band.</summary>
    public string? Ring { get; init; } = "#B8B8B0";

    /// <summary>The band is a thin line with a screw head at each end, instead of a ring with a glint.</summary>
    public bool RingScrews { get; init; }

    /// <summary>The band is only a thin pale line across the cap, no screws, no glint.</summary>
    public bool RingThin { get; init; }

    /// <summary>
    /// The cap is a raised block, as in the Gemini picture: its top face lighter towards the player, a pale line where it
    /// turns down (<see cref="Ring"/>), its dark front face, its shadow on the bar in front.
    /// </summary>
    public bool CapBlock { get; init; }

    /// <summary>Where the naturals begin, as a share of the pedals' length behind the sharps' caps' back ends.</summary>
    public double NaturalStart { get; init; } = 0.035;

    /// <summary>How much of the pitch a pedal takes, the rest is the gap between pedals.</summary>
    public double Bar { get; init; } = 0.62;

    /// <summary>
    /// Concave, as seen from the bench: the pedals in the middle stand further towards the player than those at the sides,
    /// by this share of the board's depth, and both rails follow the same arc (0 = straight).
    /// </summary>
    public double Bow { get; init; }

    /// <summary>Pale square tips on the far end of the naturals; null = the bar ends in the shade.</summary>
    public string? Tips { get; init; }

    public string Floor { get; init; } = "#130806";

    /// <summary>Rails and side boards (the back band when there is no frame).</summary>
    public string FrameWood { get; init; } = "#BE793E";

    /// <summary>The curved brackets at the sides of a <see cref="PedalFrame.Bracketed"/> pedalboard.</summary>
    public string Brackets { get; init; } = "#CD8964";

    /// <summary>The lower edge of the back rail is an arc.</summary>
    public bool CurvedRail { get; init; }

    /// <summary>Where the caps end, as a share of the pedals' length from the back.</summary>
    public double CapEnd { get; init; } = 0.23;

    /// <summary>How much darker the bars are at the back, in the shade of the rail (0..1).</summary>
    public double BackShade { get; init; } = 0.3;

    /// <summary>Depth of the pedalboard over its width, as in the picture.</summary>
    public double Aspect { get; init; } = 0.47;

    /// <summary>
    /// Drawn from the 3D model in perspective (12 Nov 2026): the name of the <see cref="Controls.Organ3D.Pedalboard3DTheme"/>
    /// and from how high it is seen, degrees; null = drawn from above as the pictures.
    /// </summary>
    public string? PerspectivePedals { get; init; }
    public double PerspectiveTilt { get; init; } = 35;

    /// <summary>With a pedalboard in perspective: the kit it belongs to (a <see cref="Controls.Organ3D.ConsoleLook3D"/>) and its shape.</summary>
    public string? Kit { get; init; }
    public string? Shape { get; init; }

    /// <summary>The pedals are the pictures cut for a special set (<see cref="SpecialSet"/>, by its name), with no frame: the set's background has their bay.</summary>
    public string? Sprites { get; init; }

    /// <summary>
    /// The pedalboards drawn from above, chosen apart from the keyboards: the theme files (<see cref="ThemeFiles.Pedalboards"/>);
    /// one plain look when none can be read (a damaged installation).
    /// </summary>
    public static IReadOnlyList<PedalboardTheme> Flat { get; } = ThemeFiles.Load(ThemeFiles.Pedalboards, (json, _) => ThemeFiles.As<PedalboardTheme>(json), p => p.Name) is { Count: > 0 } flat
        ? flat : [new() { Name = "Standard" }];

    /// <summary>
    /// Made from the 3D model, seen from the bench (12 Nov 2026), and since 13 Nov only as part of a kit: every shape in
    /// the wood of every kit's keyboards, so no pedalboard is ever put under keyboards of another wood.
    /// </summary>
    public static IReadOnlyList<PedalboardTheme> Kits { get; } =
        (from look in Controls.Organ3D.ConsoleLook3D.All
         from shape in Controls.Organ3D.Pedalboard3DTheme.Shapes
         select new PedalboardTheme
         {
             Name = "Prospettiva · " + shape.Name + " · " + look.Name,
             Description = "Disegnata dal modello 3D, vista dalla panca, nel legno delle tastiere",
             PerspectivePedals = Controls.Organ3D.Pedalboard3DTheme.ForKit(shape.Name, look).Name, PerspectiveTilt = 35, Aspect = 0.33,
             Kit = look.Name, Shape = shape.Name,
         }).ToList();

    /// <summary>Every pedalboard: those drawn from above, then the kits'.</summary>
    public static IReadOnlyList<PedalboardTheme> BuiltIn { get; } = [.. Flat, .. Kits];

    /// <summary>The pedalboard called so; the first one for an unknown name (also the names of the pedalboards removed 28 Oct 2026).</summary>
    public static PedalboardTheme Named(string? name) => BuiltIn.FirstOrDefault(t => t.Name == name) ?? BuiltIn[0];

    /// <summary>A pedalboard drawn from above: the one called so, else the first.</summary>
    public static PedalboardTheme NamedFlat(string? name) => Flat.FirstOrDefault(t => t.Name == name) ?? Flat[0];

    /// <summary>The pedalboard of a kit in a shape; the first kit and the first shape for unknown names.</summary>
    public static PedalboardTheme ForKit(string? kit, string? shape)
    {
        var ofKit = Kits.Where(p => p.Kit == kit).ToList();
        if (ofKit.Count == 0) ofKit = Kits.Where(p => p.Kit == Kits[0].Kit).ToList();
        return ofKit.FirstOrDefault(p => p.Shape == shape) ?? ofKit[0];
    }
}
