using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Ripieno.Player.Themes;

/// <summary>
/// A theme in one file (13 Dec 2026, user: «il prossimo tema speciale facciamo solo in un file e mi fai il bottone di
/// importazione»): a <c>.ripienoTema</c> is a zip of the theme's folder, its <c>theme.json</c> (with <c>Kind</c>, see
/// <see cref="ThemeFiles.KindField"/>) and its pictures side by side. The owner of that file: making it from a folder
/// (<see cref="Pack"/>, <c>Ripieno.exe --impacchetta-tema</c>) and putting it among the user's themes
/// (<see cref="Import"/>, «Importa tema speciale…» in Aspetto). For now only special sets are imported.
/// </summary>
public static class ThemeImport
{
    public const string Extension = ".ripienoTema";

    /// <summary>Biggest file taken from a theme (a background picture is a few MB) and biggest theme in all.</summary>
    private const long MaxEntry = 64L << 20, MaxTotal = 512L << 20;

    /// <summary>Every file of a theme's folder (not its subfolders) into one <c>.ripienoTema</c>.</summary>
    public static void Pack(string folder, string file)
    {
        if (!File.Exists(Path.Combine(folder, ThemeFiles.FileName))) throw new InvalidDataException(L.T("Nella cartella manca theme.json") + ": " + folder);
        string temp = file + ".part";
        File.Delete(temp);
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            foreach (var path in Directory.GetFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
                zip.CreateEntryFromFile(path, Path.GetFileName(path), CompressionLevel.Optimal);
        File.Move(temp, file, true);
    }

    /// <summary>What an import did: the theme's name (a free one when it was taken), its folder, and the set whose stops it uses when its own were the same.</summary>
    public sealed record Imported(string Name, string Folder, string? StopsOf);

    /// <summary>
    /// The theme of a <c>.ripienoTema</c> into the user's themes (<see cref="ThemeFiles.UserRoot"/>): never over another
    /// theme (a name already there gets « 2», « 3»..., as every import in Ripieno), stops the same as an existing set's
    /// are not copied but named (no second card of the same knob), then the sets are read again. Throws with a message
    /// to show when the file is not a theme Ripieno can take.
    /// </summary>
    public static Imported Import(string file, string? userRoot = null)
    {
        using var zip = ZipFile.OpenRead(file);
        // only plain files at the top, of a sane size: nothing can be written outside the theme's folder
        var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
        if (entries.Any(e => e.FullName != e.Name || e.Name.IndexOfAny(Ripieno.Core.Io.FileNames.Invalid) >= 0 || e.Length > MaxEntry)
            || entries.Sum(e => e.Length) > MaxTotal)
            throw new InvalidDataException(L.T("Il file non è un tema di Ripieno: contiene cartelle o file troppo grandi"));
        var main = entries.FirstOrDefault(e => e.Name.Equals(ThemeFiles.FileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException(L.T("Il file non è un tema di Ripieno: manca theme.json"));
        JsonObject json;
        using (var reader = new StreamReader(main.Open()))
            json = JsonNode.Parse(reader.ReadToEnd(), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new InvalidDataException(L.T("Il file non è un tema di Ripieno: theme.json non si legge"));
        string kind = json[ThemeFiles.KindField]?.GetValue<string>() ?? "";
        if (!kind.Equals(ThemeFiles.Special, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("Per ora si importano solo i temi speciali"));
        string name = (json["Name"]?.GetValue<string>() ?? "").Trim();
        if (name.Length == 0) throw new InvalidDataException(L.T("Il file non è un tema di Ripieno: il tema non ha un nome"));

        // a free name and a free folder
        var taken = SpecialSet.All.Select(s => s.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        string free = name;
        for (int n = 2; taken.Contains(free); n++) free = $"{name} {n}";
        json["Name"] = free;
        string kindFolder = Path.Combine(userRoot ?? ThemeFiles.UserRoot, ThemeFiles.Special);
        string stem = string.Concat(free.Select(c => Ripieno.Core.Io.FileNames.Invalid.Contains(c) ? '_' : c)).Trim(' ', '.');
        string folder = Path.Combine(kindFolder, stem);
        for (int n = 2; Directory.Exists(folder); n++) folder = Path.Combine(kindFolder, $"{stem} {n}");

        // unpacked beside, then moved in whole: a half theme is never read
        string work = folder + ".part";
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        try
        {
            foreach (var entry in entries.Where(e => e != main)) entry.ExtractToFile(Path.Combine(work, entry.Name));
            string? stopsOf = null;
            if (json["Stops"] is JsonObject stops && SpecialSet.WithStopsLike(stops, work) is { } twin)
            {
                // the same knob as a set already there: named, its pictures not kept twice
                var others = json.Where(p => p.Key != "Stops").Select(p => p.Value?.ToJsonString() ?? "").ToList();
                foreach (var picture in stops.Select(p => p.Value).OfType<JsonValue>())
                    if (picture.TryGetValue(out string? f) && File.Exists(Path.Combine(work, f)) && !others.Any(o => o.Contains('"' + f + '"')))
                        File.Delete(Path.Combine(work, f));
                json["Stops"] = twin.Name;
                stopsOf = twin.Name;
            }
            File.WriteAllText(Path.Combine(work, ThemeFiles.FileName), json.ToJsonString(ThemeFiles.Json));
            Directory.Move(work, folder);
            SpecialSet.Reload();
            // a file Ripieno cannot read as a set (written in the log by ThemeFiles.Load) is not left among the themes
            if (userRoot == null && SpecialSet.All.All(s => s.Name != free))
            {
                Directory.Delete(folder, true);
                SpecialSet.Reload();
                throw new InvalidDataException(L.T("Il tema non si legge: il suo theme.json ha qualcosa che Ripieno non capisce"));
            }
            return new Imported(free, folder, stopsOf);
        }
        catch
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
            throw;
        }
    }
}
