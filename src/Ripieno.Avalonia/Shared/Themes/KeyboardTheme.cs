namespace Ripieno.Player.Themes;

/// <summary>Which of the user's pictures the keys are drawn from (26 Oct 2026; the earlier drawn models were removed 28 Oct 2026).</summary>
public enum KeyModel
{
    /// <summary>White keys shaded grey at the back, flat black sharps, all on black.</summary>
    Flat,
    /// <summary>Ivory keys with red-brown fronts, black sharps, oak case with inlaid stars.</summary>
    Fronted,
    /// <summary>Warm old ivory with a pale front strip, dark brown sharps, walnut frame.</summary>
    Antique,
    /// <summary>Ivory going cool grey at the back, charcoal sharps, flame-red cheeks with a V grain, deep mahogany slips (from Bureå, 4 Nov 2026).</summary>
    Flame,
    /// <summary>
    /// Seen from the bench: a long ivory top shaded at the back, a dark lip and a pale front face, glossy ebony sharps,
    /// cheeks as dark walnut blocks (from a picture made with Gemini that the user liked, 7 Dec 2026).
    /// </summary>
    Walnut,
    /// <summary>
    /// A manual seen in perspective, drawn once from the 3D model (<see cref="Controls.Organ3D.PerspectiveKeyboard"/>) and
    /// played as pictures (12 Nov 2026).
    /// </summary>
    Perspective,
    /// <summary>The pieces cut from the pictures of a special set (<see cref="SpecialSet"/>, 7 Dec 2026), each key a picture of its own.</summary>
    Sprites,
}

/// <summary>What is drawn behind the keys.</summary>
public enum KeyboardBackdrop
{
    /// <summary>The console in wood: music desk, cheeks, knee board and the floor under the pedals.</summary>
    Console,
    /// <summary>A dark plain ground, the keys alone.</summary>
    Plain,
}

/// <summary>
/// A look for the keyboards: keys, cheeks and slips copied from one of the user's pictures,
/// seen from above. Independent of the console theme; the first one is the default.
/// </summary>
public sealed partial class KeyboardTheme
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public KeyModel Model { get; init; }

    /// <summary>
    /// The 3D console look (6 Nov 2026), by name of <see cref="Controls.Organ3D.ConsoleLook3D"/>; null for the models drawn
    /// from above. Where the keys are still drawn flat (small pictures inside the themed console) <see cref="Model"/> stands in.
    /// </summary>
    public string? Solid3D { get; init; }
    /// <summary>With <see cref="KeyModel.Sprites"/>: the name of the special set the pictures of the keys belong to.</summary>
    public string? Sprites { get; init; }
    public KeyboardBackdrop Backdrop { get; init; } = KeyboardBackdrop.Console;

    /// <summary>With <see cref="KeyModel.Perspective"/>: the 3D look the pictures are made from, and from how high (degrees) it is seen.</summary>
    public string? PerspectiveLook { get; init; }
    public double PerspectiveTilt { get; init; } = 15;

    public string Naturals { get; init; } = "#F4ECDA";
    public string Sharps { get; init; } = "#1C1612";
    public string Cheeks { get; init; } = "#3B2416";
    public string PedalNaturals { get; init; } = "#C9A06A";
    public string PedalSharps { get; init; } = "#2A1D14";

    /// <summary>Wood of the case: music desk, cheeks down to the floor, knee board.</summary>
    public string CaseWood { get; init; } = "#6B3F22";
    public string CentreWood { get; init; } = "#3A2416";

    /// <summary>Lettering of the division names on the key slips.</summary>
    public string Font { get; init; } = "Gelasio";
    public string LabelColor { get; init; } = "#E8D9B8";

    /// <summary>Thumb pistons in the key slips (divisionals; generals and GC on the lowest); otherwise they are toe studs.</summary>
    public bool SlipPistons { get; init; }
    public string Pistons { get; init; } = "#D9B65E";
    public string PistonText { get; init; } = "#2A1D10";

    /// <summary>Metal of the balanced expression shoes.</summary>
    public string Shoes { get; init; } = "#2A2420";

    /// <summary>Width of a pedal natural in manual naturals: a short Italian pedalboard is narrower.</summary>
    public double PedalPitch { get; init; } = Engine.Layout.ConsoleLayout.PedalPitch;

    /// <summary>
    /// The keyboards drawn from above are in the theme files (<see cref="ThemeFiles.Keyboards"/>); those made from the 3D
    /// models stay here, with the models: the kits in perspective, then the 3D console's.
    /// </summary>
    public static IReadOnlyList<KeyboardTheme> BuiltIn { get; } =
    [
        .. Loaded(),
        // A 2D keyboard made from the 3D model (12 Nov 2026, user: «una tastiera 2D che funzioni come se fosse 3D»)
        new()
        {
            Name = "Prospettiva · Ebano e osso, rovere chiaro",
            Description = "Disegnata dal modello 3D, vista dalla panca a 15° · naturali in ebano, diesis in osso, rovere chiaro",
            Model = KeyModel.Perspective, PerspectiveLook = "Ebano e osso, rovere chiaro", PerspectiveTilt = 15, Backdrop = KeyboardBackdrop.Plain,
            Naturals = "#35302B", Sharps = "#E9E2D2", Cheeks = "#B9844F",
            PedalNaturals = "#C69A62", PedalSharps = "#1D1714", Shoes = "#3A2A1A",
            CaseWood = "#1A1410", CentreWood = "#0C0A08", Font = "Gelasio", LabelColor = "#D8C4A0",
        },
        // The other kits (13 Nov 2026): the same three looks as the 3D console, seen from the bench as pictures
        new()
        {
            Name = "Prospettiva · Bosso ed ebano, ciliegio",
            Description = "Disegnata dal modello 3D, vista dalla panca a 15° · naturali in bosso, diesis in ebano, ciliegio",
            Model = KeyModel.Perspective, PerspectiveLook = "Bosso ed ebano, ciliegio", PerspectiveTilt = 15, Backdrop = KeyboardBackdrop.Plain,
            Naturals = "#D6B078", Sharps = "#1D1714", Cheeks = "#A0592E",
            PedalNaturals = "#C8915A", PedalSharps = "#1D1714", Shoes = "#3A2416",
            CaseWood = "#1A1410", CentreWood = "#0C0A08", Font = "Gelasio", LabelColor = "#F0DDB0",
        },
        new()
        {
            Name = "Prospettiva · Avorio ed ebano, mogano",
            Description = "Disegnata dal modello 3D, vista dalla panca a 15° · naturali in avorio, diesis in ebano, mogano scuro",
            Model = KeyModel.Perspective, PerspectiveLook = "Avorio ed ebano, mogano", PerspectiveTilt = 15, Backdrop = KeyboardBackdrop.Plain,
            Naturals = "#F0E7D2", Sharps = "#1D1714", Cheeks = "#5E2617",
            PedalNaturals = "#C8915A", PedalSharps = "#1D1714", Shoes = "#3A2416",
            CaseWood = "#1A1410", CentreWood = "#0C0A08", Font = "Gelasio", LabelColor = "#F0DDB0",
        },
        new()
        {
            Name = "Prospettiva · Rovere e noce",
            Description = "Disegnata dal modello 3D, vista dalla panca a 15° · naturali in bosso, diesis in ebano, rovere chiaro",
            Model = KeyModel.Perspective, PerspectiveLook = "Rovere e noce", PerspectiveTilt = 15, Backdrop = KeyboardBackdrop.Plain,
            Naturals = "#E2C48E", Sharps = "#1A1614", Cheeks = "#D2B48C",
            PedalNaturals = "#D4B88E", PedalSharps = "#1A1614", Shoes = "#3A2416",
            CaseWood = "#1A1410", CentreWood = "#0C0A08", Font = "Gelasio", LabelColor = "#2A1A0C",
        },
        // The 3D console (6 Nov 2026, first model): a terrace of manuals that can be seen from the bench to straight above.
        // The flat colours are for the places that still draw the keys from above.
        new()
        {
            Name = "3D · Ebano e osso, rovere chiaro",
            Description = "In tre dimensioni · naturali in ebano, diesis con la cima in osso, consolle a terrazza in rovere chiaro",
            Model = KeyModel.Flat, Solid3D = "Ebano e osso, rovere chiaro",
            Naturals = "#35302B", Sharps = "#E9E2D2", Cheeks = "#B9844F",
            PedalNaturals = "#C69A62", PedalSharps = "#1D1714", Shoes = "#3A2A1A",
            CaseWood = "#B9844F", CentreWood = "#7A5530", Font = "Gelasio", LabelColor = "#2A1A0C",
        },
        new()
        {
            Name = "3D · Bosso ed ebano, ciliegio",
            Description = "In tre dimensioni · naturali in bosso, diesis in ebano, consolle in ciliegio",
            Model = KeyModel.Antique, Solid3D = "Bosso ed ebano, ciliegio",
            Naturals = "#D9A764", Sharps = "#1D1714", Cheeks = "#A0592E",
            PedalNaturals = "#C8915A", PedalSharps = "#1D1714", Shoes = "#3A2416",
            CaseWood = "#A0592E", CentreWood = "#5A2A12", Font = "Gelasio", LabelColor = "#F0DDB0",
        },
        new()
        {
            Name = "3D · Avorio ed ebano, mogano",
            Description = "In tre dimensioni · naturali in avorio, diesis in ebano, consolle in mogano scuro",
            Model = KeyModel.Antique, Solid3D = "Avorio ed ebano, mogano",
            Naturals = "#F0E7D2", Sharps = "#1D1714", Cheeks = "#5E2617",
            PedalNaturals = "#C8915A", PedalSharps = "#1D1714", Shoes = "#3A2416",
            CaseWood = "#5E2617", CentreWood = "#3A1208", Font = "Gelasio", LabelColor = "#F0DDB0",
        },
        new()
        {
            Name = "3D · Rovere e noce",
            Description = "In tre dimensioni · naturali in bosso, diesis in ebano, consolle e cassa in rovere chiaro",
            Model = KeyModel.Antique, Solid3D = "Rovere e noce",
            Naturals = "#E2C48E", Sharps = "#1A1614", Cheeks = "#D2B48C",
            PedalNaturals = "#D4B88E", PedalSharps = "#1A1614", Shoes = "#3A2416",
            CaseWood = "#D2B48C", CentreWood = "#D2B48C", Font = "Gelasio", LabelColor = "#2A1A0C",
        },
    ];

    /// <summary>The keyboards of the theme files; one plain look when none can be read (a damaged installation).</summary>
    private static List<KeyboardTheme> Loaded()
    {
        var themes = ThemeFiles.Load(ThemeFiles.Keyboards, (json, _) => ThemeFiles.As<KeyboardTheme>(json), t => t.Name);
        return themes.Count > 0 ? themes : [new() { Name = "Standard" }];
    }

    /// <summary>The keyboards called so; the first ones for an unknown name (also the names of the themes removed 28 Oct 2026).</summary>
    public static KeyboardTheme Named(string? name) => BuiltIn.FirstOrDefault(t => t.Name == name) ?? BuiltIn[0];

    /// <summary>The looks drawn from above (the flat console) and the 3D ones: two separate lists (8 Nov 2026).</summary>
    public static IReadOnlyList<KeyboardTheme> Flat { get; } = BuiltIn.Where(t => t.Solid3D == null && t.Model is not (KeyModel.Perspective or KeyModel.Sprites)).ToList();

    /// <summary>
    /// The keyboards in perspective, one per kit (13 Nov 2026): a list of their own, chosen together with a pedalboard
    /// in the same wood (<see cref="ConsoleKit"/>).
    /// </summary>
    public static IReadOnlyList<KeyboardTheme> Kits { get; } = BuiltIn.Where(t => t.Model == KeyModel.Perspective).ToList();

    /// <summary>The keyboards of the kit called so (the name of its 3D look); the first kit for an unknown name.</summary>
    public static KeyboardTheme Kit(string? name) => Kits.FirstOrDefault(t => t.PerspectiveLook == name) ?? Kits[0];
    public static IReadOnlyList<KeyboardTheme> Looks3D { get; } = BuiltIn.Where(t => t.Solid3D != null).ToList();

    /// <summary>A drawn look: the one called so, else the first (a 3D name saved by an older version also gives the first).</summary>
    public static KeyboardTheme NamedFlat(string? name) => Flat.FirstOrDefault(t => t.Name == name) ?? Flat[0];

    /// <summary>A 3D look: the one called so, else the first.</summary>
    public static KeyboardTheme Named3D(string? name) => Looks3D.FirstOrDefault(t => t.Name == name) ?? Looks3D[0];
}
