using System.IO;

namespace Ripieno.Player.Services;

/// <summary>
/// Where the song dialogs open (6 Nov 2026, user: "quando apri col touchscreen non devo andare chissà dove"): the moment's
/// folder of the hymn archive (Canti\Santo...), the archive itself, or the folder of the last file chosen.
/// </summary>
public static class SongFolders
{
    /// <summary>The folder to open for a song of <paramref name="moment"/> (null = any song); null = the dialog's own default.</summary>
    public static string? StartFor(PlayerSettings settings, string? moment)
    {
        string? last = Existing(settings.MidiFolder);
        if (Existing(settings.SongsFolder) is not { } root) return last;
        if (string.IsNullOrWhiteSpace(moment)) return last != null && IsInside(last, root) ? last : root;
        if (MomentFolder(root, moment) is not { } folder) return root;
        // The last song came from inside this moment (e.g. Santo\Natale): open there again
        return last != null && IsInside(last, folder) ? last : folder;
    }

    /// <summary>
    /// The subfolder of <paramref name="root"/> named like the moment, or like one of its other names (Canto mariano = Mariani,
    /// Acclamazione al Vangelo = Alleluia), case ignored; null when there is none.
    /// </summary>
    public static string? MomentFolder(string root, string moment)
    {
        try
        {
            var folders = Directory.EnumerateDirectories(root).ToList();
            return Ripieno.Player.Engine.Liturgy.MassMoments.FolderNames(moment)
                .Select(name => folders.FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.CurrentCultureIgnoreCase)))
                .FirstOrDefault(d => d != null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Existing(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) ? folder : null;

    /// <summary>True for <paramref name="parent"/> itself and everything under it.</summary>
    internal static bool IsInside(string folder, string parent)
    {
        string f = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        string p = Path.GetFullPath(parent).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return f.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }
}
