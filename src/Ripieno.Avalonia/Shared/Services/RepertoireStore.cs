using System.IO;
using System.Text.Json;
using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Services;

/// <summary>
/// The repertoires on disk: one JSON file each in the settings folder, under Repertori. The name of the
/// repertoire is the file name, so the user can copy them between PCs by hand.
/// </summary>
public static class RepertoireStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where they are; only a film sets another one, so the organist's own repertoires are neither seen nor written.</summary>
    public static string Folder { get => _folder ?? Path.Combine(PlayerSettings.Folder, "Repertori"); set => _folder = value; }
    private static string? _folder;

    /// <summary>Names of the saved repertoires, in alphabetical order.</summary>
    public static List<string> Names()
    {
        try
        {
            if (!Directory.Exists(Folder)) return new List<string>();
            return Directory.EnumerateFiles(Folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("repertori non letti", ex);
            return new List<string>();
        }
    }

    public static Repertoire? Load(string name)
    {
        try
        {
            string path = PathOf(name);
            if (!File.Exists(path)) return null;
            var r = JsonSerializer.Deserialize<Repertoire>(File.ReadAllText(path), Json);
            if (r != null)
            {
                r.Name = name;
                // the moments always come in the order of the liturgy, also in lists moved by hand before 6 Nov 2026
                Ripieno.Player.Engine.Liturgy.MassMoments.Sort(r.Items);
            }
            return r;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("repertorio non letto", ex);
            return null;
        }
    }

    public static void Save(Repertoire repertoire)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            Ripieno.Core.Io.SafeFile.WriteAllText(PathOf(repertoire.Name), JsonSerializer.Serialize(repertoire, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("repertorio non salvato", ex);
        }
    }

    public static void Delete(string name)
    {
        try { File.Delete(PathOf(name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("repertorio non eliminato", ex); }
    }

    public static void Rename(Repertoire repertoire, string newName)
    {
        newName = SafeName(newName);
        if (newName.Length == 0 || newName == repertoire.Name) return;
        Delete(repertoire.Name);
        repertoire.Name = newName;
        Save(repertoire);
    }

    /// <summary>A name that can be a file name.</summary>
    public static string SafeName(string name)
    {
        var bad = Ripieno.Core.Io.FileNames.Invalid;
        return new string(name.Trim().Where(c => Array.IndexOf(bad, c) < 0).ToArray());
    }

    private static string PathOf(string name) => Path.Combine(Folder, SafeName(name) + ".json");
}
