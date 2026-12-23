using System.Text.Json;

namespace Ripieno.Player.Engine.Sound;

/// <summary>One bundled real room, as described in ir.json (credits are required by its CC BY 4.0 licence).</summary>
public sealed record BundledRoom(
    string File, string DisplayName, string Room, string Category, double Rt60,
    string Licence, string LicenceUrl, string Author, string Url, double DurationSeconds, string Notes)
{
    /// <summary>The line the About page shows: room, author, licence, and that the file was modified.</summary>
    public string CreditLine =>
        $"{Room} - {Author} - {Licence} ({LicenceUrl}) - modificato: ricampionato, ritagliato e normalizzato";
}

/// <summary>The real impulse responses shipped in the ImpulseResponses folder beside the exe.</summary>
public static class ImpulseResponseCatalog
{
    public const string FolderName = "ImpulseResponses";
    public const string IndexName = "ir.json";

    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, FolderName);

    /// <summary>Rooms listed in ir.json whose WAV is present; empty when the folder or index is missing or unreadable.</summary>
    public static IReadOnlyList<BundledRoom> Load(string? folder = null)
    {
        folder ??= DefaultFolder;
        string index = Path.Combine(folder, IndexName);
        if (!File.Exists(index)) return [];
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(index));
            var rooms = new List<BundledRoom>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                string file = Text(e, "file");
                if (file.Length == 0 || !File.Exists(Path.Combine(folder, file))) continue;
                rooms.Add(new BundledRoom(file, Text(e, "displayName"), Text(e, "room"), Text(e, "category"),
                    Number(e, "rt60"), Text(e, "licence"), Text(e, "licenceUrl"), Text(e, "author"),
                    Text(e, "url"), Number(e, "durationSeconds"), Text(e, "notes")));
            }
            return rooms;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException)
        {
            return [];
        }
    }

    public static string PathOf(BundledRoom room, string? folder = null) =>
        Path.Combine(folder ?? DefaultFolder, room.File);

    /// <summary>How the settings name a bundled room: this prefix and its file.</summary>
    public const string BundledPrefix = "Bundled:";

    public static string TagOf(BundledRoom room) => BundledPrefix + room.File;

    /// <summary>
    /// The bundled room a saved choice stands for. The synthetic rooms are no longer offered (9 Dec 2026, the user:
    /// their names jarred and they did little): an old «Cappella», «Chiesa»… (the default of older settings), or
    /// anything not found, becomes the church whose reverberation time is closest to it.
    /// </summary>
    public static BundledRoom? Resolve(string? room, IReadOnlyList<BundledRoom>? rooms = null)
    {
        rooms ??= Load();
        if (room != null && room.StartsWith(BundledPrefix, StringComparison.Ordinal))
        {
            string file = room[BundledPrefix.Length..];
            if (rooms.FirstOrDefault(r => string.Equals(r.File, file, StringComparison.OrdinalIgnoreCase)) is { } named) return named;
        }
        double rt60 = room != null && ImpulseResponses.IsKnown(room) ? ImpulseResponses.NominalRt60(room) : ImpulseResponses.NominalRt60("Chiesa");
        return rooms.Where(r => r.Category.Contains("church", StringComparison.OrdinalIgnoreCase) && r.Rt60 > 0)
            .OrderBy(r => Math.Abs(r.Rt60 - rt60)).FirstOrDefault() ?? rooms.FirstOrDefault();
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
