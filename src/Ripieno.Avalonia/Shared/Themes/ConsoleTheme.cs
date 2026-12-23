using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Themes;

/// <summary>How the program draws a piece when the theme brings no picture of its own.</summary>
public enum PieceStyle
{
    PaperCard, IvoryKnob, Modern,
    /// <summary>Round porcelain face on an ebony shank, reeds lettered in red (French romantic).</summary>
    Porcelain,
    /// <summary>Dark wooden tab with its number; the whole tab lights warm when on (German, electric action).</summary>
    NumberedTab,
    /// <summary>Hand-written parchment label above a turned wooden knob (Italian, Baroque).</summary>
    LabelKnob,
    /// <summary>Engraved dark plate with the name, a turned knob under it that gets a pale ring when the stop is on (Dutch).</summary>
    PlateKnob,
    /// <summary>Paper label in a thin frame over a black knob with a pale ring when on (Silesian Baroque).</summary>
    PaperKnob,
    /// <summary>Black plates side by side as one band, gold dividers between them, over big dark wooden knobs (Dutch, Kampen).</summary>
    BandKnob,
    /// <summary>Parchment label with a double rule and blackletter, over a black ringed knob (Silesian, Lubin).</summary>
    ParchmentKnob,
    /// <summary>Golden-ivory face in a gilt edge, thick dark turned collar, orange shank behind (Swedish, Bureå).</summary>
    CollarKnob,
    /// <summary>Flat rectangles joined edge to edge, green felt off, ivory on: the most stops on a tablet without keyboards.</summary>
    JoinedTablet,
    /// <summary>Porcelain face in an ebony ring and a gilded collar; pulled, it lights up like a lamp; names in the colour of their family (Fourier).</summary>
    LampPorcelain,
    /// <summary>Glossy black bakelite knob in a chrome ring that glows amber when pulled (Art Deco).</summary>
    BakeliteKnob,
    /// <summary>Ivory catalin knob in a chrome ring that glows amber when pulled (Art Deco).</summary>
    CatalinKnob,
    /// <summary>Cream enamel plate in a chrome frame, lit when on, over a small black knob.</summary>
    EnamelPlate,
    /// <summary>Fixed shaped push button that lights white from inside when on, grey when off.</summary>
    LitButton,
    /// <summary>Italian 20th century (6 Dec 2026, from a photo of a Mascioni console): large white porcelain face in a brass bezel
    /// and a dark collar, its number small over the name; grey when pushed in.</summary>
    WhitePorcelain,
    /// <summary>English Victorian (6 Dec 2026, from a photo): cream ivory face in a turned dark wooden collar.</summary>
    EnglishIvory,
    /// <summary>Not a drawing: the plain list of buttons ("Registri e combinazioni").</summary>
    List,
}

/// <summary>What the console is painted on behind the pieces.</summary>
public enum GroundStyle
{
    /// <summary>Wood grain in the jamb colour.</summary>
    Wood,
    /// <summary>Veined marble in the jamb colour.</summary>
    Marble,
    /// <summary>Painted plaster wall in the jamb colour.</summary>
    Plaster,
    /// <summary>Stained oak drawn like a photograph of the board (ThemeTextures.OakOf), laid as tiles; jambs and centre alike.</summary>
    Oak,
}

/// <summary>
/// A look for the generated console: background, the stop piece (on/off) and the lettering.
/// Built-in themes are drawn by the program; a theme folder (theme.json + pictures) replaces
/// any part with the user's own drawings, everything else falls back to the drawn style.
/// </summary>
public sealed class ConsoleTheme
{
    public string Name { get; set; } = "";

    /// <summary>Drawn style used for whatever the folder does not provide.</summary>
    public PieceStyle Style { get; set; } = PieceStyle.PaperCard;

    /// <summary>Background picture (file in the theme folder), tiled or stretched.</summary>
    public string? Background { get; set; }
    public bool TileBackground { get; set; } = true;

    /// <summary>Pictures of one stop piece pulled out (on) and pushed in (off).</summary>
    public string? StopOn { get; set; }
    public string? StopOff { get; set; }

    /// <summary>
    /// A knob seen turned (special sets, 12 Dec 2026): the picture of its head alone, on the canvas of <see cref="StopOn"/>
    /// (then the rosette with the shank) where it stands when the stop is drawn; drawn by StopPainter.Picture.
    /// </summary>
    public string? KnobHead { get; set; }

    /// <summary>How far the head slides towards the rosette when the stop is pushed in, in widths of the piece.</summary>
    public double KnobTravel { get; set; } = 0.13;

    /// <summary>
    /// The noise these stops make when they are drawn or pushed in (12 Dec 2026): a voice of Ripieno's drawstop noise
    /// (SyntheticStopAction.Voices, «pomello» for the wooden knobs); null = silent (tabs, lit buttons). Played only when
    /// the organ's set has no recorded drawstop noise (OrganSession.StopSound).
    /// </summary>
    public string? StopSound { get; set; }

    /// <summary>Width / height of a piece when there is no picture to take it from.</summary>
    public double PieceAspect { get; set; } = 2.2;

    /// <summary>Where the name is written inside the piece: left, top, width, height as fractions.</summary>
    public double[] TextArea { get; set; } = [0.07, 0.12, 0.86, 0.76];

    public string Font { get; set; } = "Cardo";
    public bool Italic { get; set; }
    public bool Bold { get; set; } = true;

    /// <summary>The footage goes on a line of its own under the name ("Bourdon" / "8'"), as engraved on knobs and tabs.</summary>
    public bool FootageOnOwnLine { get; set; } = true;
    public string TextColor { get; set; } = "#2A211B";

    /// <summary>Plate or label of the plate-and-knob styles, the turned knob, and the ring that lights when the stop is on; null = the style's own.</summary>
    public string? PlateColor { get; set; }
    public string? KnobColor { get; set; }
    public string? RingColor { get; set; }

    /// <summary>Colour of the first letter of the stop name (the red capitals of a hand-written card); null = same as the text.</summary>
    public string? InitialColor { get; set; } = "#B3261E";

    /// <summary>Colour of the thin rules of the plates (gold dividers, borders); null = the style's own.</summary>
    public string? LineColor { get; set; }

    /// <summary>Names in capitals with a larger first letter of every word ("small capitals" of engraved plates).</summary>
    public bool SmallCaps { get; set; }

    /// <summary>The word that replaces the foot mark of the footage ("8 VOET", "8 Fuß"); null = the mark.</summary>
    public string? FootageWord { get; set; }

    /// <summary>Size of the footage line relative to the name when it has a line of its own.</summary>
    public double FootageScale { get; set; } = 1;

    /// <summary>The font of the first letter only (the gilt gothic capital of English knobs); null = the name's own.</summary>
    public string? InitialFont { get; set; }

    /// <summary>Division names engraved on brass plates screwed to the jamb, instead of lettered over a rule.</summary>
    public bool BrassTitles { get; set; }

    /// <summary>
    /// The picture of that brass plate (with <see cref="BrassTitles"/>): its two ends keep their shape, the middle is
    /// stretched to the name; null = the drawn plate.
    /// </summary>
    public string? TitlePlate { get; set; }

    /// <summary>What is painted behind the pieces.</summary>
    public GroundStyle Ground { get; set; } = GroundStyle.Wood;

    /// <summary>How much grain the oak ground shows (spread of its brightness); 0 = from the colour.</summary>
    public double GrainContrast { get; set; }

    /// <summary>Write the division in front of the name: "PED. Subbass 16'".</summary>
    public bool DivisionPrefix { get; set; } = true;

    /// <summary>How much darker a disengaged piece is drawn when the theme has no "off" picture (0..1).</summary>
    public double OffDimming { get; set; } = 0.45;

    public StopOrientation Orientation { get; set; } = StopOrientation.Vertical;

    // ---------------------------------------------------------------- the rest of the console

    /// <summary>Wood of the jambs and of the centre of the console.</summary>
    public string JambWood { get; set; } = "#6B3F22";
    public string CentreWood { get; set; } = "#7A4A28";

    /// <summary>Key colours: naturals and sharps of the manuals, the cheeks at their sides.</summary>
    public string Naturals { get; set; } = "#F4ECDA";
    public string Sharps { get; set; } = "#1C1612";
    public string Cheeks { get; set; } = "#3B2416";

    /// <summary>Pedalboard: the long naturals and the raised sharps (or their caps).</summary>
    public string PedalNaturals { get; set; } = "#C9A06A";
    public string PedalSharps { get; set; } = "#2A1D14";

    /// <summary>Thumb pistons of the combinations in the key slips.</summary>
    public string Pistons { get; set; } = "#D9B65E";
    public string PistonText { get; set; } = "#2A1D10";

    /// <summary>Lettering of the reeds (Trompette, Posaune...) when the style colours them; null = like the others.</summary>
    public string? ReedColor { get; set; }

    /// <summary>Each division has its title above it ("Hauptwerk", "Grand-Orgue"...) and a rule under the title.</summary>
    public bool DivisionTitles { get; set; } = true;

    /// <summary>Colour of the division titles, written on the background; null = dark ink on paper, ivory on wood.</summary>
    public string? HeaderColor { get; set; }

    [JsonIgnore]
    public string TitleColor => HeaderColor ?? (Style == PieceStyle.PaperCard ? "#3B2412" : Style == PieceStyle.Modern ? "#C9A45C" : "#EAD9AE");

    /// <summary>The keyboards, pedalboard and pistons are drawn in the centre of the console.</summary>
    public bool ShowKeyboards { get; set; } = true;

    /// <summary>The folder of its file and pictures; null for the themes made by the program.</summary>
    [JsonIgnore] public string? Folder { get; internal set; }

    /// <summary>Shipped with Ripieno (or made by it), not one of the user's own.</summary>
    [JsonIgnore] public bool IsBuiltIn => Folder == null || ThemeFiles.IsShipped(Folder);

    /// <summary>Names a built-in theme had before (saved in older settings), mapped to its name now.</summary>
    public static string? CurrentName(string? saved) => saved switch
    {
        // 13 Nov 2026, the user: only «Pomelli dorati», no organ name on the card
        "Bureå (pomelli dorati, legno rosso)" => "Pomelli dorati",
        // 2 Dec 2026, the user removed these two: the nearest look left takes their place
        "Baviera (piastrelle chiare)" => "Pulsanti luminosi",
        "Dirksland (targhette verdi, parete rosa)" => "Kampen (targhe nere, pomelli scuri)",
        // 6 Dec 2026, the user: «questi 2 sono uguali … cambia solo lo sfondo»: the same plates as Kampen, its wood kept as a background
        "Dirksland (targhe incise, legno rosato)" => "Kampen (targhe nere, pomelli scuri)",
        // 6 Dec 2026, the user: «togli tasselli uniti che è uguale a cartellini carta» (its dark wood kept as a background)
        "Tasselli uniti (tablet)" => "Cartellini di carta",
        // 19 Dec 2026, the user: «rimuovi questo registro che è uguale all'altro»: the same Gothic parchment and black knob
        "Lubin (cartigli gotici, legno venato)" => "Lubin (pergamena gotica, marmo)",
        // stops named after a special set that uses another set's stops (13 Dec 2026, SpecialSet.ShareStops)
        _ => SpecialSet.Owning(saved)?.Stops?.Name ?? saved,
    };

    /// <summary>
    /// The stops in the theme files (<see cref="ThemeFiles.Stops"/>: the shipped ones, then the user's), and last the
    /// plain list of buttons, which is not a look but the console as a list (kept in the program).
    /// </summary>
    public static IReadOnlyList<ConsoleTheme> BuiltIn { get; } =
    [
        .. Loaded(ThemeFiles.Stops),
        new() { Name = "Elenco semplice (registri e combinazioni)", Style = PieceStyle.List },
    ];

    /// <summary>
    /// Backgrounds only (<see cref="ThemeFiles.Backgrounds"/>, chosen under «Sfondo», never as stops): those of themes whose
    /// stops the user removed (2 and 6 Dec 2026, same names as before, so a background chosen with them is found again)
    /// and the oak finishes of a furniture maker's sample card (25 Nov 2026, drawn like the photos, not shipped).
    /// </summary>
    public static IReadOnlyList<ConsoleTheme> Backgrounds { get; } = Loaded(ThemeFiles.Backgrounds);

    /// <summary>The oak backgrounds, drawn ahead (<see cref="Controls.WoodSurface"/>).</summary>
    public static IReadOnlyList<ConsoleTheme> OakGrounds { get; } = Backgrounds.Where(t => t.Ground == GroundStyle.Oak).ToList();

    /// <summary>The themes of a kind of the theme files; when none can be read (a damaged installation) one plain theme, so that something is drawn.</summary>
    private static List<ConsoleTheme> Loaded(string kind)
    {
        var themes = ThemeFiles.Load(kind, Read, t => t.Name);
        return themes.Count > 0 ? themes : [new() { Name = "Standard" }];
    }

    /// <summary>A theme from its file and its folder (where its pictures are).</summary>
    internal static ConsoleTheme? Read(JsonObject json, string folder)
    {
        if (ThemeFiles.As<ConsoleTheme>(json) is not { } theme) return null;
        theme.Folder = folder;
        if (string.IsNullOrWhiteSpace(theme.Name)) theme.Name = Path.GetFileName(folder);
        if (theme.TextArea is not { Length: 4 }) theme.TextArea = [0.07, 0.12, 0.86, 0.76];
        return theme;
    }

    /// <summary>
    /// Every stop theme: those of the files, the stops of the special sets, and the folders made before the themes were
    /// divided by kind (<c>Themes\&lt;name&gt;\theme.json</c>, read as stops).
    /// </summary>
    public static List<ConsoleTheme> All()
    {
        var themes = new List<ConsoleTheme>(BuiltIn);
        // the stops cut from the pictures of a special set: offered with the others too
        themes.AddRange(SpecialSet.All.Select(s => s.Stops).OfType<ConsoleTheme>().Distinct());   // shared by several sets = once
        foreach (var root in new[] { ThemeFiles.ProgramRoot, ThemeFiles.UserRoot })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
                if (TryLoad(dir) is { } theme && themes.All(t => t.Name != theme.Name))
                    themes.Add(theme);
        }
        return themes;
    }

    public static ConsoleTheme? TryLoad(string folder)
    {
        string file = Path.Combine(folder, ThemeFiles.FileName);
        if (!File.Exists(file)) return null;
        try
        {
            return JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is JsonObject json
                ? Read(json, folder) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            Services.AudioLoadLog.AppendError("tema non letto " + folder, ex);
            return null;   // a broken theme is skipped, the others still load
        }
    }

    // ------------------------------------------------------------------ pictures

    private readonly Dictionary<string, Bitmap?> _images = new(StringComparer.OrdinalIgnoreCase);

    public Bitmap? Image(string? name)
    {
        if (name == null || Folder == null) return null;
        lock (_images) if (_images.TryGetValue(name, out var cached)) return cached;
        Bitmap? image = null;
        try
        {
            image = Controls.Paint.Load(Path.Combine(Folder, name));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException)
        {
            // missing or unreadable picture: the drawn style takes its place
            Services.AudioLoadLog.AppendError("immagine del tema non letta " + name, ex);
        }
        lock (_images) return _images[name] = image;   // read ahead on another thread too (WoodSurface.Make)
    }

    private ConsoleTheme? _groundOf;

    /// <summary>
    /// The background is the picture of a special set (<see cref="SpecialSet"/>, by its name), laid by its bays: the stops
    /// inside its two panels, keyboards and pedals in their bays, no furniture drawn over it.
    /// </summary>
    [JsonIgnore] public string? Special { get; set; }

    /// <summary>The picture painted behind the pieces, from the theme the background was taken from.</summary>
    [JsonIgnore] public Bitmap? BackgroundImage => (_groundOf ?? this).Image(Background);

    /// <summary>The folder the background picture is read from (the theme the background was taken from).</summary>
    [JsonIgnore] public string? GroundFolder => (_groundOf ?? this).Folder;

    /// <summary>
    /// These stops on the background of another theme (the background is chosen apart, 26 Oct 2026): its picture or
    /// wood, marble, plaster, the colours of the jambs and of the centre, the colour of the titles written on it.
    /// </summary>
    public ConsoleTheme WithGroundOf(ConsoleTheme ground)
    {
        var mixed = (ConsoleTheme)MemberwiseClone();
        mixed.Background = ground.Background;
        mixed.TileBackground = ground.TileBackground;
        mixed.Ground = ground.Ground;
        mixed.JambWood = ground.JambWood;
        mixed.CentreWood = ground.CentreWood;
        mixed.HeaderColor = ground.HeaderColor;
        mixed.GrainContrast = ground.GrainContrast;
        mixed.Special = ground.Special;
        mixed._groundOf = ground._groundOf ?? ground;
        return mixed;
    }

    /// <summary>The first letter of each stop is drawn in an accent colour.</summary>
    [JsonIgnore] public bool HasRedInitial => InitialColor != null;

    /// <summary>The accent of the first letter when the theme has none and the organist asks for it.</summary>
    public const string RedInitialColor = "#9A1E14";

    /// <summary>
    /// The theme with the stops lettered as the organist chose for the organ (Aspetto › «Scritte», 6 Dec 2026): a lettering
    /// of RipienoFonts (its italic with it) and the first letter red or not; null = as the theme has it.
    /// </summary>
    public ConsoleTheme WithLettering(string? lettering, bool? redInitial)
    {
        if (lettering == null && redInitial == null) return this;
        var lettered = (ConsoleTheme)MemberwiseClone();
        if (lettering != null)
        {
            lettered.Font = lettering;
            lettered.Italic = Controls.RipienoFonts.Of(lettering).Italic;
        }
        if (redInitial is { } red) lettered.InitialColor = red ? InitialColor ?? RedInitialColor : null;
        return lettered;
    }

    /// <summary>The piece proportions: from the "on" picture when there is one.</summary>
    [JsonIgnore] public double Aspect => Image(StopOn) is { } on && Controls.Paint.Pixels(on) is { Height: > 0 } px ? (double)px.Width / px.Height : PieceAspect;

    public static Color ParseColor(string? text, Color fallback) => Controls.Paint.ParseColor(text, fallback);
}
