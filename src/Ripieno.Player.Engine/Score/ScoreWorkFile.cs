namespace Ripieno.Player.Engine.Score;

/// <summary>
/// The canto's music written into a work folder of Ripieno, to be opened in the «Editor partiture» and taken back
/// (2 Dec 2026). The canto's own data (sections, order, stops, speed, stanzas) is never touched: only the music inside
/// the package changes. Until 19 Dec 2026 the same file went to MuseScore too («Modifica in MuseScore», removed: who
/// wants MuseScore exports from the Editor partiture and imports the result).
/// </summary>
public static class ScoreWorkFile
{
    public static bool IsMidi(string extension) => extension.ToLowerInvariant() is ".mid" or ".midi";

    /// <summary>A file name made of the canto's title.</summary>
    public static string FileName(string title)
    {
        var invalid = Ripieno.Core.Io.FileNames.Invalid;
        string name = new string(title.Select(c => invalid.Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.');
        return name.Length == 0 ? "Canto" : name.Length > 80 ? name[..80].Trim() : name;
    }

    /// <summary>
    /// Writes the music into <paramref name="folder"/> (emptied first: only this canto's round trip lives there) as
    /// «title.ext», and returns the file to open.
    /// </summary>
    public static string Export(string folder, string title, byte[] music, string extension)
    {
        if (Directory.Exists(folder))
            foreach (var old in Directory.EnumerateFiles(folder))
                try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, FileName(title) + extension.ToLowerInvariant());
        File.WriteAllBytes(path, IsMidi(extension) ? music : Titled(music, title));
        return path;
    }

    /// <summary>The title on the score is the canto's name too; a score that cannot be read goes out as it is (who opens it says what is wrong).</summary>
    private static byte[] Titled(byte[] music, string title)
    {
        try { return MusicXmlEdit.SetTitle(music, title); }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { return music; }
    }
}
