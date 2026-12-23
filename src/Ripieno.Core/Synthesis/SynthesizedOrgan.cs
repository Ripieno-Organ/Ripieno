using System.IO.Compression;

namespace Ripieno.Core.Synthesis;

/// <summary>
/// A synthesized organ in one file (19 Nov 2026, user: «si confonde con i .organ di GrandOrgue, questo è un organo specifico
/// solo per Ripieno, diamo un'estensione diversa»): a zip of the organ folder — the .organ with the disposition and the console,
/// the pictures, the shared measures and a sintesi.json per stop, no WAV. GrandOrgue cannot play it (it has no samples), so it
/// must never look like a .organ: only Ripieno's import opens it, unpacks it in its work folder and makes the pipes there
/// (<see cref="SynthesizedSamples"/>).
/// </summary>
public static class SynthesizedOrgan
{
    public const string Extension = ".ripienoSintesi";

    public static bool Is(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Packs <paramref name="folder"/> (which holds one .organ) into <paramref name="file"/>; the preview picture is left out.</summary>
    public static void Pack(string folder, string file)
    {
        if (Directory.GetFiles(folder, "*.organ").Length != 1) throw new InvalidOperationException("La cartella deve contenere un solo .organ: " + folder);
        string temp = file + ".parziale";
        File.Delete(temp);
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            foreach (string f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                if (Path.GetFileName(f).Equals("anteprima.png", StringComparison.OrdinalIgnoreCase)) continue;
                string rel = Path.GetRelativePath(folder, f).Replace('\\', '/');
                // measures and descriptions are gzipped already: stored, not squeezed twice
                bool packed = f.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) || f.EndsWith(SynthesizedSamples.FileName, StringComparison.OrdinalIgnoreCase)
                              || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                zip.CreateEntryFromFile(f, rel, packed ? CompressionLevel.NoCompression : CompressionLevel.SmallestSize);
            }
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>The organ's name (ChurchName of its .organ, else the .organ's file name), read without unpacking; null when unreadable.</summary>
    public static string? OrganName(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".organ", StringComparison.OrdinalIgnoreCase) && !e.FullName.Contains('/'));
            if (entry == null) return null;
            using var reader = new StreamReader(entry.Open(), System.Text.Encoding.Latin1);
            for (string? line; (line = reader.ReadLine()) != null;)
                if (line.StartsWith("ChurchName=", StringComparison.OrdinalIgnoreCase) && line.Length > "ChurchName=".Length)
                    return line["ChurchName=".Length..].Trim();
            return Path.GetFileNameWithoutExtension(entry.Name);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Unpacks <paramref name="file"/> under <paramref name="workRoot"/> and returns the path of its .organ. The folder is named
    /// by the file's date and size, so an organ changed since is never read through descriptions kept from the old one; older
    /// unpacks of the same organ are deleted.
    /// </summary>
    public static string Unpack(string file, string workRoot)
    {
        var info = new FileInfo(file);
        string stem = Path.GetFileNameWithoutExtension(file);
        string target = Path.Combine(workRoot, $"{stem}-{info.LastWriteTimeUtc.Ticks:x}-{info.Length:x}");
        if (Directory.Exists(workRoot))
            foreach (string old in Directory.GetDirectories(workRoot, stem + "-*"))
                if (!old.Equals(target, StringComparison.OrdinalIgnoreCase))
                    try { Directory.Delete(old, recursive: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string done = Path.Combine(target, ".completo");
        if (!File.Exists(done))
        {
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            ZipFile.ExtractToDirectory(file, target);
            File.WriteAllText(done, "");
        }
        return Directory.GetFiles(target, "*.organ").Single();
    }
}
