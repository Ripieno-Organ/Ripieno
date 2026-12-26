using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripieno.Player.Engine.Loading.Composition;

/// <summary>
/// A «composizione» (28 Nov 2026, user's idea): an organ made of stops taken from the caches of other organs on this PC.
/// It holds no sound: only which stops of which caches, where they go and how they are aligned (pitch, level, microphones,
/// missing notes). At load <see cref="CompositionBuilder.Unpack"/> writes from it a working .organ whose pipes read their
/// samples straight from the source caches (<see cref="WholeOrganPack"/> opened on this file routes every key to its
/// source). It names the caches by their path on this PC: it is usable only here and only in Ripieno, by design.
/// </summary>
public sealed class OrganComposition
{
    public const string Extension = ".ripienoComposizione";

    /// <summary>Folder of the compositions inside Ripieno's work folder (%LocalAppData%\Ripieno).</summary>
    public const string FolderName = "Composizioni";

    public int Format { get; set; } = 1;
    public string Name { get; set; } = "";

    public List<CompositionSource> Sources { get; set; } = new();

    /// <summary>The divisions of the new console; when <see cref="HasPedal"/> the first is the pedal.</summary>
    public List<CompositionDivision> Divisions { get; set; } = new();

    public List<CompositionStop> Stops { get; set; } = new();
    public List<CompositionCoupler> Couplers { get; set; } = new();

    /// <summary>
    /// Old compositions only: the theme chosen before the console's look had a step of its own (30 Nov 2026). The look is now
    /// the organ's own (PlayerSettings.OrganViews of the working .organ); this is read only to start the look of a
    /// composition that has none yet; Ripieno no longer sets it.
    /// </summary>
    public string? Theme { get; set; }

    /// <summary>
    /// The name the working .organ is made under (<see cref="CompositionBuilder.OrganPathOf"/>), pinned when the composition
    /// is opened again (19 Dec 2026): renamed afterwards, it keeps its folder, so the organ keeps its settings (look,
    /// sound, microphones, registrations). null = <see cref="Name"/>.
    /// </summary>
    public string? WorkName { get; set; }

    /// <summary>The pitch of A every stop is brought to, chosen by the user among the measured pitches of the sources.</summary>
    public double PitchHz { get; set; } = 440;

    /// <summary>Keys a stop lacks: silent, or played by the nearest pipe transposed.</summary>
    public MissingNotes Missing { get; set; } = MissingNotes.Silent;

    /// <summary>
    /// Every source's reference principal brought to the mean of them all; the stops of a source keep their balance. The
    /// loudness itself is the general one (12 Dec 2026: the «which organ» choice is gone, a saved «LevelSource» is ignored).
    /// </summary>
    public bool AlignLevels { get; set; } = true;

    /// <summary>Every pipe tuned onto equal temperament at <see cref="PitchHz"/> (celestes keep their beat).</summary>
    public bool EqualTemperament { get; set; } = true;

    /// <summary>Audio choices given to the organ when it is first made (the organ's settings own them afterwards).</summary>
    public CompositionAudio Audio { get; set; } = new();

    /// <summary>What was measured on the samples: kept, so it is never measured again (rule «computed once, kept»).</summary>
    public Dictionary<string, SampleMeasure> Measures { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per source (its <see cref="CompositionSource.Id"/>): the measured pitch and reference level.</summary>
    public Dictionary<string, SourceMeasure> SourceMeasures { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool HasPedal => Divisions.Count > 0 && Divisions[0].Pedal;

    public static bool Is(string? path) => path != null && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where the compositions of this PC are kept.</summary>
    public static string FolderIn(string workFolder) => Path.Combine(workFolder, FolderName);

    /// <summary>Every composition of the folder (none when it does not exist).</summary>
    public static IReadOnlyList<string> All(string workFolder)
    {
        string folder = FolderIn(workFolder);
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + Extension) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static OrganComposition Read(string path)
    {
        var c = JsonSerializer.Deserialize<OrganComposition>(File.ReadAllText(path), Json)
            ?? throw new InvalidDataException(L.T("La composizione non si legge:") + " " + path);
        c.Measures = new Dictionary<string, SampleMeasure>(c.Measures, StringComparer.OrdinalIgnoreCase);
        c.SourceMeasures = new Dictionary<string, SourceMeasure>(c.SourceMeasures, StringComparer.OrdinalIgnoreCase);
        return c;
    }

    /// <summary>Written whole to a temporary file and then moved over: a composition is never left half written.</summary>
    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Ripieno.Core.Io.SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>A file name for <paramref name="name"/> in the folder that no other composition has.</summary>
    public static string FreePath(string workFolder, string name)
    {
        string safe = string.Concat(name.Select(ch => Ripieno.Core.Io.FileNames.Invalid.Contains(ch) ? '_' : ch)).Trim();
        if (safe.Length == 0) safe = "Composizione";
        string folder = FolderIn(workFolder);
        string path = Path.Combine(folder, safe + Extension);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{safe} ({n}){Extension}");
        return path;
    }

    public CompositionSource? Source(string id) => Sources.FirstOrDefault(s => s.Id == id);
}

public enum MissingNotes
{
    /// <summary>The keys the stop lacks stay silent.</summary>
    Silent,
    /// <summary>Each lacking key plays the nearest pipe of the stop, transposed onto it.</summary>
    Transposed,
}

/// <summary>A cache stops are taken from.</summary>
/// <param name="Id">Short name used inside the composed organ («F01»): the folder its samples are read under.</param>
public sealed class CompositionSource
{
    public string Id { get; set; } = "";
    public string Cache { get; set; } = "";
    public string OrganName { get; set; } = "";
}

public sealed class CompositionDivision
{
    public string Name { get; set; } = "";
    public bool Pedal { get; set; }
    public int Keys { get; set; } = 61;
    public bool Tremulant { get; set; }
    public bool SwellBox { get; set; }
}

/// <summary>One stop of a source, placed on a division of the composition.</summary>
public sealed class CompositionStop
{
    public string Source { get; set; } = "";
    /// <summary>Index of the manual in the source's .organ (0 = its pedal when it has one).</summary>
    public int SourceManual { get; set; }
    /// <summary>Index of the stop in that manual.</summary>
    public int SourceStop { get; set; }
    /// <summary>The stop's name in its source, to tell the user what went missing when the source changed.</summary>
    public string SourceName { get; set; } = "";
    public bool FromPedal { get; set; }
    public int Division { get; set; }
    public string Name { get; set; } = "";
}

public sealed class CompositionCoupler
{
    public string Name { get; set; } = "";
    /// <summary>The division the coupler sits on (that plays).</summary>
    public int On { get; set; }
    /// <summary>The division whose stops it brings.</summary>
    public int From { get; set; }
}

public sealed class CompositionAudio
{
    public bool ReverbOn { get; set; }
    public string ReverbRoom { get; set; } = "Chiesa";
    public double ReverbWetDb { get; set; } = -6;
}

/// <summary>A sample measured once: its natural pitch (0 = none found) and the level of its steady part.</summary>
public sealed record SampleMeasure(double Hz, double Db);

/// <summary>A source as measured: how far from A = 440 its pipes stand, and the level of its reference stop.</summary>
/// <param name="Cents">Median offset of its pipes from equal temperament at A = 440.</param>
/// <param name="ReferenceDb">Level of its reference principal (or of its stops when it has none).</param>
/// <param name="Reference">Name of the stop the level was measured on.</param>
public sealed record SourceMeasure(double Cents, double ReferenceDb, string Reference)
{
    [JsonIgnore]
    public double PitchHz => 440 * Math.Pow(2, Cents / 1200);
}
