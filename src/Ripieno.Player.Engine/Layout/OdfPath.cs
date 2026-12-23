namespace Ripieno.Player.Engine.Layout;

/// <summary>Where a file named in an ODF is: relative to the folder of the .organ, or rooted; null when it is not there.</summary>
public static class OdfPath
{
    public static string? Resolve(string? baseDirectory, string? odfRelativePath)
    {
        if (string.IsNullOrWhiteSpace(odfRelativePath)) return null;
        string normalized = odfRelativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (!Path.IsPathRooted(normalized) && string.IsNullOrEmpty(baseDirectory)) return null;
        // Linux: the spelling of a Windows-made .organ may not match the case on disk
        string full = Ripieno.Core.Io.RealPathResolver.FindIgnoringCase(
            Path.IsPathRooted(normalized) ? normalized : Path.GetFullPath(Path.Combine(baseDirectory!, normalized)));
        return File.Exists(full) ? full : null;
    }
}
