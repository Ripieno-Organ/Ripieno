using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Services;

/// <summary>
/// Our .cmb: the generals and divisionals the organist stored, one JSON file per organ in
/// %AppData%\Ripieno\Combinations. They override the ODF's on the next load.
/// </summary>
public static class CombinationStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where they are; only a film sets another one, so the organist's own memories are neither seen nor written.</summary>
    public static string Folder { get => _folder ?? Path.Combine(PlayerSettings.Folder, "Combinations"); set => _folder = value; }
    private static string? _folder;

    /// <summary>
    /// The organ's name keeps the folder readable; the hash of the full path tells apart two
    /// organs with the same file name in different folders.
    /// </summary>
    public static string FileFor(string organPath) => FileIn(Folder, organPath);

    /// <summary>The organ's own JSON file in <paramref name="folder"/> (combinations, voicing): its name + a hash of its full path.</summary>
    public static string FileIn(string folder, string organPath)
    {
        string full = Path.GetFullPath(organPath);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant()));
        string name = Path.GetFileNameWithoutExtension(full);
        foreach (char c in Ripieno.Core.Io.FileNames.Invalid) name = name.Replace(c, '_');
        return Path.Combine(folder, $"{name}-{Convert.ToHexString(hash, 0, 4).ToLowerInvariant()}.json");
    }

    /// <summary>
    /// The organ opened at <paramref name="old"/> is now at <paramref name="now"/> (its folder moved): the files named by that
    /// path, memories and voicing, take the new name. One already there is the organ's own by now, and stays.
    /// </summary>
    public static void Follow(string settingsFolder, string old, string now)
    {
        foreach (string kind in new[] { "Combinations", "Intonazione" })
        {
            string from = FileIn(Path.Combine(settingsFolder, kind), old), to = FileIn(Path.Combine(settingsFolder, kind), now);
            try { if (File.Exists(from) && !File.Exists(to)) File.Move(from, to); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("memorie non spostate " + from, ex); }
        }
    }

    /// <summary>
    /// Puts back what was stored for this organ and saves again after every store.
    /// Call once after building the controller.
    /// </summary>
    public static void Attach(OrganController organ, string organPath)
    {
        string file = FileFor(organPath);
        if (Load(file) is { } snapshot)
            lock (organ.Sync) organ.ImportCombinations(snapshot);
        // Raised inside the piston press, so the organ is already locked
        organ.CombinationStored += () => Save(file, organ.ExportCombinations());
    }

    private static CombinationSnapshot? Load(string file)
    {
        try
        {
            return Ripieno.Core.Io.SafeFile.Read(file, text => JsonSerializer.Deserialize<CombinationSnapshot>(text, Json));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged file must not stop the organ from loading: the ODF combinations are used
            AudioLoadLog.AppendError("combinazioni non lette " + file, ex);
            return null;
        }
    }

    private static void Save(string file, CombinationSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            // Written aside and swapped (SafeFile), so a crash mid-write does not lose every stored combination
            Ripieno.Core.Io.SafeFile.WriteAllText(file, JsonSerializer.Serialize(snapshot, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to save is not worth interrupting the music
            AudioLoadLog.AppendError("combinazioni non salvate " + file, ex);
        }
    }
}
