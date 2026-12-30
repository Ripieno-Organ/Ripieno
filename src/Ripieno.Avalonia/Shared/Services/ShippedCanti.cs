using System.IO;

namespace Ripieno.Player.Services;

/// <summary>
/// The organ pieces shipped with Ripieno («Canti» beside the program, the repository's Canti) put into the user's archive
/// the first time (27 Dec 2026, user: «chi apre per la prima volta Ripieno si trova già i canti nel posto giusto», on
/// Windows, macOS and Linux). Only into the default archive, once, and only while it holds nothing of the user's: an
/// archive chosen elsewhere is not touched, a file already there is never replaced, a piece deleted later does not come back.
/// </summary>
public static class ShippedCanti
{
    /// <summary>Where the pieces lie beside the program.</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Canti");

    // A file being copied: hidden, so a copy cut short is neither listed nor taken for a piece of the user's
    private const string Partial = ".ripieno-copia-";

    public static void Run(PlayerSettings settings)
    {
        if (settings.ShippedCantiDone || PlayerSettings.ReadOnly) return;
        Run(settings, Folder, PlayerSettings.DefaultSongsFolder);
        if (settings.ShippedCantiDone) settings.Save();
    }

    /// <summary>The same with the folders given, the settings changed but not written; returns how many files were copied.</summary>
    internal static int Run(PlayerSettings settings, string shipped, string archive)
    {
        if (settings.ShippedCantiDone || settings.SongsFolder is not { } chosen) return 0;
        int copied = 0;
        try
        {
            if (!string.Equals(Path.GetFullPath(chosen), Path.GetFullPath(archive), StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(shipped) || !Directory.Exists(archive)) return 0;
            var ours = Directory.EnumerateFiles(shipped).ToDictionary(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
            if (ours.Count == 0) return 0;
            // (a copy interrupted the last time leaves only files of ours: it goes on from there)
            bool usersOwn = Directory.EnumerateFiles(archive, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                .Select(f => Path.GetFileName(f)).Any(n => !ours.ContainsKey(n) && !IsSystemFile(n));
            if (!usersOwn)
            {
                foreach (string left in Directory.EnumerateFiles(archive, Partial + "*", new EnumerationOptions { AttributesToSkip = 0 }).ToList()) File.Delete(left);
                foreach (var (name, from) in ours)
                {
                    string to = Path.Combine(archive, name);
                    if (File.Exists(to)) continue;
                    string temp = Path.Combine(archive, Partial + Guid.NewGuid().ToString("N"));
                    // The bytes, not File.Copy: that also copies «read only» from a program folder that is so (an AppImage)
                    File.WriteAllBytes(temp, File.ReadAllBytes(from));
                    File.Move(temp, to);
                    copied++;
                }
            }
            settings.ShippedCantiDone = true;
            if (copied > 0) AudioLoadLog.AppendNote("canti", $"{copied} file dei canti di Ripieno messi in {archive}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("canti di Ripieno non copiati, riprovo al prossimo avvio", ex);
        }
        return copied;
    }

    // What the system leaves in a folder by itself (macOS, Windows), and a copy of ours cut short
    private static bool IsSystemFile(string name) =>
        name.StartsWith('.') || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase);
}
