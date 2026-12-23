using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// Pictures drawn from the 3D model, kept on disk under a key made of what they show (previews of the 3D console,
/// keyboards in perspective): drawn once, read back in the next sessions. A broken or missing file is simply drawn again.
/// </summary>
internal static partial class PictureDiskCache
{
    /// <summary>The file for <paramref name="key"/> in the cache folder <paramref name="folder"/>.</summary>
    public static string FileOf(string folder, string key)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(Services.PlayerSettings.Folder, "Cache", folder, hash + ".png");
    }

    public static Bitmap? Load(string file)
    {
        if (!File.Exists(file)) return null;
        try { return Paint.Load(file); }
        catch (Exception) { return null; } // a broken file: drawn again
    }
}
