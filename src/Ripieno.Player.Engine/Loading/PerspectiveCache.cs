using System.Text.Json;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// The measured microphones of an organ (<see cref="PerspectiveProfile"/>) kept in the organ's cache folder (28 Oct 2026:
/// measuring them reads a few files of every microphone not loaded, at every load, and the simulated microphones waited
/// for it). The measure depends on the samples only, not on which microphones are loaded; it is read again when the
/// .organ changes or the measure itself does (<see cref="Version"/>).
/// </summary>
public static class PerspectiveCache
{
    /// <summary>Raised whenever PerspectiveAnalyzer measures differently (or the file's layout changes).</summary>
    private const int Version = 9;
    private const string FileName = "microfoni.json";

    // Measures not taken are NaN
    private static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static string? PathFor(string? cacheRoot, string organPath) => OrganMeasureFile.PathFor(cacheRoot, organPath, FileName);

    /// <summary>The profile measured before for this very .organ, null when there is none or it is out of date.</summary>
    /// <summary>
    /// The measures kept are not read: every microphone is measured again and saved over them (RipienoCheck --rimisura,
    /// to see a change of the analyzer on an organ already measured; the copy inside the organ's cache is replaced too).
    /// </summary>
    public static bool Remeasure { get; set; }

    public static PerspectiveProfile? Read(string? path, string organPath) => Remeasure ? null : OrganMeasureFile.Read<PerspectiveProfile>(path, organPath, Version, Json);

    public static void Write(string? path, string organPath, PerspectiveProfile profile) => OrganMeasureFile.Write(path, organPath, Version, profile, Json);

    // ---------------------------------------------------------------- the only microphone of a set («Lontano» built from it)

    /// <summary>Raised whenever PerspectiveAnalyzer.MeasureSingle measures differently.</summary>
    private const int SingleVersion = 2;
    private const string SingleFileName = "microfono-unico.json";

    public static string? SinglePathFor(string? cacheRoot, string organPath) => OrganMeasureFile.PathFor(cacheRoot, organPath, SingleFileName);

    /// <summary>
    /// The only microphone measured for this .organ and this way of loading (16 Nov 2026: measured again at every load it
    /// took 13.5 s of Litomysl's 15.7 s analysis). Mono/stereo and «Su richiesta» (only the starts in memory) change what
    /// MeasureSingle sees, so one measure is kept for every way of loading used (user: going to mono and back must not
    /// measure again what was already measured).
    /// </summary>
    public static PerspectiveMeasure? ReadSingle(string? path, string organPath, string shape) => Remeasure ? null :
        OrganMeasureFile.Read<Dictionary<string, PerspectiveMeasure>>(path, organPath, SingleVersion, Json)?.GetValueOrDefault(shape);

    /// <summary>Adds the measure of this way of loading to the ones kept, the others stay.</summary>
    public static void WriteSingle(string? path, string organPath, string shape, PerspectiveMeasure measure)
    {
        var kept = OrganMeasureFile.Read<Dictionary<string, PerspectiveMeasure>>(path, organPath, SingleVersion, Json) ?? new Dictionary<string, PerspectiveMeasure>();
        kept[shape] = measure;
        OrganMeasureFile.Write(path, organPath, SingleVersion, kept, Json);
    }
}
