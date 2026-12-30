using System.IO.Compression;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// A hymn in one file (4 Nov 2026, the user: "un formato di Ripieno per i canti invece di avere 2 file", ".cantoRipieno"):
/// a zip holding only what Ripieno needs: the music as it came (MusicXML or MIDI, unchanged) and the canto (sections, order,
/// later the words and the stops), and everything else that belongs to the canto (3 Dec 2026, user: «meglio che i file di un
/// canto siano dentro il canto così non ci sono problemi di alcun tipo»): the scanned pages, the doubts, the title read, as
/// extra entries (<see cref="ReadExtra"/>). The PDF of the printed score stays a loose file beside it. Ripieno opens it wherever a MIDI or MusicXML file is
/// accepted; a package whose canto has no sections yet plays like the bare music (verses guessed).
/// </summary>
public static class CantoPackage
{
    public const string Extension = ".cantoRipieno";
    private const string CantoEntry = "canto.json", MusicName = "musica";

    public static bool IsPackage(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The package a loose music file becomes (same folder, same name).</summary>
    public static string PathFor(string musicPath) => Path.ChangeExtension(musicPath, Extension);

    /// <summary>The music inside: its bytes and its kind by extension (".mxl", ".musicxml", ".mid").</summary>
    public static (byte[] Bytes, string Extension) Music(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.Entries.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e.Name).Equals(MusicName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException(L.T("Il canto non contiene la musica."));
        return (Read(entry), Path.GetExtension(entry.Name).ToLowerInvariant());
    }

    /// <summary>The song inside the package, read like a loose file of its kind.</summary>
    public static MidiSong LoadSong(string path)
    {
        var (bytes, ext) = Music(path);
        return ext is ".mxl" or ".musicxml" or ".xml" ? MusicXmlSong.Read(bytes) : MidiSong.Read(bytes);
    }

    /// <summary>
    /// The canto inside (sections and order); null when it has none, no sections yet, or it cannot be read. Who is going to
    /// WRITE the canto back must use <see cref="ReadCanto"/>: here «not read» and «none» look the same.
    /// </summary>
    public static Canto? LoadCanto(string path)
    {
        try { return ReadCanto(path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The canto inside, null only when the package really has none (or no sections yet). A package that cannot be opened
    /// throws its IO error, a canto.json that cannot be understood an <see cref="InvalidDataException"/> (19 Dec 2026: a
    /// canto not read was taken for «none», the editor showed a guessed draft and «Salva» wrote it over the real one).
    /// </summary>
    public static Canto? ReadCanto(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        if (zip.GetEntry(CantoEntry) is not { } entry) return null;
        try
        {
            var canto = Canto.FromJson(System.Text.Encoding.UTF8.GetString(Read(entry)));
            return canto is { Sections.Count: > 0 } ? canto : null;
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new InvalidDataException(L.T("Le parti, l'ordine e i registri salvati in questo canto non si leggono."), ex);
        }
    }

    /// <summary>What the canto inside says of where it belongs: its moments as tags, «Anche per», its season.</summary>
    public sealed record Tags(IReadOnlyList<string> Moments, IReadOnlyList<string> AlsoFor, string? Season, bool MusicOnly = false, PieceCard? Card = null)
    {
        public static readonly Tags None = new([], [], null);
    }

    /// <summary>The tags of the canto inside (<see cref="Canto.Moments"/>, <see cref="Canto.AlsoFor"/>, <see cref="Canto.Season"/>); <see cref="Tags.None"/> when none or unreadable.</summary>
    public static Tags TagsOf(string path) => ReadTags(path) ?? Tags.None;

    /// <summary>As <see cref="TagsOf"/>, but null when the file could not be opened now (the network, another program): not «no tags».</summary>
    public static Tags? ReadTags(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(CantoEntry) is not { } entry) return Tags.None;
            return Canto.FromJson(System.Text.Encoding.UTF8.GetString(Read(entry))) is { } canto
                ? new Tags(canto.Moments, canto.AlsoFor, string.IsNullOrWhiteSpace(canto.Season) ? null : canto.Season.Trim(), canto.MusicOnly, canto.Card)
                : Tags.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or NotSupportedException)
        {
            return Tags.None;
        }
    }

    /// <summary>
    /// Writes the tags into the canto as saved in the package (<see cref="Canto.SetMoments"/>, <see cref="Canto.Season"/>),
    /// everything else in it untouched, also when it has no sections yet. A package or a canto.json that cannot be read
    /// throws (<see cref="InvalidDataException"/> or its IO error): nothing is written over what was not understood.
    /// </summary>
    public static void SetTags(string path, IEnumerable<string> moments, string? season) => Change(path, canto =>
    {
        canto.SetMoments(moments);
        canto.Season = string.IsNullOrWhiteSpace(season) ? null : season.Trim();
    });

    /// <summary>
    /// Changes the canto as saved in the package (its tags, its card…), the music and everything else in it untouched,
    /// also when it has no sections yet. A package or a canto.json that cannot be read throws
    /// (<see cref="InvalidDataException"/> or its IO error): nothing is written over what was not understood.
    /// </summary>
    public static void Change(string path, Action<Canto> change)
    {
        var (music, ext) = Music(path);
        Canto canto;
        using (var zip = ZipFile.OpenRead(path))
        {
            try
            {
                canto = (zip.GetEntry(CantoEntry) is { } entry ? Canto.FromJson(System.Text.Encoding.UTF8.GetString(Read(entry))) : null) ?? new Canto { Round = [] };
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new InvalidDataException(L.T("Le parti, l'ordine e i registri salvati in questo canto non si leggono."), ex);
            }
        }
        change(canto);
        Save(path, music, ext, canto);
    }

    /// <summary>
    /// Writes a package: the music (bytes and the extension of its kind) and the canto (may be empty: sections set later).
    /// Written beside and renamed at the end, so a failed save never leaves a broken file.
    /// </summary>
    public static void Save(string path, byte[] music, string musicExtension, Canto canto) =>
        Save(path, music, musicExtension, System.Text.Encoding.UTF8.GetBytes(canto.ToJson()));

    /// <summary>Replaces the music inside the package (words fixed by hand, 6 Nov 2026), keeping its canto byte for byte.</summary>
    /// <remarks><paramref name="extension"/> changes the kind stored (a MIDI canto can come back as MusicXML, 17 Nov 2026).</remarks>
    public static void ReplaceMusic(string path, byte[] music, string? extension = null)
    {
        byte[] canto;
        using (var zip = ZipFile.OpenRead(path))
            canto = zip.GetEntry(CantoEntry) is { } entry ? Read(entry) : System.Text.Encoding.UTF8.GetBytes(new Canto { Round = [] }.ToJson());
        Save(path, music, extension ?? Music(path).Extension, canto);
    }

    private static void Save(string path, byte[] music, string musicExtension, byte[] canto) =>
        Rewrite(path, music, musicExtension, canto, File.Exists(path) ? Extras(path) : []);

    /// <summary>Written through <see cref="Ripieno.Core.Io.SafeFile"/>, the owner of the write that never leaves a broken file.</summary>
    private static void Rewrite(string path, byte[] music, string musicExtension, byte[] canto, IReadOnlyList<(string Name, byte[] Data)> extras) =>
        Ripieno.Core.Io.SafeFile.Write(path, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            Write(zip, CantoEntry, canto, CompressionLevel.Optimal);
            // The score is already compressed (.mxl) or tiny (.mid)
            Write(zip, MusicName + musicExtension.ToLowerInvariant(), music, CompressionLevel.Fastest);
            foreach (var (name, data) in extras)
                Write(zip, name, data, name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        });

    private static bool IsExtra(ZipArchiveEntry e) =>
        e.FullName != CantoEntry && !Path.GetFileNameWithoutExtension(e.Name).Equals(MusicName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The other files kept in the package (scanned pages, doubts, title), name and bytes.</summary>
    private static List<(string Name, byte[] Data)> Extras(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Where(IsExtra).Select(e => (e.FullName, Read(e))).ToList();
    }

    /// <summary>The names of the other files kept in the package.</summary>
    public static IReadOnlyList<string> ExtraNames(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Where(IsExtra).Select(e => e.FullName).ToList();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A file kept in the package (a scanned page, the doubts…), null when it has none.</summary>
    public static byte[]? ReadExtra(string path, string name)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.FirstOrDefault(e => IsExtra(e) && e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } entry ? Read(entry) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Files put into the package or taken out of it (null bytes = taken out), music and canto untouched; one rewrite.</summary>
    public static void WriteExtras(string path, IReadOnlyDictionary<string, byte[]?> changes)
    {
        if (changes.Count == 0) return;
        var (music, ext) = Music(path);
        byte[] canto;
        using (var zip = ZipFile.OpenRead(path))
            canto = zip.GetEntry(CantoEntry) is { } entry ? Read(entry) : System.Text.Encoding.UTF8.GetBytes(new Canto { Round = [] }.ToJson());
        var extras = Extras(path).Where(x => !changes.ContainsKey(x.Name)).ToList();
        foreach (var (name, data) in changes) if (data != null) extras.Add((name, data));
        Rewrite(path, music, ext, canto, extras);
    }

    /// <summary>
    /// A package made from a loose music file: its bytes and its canto (the one beside it, else an empty one). Returns the
    /// package's path (<paramref name="package"/>, or beside the music when null). The loose file is left as it is.
    /// </summary>
    public static string FromLooseFile(string musicPath, Canto? canto = null, string? package = null)
    {
        package ??= PathFor(musicPath);
        canto ??= Canto.Beside(musicPath) ?? new Canto { Round = [] };
        canto.File = Path.GetFileName(package);
        // A package already there under this name is ANOTHER canto being replaced: its scanned pages, doubts and title
        // do not belong to this music (19 Dec 2026), so nothing of it is kept
        Rewrite(package, File.ReadAllBytes(musicPath), Path.GetExtension(musicPath), System.Text.Encoding.UTF8.GetBytes(canto.ToJson()), []);
        return package;
    }

    /// <summary>Replaces the canto inside the package, keeping its music.</summary>
    public static void SaveCanto(string path, Canto canto)
    {
        var (music, ext) = Music(path);
        canto.File = Path.GetFileName(path);
        Save(path, music, ext, canto);
    }

    /// <summary>
    /// The stops <paramref name="stops"/> of <paramref name="organ"/> written into the canto as saved in the package, everything
    /// else in it untouched (the other organs' stops above all: 14 Nov 2026, user «per ogni organo che salvo i registri me li
    /// salva legati all'organo»). False when the package has no confirmed canto yet: the stops then go with its first save.
    /// </summary>
    public static bool SaveRegistration(string path, string organ, string[] stops)
    {
        // ReadCanto: a canto not read throws, it is never «not confirmed yet» (the caller says the stops were not saved)
        if (organ.Length == 0 || ReadCanto(path) is not { } stored) return false;
        stored.Registrations[organ] = stops;
        SaveCanto(path, stored);
        return true;
    }

    /// <summary>The most one entry may hold unpacked: a foreign package cannot fill the memory while the archive is only listed.</summary>
    private const long MaxEntryBytes = 512L * 1024 * 1024;

    private static byte[] Read(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes) throw new InvalidDataException(L.F("«{0}» nel canto è troppo grande per essere letto.", entry.Name));
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static void Write(ZipArchive zip, string name, byte[] data, CompressionLevel level)
    {
        using var s = zip.CreateEntry(name, level).Open();
        s.Write(data);
    }
}
