namespace Ripieno.Core.Io;

/// <summary>
/// The editor never saves over an organ it did not make: it saves a copy beside it. A copy is
/// recognised by a small marker file next to the .organ (the .organ itself stays untouched, so
/// GrandOrgue sees nothing unusual). Copies stay in the same folder because the sample and image
/// paths inside an .organ are relative to where the file is.
/// </summary>
public static class EditedCopies
{
    public const string MarkerExtension = ".ripieno";

    public static string MarkerPath(string organPath) => organPath + MarkerExtension;

    /// <summary>True when the organ was saved by the editor, so it can be saved over again.</summary>
    public static bool IsOurs(string organPath) => File.Exists(MarkerPath(organPath));

    /// <summary>Writes the marker; <paramref name="original"/> is the organ the copy came from (kept in the marker for reference).</summary>
    public static void MarkOurs(string organPath, string? original)
    {
        string text = "Saved by Ripieno" + (original == null ? "" : "\r\nOriginal: " + original) + "\r\n";
        File.WriteAllText(MarkerPath(organPath), text);
    }

    /// <summary>"Name (modificato).organ" beside the organ, or "(modificato 2)" and so on if that name is taken.</summary>
    public static string NextCopyPath(string organPath)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(organPath)) ?? "";
        string name = Path.GetFileNameWithoutExtension(organPath);
        string ext = Path.GetExtension(organPath);
        string candidate = Path.Combine(folder, $"{name} (modificato){ext}");
        for (int n = 2; File.Exists(candidate); n++)
            candidate = Path.Combine(folder, $"{name} (modificato {n}){ext}");
        return candidate;
    }
}
