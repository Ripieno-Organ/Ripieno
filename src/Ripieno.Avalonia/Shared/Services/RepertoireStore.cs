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

    /// <summary>The repertoire of this name; null = none, or one that is there and could not be read (<paramref name="why"/> says it).</summary>
    public static Repertoire? Load(string name) => Load(name, out _);

    public static Repertoire? Load(string name, out string? why)
    {
        why = null;
        try
        {
            var r = Ripieno.Core.Io.SafeFile.Read(PathOf(name), text => JsonSerializer.Deserialize<Repertoire>(text, Json));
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
            why = ex.Message;
            return null;
        }
    }

    /// <summary>A repertoire of this name is there (whatever its capitals); <paramref name="except"/> = the one being renamed.</summary>
    public static bool Taken(string name, string? except = null) =>
        SafeName(name) is { Length: > 0 } safe && !string.Equals(safe, except, StringComparison.OrdinalIgnoreCase)
        && Names().Contains(safe, StringComparer.OrdinalIgnoreCase);

    /// <summary>False = not written (a full disk, no rights), said in the log.</summary>
    public static bool Save(Repertoire repertoire)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            Ripieno.Core.Io.SafeFile.WriteAllText(PathOf(repertoire.Name), JsonSerializer.Serialize(repertoire, Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("repertorio non salvato", ex);
            return false;
        }
    }

    public static void Delete(string name)
    {
        try { File.Delete(PathOf(name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("repertorio non eliminato", ex); }
    }

    /// <summary>The new name written first, then the old file goes: false = nothing changed (a name taken, a disk that does not write).</summary>
    public static bool Rename(Repertoire repertoire, string newName)
    {
        string old = repertoire.Name;
        newName = SafeName(newName);
        if (newName.Length == 0 || newName == old || Taken(newName, except: old)) return false;
        bool onlyCapitals = string.Equals(newName, old, StringComparison.OrdinalIgnoreCase);
        if (onlyCapitals)
            try { if (File.Exists(PathOf(old))) File.Move(PathOf(old), PathOf(newName)); }   // one file on Windows, whatever its capitals
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("repertorio non rinominato", ex); return false; }
        repertoire.Name = newName;
        if (!Save(repertoire)) { repertoire.Name = old; return false; }
        if (!onlyCapitals) Delete(old);
        return true;
    }

    /// <summary>A name that can be a file name.</summary>
    public static string SafeName(string name)
    {
        var bad = Ripieno.Core.Io.FileNames.Invalid;
        return new string(name.Trim().Where(c => Array.IndexOf(bad, c) < 0).ToArray());
    }

    private static string PathOf(string name) => Path.Combine(Folder, SafeName(name) + ".json");
}
