using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ripieno.Player.Services;

/// <summary>
/// Where the pictures of the library cards are kept: PNG files in the settings folder, one or two per organ file (its own
/// console, and the organ as it was last played). No drawing here, so every front end (WPF, Avalonia) reads the same files;
/// <see cref="OrganScreenshots"/> makes them.
/// </summary>
public static class OrganPictureFiles
{
    public static string FolderPath => Path.Combine(PlayerSettings.Folder, "Screenshots");

    /// <summary>
    /// What the library card of an organ (by its path) shows: false (default) = the organ's own graphics, as the original
    /// console draws it; true = the organ as it was last played, with the user's theme and look (a choice of each organ).
    /// </summary>
    public static Func<string, bool> ShowLastUse { get; set; } = _ => false;

    /// <param name="original">The picture of the organ's own console, apart from the one of the user's look.</param>
    public static string PathFor(string organPath, bool original = false)
    {
        string key = Path.GetFullPath(organPath).ToLowerInvariant();
        string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(FolderPath, hash + (original ? "-originale" : "") + ".png");
    }

    /// <summary>The files a library card may show, the wanted one first (by <see cref="ShowLastUse"/>).</summary>
    public static string[] ForCard(string organPath)
    {
        bool lastUse = ShowLastUse(organPath);
        return [PathFor(organPath, original: !lastUse), PathFor(organPath, original: lastUse)];
    }
}
