using System.Text.Json;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// A measure of an organ kept as JSON in its cache folder, stamped with a version and the .organ's size and time:
/// read back only while all three still match, otherwise (or on any read error) it is simply missing. Writing goes
/// through a temporary file; failures are ignored, the file is only a speed-up.
/// </summary>
internal static class OrganMeasureFile
{
    private sealed record Stamped<T>(int Version, long OrganSize, long OrganTicks, T Payload);

    public static string? PathFor(string? cacheRoot, string organPath, string fileName) =>
        string.IsNullOrEmpty(cacheRoot) ? null : Path.Combine(SampleCache.OrganFolder(cacheRoot, organPath), fileName);

    public static T? Read<T>(string? path, string organPath, int version, JsonSerializerOptions? options = null) where T : class
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var entry = JsonSerializer.Deserialize<Stamped<T>>(File.ReadAllBytes(path), options);
            var organ = new FileInfo(organPath);
            return entry != null && entry.Version == version && entry.OrganSize == organ.Length && entry.OrganTicks == organ.LastWriteTimeUtc.Ticks
                ? entry.Payload
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            EngineLog.Report("misure dell'organo non lette " + path, ex);
            return null;
        }
    }

    public static void Write<T>(string? path, string organPath, int version, T payload, JsonSerializerOptions? options = null)
    {
        if (path == null) return;
        try
        {
            var organ = new FileInfo(organPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new Stamped<T>(version, organ.Length, organ.LastWriteTimeUtc.Ticks, payload), options));
            File.Move(temp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            EngineLog.Report("misure dell'organo non salvate " + path, ex);
        }
    }
}
