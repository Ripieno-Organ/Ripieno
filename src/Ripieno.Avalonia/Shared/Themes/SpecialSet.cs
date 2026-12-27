using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ripieno.Player.Services;

namespace Ripieno.Player.Themes;

/// <summary>
/// A special set (7 Dec 2026, user: «dei set speciali dove non si può scegliere sfondo tastiere pedaliere, sono set a sé
/// ma fatti molto bene»): a background, its keyboards and its pedalboard taken together from pictures, the pieces cut
/// from them (<c>tools/temi-speciali/ritaglia.py</c>) and put together by Ripieno, each key a piece of its own. A mode of
/// its own beside the themed console, the kits and the 3D: only the stops and their lettering are still chosen apart.
/// The owner of which set an organ shows and of every measure taken on the pictures.
/// </summary>
public sealed class SpecialSet
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>
    /// The names the set had before (13 Dec 2026: «Noce gotico con pomelli d'ottone» became «Noce gotico»): an organ that
    /// saved one keeps its set, and its stops through <see cref="ConsoleTheme.CurrentName"/>.
    /// </summary>
    public string[] Formerly { get; init; } = [];

    private bool Called(string? name) => name == Name || Formerly.Contains(name);

    /// <summary>The folder of its file and pictures (<see cref="ThemeFiles.Special"/>).</summary>
    [JsonIgnore] public string Folder { get; private set; } = "";

    /// <summary>Keyboards, pedalboard and background of the set: never offered among the ordinary choices.</summary>
    [JsonIgnore] public KeyboardTheme Keys { get; private set; } = null!;
    [JsonIgnore] public PedalboardTheme Pedals { get; private set; } = null!;
    [JsonIgnore] public ConsoleTheme Ground { get; private set; } = null!;

    /// <summary>
    /// The set's own stops, cut from its pictures (12 Dec 2026: knob and brass plate of the «Noce gotico» picture),
    /// offered among the stops and chosen with the set; null = the set has none, the stops are chosen apart.
    /// </summary>
    [JsonIgnore] public ConsoleTheme? Stops { get; private set; }

    /// <summary>
    /// <c>"Stops": "&lt;name of another set&gt;"</c> in the file: the set uses that set's stops, no copy of the pictures
    /// (13 Dec 2026, user: «togline uno che sono identici»); resolved by <see cref="ShareStops"/>.
    /// </summary>
    private string? _stopsOf;

    /// <summary>What the set's own stops look like (their file part and the bytes of every picture it names): equal = a duplicate.</summary>
    private string? _stopsPrint;

    /// <summary>How many different naturals, sharps, pedals and pedal sharps were cut.</summary>
    public int Naturals { get; init; }
    public int Sharps { get; init; }
    public int PedalNaturals { get; init; }
    public int PedalSharps { get; init; }

    // ---- the keyboards, in widths of a natural (15.25 pixels of the first set's picture; each set gives its own)

    /// <summary>The wood behind the keys, where the keyboard's name is written.</summary>
    public double Board { get; init; } = 0.5;

    /// <summary>A natural from where it leaves the board to the foot of its front face.</summary>
    public double NaturalLength { get; init; } = 3.6;

    /// <summary>
    /// The wood under a manual's keys, down to the board of the next one (no gap): in the picture a manual comes again every
    /// 5.0 naturals, 3.6 of keys and 1.4 of wood that is the slip of one and the board of the next (8 Dec 2026, user:
    /// «avvicina le tastiere come l'originale»).
    /// </summary>
    public double Slip { get; init; } = 0.9;

    /// <summary>The picture of a sharp, wider than its body by the shadow it throws: its size, how far above the naturals it starts, its body.</summary>
    public double SharpWidth { get; init; } = 17 / 15.25;
    public double SharpLength { get; init; } = 36 / 15.25;
    public double SharpLead { get; init; } = 2 / 15.25;
    public double SharpBody { get; init; } = 9 / 15.25;
    public double SharpBodyLength { get; init; } = 31 / 15.25;

    /// <summary>A cheek block: its width, how far under the top of the naturals it starts and how far below their foot it ends.</summary>
    public double CheekWidth { get; init; } = 2;
    public double CheekTop { get; init; } = 2 / 15.25;
    public double CheekBelow { get; init; } = 18 / 15.25;

    // ---- the pedalboard, in pitches of its pedals (14.6 pixels of the picture)

    /// <summary>The wood of a pedal, without the dark gap beside it (11 of the 14.6 pixels).</summary>
    public double PedalBar { get; init; } = 11 / 14.6;
    public double PedalLength { get; init; } = 95 / 14.6;

    /// <summary>
    /// How much longer than in the picture a pedal may be drawn: the picture sees them foreshortened, and pedals as short
    /// as there left a knee board as tall as the keyboards (8 Dec 2026).
    /// </summary>
    public double PedalStretch { get; init; } = 1.4;

    /// <summary>
    /// The room left between E and F and between B and C, in pitches (the other pedalboards leave 0.45; the Gothic picture
    /// leaves the place of a missing sharp, 1).
    /// </summary>
    public double PedalGap { get; init; } = 0.45;

    /// <summary>A sharp starts this much further back than the naturals, with its block.</summary>
    public double PedalSharpLead { get; init; } = 9 / 14.6;

    // ---- the front rail of the pedals' bay, in pixels of the background

    /// <summary>
    /// The top edge of the front rail in the middle of the floor, and how much higher it is at the floor's two sides (an
    /// arc): the pedals end just before it, following it (8 Dec 2026, user: «mi vai sopra il legno e non è reale,
    /// fermati prima»).
    /// </summary>
    public double RailEdge { get; init; }
    public double RailRise { get; init; }

    /// <summary>The depth of the floor the pedals need, in pitches: their room is never made deeper.</summary>
    [JsonIgnore] public double PedalDepth => (PedalLength + PedalSharpLead) * PedalStretch * PedalFloor.Height / (RailEdge - RailRise - PedalFloor.Y);

    // ---- the background, in pixels of its picture

    public Size GroundSize { get; init; }

    /// <summary>
    /// The outer frame, cut from the picture of the keyboards (7 Dec 2026, user: «usa tutto l'interno della cornice per gli
    /// stop», the panels of the background were «veramente piccoli»): the carved corner, the height of that picture and
    /// the width of the frame's side. The stops take all the inside, on the wood of the background's panels.
    /// </summary>
    public Size FrameCorner { get; init; }
    public double FrameHeight { get; init; }
    public double FrameSide { get; init; }

    /// <summary>
    /// The arch under the corner, where the frame curves down into the side (<c>cornice-arco-*.png</c>, see-through inside
    /// the curve); empty = the set has none. 12 Dec 2026, user: «negli spigoli è rimasto l'angolo dello sfondo».
    /// </summary>
    public Size FrameArch { get; init; }

    /// <summary>The bay in the middle, from its left post to its right one.</summary>
    public double CentreLeft { get; init; }
    public double CentreRight { get; init; }

    /// <summary>The dark bay of the keyboards (cheeks included) and the floor of the pedals' bay.</summary>
    public Rect KeysBay { get; init; }
    public Rect PedalFloor { get; init; }

    /// <summary>Where the knee board starts and ends (between the two bays).</summary>
    public double KneeTop { get; init; }
    public double KneeBottom { get; init; }

    /// <summary>The sets in the theme files (<see cref="ThemeFiles.Special"/>): «Noce scuro intagliato» (7 Dec 2026), «Noce gotico» (12 Dec 2026).</summary>
    public static IReadOnlyList<SpecialSet> All { get; private set; } = LoadFrom();

    /// <summary>The sets read again from their files (after «Importa tema speciale…», ThemeImport).</summary>
    internal static void Reload() => All = LoadFrom();

    /// <summary>The set whose own stops look exactly as these (file part + pictures), so an imported set can use them by name; null = none.</summary>
    internal static SpecialSet? WithStopsLike(JsonObject stops, string folder) =>
        StopsPrint(stops, folder) is var print ? All.FirstOrDefault(s => s._stopsPrint == print) : null;

    /// <summary>The sets under the given theme roots (default: the program's and the user's), their stops shared.</summary>
    internal static List<SpecialSet> LoadFrom(IReadOnlyList<string>? roots = null) =>
        ShareStops(ThemeFiles.Load(ThemeFiles.Special, Read, s => s.Name, roots));

    /// <summary>
    /// One stop theme for one look (13 Dec 2026, user: «quando importiamo i temi speciali dobbiamo stare attenti a non fare
    /// doppioni di stop»): a set naming another set's stops gets that set's theme, and a set whose stops are the same as
    /// an earlier set's (same file part, same pictures byte for byte, e.g. an imported set carrying a copy) gets the
    /// earlier one, so «Registri» never lists the same knob twice. The saved name of a dropped theme is read through
    /// <see cref="ConsoleTheme.CurrentName"/>.
    /// </summary>
    private static List<SpecialSet> ShareStops(List<SpecialSet> sets)
    {
        for (int i = 0; i < sets.Count; i++)
        {
            var set = sets[i];
            if (set._stopsOf != null)
                set.Stops = sets.FirstOrDefault(s => s.Called(set._stopsOf) && s._stopsOf == null)?.Stops;
            else if (set._stopsPrint != null && sets.Take(i).FirstOrDefault(s => s._stopsPrint == set._stopsPrint) is { } same)
                set.Stops = same.Stops;
        }
        return sets;
    }

    /// <summary>The print of a set's stops: their file part without the name, then the bytes of each picture it names in the folder.</summary>
    private static string StopsPrint(JsonObject stops, string folder)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var part = (JsonObject)stops.DeepClone();
        part.Remove("Name");
        sha.AppendData(System.Text.Encoding.UTF8.GetBytes(part.ToJsonString()));
        foreach (var value in part.Select(p => p.Value).OfType<JsonValue>())
            if (value.TryGetValue(out string? file) && file.Length > 0 && file.IndexOfAny(Ripieno.Core.Io.FileNames.Invalid) < 0
                && Path.Combine(folder, file) is var path && File.Exists(path))
                sha.AppendData(File.ReadAllBytes(path));
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>
    /// The file gives the keyboard's measures in pixels of its picture with <c>Key</c>, the width of a natural there, and
    /// the pedals' with <c>Pedal</c>, the pitch of a pedal (as they are measured, by tools/temi-speciali); Ripieno keeps
    /// them in naturals and pitches. Board and Slip are given in naturals already.
    /// </summary>
    private static string[] KeyMeasures => [nameof(NaturalLength), nameof(SharpWidth), nameof(SharpLength), nameof(SharpLead), nameof(SharpBody), nameof(SharpBodyLength), nameof(CheekWidth), nameof(CheekTop), nameof(CheekBelow)];
    private static string[] PedalMeasures => [nameof(PedalBar), nameof(PedalLength), nameof(PedalSharpLead)];

    /// <summary>
    /// A set from its file: its measures, and its keyboards (<c>Keys</c>), pedalboard (<c>Pedals</c>), background
    /// (<c>Ground</c>) and own stops (<c>Stops</c>, optional) as the themes of their kinds, named after the set.
    /// </summary>
    private static SpecialSet? Read(JsonObject json, string folder)
    {
        foreach (var (measures, unit) in new[] { (KeyMeasures, "Key"), (PedalMeasures, "Pedal") })
            if (json[unit] is JsonValue u && u.GetValue<double>() is var size and > 0)
                foreach (var m in measures)
                    if (json[m] is JsonValue v) json[m] = v.GetValue<double>() / size;
        if (ThemeFiles.As<SpecialSet>(json) is not { } set || string.IsNullOrWhiteSpace(set.Name)) return null;
        JsonObject Part(string name)
        {
            var part = json[name] as JsonObject ?? [];
            part["Name"] = set.Name;
            return part;
        }
        set.Folder = folder;
        var keys = Part("Keys");
        keys["Description"] = set.Description;
        keys["Model"] = nameof(KeyModel.Sprites);
        keys["Sprites"] = set.Name;
        set.Keys = ThemeFiles.As<KeyboardTheme>(keys)!;
        var pedals = Part("Pedals");
        pedals["Description"] = set.Description;
        pedals["Sprites"] = set.Name;
        set.Pedals = ThemeFiles.As<PedalboardTheme>(pedals)!;
        set.Ground = ConsoleTheme.Read(Part("Ground"), folder)!;
        set.Ground.Special = set.Name;
        // the set's own stops (12 Dec 2026, the knob and brass plate of «Noce gotico»), their pictures in its folder
        if (json["Stops"] is JsonObject stops)
        {
            set.Stops = ConsoleTheme.Read(Part("Stops"), folder);
            set._stopsPrint = StopsPrint(stops, folder);
        }
        // or another set's stops, by its name (13 Dec 2026): no copy of the same pictures
        else if (json["Stops"] is JsonValue other && other.TryGetValue(out string? name) && !string.IsNullOrWhiteSpace(name))
            set._stopsOf = name;
        return set;
    }

    /// <summary>The set called so; the first one for an unknown name.</summary>
    public static SpecialSet? Named(string? name) => All.FirstOrDefault(s => s.Called(name)) ?? All.FirstOrDefault();

    /// <summary>The set a keyboard, a pedalboard or a background belongs to (their <c>Sprites</c> / <c>Special</c>); null for the ordinary ones.</summary>
    public static SpecialSet? Owning(string? name) => name == null ? null : All.FirstOrDefault(s => s.Called(name));

    /// <summary>Whether the «Console» button of an organ shows a special set (the 3D organ wins, as over the kits).</summary>
    public static bool IsOn(OrganView view) =>
        view.ConsoleSpecial == true && !(Controls.Organ3D.Console3DBuild.Included && view.Console3D == true);

    /// <summary>The special set an organ shows, null when it shows something else.</summary>
    public static SpecialSet? Of(OrganView view) => IsOn(view) ? Named(view.SpecialSetName) : null;

    private readonly ConcurrentDictionary<string, Bitmap?> _pictures = new();

    /// <summary>A picture of the set (read once); null when it is not there.</summary>
    public Bitmap? Picture(string file) => _pictures.GetOrAdd(file, f =>
    {
        try
        {
            string path = Path.Combine(Folder, f);
            return File.Exists(path) ? Controls.Paint.Load(path) : null;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or UnauthorizedAccessException)
        {
            Services.AudioLoadLog.AppendError("immagine del set speciale non letta " + f, ex);
            return null;
        }
    });

    /// <summary>One of the numbered pictures of a piece («naturale-3.png»): which one is told by the note, so that it never changes.</summary>
    public Bitmap? Piece(string kind, int count, int note) => Picture($"{kind}-{(note * 5 + note / 12) % Math.Max(1, count)}.png");
}
