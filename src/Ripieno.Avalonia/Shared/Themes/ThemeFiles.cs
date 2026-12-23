using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Ripieno.Player.Themes;

/// <summary>
/// Where every theme lives (12 Dec 2026, user: «tutto in una cartella divisa per tipologia … un giorno uno potrebbe
/// scaricarsi il nuovo tema dal portale»): one folder per theme, its <c>theme.json</c> and its pictures, inside a folder
/// per kind, in <c>Themes</c> beside the program (the ones shipped with Ripieno) and in <c>%AppData%\Ripieno\Themes</c>
/// (the user's own and the downloaded ones). The owner of those places, of how a theme file is read and of the order of
/// the themes; each kind of theme reads its own fields. Only the looks made from the 3D models stay in the program.
/// </summary>
public static class ThemeFiles
{
    /// <summary>The kinds, each a folder: the stops (with the background they bring), backgrounds alone, keyboards, pedalboards, special sets.</summary>
    public const string Stops = "Stops", Backgrounds = "Backgrounds", Keyboards = "Keyboards", Pedalboards = "Pedalboards", Special = "Special";

    /// <summary>The file of a theme, in its folder.</summary>
    public const string FileName = "theme.json";

    public static string ProgramRoot => Path.Combine(AppContext.BaseDirectory, "Themes");
    public static string UserRoot => Path.Combine(Services.PlayerSettings.Folder, "Themes");

    /// <summary>Whether a theme's folder is one shipped with Ripieno.</summary>
    public static bool IsShipped(string? folder) =>
        folder != null && Path.GetFullPath(folder).StartsWith(Path.GetFullPath(ProgramRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Fields every theme file may have besides its own: <c>Kind</c> (one of the folders above, for a theme received as a
    /// single file) and <c>Order</c> (where it stands in the lists; the themes without one come last, by name).
    /// </summary>
    public const string KindField = "Kind", OrderField = "Order";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new SizeConverter(), new RectConverter() },
    };

    private static readonly JsonDocumentOptions Document = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// Every theme of a kind: the shipped ones, then the user's; a name already met is skipped (the shipped theme wins);
    /// sorted by their <c>Order</c>. <paramref name="read"/> makes the theme from its file and its folder (null = skip it);
    /// a file that cannot be read is written in the log and skipped, the others still load. <paramref name="roots"/>
    /// replaces the two places (tests).
    /// </summary>
    public static List<T> Load<T>(string kind, Func<JsonObject, string, T?> read, Func<T, string> name, IReadOnlyList<string>? roots = null) where T : class
    {
        var found = new List<(double Order, string Name, T Theme)>();
        foreach (var root in roots ?? [ProgramRoot, UserRoot])
        {
            string folder = Path.Combine(root, kind);
            if (!Directory.Exists(folder)) continue;
            foreach (var dir in Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase))
            {
                string file = Path.Combine(dir, FileName);
                if (!File.Exists(file)) continue;
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(file), documentOptions: Document) is not JsonObject json) continue;
                    if (read(json, dir) is not { } theme) continue;
                    string themeName = name(theme);
                    if (found.Any(f => f.Name == themeName)) continue;
                    double order = json[OrderField] is JsonValue value && value.TryGetValue(out double o) ? o : double.MaxValue;
                    found.Add((order, themeName, theme));
                }
                // whatever is wrong in one theme (a file written by hand, a downloaded one) only skips that theme
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Services.AudioLoadLog.AppendError("tema non letto " + dir, ex);
                }
            }
        }
        return found.OrderBy(f => f.Order).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Select(f => f.Theme).ToList();
    }

    /// <summary>The theme of a file as the class of its kind; the fields it does not give keep the class's own values.</summary>
    public static T? As<T>(JsonObject json) => json.Deserialize<T>(Json);

    /// <summary>A size written as [width, height].</summary>
    private sealed class SizeConverter : JsonConverter<Size>
    {
        public override Size Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<double[]>(ref reader, options) is [var w, var h] ? new Size(w, h) : throw new JsonException("una misura vuole [larghezza, altezza]");

        public override void Write(Utf8JsonWriter writer, Size value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new[] { value.Width, value.Height }, options);
    }

    /// <summary>A rectangle written as [left, top, width, height].</summary>
    private sealed class RectConverter : JsonConverter<Rect>
    {
        public override Rect Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<double[]>(ref reader, options) is [var x, var y, var w, var h] ? new Rect(x, y, w, h) : throw new JsonException("un riquadro vuole [sinistra, alto, larghezza, altezza]");

        public override void Write(Utf8JsonWriter writer, Rect value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new[] { value.X, value.Y, value.Width, value.Height }, options);
    }
}
